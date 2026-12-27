using System;
using System.Collections.Generic;

namespace NeuroGrid.Core {
  /// <summary>How something was when the user was asked about it, to notice later if something else has taken its place. See Jobs.Remember.</summary>
  public sealed class Mark {
    public string Path { get; private set; }
    public bool IsFolder { get; private set; }
    FileId id;
    long size, modified;

    internal static Mark Of(string path) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var facts = Win32.Look(path);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var facts = Linux.Look(path);
#endif
      return new Mark { Path = path, IsFolder = facts.IsFolder, id = facts.Id, size = facts.Size, modified = facts.Modified };
    }

    internal bool Fits(FileFacts now) => id.Fits(now.Id) && now.IsFolder == IsFolder && now.Size == size && now.Modified == modified;
  }

  /// <summary>What Undo would take back, and what has happened to that since.</summary>
  public sealed class UndoOutlook {
    /// <summary>For Jobs.Undo.</summary>
    public int Step { get; internal set; }
    /// <summary>As Jobs.UndoLabel.</summary>
    public string Label { get; internal set; }
    /// <summary>What is taken back: Copy, Move, Rename, Trash, New, Restore, Zip or Unzip.</summary>
    public JobKind Kind { get; internal set; }
    /// <summary>The folder in which it was done, for Trash the one things were deleted from. Null if there are several.</summary>
    public string Folder { get; internal set; }
    /// <summary>Paths of files in copies and other new things that are not as they were made, and of what was put in there since. At most 100 each.</summary>
    public IReadOnlyList<string> Changed => changed;
    public IReadOnlyList<string> Added => added;
    public int ChangedCount { get; private set; }
    public int AddedCount { get; private set; }
    /// <summary>What is not there any more.</summary>
    public int MissingCount { get; internal set; }
    /// <summary>Not everything could be looked at.</summary>
    public bool Unclear { get; internal set; }
    /// <summary>Somebody's work would go to the recycle bin with it, so ask about that in particular.</summary>
    public bool Touched => ChangedCount + AddedCount > 0 || Unclear;

    const int Most = 100;
    readonly List<string> changed = new List<string>(), added = new List<string>();

    internal void Change(string path) {
      if (ChangedCount++ < Most) changed.Add(path);
    }
    internal void Add(string path) {
      if (AddedCount++ < Most) added.Add(path);
    }
  }

  /// <summary>
  /// What a copy consisted of when it was made: 16 bytes for each thing in it, so that there is enough memory for it even with a million files.
  /// Goes by size and time, as programs that keep files in the cloud touch everything else soon after. If a change escapes this, it is still in the recycle bin.
  /// </summary>
  sealed class Traces {
    /// <summary>In order.</summary>
    readonly ulong[] places, states;

    Traces(Tree tree, bool copied) {
      (places, states) = (new ulong[tree.Parts.Count], new ulong[tree.Parts.Count]);
      for (var i = 0; i < places.Length; i++) {
        var part = tree.Parts[i];
        (places[i], states[i]) = (Hash(part.Below), State(part, copied ? part.Copied : part.Modified));
      }
      Array.Sort(places, states);
    }

    /// <summary>From what was noted while copying.</summary>
    public static Traces OfCopy(Tree tree) => new Traces(tree, true);
    /// <summary>From how it is now. Null if that cannot be read.</summary>
    public static Traces Of(string path) {
      try {
        return new Traces(Transfer.Collect(path, new Quiet()), false);
      } catch (Fail) {
        return null;
      }
    }

    static ulong Hash(string text) {
      var hash = 14695981039346656037;
      foreach (var c in text) hash = unchecked((hash ^ c) * 1099511628211);
      return hash;
    }

    static ulong State(Part part, long modified) => part.Kind == PartKind.File ? unchecked((ulong)modified * 1099511628211 ^ (ulong)part.Size << 2 | 3) : (ulong)part.Kind;

    /// <summary>Notes what is different now.</summary>
    public void Compare(string path, IFlow flow, UndoOutlook outlook) {
      var skipped = new List<Func<string>>();
      var tree = Transfer.Collect(path, flow, skipped);
      if (skipped.Count > 0) outlook.Unclear = true;
      var there = 0;
      foreach (var part in tree.Parts) {
        var at = Array.BinarySearch(places, Hash(part.Below));
        if (at < 0) {
          outlook.Add(tree.FromOf(part));
          continue;
        }
        there++;
        if (states[at] != State(part, part.Modified)) outlook.Change(tree.FromOf(part));
      }
      outlook.MissingCount += places.Length - there;
    }

    public int Count => places.Length;
  }
}
