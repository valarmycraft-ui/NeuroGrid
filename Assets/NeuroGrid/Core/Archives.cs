using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NeuroGrid.Core {
  /// <summary>One line of the table of contents of an archive.</summary>
  public sealed class ArchiveEntry {
    /// <summary>As it is written in the archive, with "/" between folders and none at the end. Only for reading: it can be anything, also a trap.</summary>
    public string Path { get; internal set; }
    public string Name => Path.Substring(Path.LastIndexOf('/') + 1);
    public bool IsFolder { get; internal set; }
    /// <summary>A symbolic link. It is not unpacked.</summary>
    public bool IsLink { get; internal set; }
    /// <summary>Needs a password, so it cannot be unpacked here.</summary>
    public bool Encrypted { get; internal set; }
    /// <summary>Bytes when unpacked, as the archive claims.</summary>
    public long Size { get; internal set; }
    public long Packed { get; internal set; }
    /// <summary>UTC. Default if unknown.</summary>
    public DateTime Modified { get; internal set; }
    internal uint Crc;
    internal int Method;
    internal long Offset;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>Where this line begins in the archive.</summary>
    internal long Place;
#endif
  }

  public sealed class ArchiveListing {
    internal Fail Unsafe;
    public string Path { get; internal set; }
    public IReadOnlyList<ArchiveEntry> Entries { get; internal set; }
    public int Files { get; internal set; }
    /// <summary>Bytes of everything when unpacked.</summary>
    public long Bytes { get; internal set; }
    /// <summary>Why it will not be unpacked, for people, or "".</summary>
    public string Problem => Unsafe == null ? "" : Unsafe.Message;
  }

  /// <summary>
  /// ZIP archives. They come from anywhere, so nothing in them is believed: no path may leave the new folder, and no more is written than was announced.
  /// Packing and unpacking are jobs, see Jobs.Zip and Jobs.Unzip.
  /// </summary>
  public static class Archives {
    /// <summary>So much stays free on the drive.</summary>
    internal const long Reserve = 256 << 20;
    const int MaxEntries = 500000;
    const long MaxDirectory = 256 << 20;
    /// <summary>Ordinary files hardly ever shrink to a hundredth. Small ones do no harm.</summary>
    const long SuspectBytes = 2L << 30, SuspectRatio = 250;

    /// <summary>Reads the table of contents. Throws FileTrouble. Refuses archives that lie only in the cloud, as reading would download them.</summary>
    public static Task<ArchiveListing> Read(string path, CancellationToken token = default) {
      path = Paths.Normalize(path);
      return Task.Run(() => {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Win32.NoDialogs();
        try {
          if (Win32.LookThrough(path).OnlineOnly) throw new Fail(Trouble.Unreachable, () => L.T("Dieses Archiv liegt nur in der Cloud", "This archive is only in the cloud"));
          using var file = Win32.OpenRead(path);
          return ReadListing(file, path, token);
        } catch (Exception error) {
          throw Fail.Public(error);
        }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        Linux.NoDialogs();
        try {
          using var file = Linux.OpenRead(path);
          return ReadListing(file, path, token);
        } catch (Exception error) {
          throw Fail.Public(error);
        }
#endif
      });
    }

    static Fail Broken() => new Fail(Trouble.Invalid, () => L.T("das ist kein ZIP-Archiv, oder es ist beschädigt", "this is not a ZIP archive, or it is damaged"));
    static Fail TooMuch() => new Fail(Trouble.Invalid, () => L.T("darin sind zu viele Dateien", "there are too many files in it"));

    static ArchiveListing ReadListing(Stream file, string path, CancellationToken token) {
      var entries = ReadDirectory(file, token);
      var listing = new ArchiveListing { Path = path, Entries = entries };
      foreach (var entry in entries) {
        if (entry.IsFolder) continue;
        listing.Files++;
        listing.Bytes = Sum(listing.Bytes, entry.Size);
      }
      listing.Unsafe = FindTrap(entries, listing.Bytes, file.Length);
      return listing;
    }

    static long Sum(long a, long b) => a > long.MaxValue - b ? long.MaxValue : a + b;

    static byte[] ReadAt(Stream file, long position, int count) {
      if (position < 0 || position + count > file.Length) throw Broken();
      var bytes = new byte[count];
      file.Position = position;
      for (var at = 0; at < count;) {
        var more = file.Read(bytes, at, count - at);
        if (more == 0) throw Broken();
        at += more;
      }
      return bytes;
    }

    static ushort U16(byte[] bytes, int at) => BitConverter.ToUInt16(bytes, at);
    static uint U32(byte[] bytes, int at) => BitConverter.ToUInt32(bytes, at);
    static long I64(byte[] bytes, int at) {
      var value = BitConverter.ToInt64(bytes, at);
      return value >= 0 ? value : throw Broken();
    }

    /// <summary>The part of .NET for this hides what matters here: passwords, checksums and what kind of thing an entry is.</summary>
    static List<ArchiveEntry> ReadDirectory(Stream file, CancellationToken token) {
      // It is described at the very end, in front of a comment of unknown length.
      var tail = ReadAt(file, Math.Max(0, file.Length - 65557), (int)Math.Min(file.Length, 65557));
      var end = tail.Length - 22;
      while (end >= 0 && !(U32(tail, end) == 0x06054b50 && end + 22 + U16(tail, end + 20) <= tail.Length)) end--;
      if (end < 0) throw Broken();
      long count = U16(tail, end + 10), size = U32(tail, end + 12), offset = U32(tail, end + 16);
      var position = file.Length - tail.Length + end;
      if (count == 0xffff || size == 0xffffffff || offset == 0xffffffff) {
        if (end >= 20 && U32(tail, end - 20) == 0x07064b50) {
          var large = ReadAt(file, I64(tail, end - 12), 56);
          if (U32(large, 0) != 0x06064b50) throw Broken();
          (count, size, offset) = (I64(large, 32), I64(large, 40), I64(large, 48));
        }
      }
      if (count > MaxEntries || size > MaxDirectory) throw TooMuch();
      if (offset > position || size > position - offset) throw Broken();

      var bytes = ReadAt(file, offset, (int)size);
      var list = new List<ArchiveEntry>();
      var at = 0;
      for (long i = 0; i < count; i++) {
        if (token.IsCancellationRequested) throw new Cancelled();
        if (at + 46 > bytes.Length || U32(bytes, at) != 0x02014b50) throw Broken();
        int nameLength = U16(bytes, at + 28), extraLength = U16(bytes, at + 30), next = at + 46 + nameLength + extraLength + U16(bytes, at + 32);
        if (next > bytes.Length) throw Broken();
        list.Add(ReadEntry(bytes, at, nameLength, extraLength));
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        list[list.Count - 1].Place = offset + at;
#endif
        at = next;
      }
      return list;
    }

    static ArchiveEntry ReadEntry(byte[] bytes, int at, int nameLength, int extraLength) {
      var flags = U16(bytes, at + 8);
      var entry = new ArchiveEntry {
        Encrypted = (flags & 1) != 0, Method = U16(bytes, at + 10), Crc = U32(bytes, at + 16),
        Packed = U32(bytes, at + 20), Size = U32(bytes, at + 24), Offset = U32(bytes, at + 42), Modified = DosTime(U16(bytes, at + 14), U16(bytes, at + 12)),
      };
      var name = new byte[nameLength];
      Array.Copy(bytes, at + 46, name, 0, nameLength);
      string text = null;
      for (int extra = at + 46 + nameLength, end = extra + extraLength; extra + 4 <= end;) {
        int kind = U16(bytes, extra), length = U16(bytes, extra + 2), data = extra + 4;
        extra = data + length;
        if (extra > end) break;
        if (kind == 1) {
          // Only what did not fit into 32 bits is here.
          if (entry.Size == 0xffffffff && data + 8 <= extra) (entry.Size, data) = (I64(bytes, data), data + 8);
          if (entry.Packed == 0xffffffff && data + 8 <= extra) (entry.Packed, data) = (I64(bytes, data), data + 8);
          if (entry.Offset == 0xffffffff && data + 8 <= extra) entry.Offset = I64(bytes, data);
        } else if (kind == 0x5455 && length >= 5 && (bytes[data] & 1) != 0) {
          entry.Modified = DateTime.UnixEpoch.AddSeconds((int)U32(bytes, data + 1));
        } else if (kind == 0x7075 && length > 5) {
          text = Encoding.UTF8.GetString(bytes, data + 5, length - 5);
        }
      }
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      text = (text ?? Text(name, (flags & 0x800) != 0)).Replace('\\', '/');
      int system = bytes[at + 5], type = (int)(U32(bytes, at + 38) >> 28);
      // Unix and macOS write there what kind of file it is.
      if (system == 3 || system == 19) entry.IsLink = type == 10;
      else entry.IsLink = (U32(bytes, at + 38) & Win32.AttributeReparse) != 0;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      int system = bytes[at + 5], type = (int)(U32(bytes, at + 38) >> 28);
      text = text ?? Text(name, (flags & 0x800) != 0);
      // Only convert Windows archive separators; keep POSIX backslashes literal.
      if (system == 0) text = text.Replace('\\', '/');
      if (system == 3 || system == 19) entry.IsLink = type == 10;
      else entry.IsLink = (U32(bytes, at + 38) & 0x400U) != 0;
#endif
      entry.IsFolder = text.EndsWith("/", StringComparison.Ordinal);
      entry.Path = entry.IsFolder ? text.Substring(0, text.Length - 1) : text;
      return entry;
    }

    static readonly UTF8Encoding Strict = new UTF8Encoding(false, true);

    /// <summary>Many programs write UTF-8 without saying so. Text in an old character set practically never looks like it by chance.</summary>
    static string Text(byte[] name, bool isUtf8) {
      try {
        return isUtf8 ? Encoding.UTF8.GetString(name) : Strict.GetString(name);
      } catch (ArgumentException) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        return Win32.OldText(name);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        return Linux.OldText(name);
#endif
      }
    }

    static DateTime DosTime(int date, int time) {
      try {
        return new DateTime(1980 + (date >> 9), date >> 5 & 15, date & 31, time >> 11, time >> 5 & 63, (time & 31) * 2, DateTimeKind.Local).ToUniversalTime();
      } catch (ArgumentException) {
        return default;
      }
    }

    // Unpacking

    /// <summary>What makes an archive dangerous as a whole, or null.</summary>
    static Fail FindTrap(List<ArchiveEntry> entries, long bytes, long length) {
      foreach (var entry in entries) {
        var path = entry.Path;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        var isDrive = path.Length > 1 && path[1] == ':';
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        // A colon is a letter like any other here.
        const bool isDrive = false;
#endif
        if (path.StartsWith("/", StringComparison.Ordinal) || isDrive || Array.IndexOf(path.Split('/'), "..") >= 0) {
          return new Fail(Trouble.Invalid, () => L.T($"darin will „{path}“ an einen anderen Ort als den neuen Ordner. So etwas entpackt NeuroGrid nicht", $"“{path}” in it wants to get to another place than the new folder. NeuroGrid does not unpack such things"));
        }
      }
      var bomb = new Fail(Trouble.Invalid, () => L.T("es würde entpackt riesig. Das sieht nach einer Falle aus", "it would become huge when unpacked. That looks like a trap"));
      if (bytes > SuspectBytes && bytes / SuspectRatio > length) return bomb;
      // Entries that share the same packed bytes are a trick to look harmless.
      var ordered = entries.FindAll(entry => entry.Packed > 0);
      ordered.Sort((a, b) => a.Offset.CompareTo(b.Offset));
      long end = 0;
      foreach (var entry in ordered) {
        if (entry.Offset < end) return bomb;
        end = Sum(entry.Offset, Sum(30, entry.Packed));
      }
      return end > length ? Broken() : null;
    }

    static readonly Func<string> IsLinkText = () => L.T("Verknüpfungen werden nicht entpackt", "links are not unpacked"), NeedsPassword = () => L.T("braucht ein Kennwort", "needs a password"),
      Damaged = () => L.T("ist beschädigt", "is damaged"), Twice = () => L.T("ist doppelt im Archiv", "is in the archive twice");

    /// <summary>
    /// Unpacks everything into a new folder `temp` and notes it in `tree`, also if it fails in the middle. `ready` hears how much there is to do before anything is written,
    /// and may refuse. What cannot be unpacked is left out and noted.
    /// </summary>
    internal static void Extract(string path, string temp, Tree tree, IFlow flow, List<Func<string>> skipped, Action<long, int> ready) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      using var file = Win32.OpenRead(path);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      using var file = Linux.OpenRead(path);
#endif
      using var watch = new CancellationTokenSource();
      var listing = ReadListing(file, path, watch.Token);
      if (listing.Unsafe != null) throw new Fail(listing.Unsafe.Kind, () => $"{Say.Quote(path)}: {listing.Problem}");
      ready(listing.Bytes, listing.Entries.Count);
      var zone = ReadZone(path);
      file.Position = 0;
      ZipArchive archive;
      try {
        archive = new ZipArchive(file, ZipArchiveMode.Read, true, Encoding.UTF8);
      } catch (InvalidDataException) {
        throw Broken();
      }
      using (archive) {
        if (archive.Entries.Count != listing.Entries.Count) throw Broken();
        tree.To = temp;
        var made = new Dictionary<string, Part>(Paths.Comparer);
        MakeFolder(tree, made, "");
        for (var i = 0; i < listing.Entries.Count; i++) {
          if (flow.Cancelled) throw new Cancelled();
          var entry = listing.Entries[i];
          flow.At(entry.Name);
          var problem = Problem(entry, out var below);
          if (problem == null) {
            try {
              problem = entry.IsFolder ? MakeFolder(tree, made, below, entry.Modified) : Unpack(archive.Entries[i], entry, tree, made, below, zone, flow);
            } catch (Exception error) when (!(error is Cancelled) && Fail.KindOf(error) != Trouble.Full && Fail.KindOf(error) != Trouble.Unreachable) {
              problem = error is InvalidDataException ? Damaged : Fail.Text(error);
            }
          }
          flow.Step();
          if (problem != null) skipped.Add(() => L.T($"„{entry.Path}“ fehlt: {problem()}", $"“{entry.Path}” is missing: {problem()}"));
        }
      }
      if (tree.Parts.Count == 1 && skipped.Count > 0) throw new Fail(Trouble.Invalid, skipped[0]);
      // Last, because every new entry changes the time of its folder.
      for (var i = tree.Parts.Count - 1; i > 0; i--) if (tree.Parts[i].Kind == PartKind.Folder) Transfer.TrySetTimes(tree.ToOf(tree.Parts[i]), 0, tree.Parts[i].Modified);
    }

    /// <summary>Why an entry cannot become a file here, or null. `below` is its place in the new folder.</summary>
    static Func<string> Problem(ArchiveEntry entry, out string below) {
      below = "";
      if (entry.IsLink) return IsLinkText;
      if (entry.Encrypted) return NeedsPassword;
      foreach (var name in entry.Path.Split('/')) {
        if (name == "" || name == ".") continue;
        if (Names.Problem(name) != "") return () => Names.Problem(name);
        below += Paths.SepText + name;
      }
      return below == "" && !entry.IsFolder ? Damaged : null;
    }

    static Func<string> MakeFolder(Tree tree, Dictionary<string, Part> made, string below, DateTime modified = default) {
      if (!made.TryGetValue(below, out var part)) {
        if (below != "") {
          var problem = MakeFolder(tree, made, below.Substring(0, below.LastIndexOf(Paths.Sep)));
          if (problem != null) return problem;
        }
        part = new Part { Below = below, Kind = PartKind.Folder, ForFolder = true, Copied = 0 };
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Win32.CreateFolder(tree.ToOf(part));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        Linux.CreateFolder(tree.ToOf(part));
#endif
        tree.Parts.Add(part);
        made[below] = part;
      }
      if (part.Kind != PartKind.Folder) return Twice;
      if (modified != default) part.Modified = FileTime(modified);
      return null;
    }

    static long FileTime(DateTime time) =>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      time.Year < 1601 ? 0 : time.ToFileTimeUtc();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.FromDateTime(time);
#endif

    static Func<string> Unpack(ZipArchiveEntry source, ArchiveEntry entry, Tree tree, Dictionary<string, Part> made, string below, byte[] zone, IFlow flow) {
      if (made.ContainsKey(below)) return Twice;
      if (source.Length != entry.Size || source.CompressedLength != entry.Packed) return Damaged;
      var problem = MakeFolder(tree, made, below.Substring(0, below.LastIndexOf(Paths.Sep)));
      if (problem != null) return problem;
      var part = new Part { Below = below, Kind = PartKind.File, Size = entry.Size };
      var path = tree.ToOf(part);
      long written = 0;
      try {
        using (var input = source.Open())
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        using (var output = Win32.Create(path)) {
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        using (var output = Linux.Create(path)) {
#endif
          tree.Parts.Add(part);
          made[below] = part;
          var check = Crc32.Start;
          Transfer.CopyBytes(input, output, flow, (bytes, count) => {
            written += count;
            // More than was announced is a trap, or nonsense.
            if (written > entry.Size) throw new InvalidDataException();
            check = Crc32.Add(check, bytes, count);
            flow.Bytes(count);
          });
          if (written != entry.Size || Crc32.End(check) != entry.Crc) throw new InvalidDataException();
        }
        if (zone != null) {
          try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            using var note = Win32.CreateStream(path, Win32.ZoneStream);
            note.Write(zone, 0, zone.Length);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
            Linux.TryWriteXattr(path, Linux.ZoneStream, zone);
#endif
          } catch (Fail) { }
        }
        Transfer.TrySetTimes(path, 0, FileTime(entry.Modified));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        part.Copied = part.Modified = Win32.Look(path).Modified;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        part.Copied = part.Modified = Linux.Look(path).Modified;
#endif
        return null;
      } catch (Exception error) when (!(error is Cancelled)) {
        flow.Bytes(-written);
        if (made.Remove(below)) {
          tree.Parts.Remove(part);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
          Win32.Patiently(() => Win32.Delete(path, facts => !facts.IsFolder && !facts.IsLink));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
          Linux.Patiently(() => Linux.Delete(path, facts => !facts.IsFolder && !facts.IsLink, true));
#endif
        }
        throw;
      }
    }

    /// <summary>Where Windows notes that an archive came from the internet. Then everything in it did as well.</summary>
    static byte[] ReadZone(string path) {
      try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        using var note = Win32.OpenRead(path, Win32.ZoneStream);
        var bytes = new byte[(int)Math.Min(note.Length, 1 << 16)];
        var count = note.Read(bytes, 0, bytes.Length);
        Array.Resize(ref bytes, count);
        return bytes;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        return Linux.ReadXattr(path, Linux.ZoneStream);
#endif
      } catch (Exception error) when (error is Fail || error is IOException) {
        return null;
      }
    }

    // Packing

    static readonly DateTime First = new DateTime(1980, 1, 1), Last = new DateTime(2107, 12, 31);

    /// <summary>
    /// Writes a new archive and reads its table of contents again to make sure that it is complete. The file stays behind if this fails.
    /// `streamsLost` gets the files and folders with additional data, which no archive can hold.
    /// </summary>
    internal static void Write(List<Tree> trees, string path, IFlow flow, List<Func<string>> skipped, Action<string> streamsLost, Action finishing) {
      var expected = new List<(long Size, uint Crc)>();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      using (var file = Win32.Create(path))
      using (var archive = new ZipArchive(file, ZipArchiveMode.Create, false, Encoding.UTF8)) {
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      // By their place among all entries.
      var literal = new Dictionary<int, string>();
      var packed = 0;
      using var file = Linux.Create(path);
      using (var archive = new ZipArchive(file, ZipArchiveMode.Create, true, Encoding.UTF8)) {
#endif
        var tops = new HashSet<string>(Paths.Comparer);
        foreach (var tree in trees) {
          var top = Paths.Name(tree.From);
          for (var n = 2; !tops.Add(top); n++) top = Names.Numbered(Paths.Name(tree.From), n, tree.IsFolder);
          foreach (var part in tree.Parts) {
            if (flow.Cancelled) throw new Cancelled();
            var from = tree.FromOf(part);
            flow.At(Paths.Name(from));
            if (part.Kind == PartKind.Link) Transfer.Skip(skipped, from, new Fail(Trouble.Other, () => L.T("Verknüpfungen werden nicht mitgepackt", "links are not packed")));
            else {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
              var entryName = top + part.Below.Replace('\\', '/');
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
              // Keep backslashes in Linux filenames verbatim (do NOT convert '\\' to '/').
              var entryName = top + part.Below;
#endif
              var entry = Pack(archive, from, part, entryName, flow, skipped);
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
              if (entry.Size >= 0) {
                if (entryName.IndexOf('\\') >= 0) literal[packed] = entryName;
                packed++;
              }
#endif
              expected.Add(entry);
              if (entry.Size >= 0 && Transfer.HasStreams(from)) streamsLost(from);
            }
            flow.Step();
          }
        }
        expected.RemoveAll(entry => entry.Size < 0);
      }
      if (expected.Count == 0) throw new Fail(Trouble.Other, skipped[0]);
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      KeepBackslashes(file, path, literal);
#endif
      finishing();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.Flush(path);
      using var written = Win32.OpenRead(path);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.Flush(path);
      using var written = Linux.OpenRead(path);
#endif
      using var watch = new CancellationTokenSource();
      var entries = ReadDirectory(written, watch.Token);
      var good = entries.Count == expected.Count;
      for (var i = 0; good && i < entries.Count; i++) good = entries[i].Size == expected[i].Size && entries[i].Crc == expected[i].Crc;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      foreach (var pair in literal) good = good && entries[pair.Key].Path == pair.Value;
#endif
      if (!good) throw new Fail(Trouble.Other, () => L.T("das Archiv ist nicht vollständig geworden", "the archive did not become complete"));
    }

#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>
    /// .NET notes every entry as made by DOS, where a backslash separates folders. Every program that unpacks it would make folders of such a name. So these are
    /// noted as made by Unix, together with the rights, which would otherwise be read as none at all.
    /// </summary>
    static void KeepBackslashes(Stream file, string path, Dictionary<int, string> literal) {
      if (literal.Count == 0) return;
      List<ArchiveEntry> entries;
      using (var written = Linux.OpenRead(path)) entries = ReadDirectory(written, CancellationToken.None);
      foreach (var n in literal.Keys) {
        if (n >= entries.Count) return;
        file.Position = entries[n].Place + 5;
        file.WriteByte(3);
        var rights = entries[n].IsFolder ? 0x41ed0010 : 0x81a40000; // drwxr-xr-x, -rw-r--r--
        file.Position = entries[n].Place + 38;
        file.Write(BitConverter.GetBytes((uint)rights), 0, 4);
      }
    }
#endif

    /// <summary>Size and checksum of the new entry. The size is -1 if there is none.</summary>
    static (long Size, uint Crc) Pack(ZipArchive archive, string from, Part part, string name, IFlow flow, List<Func<string>> skipped) {
      Stream source = null;
      FileFacts facts;
      try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        facts = Win32.Look(from);
        if (facts.IsLink || facts.IsFolder != (part.Kind == PartKind.Folder)) throw Transfer.Changed();
        if (!facts.IsFolder) source = Win32.OpenRead(from);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        facts = Linux.Look(from);
        if (facts.IsLink || facts.IsFolder != (part.Kind == PartKind.Folder)) throw Transfer.Changed();
        if (!facts.IsFolder) source = Linux.OpenRead(from);
#endif
      } catch (Fail fail) {
        Transfer.Skip(skipped, from, fail);
        return (-1, 0);
      }
      using (source) {
        var entry = archive.CreateEntry(source == null ? name + "/" : name);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        var time = Win32.Time(facts.Modified).ToLocalTime();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        var time = Linux.ToDateTime(facts.Modified).ToLocalTime();
#endif
        entry.LastWriteTime = time < First ? First : time > Last ? Last : time;
        if (source == null) return (0, 0);
        long size = 0;
        var check = Crc32.Start;
        using (var target = entry.Open()) {
          Transfer.CopyBytes(source, target, flow, (bytes, count) => {
            size += count;
            check = Crc32.Add(check, bytes, count);
            flow.Bytes(count);
          });
        }
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if (size != facts.Size || !Win32.Look(from).IsFile(facts.Size, facts.Modified)) Transfer.Skip(skipped, from, Transfer.Changed());
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        if (size != facts.Size || !Linux.Look(from).IsFile(facts.Size, facts.Modified)) Transfer.Skip(skipped, from, Transfer.Changed());
#endif
        return (size, Crc32.End(check));
      }
    }

    static class Crc32 {
      public const uint Start = 0xffffffff;
      static readonly uint[] Table = MakeTable();

      static uint[] MakeTable() {
        // Four tables, to take four bytes at once.
        var table = new uint[1024];
        for (uint i = 0; i < 256; i++) {
          var value = i;
          for (var bit = 0; bit < 8; bit++) value = (value & 1) != 0 ? value >> 1 ^ 0xedb88320 : value >> 1;
          table[i] = value;
        }
        for (var i = 256; i < 1024; i++) table[i] = table[i - 256] >> 8 ^ table[table[i - 256] & 255];
        return table;
      }

      public static uint Add(uint check, byte[] bytes, int count) {
        var table = Table;
        var i = 0;
        for (; i + 4 <= count; i += 4) {
          check ^= (uint)(bytes[i] | bytes[i + 1] << 8 | bytes[i + 2] << 16 | bytes[i + 3] << 24);
          check = table[768 + (check & 255)] ^ table[512 + (check >> 8 & 255)] ^ table[256 + (check >> 16 & 255)] ^ table[check >> 24];
        }
        for (; i < count; i++) check = table[(check ^ bytes[i]) & 255] ^ check >> 8;
        return check;
      }

      public static uint End(uint check) => ~check;
    }
  }
}
