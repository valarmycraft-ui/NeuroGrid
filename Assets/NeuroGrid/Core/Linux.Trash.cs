#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NeuroGrid.Core {
  /// <summary>
  /// freedesktop.org Trash specification 1.0 implementation for Linux.
  /// Never copies across devices and never permanently deletes when no trash exists.
  /// </summary>
  static unsafe class LinuxTrash {
    public static readonly IBin Real = new FreedesktopBin();

    /// <summary>For tests: injects a fake home trash directory and/or mount topdir without touching the user's real trash.</summary>
    internal static string TestHomeTrash;
    internal static Func<string, string> TestTopDir;
    internal static Func<string, bool> TestDisableTrash;

    const int PatienceMs = 1500;
    /// <summary>The capacity of a bin that takes things of any size, so that they need not be measured.</summary>
    internal const long NoLimit = long.MaxValue / 2;

    sealed class FreedesktopBin : IBin {
      public long Capacity(string root) {
        if (TestDisableTrash != null && TestDisableTrash(root)) return 0;
        if (Linux.IsRootUser) return 0;
        // Things only get another path on the same drive, which needs no space. So a file goes into the trash even if it is larger than what is still free.
        return FindOrPrepareTrash(root, false, out _, out _) == null ? 0 : NoLimit;
      }

      public void Trash(IReadOnlyList<string> paths, Func<string, Fail> check, Func<bool> cancelled, Action<string, RecycledItem, Fail> done) {
        foreach (var path in paths) {
          if (cancelled()) return;
          if (check(path) is { } objection) {
            done(path, null, objection);
            continue;
          }
          try {
            var item = MoveOne(path);
            done(path, item, null);
          } catch (Fail fail) {
            done(path, null, fail);
          } catch (Exception error) {
            done(path, null, Fail.Of(Linux.Errno) is var f && f.Code != 0 ? f : new Fail(Trouble.Other, () => error.Message));
          }
        }
      }
    }

    static string HomeDir => Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    static string HomeTrashDir {
      get {
        if (!string.IsNullOrEmpty(TestHomeTrash)) return TestHomeTrash;
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var dataHome = !string.IsNullOrEmpty(xdg) ? xdg : Path.Combine(HomeDir, ".local", "share");
        return Path.Combine(dataHome, "Trash");
      }
    }

    static string TopDirOf(string path) {
      if (TestTopDir != null) return TestTopDir(path);
      return Linux.MountOf(path, true)?.MountPoint ?? "/";
    }

    static bool IsSameDevice(string a, string b) {
      try {
        return Linux.Look(a).Dev == Linux.Look(b).Dev;
      } catch (Fail) {
        return false;
      }
    }

    /// <summary>
    /// Resolves the freedesktop trash directory for an item or mount root.
    /// Rules: Home trash if on same device; otherwise $topdir/.Trash/$uid (ONLY if .Trash is a real dir with sticky bit);
    /// otherwise $topdir/.Trash-$uid.
    /// </summary>
    internal static string FindOrPrepareTrash(string pathOrRoot, bool create, out string relativeBase, out bool isHomeTrash) {
      relativeBase = null;
      isHomeTrash = false;
      if (TestDisableTrash != null && TestDisableTrash(pathOrRoot)) return null;

      var homeTrash = HomeTrashDir;
      var homeParent = Paths.Parent(homeTrash) ?? "/";
      if (Directory.Exists(homeTrash) || (create && Directory.Exists(homeParent))) {
        var refPath = Directory.Exists(homeTrash) ? homeTrash : homeParent;
        if (IsSameDevice(pathOrRoot, refPath)) {
          if (create && !EnsureTrashLayout(homeTrash)) return null;
          isHomeTrash = true;
          return homeTrash;
        }
      }

      var topdir = TopDirOf(pathOrRoot);
      if (string.IsNullOrEmpty(topdir)) return null;
      var uid = Linux.AccountIdNum.ToString(CultureInfo.InvariantCulture);

      // Option 1: $topdir/.Trash/$uid (must be real dir, NOT symlink, WITH sticky bit 01000).
      var sharedTrash = Paths.Join(topdir, ".Trash");
      try {
        if (Linux.Exists(sharedTrash)) {
          var st = Linux.Look(sharedTrash);
          if (st.IsFolder && !st.IsLink && (st.Mode & Linux.S_ISVTX) != 0) {
            var userShared = Paths.Join(sharedTrash, uid);
            if (!create || EnsureTrashLayout(userShared)) {
              relativeBase = topdir;
              return userShared;
            }
          }
        }
      } catch (Fail) { }

      // Option 2: $topdir/.Trash-$uid
      var personalTrash = Paths.Join(topdir, ".Trash-" + uid);
      try {
        if (create) {
          if (!EnsureTrashLayout(personalTrash)) return null;
        } else {
          if (Linux.Exists(personalTrash)) {
            var st = Linux.Look(personalTrash);
            if (!st.IsFolder || st.IsLink) return null;
          } else {
            // Check whether creating .Trash-$uid on topdir looks possible (writable mount, not root).
            var mount = Linux.MountOf(topdir, false);
            if (mount != null && mount.IsReadOnly) return null;
            var topSt = Linux.Look(topdir);
            if (!topSt.IsFolder) return null;
          }
        }
        relativeBase = topdir;
        return personalTrash;
      } catch (Fail) {
        return null;
      }
    }

    static bool EnsureTrashLayout(string trashDir) {
      try {
        Linux.EnsureWriteAllowed(trashDir);
        var uid = Linux.AccountIdNum;
        if (!Linux.Exists(trashDir)) Linux.CreateFolder(trashDir, 0x1C0 /* 0700 */);
        var st = Linux.Look(trashDir);
        if (!st.IsFolder || st.IsLink || st.Uid != uid) return false;
        foreach (var sub in new[] { "files", "info" }) {
          var p = Paths.Join(trashDir, sub);
          if (!Linux.Exists(p)) Linux.CreateFolder(p, 0x1C0 /* 0700 */);
          var subSt = Linux.Look(p);
          if (!subSt.IsFolder || subSt.IsLink || subSt.Uid != uid) return false;
        }
        return true;
      } catch (Fail) {
        return false;
      }
    }

    /// <summary>Moves one item into its freedesktop trash directory using O_EXCL for .trashinfo and RENAME_NOREPLACE for files/.</summary>
    static RecycledItem MoveOne(string path) {
      Linux.EnsureWriteAllowed(path);
      var facts = Linux.Look(path);
      if (facts.IsFolder) Linux.EnsureNoMountInside(path);

      var trashDir = FindOrPrepareTrash(path, true, out var relBase, out _);
      if (trashDir == null) {
        throw new Fail(Trouble.Other, () => L.T("Hier gibt es keinen Papierkorb, und endgültig löscht NeuroGrid nichts", "There is no recycle bin here, and NeuroGrid deletes nothing for good"));
      }
      var filesDir = Paths.Join(trashDir, "files");
      var infoDir = Paths.Join(trashDir, "info");
      var originalName = Paths.Name(path);
      var rawNow = DateTime.Now;
      // Truncate to whole seconds so the stored RecycledItem.Deleted matches the .trashinfo DeletionDate format exactly.
      var deletedAt = new DateTime(rawNow.Ticks - rawNow.Ticks % TimeSpan.TicksPerSecond, rawNow.Kind);
      var encodedPath = EncodeTrashPath(relBase != null ? RelativeTo(path, relBase) : path);
      var content = Encoding.ASCII.GetBytes($"[Trash Info]\nPath={encodedPath}\nDeletionDate={deletedAt:yyyy-MM-ddTHH:mm:ss}\n");

      // Step 1: Reserve unique .trashinfo atomically with O_CREAT | O_EXCL | O_NOFOLLOW.
      for (var n = 1; n < 10000; n++) {
        var trashName = NameInTrash(originalName, n, facts.IsFolder);
        var infoPath = Paths.Join(infoDir, trashName + ".trashinfo");
        var dataPath = Paths.Join(filesDir, trashName);

        Linux.RawFile infoFile;
        try {
          infoFile = Linux.Create(infoPath, 0x180 /* 0600 */);
        } catch (Fail fail) when (fail.Kind == Trouble.Conflict) {
          continue;
        }

        try {
          using (infoFile) {
            infoFile.Write(content, 0, content.Length);
          }
          Linux.Flush(infoPath);
          Linux.FlushDir(infoDir);
        } catch {
          TryUnlinkInfo(infoPath);
          throw;
        }

        // Step 2: Move item into files/ with RENAME_NOREPLACE (never overwrite, never copy!).
        try {
          Linux.Move(path, dataPath);
          return new RecycledItem {
            Original = path,
            IsFolder = facts.IsFolder,
            Size = facts.IsFolder ? 0 : facts.Size,
            Deleted = deletedAt.ToUniversalTime(),
            Data = dataPath,
            Info = infoPath,
            Mount = MountPointOf(filesDir),
          };
        } catch (Fail fail) {
          // Always clean up our own .trashinfo if move failed!
          TryUnlinkInfo(infoPath);
          if (fail.Kind == Trouble.Conflict) continue;
          if (fail.Code == Linux.EXDEV) {
            throw new Fail(Trouble.Other, () => L.T("Der Papierkorb liegt auf einem anderen Gerät. NeuroGrid kopiert nicht in den Papierkorb und löscht nichts endgültig", "The recycle bin is on another device. NeuroGrid does not copy into the recycle bin and deletes nothing for good"));
          }
          throw;
        }
      }
      throw new Fail(Trouble.Conflict, () => L.T("Es gibt im Papierkorb schon zu viele Einträge mit diesem Namen", "There are already too many entries with this name in the recycle bin"));
    }

    /// <summary>Null if that cannot be told: the thing is in the bin already then.</summary>
    static string MountPointOf(string path) {
      try {
        return Linux.MountOver(path)?.MountPoint;
      } catch (Fail) {
        return null;
      }
    }

    /// <summary>A name may have 255 bytes, but the one of its description is longer. So it gets shorter in the trash; the description knows the real one.</summary>
    static string NameInTrash(string name, int n, bool isFolder) {
      const int most = Linux.MaxNameBytes - 10 /* .trashinfo */;
      var text = Names.Numbered(name, n, isFolder);
      if (Linux.ByteLength(text) <= most) return text;
      var (stem, extension) = Names.Split(name, isFolder);
      if (Linux.ByteLength(extension) > most / 2) (stem, extension) = (name, "");
      while (Linux.ByteLength(text) > most) {
        stem = stem.Substring(0, stem.Length - (stem.Length > 1 && char.IsLowSurrogate(stem[stem.Length - 1]) ? 2 : 1));
        text = n < 2 ? stem + extension : $"{stem} ({n}){extension}";
      }
      return text;
    }

    static void TryUnlinkInfo(string infoPath) {
      try {
        Linux.Delete(infoPath, f => !f.IsFolder && !f.IsLink, true);
      } catch (Fail) { }
    }

    static string RelativeTo(string path, string topdir) {
      if (topdir == "/") return path;
      if (path.StartsWith(topdir + "/", StringComparison.Ordinal)) return path.Substring(topdir.Length + 1);
      return path;
    }

    /// <summary>URL-encodes bytes according to freedesktop Trash 1.0 (leaves unreserved ASCII and '/' untouched).</summary>
    internal static string EncodeTrashPath(string path) {
      var bytes = Linux.ToBytesZ(path);
      var sb = new StringBuilder(bytes.Length * 2);
      for (var i = 0; i < bytes.Length - 1; i++) {
        var b = bytes[i];
        var ok = (b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z') || (b >= '0' && b <= '9') || b == '-' || b == '.' || b == '_' || b == '~' || b == '/';
        if (ok) sb.Append((char)b);
        else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
      }
      return sb.ToString();
    }

    static bool IsHex(char c) => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

    internal static string DecodeTrashPath(string encoded) {
      var bytes = new List<byte>(encoded.Length);
      for (var i = 0; i < encoded.Length; i++) {
        if (encoded[i] == '%' && i + 2 < encoded.Length && IsHex(encoded[i + 1]) && IsHex(encoded[i + 2])) {
          bytes.Add(byte.Parse(encoded.Substring(i + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
          i += 2;
        } else if (encoded[i] < 0x80) {
          bytes.Add((byte)encoded[i]);
        } else {
          // Preserve unescaped UTF-8 characters written by other file managers without 8-bit truncation.
          var len = char.IsHighSurrogate(encoded[i]) && i + 1 < encoded.Length && char.IsLowSurrogate(encoded[i + 1]) ? 2 : 1;
          bytes.AddRange(Encoding.UTF8.GetBytes(encoded.Substring(i, len)));
          i += len - 1;
        }
      }
      return Linux.FromBytes(bytes.ToArray(), out _);
    }

    // --- Listing ---

    /// <summary>Drives that did not answer the last time. What is in their trash is not in the list.</summary>
    public static IReadOnlyList<string> Silent { get; private set; } = Array.Empty<string>();

    /// <summary>Questions that are still open. Every one of them keeps a thread waiting, so there is only one per drive.</summary>
    static readonly Dictionary<string, Task<List<RecycledItem>>> asking = new Dictionary<string, Task<List<RecycledItem>>>(StringComparer.Ordinal);

    /// <summary>Waits for other drives only for a moment, so that one that hangs does not keep the rest from the user.</summary>
    public static Task<List<RecycledItem>> List(CancellationToken token = default) => Task.Run(() => {
      var home = HomeTrashDir;
      var others = TestTopDir != null ? new List<string>()
        : Linux.ReadMounts(false).Where(mount => mount.MountPoint != "/").GroupBy(mount => mount.MountPoint).Where(same => !same.Last().IsPseudo).Select(same => same.Key).ToList();
      var answers = others.Select(Ask).ToArray();
      var all = string.IsNullOrEmpty(home) ? new List<RecycledItem>() : ListFolder(home, null, token);
      Task.WaitAll(answers, PatienceMs, token);
      bool Answered(int i) => answers[i].IsCompleted && answers[i].Result != null;
      foreach (var answer in answers.Where((_, i) => Answered(i))) all.AddRange(answer.Result.Where(item => Paths.Parent(Paths.Parent(item.Data)) != home));
      Silent = others.Where((_, i) => !Answered(i)).ToList();
      all.Sort((a, b) => b.Deleted.CompareTo(a.Deleted));
      Measure(all, token);
      return all;
    }, token);

    /// <summary>What is in the trash of a drive, or null if it does not answer.</summary>
    static Task<List<RecycledItem>> Ask(string top) {
      lock (asking) {
        // It may have looked before the last thing was thrown away.
        if (asking.TryGetValue(top, out var open)) return open.ContinueWith(_ => Ask(top)).Unwrap();
        var answer = new TaskCompletionSource<List<RecycledItem>>(TaskCreationOptions.RunContinuationsAsynchronously);
        asking[top] = answer.Task;
        Disk.Start("Trash " + top, () => {
          var found = new List<RecycledItem>();
          try {
            // The one who asked may be gone by then, but the next one gets the same answer.
            if (Reach.To(top)) ListDrive(top, found);
            else found = null;
          } catch (Exception error) {
            // Without a trash that can be read. Nothing may escape from here, as nobody is above this thread.
            if (error is Fail { Kind: Trouble.Unreachable }) found = null;
          } finally {
            lock (asking) asking.Remove(top);
            answer.SetResult(found);
          }
        });
        return answer.Task;
      }
    }

    static void ListDrive(string top, List<RecycledItem> found) {
      var uid = Linux.AccountIdNum.ToString(CultureInfo.InvariantCulture);
      var shared = Paths.Join(top, ".Trash");
      try {
        if (Linux.Exists(shared)) {
          var st = Linux.Look(shared);
          if (st.IsFolder && !st.IsLink && (st.Mode & Linux.S_ISVTX) != 0) found.AddRange(ListFolder(Paths.Join(shared, uid), top));
        }
      } catch (Fail) { }
      found.AddRange(ListFolder(Paths.Join(top, ".Trash-" + uid), top));
    }

    /// <summary>Descriptions do not tell how large folders are. Counting very large ones is not worth waiting for: they stay at 0, as everything after them.</summary>
    static void Measure(List<RecycledItem> items, CancellationToken token) {
      using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
      limit.CancelAfter(PatienceMs);
      foreach (var item in items) {
        try {
          if (item.IsFolder && Linux.Look(item.Data).IsFolder) item.Size = Transfer.Collect(item.Data, new Quiet(limit.Token), new List<Func<string>>()).Bytes;
        } catch (Fail) {
        } catch (Cancelled) {
          return;
        }
      }
    }

    internal static List<RecycledItem> ListFolder(string trashDir, string relBase, CancellationToken token = default) {
      var list = new List<RecycledItem>();
      var infoDir = Paths.Join(trashDir, "info");
      var filesDir = Paths.Join(trashDir, "files");
      try {
        if (!Linux.Exists(infoDir) || !Linux.Exists(filesDir)) return list;
        if (Linux.Look(trashDir).IsLink || Linux.Look(infoDir).IsLink || Linux.Look(filesDir).IsLink) return list;
      } catch (Fail) {
        return list;
      }
      using (var reader = new FolderReader()) {
        if (!reader.Open(infoDir)) return list;
        while (reader.Next()) {
          if (token.IsCancellationRequested) break;
          if (reader.IsFolder || reader.IsLink) continue;
          var name = reader.Name.ToString();
          if (!name.EndsWith(".trashinfo", StringComparison.Ordinal)) continue;
          var item = Read(Paths.Join(infoDir, name), relBase);
          if (item == null) continue;
          item.IsFolder |= LeadsToFolder(item);
          list.Add(item);
        }
      }
      return list;
    }

    /// <summary>A link to a folder counts as one, as in the lists of folders. A relative one is looked at from where it was.</summary>
    static bool LeadsToFolder(RecycledItem item) {
      try {
        if (!Linux.Look(item.Data).IsLink) return false;
        var goal = Linux.ReadLink(item.Data);
        var path = goal.Relative ? Paths.Join(Paths.Parent(item.Original) ?? "/", goal.Written) : goal.Written;
        return Reach.To(path, true, Reach.Glance) && Linux.LookThrough(path).IsFolder;
      } catch (Fail) {
        return false;
      }
    }

    /// <summary>The top of the drive that $topdir/.Trash-$uid and $topdir/.Trash/$uid belong to: their descriptions give paths from there. Null for the trash in the home folder.</summary>
    static string TopOfTrash(string trashDir) {
      var above = Paths.Parent(trashDir);
      if (above == null) return null;
      if (Paths.Name(trashDir).StartsWith(".Trash-", StringComparison.Ordinal)) return above;
      return Paths.Name(above) == ".Trash" ? Paths.Parent(above) : null;
    }

    internal static RecycledItem Read(string infoPath, string relBase = null) {
      try {
        var st = Linux.Look(infoPath);
        if (st.IsFolder || st.IsLink || st.Size > (1 << 16)) return null;
        string content;
        using (var file = Linux.OpenRead(infoPath)) {
          var bytes = new byte[st.Size];
          var read = 0;
          while (read < bytes.Length) {
            var n = file.Read(bytes, read, bytes.Length - read);
            if (n == 0) break;
            read += n;
          }
          content = Encoding.UTF8.GetString(bytes, 0, read);
        }
        var trashDir = Paths.Parent(Paths.Parent(infoPath));
        var item = Parse(content, relBase ?? TopOfTrash(trashDir));
        if (item == null) return null;
        var infoName = Paths.Name(infoPath);
        if (!infoName.EndsWith(".trashinfo", StringComparison.Ordinal)) return null;
        var baseName = infoName.Substring(0, infoName.Length - ".trashinfo".Length);
        item.Info = infoPath;
        item.Data = Paths.Join(Paths.Join(trashDir, "files"), baseName);
        var data = Linux.Look(item.Data);
        item.IsFolder = data.IsFolder;
        item.Size = data.IsFolder ? 0 : data.Size;
        return item;
      } catch (Exception error) when (error is Fail || error is IOException) {
        return null;
      }
    }

    internal static RecycledItem Parse(string content, string relBase = null) {
      string path = null;
      DateTime deleted = default;
      var inSection = false;
      foreach (var raw in content.Split('\n')) {
        var line = raw.TrimEnd('\r').TrimStart('\uFEFF');
        if (line == "[Trash Info]") { inSection = true; continue; }
        if (line.StartsWith("[", StringComparison.Ordinal)) { inSection = false; continue; }
        if (!inSection) continue;
        if (line.StartsWith("Path=", StringComparison.Ordinal)) path = DecodeTrashPath(line.Substring(5));
        else if (line.StartsWith("DeletionDate=", StringComparison.Ordinal)) {
          if (DateTime.TryParseExact(line.Substring(13), "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt)) {
            deleted = dt.ToUniversalTime();
          }
        }
      }
      if (string.IsNullOrEmpty(path)) return null;
      if (!path.StartsWith("/", StringComparison.Ordinal)) {
        if (string.IsNullOrEmpty(relBase)) return null;
        foreach (var seg in path.Split('/')) if (seg == "..") return null;
        path = Paths.Join(relBase, path);
        if (!Paths.IsInside(path, relBase)) return null;
      }
      try {
        path = Paths.Normalize(path);
      } catch (FileTrouble) {
        return null;
      }
      return Paths.IsRoot(path) ? null : new RecycledItem { Original = path, Deleted = deleted };
    }

    /// <summary>Whether something is what the user deleted, or lies in it. Only looks at the path and the mounts known already, never at the drive.</summary>
    internal static bool IsInsideTrash(string path) {
      if (string.IsNullOrEmpty(path)) return false;
      if (Paths.IsInside(path, Paths.Join(HomeTrashDir, "files"))) return true;
      var top = TestTopDir != null ? TestTopDir(path) : Linux.MountOf(path)?.MountPoint;
      if (string.IsNullOrEmpty(top)) return false;
      var uid = Linux.AccountIdNum.ToString(CultureInfo.InvariantCulture);
      return Paths.IsInside(path, Paths.Join(top, ".Trash-" + uid + "/files")) || Paths.IsInside(path, Paths.Join(top, ".Trash/" + uid + "/files"));
    }
  }
}
#endif
