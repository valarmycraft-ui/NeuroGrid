using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NeuroGrid.Core {
  /// <summary>Who follows and may stop a piece of work.</summary>
  interface IFlow {
    bool Cancelled { get; }
    /// <summary>So many more bytes have really arrived. Negative if some of them have to come again.</summary>
    void Bytes(long more);
    /// <summary>What it is at now.</summary>
    void At(string name);
    /// <summary>One more file, folder or link is finished.</summary>
    void Step();
  }

  /// <summary>For work that nobody follows.</summary>
  sealed class Quiet : IFlow {
    readonly CancellationToken token;
    readonly IFlow loud;
    public Quiet(CancellationToken token = default) => this.token = token;
    /// <summary>For a part of somebody's work that should not show in its progress.</summary>
    public Quiet(IFlow loud) => this.loud = loud;
    public bool Cancelled => loud != null ? loud.Cancelled : token.IsCancellationRequested;
    public void Bytes(long more) { }
    public void At(string name) { }
    public void Step() { }
  }

  enum PartKind : byte { Folder, File, Link }

  /// <summary>One file, folder or link of a tree.</summary>
  sealed class Part {
    /// <summary>Path below the top, with a backslash in front. "" for the top itself.</summary>
    public string Below;
    public PartKind Kind;
    /// <summary>Of a link, whether it is made for folders.</summary>
    public bool ForFolder;
    public long Size, Created, Modified;
    public uint Attributes;
    /// <summary>Of the original at the time it was copied, to be sure later that it is still the same.</summary>
    public FileId Id;
    public long Changed;
    /// <summary>Time of the finished copy, to recognise it later. -1 as long as it is not finished.</summary>
    public long Copied = -1;
    public LinkGoal From, To;
    /// <summary>For a link that leads to something copied along with it: where to, below the top.</summary>
    public string Inner;
  }

  /// <summary>Something with everything inside, on its way from one place to another. Parents come before what is in them.</summary>
  sealed class Tree {
    public string From, To;
    /// <summary>Where the original really was when it was copied.</summary>
    public string Real;
    /// <summary>Whether the drive of the originals keeps FileFacts.Changed for certain. FAT32 and exFAT have no such time, and some servers give another one instead.</summary>
    public bool NotesChanges;
    public readonly List<Part> Parts = new List<Part>();
    public bool IsFolder => Parts[0].Kind == PartKind.Folder;
    public string FromOf(Part part) => From + part.Below;
    public string ToOf(Part part) => To + part.Below;
    /// <summary>Whether nobody can have touched a file since it was copied. If not, only its content can tell.</summary>
    public bool IsUntouched(Part part, FileFacts now) => now.Changed == part.Changed && now.Changed != 0 && (NotesChanges || now.Changed != now.Modified && now.Changed != now.Created);
    public long Bytes {
      get {
        long sum = 0;
        foreach (var part in Parts) sum += part.Size;
        return sum;
      }
    }
  }

  public enum ConflictRule {
    /// <summary>Takes a free name, such as "Bild (2).jpg".</summary>
    Rename,
    /// <summary>Leaves out what has a name that is taken.</summary>
    Skip,
  }

  /// <summary>Copies one file to a path that does not exist. Throws Fail or Cancelled.</summary>
  delegate void FileCopier(string from, string to, Func<long, bool> progress);

  /// <summary>
  /// Copies without ever overwriting anything, and deletes nothing that was not copied before. A copy grows under a temporary name in the target folder
  /// and gets its real name only when it is complete.
  /// </summary>
  static class Transfer {
    const int Piece = 1 << 20, MaxNumber = 1000, MaxSkipped = 50, FlushThreads = 8;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>So many originals are removed at once.</summary>
    const int Batch = 100;
#endif
    const long FatLimit = uint.MaxValue;
    const string TempStart = ".neurogrid-", TempEnd = ".tmp";

    /// <summary>Call TempNotes.New instead, so that it is found again after a crash.</summary>
    public static string TempPath(string folder, string id) => Paths.Join(folder, TempStart + id + TempEnd);
    /// <summary>12 letters that tell one unfinished copy from another. They begin with TempNotes.Program.</summary>
    public static string TempId(ReadOnlySpan<char> name) => name.Slice(TempStart.Length, 12).ToString();
    public static bool IsTemp(ReadOnlySpan<char> name) => name.Length == TempStart.Length + 12 + TempEnd.Length && name.StartsWith(TempStart, StringComparison.OrdinalIgnoreCase) && name.EndsWith(TempEnd, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Tries names until one is free: "Bild.jpg", "Bild (2).jpg" and so on. `attempt` has to fail with Conflict if the name is taken after all.
    /// Returns the path it took, or null if it is taken and the rule is to skip.
    /// </summary>
    public static string WithFreeName(string folder, string name, bool isFolder, ConflictRule rule, Action<string> attempt) {
      for (var n = 1; n < MaxNumber; n++) {
        var to = Paths.Join(folder, Names.Numbered(name, n, isFolder));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if (!Win32.Exists(to)) {
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        if (!Linux.Exists(to)) {
#endif
          try {
            attempt(to);
            return to;
          } catch (Fail fail) when (fail.Kind == Trouble.Conflict) { }
        }
        if (rule == ConflictRule.Skip) return null;
      }
      throw new Fail(Trouble.Conflict, () => L.T("es gibt dort schon zu viele mit diesem Namen", "there are already too many with this name"));
    }

    /// <summary>Notes what could not be read or copied, so that the rest can go on. Gives up if nothing may be missing, or if there is too much of it, as when a drive is gone.</summary>
    public static void Skip(List<Func<string>> skipped, string path, Exception error) {
      if (error is Cancelled) throw error;
      var text = Fail.Text(error);
      Func<string> note = () => $"{Say.Quote(path)}: {text()}";
      var kind = Fail.KindOf(error);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      if (skipped == null || kind == Trouble.Full && (error as Fail)?.Code != Win32.FileTooLarge || kind == Trouble.Unreachable || skipped.Count >= MaxSkipped) throw new Fail(kind, note);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      if (skipped == null || kind == Trouble.Full && (error as Fail)?.Code != Linux.FileTooLarge || kind == Trouble.Unreachable || skipped.Count >= MaxSkipped) throw new Fail(kind, note);
#endif
      skipped.Add(note);
    }

    /// <summary>Everything inside a file or folder. Links are not followed. With `skipped`, what cannot be read is left out and noted there.</summary>
    public static Tree Collect(string from, IFlow flow, List<Func<string>> skipped = null) {
      var tree = new Tree { From = from };
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var top = Win32.Look(from);
      tree.Parts.Add(new Part {
        Below = "", Kind = top.IsLink ? PartKind.Link : top.IsFolder ? PartKind.Folder : PartKind.File, ForFolder = top.IsFolder,
        Size = top.IsLink ? 0 : top.Size, Created = top.Created, Modified = top.Modified, Attributes = top.Attributes,
      });
      if (!tree.IsFolder) return tree;
      var open = new Stack<string>();
      open.Push("");
      using (var reader = new FolderReader()) {
        while (open.Count > 0) {
          var below = open.Pop();
          var folder = from + below;
          flow.At(Paths.Name(folder));
          reader.Open(folder);
          while (reader.Next()) {
            if (flow.Cancelled) throw new Cancelled();
            var part = new Part { Below = below + "\\" + reader.Name.ToString(), Kind = reader.IsLink ? PartKind.Link : reader.IsFolder ? PartKind.Folder : PartKind.File, ForFolder = reader.IsFolder, Size = reader.Size, Modified = reader.ModifiedTime };
            try {
              // Another drive that is mounted here is not a part of the folder.
              if (part.Kind == PartKind.Link && Win32.ReadLink(from + part.Below).IsVolume) throw new Fail(Trouble.Other, () => L.T("dort ist ein anderes Laufwerk eingehängt", "another drive is mounted there"));
            } catch (Fail fail) {
              Skip(skipped, from + part.Below, fail);
              continue;
            }
            tree.Parts.Add(part);
            if (part.Kind == PartKind.Folder) open.Push(part.Below);
          }
          if (reader.Error != 0) Skip(skipped, folder, Fail.Of(reader.Error));
          if (flow.Cancelled) throw new Cancelled();
        }
      }
      return tree;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var top = Linux.Look(from);
      if (top.IsSpecial) throw new Fail(Trouble.Invalid, () => L.T("Pipes, Sockets und Gerätedateien lassen sich nicht kopieren", "Pipes, sockets and device files cannot be copied"));
      tree.Parts.Add(new Part {
        Below = "", Kind = top.IsLink ? PartKind.Link : top.IsFolder ? PartKind.Folder : PartKind.File, ForFolder = top.IsFolder,
        Size = top.IsLink ? 0 : top.Size, Created = top.Created, Modified = top.Modified, Attributes = top.Mode,
      });
      if (!tree.IsFolder) return tree;
      // Linux knows where drives are mounted by the real path. From the top on, no link is followed.
      var real = Paths.Parent(from) is { } parent ? Paths.Join(Linux.RealPath(parent), Paths.Name(from)) : from;
      var open = new Stack<string>();
      open.Push("");
      using (var reader = new FolderReader()) {
        while (open.Count > 0) {
          var below = open.Pop();
          var folder = from + below;
          flow.At(Paths.Name(folder));
          reader.Open(folder);
          while (reader.Next()) {
            if (flow.Cancelled) throw new Cancelled();
            var subBelow = below + Paths.SepText + reader.Name.ToString();
            var fullPath = from + subBelow;
            if (reader.IsSpecial) {
              Skip(skipped, fullPath, new Fail(Trouble.Invalid, () => L.T("Pipes, Sockets und Gerätedateien lassen sich nicht kopieren", "Pipes, sockets and device files cannot be copied")));
              continue;
            }
            if (reader.IsFolder && !reader.IsLink && Linux.IsMountPoint(real + subBelow, true)) {
              Skip(skipped, fullPath, new Fail(Trouble.Other, () => L.T("dort ist ein anderer Datenträger eingehängt", "another drive is mounted there")));
              continue;
            }
            var part = new Part { Below = subBelow, Kind = reader.IsLink ? PartKind.Link : reader.IsFolder ? PartKind.Folder : PartKind.File, ForFolder = reader.IsFolder, Size = reader.Size, Modified = reader.ModifiedTime };
            tree.Parts.Add(part);
            if (part.Kind == PartKind.Folder) open.Push(part.Below);
          }
          if (reader.Error != 0) Skip(skipped, folder, Fail.Of(reader.Error));
          if (flow.Cancelled) throw new Cancelled();
        }
      }
      return tree;
#endif
    }

    public sealed class Copying {
      public IFlow Flow;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      public FileCopier Copier = Win32.CopyFile;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      public FileCopier Copier = Linux.CopyFile;
#endif
      /// <summary>What was left out is noted here. Without it, everything has to arrive.</summary>
      public List<Func<string>> Skipped;
      /// <summary>The originals will be deleted, so everything that belongs to them has to arrive, and has to be on the drive for certain.</summary>
      public bool Strict;
      /// <summary>Gets files whose streams the target cannot keep. Only without Strict.</summary>
      public Action<string> StreamsLost;
      /// <summary>Called when all bytes are there and only checks are left.</summary>
      public Action Finishing;
    }

    /// <summary>
    /// Copies a whole tree to a temporary path and makes sure that it is complete. Leaves nothing behind if that fails.
    /// Files that cannot be copied are taken out of the tree and noted in `Skipped`. `final` is where the copy is going to be, for links to things inside.
    /// </summary>
    public static void CopyTree(Tree tree, string temp, string final, Copying how) {
      var flow = how.Flow;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var root = Win32.VolumeRoot(Paths.Parent(temp));
      var isFat32 = Win32.FileSystem(root).Equals("FAT32", StringComparison.OrdinalIgnoreCase);
      tree.To = temp;
      tree.Real = Win32.RealPath(Paths.Parent(tree.From));
      if (how.Strict) {
        var home = Win32.VolumeRoot(tree.Real);
        tree.NotesChanges = !Win32.IsNetwork(home) && Win32.FileSystem(home) is "NTFS" or "ReFS";
      }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var root = Linux.VolumeRoot(Paths.Parent(temp) ?? "/");
      var fs = Linux.FileSystem(root);
      var isFat32 = fs is "vfat" or "msdos";
      tree.To = temp;
      tree.Real = Linux.RealPath(Paths.Parent(tree.From) ?? "/");
      if (how.Strict) {
        var home = Linux.VolumeRoot(tree.Real);
        tree.NotesChanges = Linux.SupportsChangeTime(home);
      }
#endif
      var kept = new List<Part>(tree.Parts.Count);
      try {
        foreach (var part in tree.Parts) {
          if (flow.Cancelled) throw new Cancelled();
          flow.At(Paths.Name(tree.FromOf(part)));
          kept.Add(part);
          try {
            if (part.Kind == PartKind.Link) CopyLink(tree, part, final);
            else if (part.Kind == PartKind.Folder) CopyFolder(tree, part, how);
            else CopyFile(tree, part, isFat32, how);
            flow.Step();
          } catch (Exception error) when (!(error is Cancelled)) {
            kept.RemoveAt(kept.Count - 1);
            Remove(tree, part);
            // Without a folder, nothing in it would have a place.
            Skip(part.Below.Length == 0 || part.Kind == PartKind.Folder ? null : how.Skipped, tree.FromOf(part), error);
          }
        }
        how.Finishing?.Invoke();
        // Last, because every new entry changes the time of its folder.
        for (var i = kept.Count - 1; i >= 0; i--) if (kept[i].Kind == PartKind.Folder) FinishFolder(tree, kept[i], how.Strict);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if (how.Strict || Win32.DriveType(root) == 2) FlushAll(tree, kept, flow);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        if (how.Strict) FlushAll(tree, kept, flow);
#endif
      } catch {
        tree.Parts.Clear();
        tree.Parts.AddRange(kept);
        Discard(tree);
        throw;
      }
      if (kept.Count == tree.Parts.Count) return;
      tree.Parts.Clear();
      tree.Parts.AddRange(kept);
    }

    public static Fail Changed() => new Fail(Trouble.Other, () => L.T("hat sich währenddessen geändert", "has changed meanwhile"));
    static Fail StreamsLost() => new Fail(Trouble.Other, () => L.T("hat Zusatzdaten, die sich dort nicht speichern lassen", "has additional data that cannot be stored there"));

    static void CopyFile(Tree tree, Part part, bool isFat32, Copying how) {
      string from = tree.FromOf(part), to = tree.ToOf(part);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var before = Win32.Look(from);
      if (before.IsLink || before.IsFolder) throw Changed();
      part.Size = before.Size;
      if (isFat32 && part.Size > FatLimit) throw Fail.Of(Win32.FileTooLarge);
      (part.Created, part.Modified, part.Attributes) = (before.Created, before.Modified, before.Attributes);
      long told = 0;
      void Tell(long bytes) {
        bytes = Math.Min(bytes, part.Size);
        if (bytes == told) return;
        how.Flow.Bytes(bytes - told);
        told = bytes;
      }
      try {
        how.Copier(from, to, bytes => {
          Tell(bytes);
          return !how.Flow.Cancelled;
        });
        FileFacts copy = Win32.Look(to), after = Win32.Look(from);
        if (copy.IsLink || copy.IsFolder || copy.Size != part.Size || !after.IsFile(part.Size, part.Modified) || !before.Id.Fits(after.Id)) throw Changed();
        // Somebody may have changed it and set the old time again. Fetching it from the cloud changes it as well.
        if (how.Strict && after.Changed != before.Changed && !IsCopy(from, to, new Quiet(how.Flow))) throw Changed();
        (part.Id, part.Changed) = (after.Id, after.Changed);
        // Windows takes streams along, but says nothing if the drive cannot hold them.
        if (!SameStreams(from, to)) {
          if (how.Strict) throw StreamsLost();
          how.StreamsLost?.Invoke(from);
        }
        if (how.Strict) TrySetTimes(to, part.Created, 0);
        part.Copied = Win32.Look(to).Modified;
        Tell(part.Size);
      } catch {
        Tell(0);
        throw;
      }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var before = Linux.Look(from);
      if (before.IsLink || before.IsFolder || before.IsSpecial) throw Changed();
      part.Size = before.Size;
      if (isFat32 && part.Size > FatLimit) throw Fail.Of(Linux.FileTooLarge);
      (part.Created, part.Modified, part.Attributes) = (before.Created, before.Modified, before.Mode);
      long told = 0;
      void Tell(long bytes) {
        bytes = Math.Min(bytes, part.Size);
        if (bytes == told) return;
        how.Flow.Bytes(bytes - told);
        told = bytes;
      }
      try {
        how.Copier(from, to, bytes => {
          Tell(bytes);
          return !how.Flow.Cancelled;
        });
        FileFacts copy = Linux.Look(to), after = Linux.Look(from);
        if (copy.IsLink || copy.IsFolder || !copy.IsRegular || copy.Size != part.Size || !after.IsFile(part.Size, part.Modified) || !before.Id.Fits(after.Id)) throw Changed();
        if (how.Strict && after.Changed != before.Changed && !IsCopy(from, to, new Quiet(how.Flow))) throw Changed();
        (part.Id, part.Changed) = (after.Id, after.Changed);
        if (!SameStreams(from, to)) {
          if (how.Strict) throw StreamsLost();
          how.StreamsLost?.Invoke(from);
        }
        part.Copied = Linux.Look(to).Modified;
        Tell(part.Size);
      } catch {
        Tell(0);
        throw;
      }
#endif
    }

    /// <summary>Whether everything attached to one file is also attached to another. The note that something came from the internet does not count, as it is not worth giving up for.</summary>
    static bool SameStreams(string from, string to) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var wanted = Win32.Streams(from);
      wanted.RemoveAll(stream => stream.Name == Win32.ZoneStream);
      if (wanted.Count == 0) return true;
      var there = Win32.Streams(to);
      return wanted.TrueForAll(there.Contains);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var wanted = Linux.Xattrs(from);
      if (wanted.Count == 0) return true;
      var there = Linux.Xattrs(to);
      return wanted.TrueForAll(there.Contains);
#endif
    }

    /// <summary>Whether programs have attached something to a file or folder, apart from the note that it came from the internet.</summary>
    public static bool HasStreams(string path) {
      try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        return Win32.Streams(path).Exists(stream => stream.Name != Win32.ZoneStream);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        return Linux.Xattrs(path).Count > 0;
#endif
      } catch (Fail) {
        return false;
      }
    }

    static void CopyFolder(Tree tree, Part part, Copying how) {
      string from = tree.FromOf(part), to = tree.ToOf(part);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var facts = Win32.Look(from);
      if (facts.IsLink || !facts.IsFolder) throw Changed();
      (part.Created, part.Modified, part.Attributes, part.Id) = (facts.Created, facts.Modified, facts.Attributes, facts.Id);
      Win32.CreateFolder(to);
      part.Copied = 0;
      foreach (var (name, _) in Win32.Streams(from)) {
        try {
          using var source = Win32.OpenRead(from, name);
          using var target = Win32.CreateStream(to, name);
          CopyBytes(source, target, how.Flow, null);
        } catch (Exception error) when (!(error is Cancelled)) {
          if (name == Win32.ZoneStream) continue;
          if (how.Strict) throw StreamsLost();
          how.StreamsLost?.Invoke(from);
          break;
        }
      }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var facts = Linux.Look(from);
      if (facts.IsLink || !facts.IsFolder) throw Changed();
      (part.Created, part.Modified, part.Attributes, part.Id) = (facts.Created, facts.Modified, facts.Mode, facts.Id);
      // Writable while it is filled. Where a list says who may do what, the rights alone would let in too many until that is there, too.
      Linux.CreateFolder(to, Linux.HasAccessList(from) ? OwnerAll : (uint)(facts.Mode & 0x1FF) | OwnerAll);
      part.Copied = 0;
      foreach (var (name, _) in Linux.Xattrs(from)) {
        try {
          var data = Linux.ReadXattr(from, name);
          if (data != null && !Linux.TryWriteXattr(to, name, data)) throw StreamsLost();
        } catch (Exception error) when (!(error is Cancelled)) {
          if (how.Strict) throw StreamsLost();
          how.StreamsLost?.Invoke(from);
          break;
        }
      }
#endif
    }

    static void FinishFolder(Tree tree, Part part, bool strict) {
      var to = tree.ToOf(part);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      // Neither is worth giving up for.
      TrySetTimes(to, strict ? part.Created : 0, part.Modified);
      const uint worthy = Win32.AttributeReadOnly | Win32.AttributeHidden | Win32.AttributeSystem | 0x20 | 0x2000;
      if ((part.Attributes & worthy) == 0) return;
      try {
        Win32.SetAttributes(to, part.Attributes & worthy);
      } catch (Fail) { }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      TrySetTimes(to, 0, part.Modified);
      try {
        part.Attributes = Linux.CopyRights(tree.FromOf(part), to, (ushort)part.Attributes);
      } catch (Fail) { }
#endif
    }

    public static void TrySetTimes(string path, long created, long modified) {
      try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Win32.SetTimes(path, created, modified);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        Linux.SetTimes(path, created, modified);
#endif
      } catch (Fail) { }
    }

    /// <summary>Copies everything from here to the end. `told` gets the pieces.</summary>
    public static void CopyBytes(Stream source, Stream target, IFlow flow, Action<byte[], int> told) {
      var buffer = ArrayPool<byte>.Shared.Rent(Piece);
      try {
        for (;;) {
          if (flow.Cancelled) throw new Cancelled();
          var count = source.Read(buffer, 0, buffer.Length);
          if (count == 0) return;
          target.Write(buffer, 0, count);
          told?.Invoke(buffer, count);
        }
      } finally {
        ArrayPool<byte>.Shared.Return(buffer);
      }
    }

    /// <summary>Creates the same link again. If it leads to something that is copied along with it, the new one leads to the copy.</summary>
    static void CopyLink(Tree tree, Part part, string final) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      string from = tree.FromOf(part), top = tree.From;
      var facts = Win32.Look(from);
      var goal = Win32.ReadLink(from);
      if (!facts.IsLink || goal.Written == null || goal.IsVolume) throw NoLink();
      (part.From, part.Attributes, part.ForFolder, part.Id) = (goal, facts.Attributes, facts.IsFolder, facts.Id);
      string full;
      try {
        full = Paths.Normalize(goal.Relative ? Paths.Join(goal.Written.StartsWith("\\", StringComparison.Ordinal) ? Paths.RootOf(from) : Paths.Parent(from), goal.Written.TrimStart('\\')) : goal.Written);
      } catch (FileTrouble) {
        throw NoLink();
      }
      if (!Paths.Same(full, top) && !Paths.IsInside(full, top)) MakeLink(tree, part, full);
      else if (!part.ForFolder && goal.Relative) MakeLink(tree, part, goal.Written);
      else {
        part.Inner = full.Substring(top.Length);
        MakeLink(tree, part, final + part.Inner);
      }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      string from = tree.FromOf(part);
      var facts = Linux.Look(from);
      var goal = Linux.ReadLink(from);
      if (!facts.IsLink || goal.Written == null) throw NoLink();
      (part.From, part.Attributes, part.ForFolder, part.Id) = (goal, facts.Mode, false, facts.Id);
      // Relative links keep their text and fit again by themselves. One with a full path into the tree would still lead to the original, which may be gone soon.
      if (goal.Relative || !Linux.IsSameOrInside(goal.Written, tree.From) || HasDetour(goal.Written)) MakeLink(tree, part, goal.Written);
      else {
        part.Inner = goal.Written.Substring(tree.From.Length);
        MakeLink(tree, part, final + part.Inner);
      }
#endif
    }

#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>Where ".." leads depends on the links before it, so the text alone does not tell.</summary>
    static bool HasDetour(string path) => Array.IndexOf(path.Split(Paths.Sep), "..") >= 0;

    /// <summary>
    /// Nothing can be added to or removed from a write-protected folder, not even by its owner. Opens those of a copy that still are as they were made. Protect closes them again.
    /// </summary>
    static List<Part> Unprotect(Tree tree) {
      var opened = new List<Part>();
      if (!tree.Parts.Exists(IsProtected)) return opened;
      // Never through a link that has taken the place of a folder.
      var real = new HashSet<string>();
      foreach (var part in tree.Parts) {
        if (part.Kind != PartKind.Folder || part.Copied < 0) continue;
        if (part.Below.Length > 0 && !real.Contains(part.Below.Substring(0, part.Below.LastIndexOf(Paths.Sep)))) continue;
        try {
          var now = Linux.Look(tree.ToOf(part));
          if (!now.IsFolder) continue;
          real.Add(part.Below);
          if (!IsProtected(part) || (now.Mode & 0x1FF) != (part.Attributes & 0x1FF)) continue;
          Linux.SetMode(tree.ToOf(part), (ushort)(part.Attributes & 0x1FF | OwnerAll));
          opened.Add(part);
        } catch (Fail) { }
      }
      return opened;
    }

    static void Protect(Tree tree, List<Part> opened) {
      for (var i = opened.Count - 1; i >= 0; i--) {
        var path = tree.ToOf(opened[i]);
        var mode = opened[i].Attributes & 0x1FF;
        try {
          var now = Linux.Look(path);
          if (now.IsFolder && (now.Mode & 0x1FF) == (mode | OwnerAll)) Linux.SetMode(path, (ushort)mode);
        } catch (Fail) { }
      }
    }

    const uint OwnerAll = 0x1C0; // rwx------
    static bool IsProtected(Part part) => part.Kind == PartKind.Folder && (part.Attributes & OwnerAll) != OwnerAll;

    /// <summary>Better now than after copying all of it: throws if the originals could not be removed afterwards.</summary>
    public static void EnsureRemovable(Tree tree) {
      Linux.EnsureCanRemoveFrom(Paths.Parent(tree.From) ?? "/");
      var above = new HashSet<string>();
      foreach (var part in tree.Parts) {
        if (part.Below.Length == 0 || !above.Add(part.Below.Substring(0, part.Below.LastIndexOf(Paths.Sep)))) continue;
        var folder = Paths.Parent(tree.FromOf(part));
        try {
          Linux.EnsureCanRemoveFrom(folder);
        } catch (Fail fail) {
          Skip(null, folder, fail);
        }
      }
    }
#endif

    static Fail NoLink() => new Fail(Trouble.Other, () => L.T("solche Verknüpfungen lassen sich hier nicht anlegen", "such links cannot be created here"));

    static void MakeLink(Tree tree, Part part, string goal) {
      var to = tree.ToOf(part);
      try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        // A junction can neither lead to another computer nor be stored on one. Windows would create it nevertheless, but broken.
        if (part.ForFolder && !Win32.IsNetwork(Paths.RootOf(goal)) && !Win32.IsNetwork(Paths.RootOf(to))) Win32.CreateJunction(to, goal);
        else Win32.CreateSymlink(to, goal, part.ForFolder);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        Linux.CreateSymlink(to, goal);
#endif
      } catch (Fail fail) when (fail.Kind != Trouble.Conflict && fail.Kind != Trouble.Full) {
        throw NoLink();
      }
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      part.To = Win32.ReadLink(to);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      part.To = Linux.ReadLink(to);
#endif
    }

    /// <summary>The copy gets another name than was thought, so links to things inside have to lead there.</summary>
    static void Redirect(Tree tree, string final) {
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var opened = tree.Parts.Exists(part => part.Inner != null) ? Unprotect(tree) : new List<Part>();
      try {
        RedirectLinks(tree, final);
      } finally {
        Protect(tree, opened);
      }
    }

    static void RedirectLinks(Tree tree, string final) {
#endif
      foreach (var part in tree.Parts) {
        if (part.Inner == null) continue;
        Remove(tree, part);
        MakeLink(tree, part, final + part.Inner);
      }
      // That has changed the times of the folders around them.
      foreach (var part in tree.Parts) if (part.Inner != null) RestoreTime(tree, part);
    }

    static void RestoreTime(Tree tree, Part link) {
      var above = link.Below.Substring(0, link.Below.LastIndexOf(Paths.Sep));
      var folder = tree.Parts.Find(part => part.Below == above);
      if (folder != null) TrySetTimes(tree.ToOf(folder), 0, folder.Modified);
    }

    /// <summary>Nothing is deleted before the copy is really on the other drive.</summary>
    static void FlushAll(Tree tree, List<Part> parts, IFlow flow) {
      Fail first = null;
      Parallel.ForEach(parts, new ParallelOptions { MaxDegreeOfParallelism = FlushThreads }, (part, loop) => {
        if (part.Kind != PartKind.File || flow.Cancelled) return;
        try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
          Win32.Patiently(() => Win32.Flush(tree.ToOf(part)));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
          Linux.Patiently(() => Linux.Flush(tree.ToOf(part)));
#endif
        } catch (Fail fail) {
          Interlocked.CompareExchange(ref first, new Fail(fail.Kind, () => $"{Say.Quote(tree.FromOf(part))}: {fail.Message}", fail.Code), null);
          loop.Stop();
        }
      });
      if (flow.Cancelled) throw new Cancelled();
      if (first != null) throw first;
    }

    /// <summary>
    /// Gives a finished copy its real name. Nothing that exists is replaced, even if it appeared only now. Returns null if the name is taken and the rule is to skip.
    /// Then, and if it throws, the copy is still there under its temporary name.
    /// </summary>
    public static string Publish(Tree tree, string folder, string name, ConflictRule rule) {
      var expected = Paths.Join(folder, name);
      var path = WithFreeName(folder, name, tree.IsFolder, rule, to => {
        if (to != expected) Redirect(tree, to);
        expected = to;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Win32.Move(tree.To, to);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        Linux.Move(tree.To, to);
#endif
      });
      if (path != null) tree.To = path;
      return path;
    }

    /// <summary>
    /// Removes a copy that is not needed after all, while the original is still there. Takes only what was made here and is still as it was made,
    /// and folders only if they are empty then. Returns what is left of it, or null.
    /// </summary>
    public static string Discard(Tree tree) {
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      using var notes = TempNotes.HoldDeletes();
      Unprotect(tree);
#endif
      for (var i = tree.Parts.Count - 1; i >= 0; i--) Remove(tree, tree.Parts[i]);
      try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        return Win32.Exists(tree.To) ? tree.To : null;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        return Linux.Exists(tree.To) ? tree.To : null;
#endif
      } catch (Fail) {
        return tree.To;
      }
    }

    static void Remove(Tree tree, Part part) {
      var path = tree.ToOf(part);
      try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if (!Win32.Exists(path)) return;
        if (part.Kind == PartKind.Link && part.To != null && !part.To.Same(Win32.ReadLink(path))) return;
        Win32.Patiently(() => Win32.Delete(path, facts => {
          switch (part.Kind) {
            case PartKind.Folder: return facts.IsFolder && !facts.IsLink;
            // A folder without a goal is a junction that did not get finished.
            case PartKind.Link: return facts.IsLink || part.To == null && facts.IsFolder;
            default: return part.Copied < 0 ? !facts.IsLink && !facts.IsFolder : facts.IsFile(part.Size, part.Copied);
          }
        }));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        if (!Linux.Exists(path)) return;
        if (part.Kind == PartKind.Link && part.To != null && !part.To.Same(Linux.ReadLink(path))) return;
        Linux.Patiently(() => Linux.Delete(path, (facts, checkPath) => {
          switch (part.Kind) {
            case PartKind.Folder: return facts.IsFolder && !facts.IsLink;
            case PartKind.Link: return facts.IsLink && (part.To == null || part.To.Same(Linux.ReadLink(checkPath)));
            default: return part.Copied < 0 ? !facts.IsLink && !facts.IsFolder && facts.IsRegular : facts.IsFile(part.Size, part.Copied);
          }
        }, true));
#endif
      } catch (Fail) { }
    }

    /// <summary>Whether all originals are still as they were when they were copied, as far as the drive can tell without reading them. RemoveOriginals has the last word.</summary>
    public static bool OriginalsUnchanged(Tree tree, IFlow flow) {
      foreach (var part in tree.Parts) {
        try {
          if (!IsUnchanged(tree, part, flow)) return false;
        } catch (Fail) {
          return false;
        }
      }
      return true;
    }

    /// <summary>
    /// Whether an original is still what was copied. If anything about a file was touched, even if it looks as before, its content is compared with the copy:
    /// some programs set the old time again, and some change nothing but its attributes.
    /// </summary>
    static bool IsUnchanged(Tree tree, Part part, IFlow flow) {
      string from = tree.FromOf(part), to = tree.ToOf(part);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var facts = Win32.Look(from);
      if (!part.Id.Fits(facts.Id)) return false;
      if (part.Kind == PartKind.Link) return facts.IsLink && part.From.Same(Win32.ReadLink(from));
      if (part.Kind == PartKind.Folder) return facts.IsFolder && !facts.IsLink && SameAttached(from, to, flow);
      if (!facts.IsFile(part.Size, part.Modified)) return false;
      if (facts.Changed == part.Changed) return true;
      if (!IsCopy(from, to, new Quiet(flow))) return false;
      part.Changed = facts.Changed;
      return true;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var facts = Linux.Look(from);
      if (!part.Id.Fits(facts.Id)) return false;
      if (part.Kind == PartKind.Link) return facts.IsLink && part.From.Same(Linux.ReadLink(from));
      if (part.Kind == PartKind.Folder) return facts.IsFolder && !facts.IsLink && SameAttached(from, to, flow);
      if (!facts.IsFile(part.Size, part.Modified)) return false;
      if (facts.Changed == part.Changed) return true;
      if (!IsCopy(from, to, new Quiet(flow))) return false;
      part.Changed = facts.Changed;
      return true;
#endif
    }

    /// <summary>Whether everything in a file is also in another, byte by byte, together with what programs have attached to it.</summary>
    static bool IsCopy(string from, string to, IFlow flow) => SameContent(from, to, flow) && SameAttached(from, to, flow);

    /// <summary>
    /// The same for a file that is about to be deleted. Holding it keeps others from writing its content, but not from attaching something meanwhile,
    /// and comparing can take minutes. So what is attached comes last, and then the drive is asked once more. Linux cannot hold it, but it has a name there that nobody knows.
    /// </summary>
    static bool IsStillCopy(string path, string copy, FileFacts before, IFlow flow) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      if (!IsCopy(path, copy, flow) || !SameStreams(path, copy)) return false;
      var now = Win32.Look(path);
      return now.Modified == before.Modified && now.Changed == before.Changed;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var ctimeBefore = Linux.Look(path).Changed;
      if (!IsCopy(path, copy, flow) || !SameStreams(path, copy)) return false;
      var now = Linux.Look(path);
      // Compare current ctime against ctime captured right before reading (which already reflects Delete's rename).
      return now.Modified == before.Modified && now.Changed == ctimeBefore && now.Size == before.Size && now.Dev == before.Dev && now.Ino == before.Ino;
#endif
    }

    /// <summary>Whether what programs have attached to a file or folder has arrived with it, byte by byte.</summary>
    static bool SameAttached(string from, string to, IFlow flow) =>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      SameStreams(from, to) && Win32.Streams(from).TrueForAll(stream => stream.Name == Win32.ZoneStream || SameContent(from, to, new Quiet(flow), stream.Name));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      SameStreams(from, to) && Linux.Xattrs(from).TrueForAll(x => Linux.SameXattrContent(from, to, x.Name));
#endif

    /// <summary>Where files have no numbers, only their real place tells whether one of the folders above has become a link to somewhere else.</summary>
    static bool IsElsewhere(Tree tree, Part part) {
      if (part.Id.Known) return false;
      var name = Paths.Name(tree.From);
      var folder = part.Below.Length == 0 ? tree.Real : Paths.Join(tree.Real, name + part.Below.Substring(0, part.Below.LastIndexOf(Paths.Sep)));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      return !Paths.Same(Win32.RealPath(Paths.Parent(tree.FromOf(part))), folder);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      return !Paths.Same(Linux.RealPath(Paths.Parent(tree.FromOf(part)) ?? "/"), folder);
#endif
    }

    /// <summary>
    /// Removes the originals after they were copied to another drive, for good. Returns how many of them stayed, and whether that is because something has changed.
    /// Only takes files that still are what was copied, and folders only if they are empty then. Where the drive cannot tell, each file is compared with its copy
    /// while nobody else can write to it.
    /// </summary>
    public static (int Left, bool Changed) RemoveOriginals(Tree tree, IFlow flow) {
      var left = 0;
      var changed = false;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      for (var i = tree.Parts.Count - 1; i >= 0; i--) {
        var part = tree.Parts[i];
        var path = tree.FromOf(part);
        flow.At(Paths.Name(path));
        try {
          var gone = false;
          if (!IsElsewhere(tree, part) && (part.Kind == PartKind.File || IsUnchanged(tree, part, flow))) {
            // With many files in use, waiting for each of them would take forever. Removing another name of the same file, a hard link, touches this one, too.
            Win32.Patiently(() => gone = Win32.Delete(path, facts => part.Id.Fits(facts.Id) && (part.Kind == PartKind.File
              ? facts.IsFile(part.Size, part.Modified) && (tree.IsUntouched(part, facts) || IsStillCopy(path, tree.ToOf(part), facts, new Quiet(flow)))
              : facts.IsLink == (part.Kind == PartKind.Link) && facts.IsFolder == part.ForFolder)), left < 5);
          }
          if (gone) continue;
          left++;
          changed = true;
        } catch (Fail fail) {
          if (fail.Kind != Trouble.NotFound) left++;
        } catch (Cancelled) {
          left++;
        }
      }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      // `where` is the name it has while it is deleted. The old path leads to nothing then, or to something new.
      bool IsMeant(Part part, FileFacts facts, string where) => part.Id.Fits(facts.Id) && !IsElsewhere(tree, part) && (part.Kind == PartKind.File
        ? facts.IsFile(part.Size, part.Modified) && (tree.IsUntouched(part, facts) || IsStillCopy(where, tree.ToOf(part), facts, new Quiet(flow)))
        : facts.IsLink == (part.Kind == PartKind.Link) && facts.IsFolder == part.ForFolder && (part.Kind != PartKind.Link || part.From.Same(Linux.ReadLink(where))));
      void Try(Func<bool> remove) {
        try {
          if (remove()) return;
          left++;
          changed = true;
        } catch (Fail fail) {
          if (fail.Kind != Trouble.NotFound) left++;
        } catch (Cancelled) {
          left++;
        }
      }
      bool Alone(Part part) {
        var gone = false;
        // With many files in use, waiting for each of them would take forever. Removing another name of the same file, a hard link, touches this one, too.
        Linux.Patiently(() => gone = Linux.Delete(tree.FromOf(part), (facts, where) => IsMeant(part, facts, where)), left < 5);
        return gone;
      }
      // Noting names and searching for programs that write takes the same time for one file and for many. But none should be without its name for long, so not all go at once.
      using var notes = TempNotes.HoldDeletes();
      for (var end = tree.Parts.Count; end > 0; end -= Batch) {
        var parts = tree.Parts.GetRange(Math.Max(0, end - Batch), Math.Min(Batch, end));
        parts.Reverse();
        var together = new List<Part>();
        foreach (var part in parts) {
          if (part.Kind == PartKind.Folder) continue;
          flow.At(Paths.Name(tree.FromOf(part)));
          Try(() => {
            if (IsElsewhere(tree, part) || part.Kind == PartKind.Link && !IsUnchanged(tree, part, flow)) return false;
            // Comparing large ones can take minutes.
            if (part.Size > Piece && !tree.IsUntouched(part, Linux.Look(tree.FromOf(part)))) return Alone(part);
            together.Add(part);
            return true;
          });
        }
        var doomed = together.ConvertAll(part => new Linux.Doomed(tree.FromOf(part), (facts, where) => IsMeant(part, facts, where)));
        Linux.Delete(doomed);
        for (var i = 0; i < doomed.Count; i++) {
          var (part, one) = (together[i], doomed[i]);
          Try(() => {
            if (one.Error == null) return one.Gone;
            if (Fail.KindOf(one.Error) == Trouble.InUse && left < 5) return Alone(part);
            throw one.Error;
          });
        }
        // What was in them is gone by now, if it could go at all.
        foreach (var part in parts) {
          if (part.Kind != PartKind.Folder) continue;
          flow.At(Paths.Name(tree.FromOf(part)));
          Try(() => !IsElsewhere(tree, part) && IsUnchanged(tree, part, flow) && Alone(part));
        }
      }
#endif
      return (left, changed);
    }

    /// <summary>
    /// Deletes a copy for good, but only as long as the original is still there and nothing about either of them has changed. Returns whether all of it is gone.
    /// </summary>
    public static bool RemoveCopy(Tree tree, IFlow flow) {
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      using var notes = TempNotes.HoldDeletes();
      var opened = Unprotect(tree);
      try {
        return RemoveParts(tree, flow);
      } finally {
        Protect(tree, opened);
      }
    }

    static bool RemoveParts(Tree tree, IFlow flow) {
#endif
      var clean = true;
      for (var i = tree.Parts.Count - 1; i >= 0; i--) {
        if (flow.Cancelled) throw new Cancelled();
        var part = tree.Parts[i];
        var path = tree.ToOf(part);
        flow.At(Paths.Name(path));
        try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
          if (!Win32.Exists(path)) continue;
          var gone = false;
          // Compared while nobody else can write to it.
          Win32.Patiently(() => gone = Win32.Delete(path, facts => (part.Kind == PartKind.File ? facts.IsFile(part.Size, part.Copied) : facts.IsLink == (part.Kind == PartKind.Link) && facts.IsFolder == part.ForFolder)
            && IsNeedless(tree, part, facts, flow)), clean);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
          if (!Linux.Exists(path)) continue;
          var gone = false;
          Linux.Patiently(() => gone = Linux.Delete(path, (facts, checkPath) => (part.Kind == PartKind.File ? facts.IsFile(part.Size, part.Copied) : facts.IsLink == (part.Kind == PartKind.Link) && facts.IsFolder == part.ForFolder)
            && IsNeedless(tree, part, checkPath, facts, flow)), clean);
#endif
          if (gone) flow.Step();
          else clean = false;
        } catch (Exception error) when (!(error is Cancelled)) {
          clean = false;
        }
      }
      return clean;
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    /// <summary>Whether there is nothing in a part of a copy that is not in the original as well.</summary>
    static bool IsNeedless(Tree tree, Part part, FileFacts copy, IFlow flow) {
      string from = tree.FromOf(part), to = tree.ToOf(part);
      if (part.Kind == PartKind.Link) return part.To.Same(Win32.ReadLink(to)) && part.From.Same(Win32.ReadLink(from));
      if (IsSameThing(from, to)) return false;
      var original = Win32.Look(from);
      if (part.Kind == PartKind.Folder) return original.IsFolder && !original.IsLink && SameAttached(to, from, flow);
      return original.IsFile(part.Size, part.Modified) && !original.OnlineOnly && IsStillCopy(to, from, copy, flow);
    }

    /// <summary>Whether two paths lead to one and the same file or folder, perhaps because one of the folders above is a link.</summary>
    public static bool IsSameThing(string a, string b) {
      FileId x = Win32.Look(a).Id, y = Win32.Look(b).Id;
      return x.Known && y.Known ? x.Equals(y) : Paths.Same(Win32.RealPath(a), Win32.RealPath(b));
    }

    /// <summary>Some programs change a file and then set its old time again, so size and time are not enough to be sure.</summary>
    static bool SameContent(string a, string b, IFlow flow, string stream = null) {
      using var one = Win32.OpenRead(a, stream);
      using var two = Win32.OpenRead(b, stream);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>Whether there is nothing in a part of a copy that is not in the original as well.</summary>
    static bool IsNeedless(Tree tree, Part part, string checkTo, FileFacts copy, IFlow flow) {
      string from = tree.FromOf(part);
      if (part.Kind == PartKind.Link) return part.To.Same(Linux.ReadLink(checkTo)) && part.From.Same(Linux.ReadLink(from));
      if (IsSameThing(from, checkTo)) return false;
      var original = Linux.Look(from);
      if (part.Kind == PartKind.Folder) return original.IsFolder && !original.IsLink && SameAttached(checkTo, from, flow);
      return original.IsFile(part.Size, part.Modified) && IsStillCopy(checkTo, from, copy, flow);
    }

    /// <summary>Whether two paths lead to one and the same file or folder, perhaps because one of the folders above is a link.</summary>
    public static bool IsSameThing(string a, string b) {
      FileId x = Linux.Look(a).Id, y = Linux.Look(b).Id;
      return x.Known && y.Known ? x.Equals(y) : Paths.Same(Linux.RealPath(a), Linux.RealPath(b));
    }

    /// <summary>Some programs change a file and then set its old time again, so size and time are not enough to be sure.</summary>
    static bool SameContent(string a, string b, IFlow flow, string stream = null) {
      using var one = Linux.OpenRead(a);
      using var two = Linux.OpenRead(b);
#endif
      byte[] left = ArrayPool<byte>.Shared.Rent(Piece), right = ArrayPool<byte>.Shared.Rent(Piece);
      try {
        for (;;) {
          if (flow.Cancelled) throw new Cancelled();
          int count = Fill(one, left), other = Fill(two, right);
          if (count != other || !left.AsSpan(0, count).SequenceEqual(right.AsSpan(0, count))) return false;
          if (count == 0) return true;
          flow.Bytes(count);
        }
      } finally {
        ArrayPool<byte>.Shared.Return(left);
        ArrayPool<byte>.Shared.Return(right);
      }
    }

    static int Fill(Stream stream, byte[] buffer) {
      var filled = 0;
      while (filled < Piece) {
        var count = stream.Read(buffer, filled, Piece - filled);
        if (count == 0) break;
        filled += count;
      }
      return filled;
    }
  }
}
