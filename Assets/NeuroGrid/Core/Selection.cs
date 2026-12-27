using System;
using System.Collections.Generic;
using System.Linq;

namespace NeuroGrid.Core {
  /// <summary>
  /// DataSelect: what the user marked. Marking never does anything to files. Every folder keeps its own marks while the program runs.
  /// Everything without a folder in its name is about the folder the user is in (`Here`), so nothing that is out of sight is ever meant.
  /// Main thread only.
  /// </summary>
  public sealed class Selection {
    private static readonly Dictionary<string, Entry> Nothing = new Dictionary<string, Entry>();
    private readonly Dictionary<string, Dictionary<string, Entry>> folders = new Dictionary<string, Dictionary<string, Entry>>(Paths.Comparer);
    private string here = "";

    /// <summary>On the thread that changed it, once per change of any size.</summary>
    public event Action Changed;

    /// <summary>The folder the user is in, "" in the hub. Set by whoever takes them there.</summary>
    public string Here {
      get => here;
      set {
        if (here == (value ?? "")) return;
        here = value ?? "";
        Changed?.Invoke();
      }
    }

    public int Count => Marks(here).Count;
    public int Folders => Marks(here).Values.Count(entry => entry.IsFolder);
    public int Files => Count - Folders;
    /// <summary>What is marked here, in no particular order.</summary>
    public IReadOnlyCollection<Entry> Items => Of(here);
    /// <summary>In all folders together.</summary>
    public int Total => folders.Values.Sum(marks => marks.Count);
    /// <summary>Bytes of the marked files. Folders do not count, as their size is not known here.</summary>
    public long Bytes => Marks(here).Values.Sum(entry => entry.IsFolder ? 0 : Math.Max(0, entry.Size));

    /// <summary>What is marked in a folder. A copy.</summary>
    public IReadOnlyCollection<Entry> Of(string folder) => Marks(folder).Values.ToArray();

    /// <summary>Whether something is marked, in any folder.</summary>
    public bool Has(string path) => !string.IsNullOrEmpty(path) && Marks(Paths.Parent(path)).ContainsKey(path);

    public void Add(Entry entry) => AddRange(new[] { entry });

    /// <summary>Marks many things at once, such as all files of a letter. Hosts cannot be marked.</summary>
    public void AddRange(IEnumerable<Entry> entries) {
      var changed = false;
      foreach (var entry in entries) changed |= Put(entry);
      if (changed) Changed?.Invoke();
    }

    public void Remove(string path) => RemoveRange(new[] { path });

    public void RemoveRange(IEnumerable<string> paths) {
      var changed = false;
      foreach (var path in paths) changed |= Drop(path);
      if (changed) Changed?.Invoke();
    }

    /// <summary>Returns whether it is marked now.</summary>
    public bool Toggle(Entry entry) {
      if (Has(entry.Path)) Remove(entry.Path);
      else Add(entry);
      return Has(entry.Path);
    }

    /// <summary>Takes away the marks here.</summary>
    public void Clear() {
      if (folders.Remove(here)) Changed?.Invoke();
    }

    public void ClearAll() {
      if (folders.Count == 0) return;
      folders.Clear();
      Changed?.Invoke();
    }

    /// <summary>Forgets what is no longer in a folder that was read again, and takes over new sizes and dates. Returns whether marks were lost.</summary>
    public bool Prune(Listing listing) {
      if (!folders.TryGetValue(listing.Path, out var marks)) return false;
      var left = new Dictionary<string, Entry>(Paths.Precise);
      foreach (var entries in new[] { listing.Folders, listing.Files })
        foreach (var entry in entries) if (marks.TryGetValue(entry.Path, out var old) && old.IsFolder == entry.IsFolder) left[entry.Path] = entry;
      var lost = left.Count < marks.Count;
      if (left.Count > 0) folders[listing.Path] = left;
      else folders.Remove(listing.Path);
      if (lost) Changed?.Invoke();
      return lost;
    }

    /// <summary>Something was renamed or moved. It stays marked at its new place, and so does what is marked inside it.</summary>
    public void Moved(string from, string to) => Moved(new[] { (from, to) });

    public void Moved(IEnumerable<(string From, string To)> moves) {
      var follow = new Moves(moves, true);
      var moved = new List<Entry>();
      foreach (var marks in folders.Values)
        foreach (var entry in marks.Values)
          if (follow.Path(entry.Path) != entry.Path) moved.Add(entry);
      if (moved.Count == 0) return;
      foreach (var entry in moved) Drop(entry.Path);
      foreach (var entry in moved) Put(Moves.Entry(entry, follow.Path(entry.Path)));
      Changed?.Invoke();
    }

    /// <summary>Things that are gone, for example to the recycle bin, with everything that is marked inside them.</summary>
    public void Gone(IEnumerable<string> paths) {
      var gone = Moves.Within(paths);
      RemoveRange(folders.Values.SelectMany(marks => marks.Keys).Where(gone).ToArray());
    }

    /// <summary>Returns whether it is new. Hosts are left out.</summary>
    private bool Put(Entry entry) {
      var folder = Paths.Parent(entry.Path);
      if (folder == null) return false;
      if (!folders.TryGetValue(folder, out var marks)) folders[folder] = marks = new Dictionary<string, Entry>(Paths.Precise);
      var known = marks.ContainsKey(entry.Path);
      marks[entry.Path] = entry;
      return !known;
    }

    private Dictionary<string, Entry> Marks(string folder) => folder != null && folders.TryGetValue(folder, out var marks) ? marks : Nothing;

    private bool Drop(string path) {
      var folder = Paths.Parent(path);
      if (folder == null || !folders.TryGetValue(folder, out var marks) || !marks.Remove(path)) return false;
      if (marks.Count == 0) folders.Remove(folder);
      return true;
    }
  }

  /// <summary>Follows things to their new places after they or a folder above them were renamed or moved.</summary>
  internal sealed class Moves {
    private readonly Dictionary<string, string> moves = new Dictionary<string, string>(Paths.Comparer), itself;

    /// <summary>`precise` if the paths come from reading folders and not from what somebody typed: a thing itself is then only meant if its name is spelled alike.</summary>
    public Moves(IEnumerable<(string From, string To)> moves, bool precise = false) {
      itself = precise ? new Dictionary<string, string>(Paths.Precise) : this.moves;
      foreach (var move in moves) this.moves[move.From] = itself[move.From] = move.To;
    }

    /// <summary>Where a path leads now. The very same string if nothing changed for it.</summary>
    public string Path(string path) =>
      string.IsNullOrEmpty(path) ? path : itself.TryGetValue(path, out var to) ? to : Above(Paths.Parent(path), moves.ContainsKey) is string from ? moves[from].TrimEnd(Paths.Sep) + Paths.SepText + path.Substring(from.Length).TrimStart(Paths.Sep) : path;

    /// <summary>The first of a path and the folders above it that is meant. Null if none is.</summary>
    public static string Above(string path, Func<string, bool> meant) {
      // The hub is "" and has nothing above it.
      while (!string.IsNullOrEmpty(path) && !meant(path)) path = Paths.Parent(path);
      return string.IsNullOrEmpty(path) ? null : path;
    }

    /// <summary>Tells of a path from reading folders whether it is one of these or lies inside one.</summary>
    public static Func<string, bool> Within(IEnumerable<string> paths) {
      var folders = new HashSet<string>(paths, Paths.Comparer);
      var itself = new HashSet<string>(paths, Paths.Precise);
      return path => itself.Contains(path) || Above(Paths.Parent(path), folders.Contains) != null;
    }

    public static Entry Entry(Entry entry, string path) => new Entry {
      Path = path, Name = Paths.Name(path), IsFolder = entry.IsFolder, IsLink = entry.IsLink, OnlineOnly = entry.OnlineOnly, Hidden = entry.Hidden,
      Size = entry.Size, Modified = entry.Modified, Created = entry.Created,
    };
  }
}
