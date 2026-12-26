using System;
using System.Collections.Generic;
using System.Linq;

namespace NeuroGrid.Core {
  public enum Intent { Copy, Move }

  public sealed class BagItem {
    public readonly Entry Entry;
    public readonly Intent Intent;
    /// <summary>UTC.</summary>
    public readonly DateTime Added;
    public BagItem(Entry entry, Intent intent, DateTime added) => (Entry, Intent, Added) = (entry, intent, added);
  }

  /// <summary>
  /// DataBag: what the user carries with them to copy or move it elsewhere. Only notes where things are and what is intended; nothing happens to files
  /// until they are put down. Lasts while the program runs. Main thread only.
  /// </summary>
  public sealed class Bag {
    private List<BagItem> items = new List<BagItem>();
    private readonly Dictionary<string, BagItem> byPath = new Dictionary<string, BagItem>(Paths.Precise);

    /// <summary>On the thread that changed it, once per change of any size.</summary>
    public event Action Changed;

    /// <summary>In the order in which they were put in. Stays as it is when the bag changes later.</summary>
    public IReadOnlyList<BagItem> Items => items;
    public int Count => items.Count;
    /// <summary>Of the files. `Unmeasured` tells how many things are left out because their size is not known, such as folders.</summary>
    public long Bytes => items.Sum(item => item.Entry.IsFolder ? 0 : Math.Max(0, item.Entry.Size));
    public int Unmeasured => items.Count(item => item.Entry.IsFolder || item.Entry.Size < 0);

    /// <summary>Null if it is not in the bag itself. What lies in a folder in the bag does not count.</summary>
    public BagItem Find(string path) => path != null && byPath.TryGetValue(path, out var item) ? item : null;

    public IReadOnlyList<BagItem> With(Intent intent) => items.Where(item => item.Intent == intent).ToArray();

    /// <summary>
    /// Puts things in. What is in already gets the new intent. A folder takes the place of anything from inside it, as it brings that along.
    /// Returns what was not taken: hosts, and things whose folder is in the bag.
    /// </summary>
    public List<Entry> Put(IEnumerable<Entry> entries, Intent intent) {
      var refused = new List<Entry>();
      var put = new HashSet<string>(Paths.Precise);
      var next = new List<BagItem>(items);
      var places = new Dictionary<string, int>(Paths.Precise);
      for (var i = 0; i < next.Count; i++) places[next[i].Entry.Path] = i;
      foreach (var entry in entries) {
        if (Paths.Parent(entry.Path) == null) {
          refused.Add(entry);
          continue;
        }
        if (places.TryGetValue(entry.Path, out var place)) next[place] = new BagItem(entry, intent, next[place].Added);
        else {
          places[entry.Path] = next.Count;
          next.Add(new BagItem(entry, intent, DateTime.UtcNow));
        }
        put.Add(entry.Path);
      }
      if (put.Count == 0) return refused;
      foreach (var covered in Take(next)) if (put.Contains(covered.Path)) refused.Add(covered);
      return refused;
    }

    public void Remove(string path) => Remove(new[] { path });

    public void Remove(IEnumerable<string> paths) {
      var gone = new HashSet<string>(paths, Paths.Precise);
      Keep(item => !gone.Contains(item.Entry.Path));
    }

    /// <summary>Throws away the notes, not the things.</summary>
    public void Clear() => Keep(_ => false);

    /// <summary>Things were renamed or moved. The bag still knows where they are.</summary>
    public void Moved(string from, string to) => Moved(new[] { (from, to) });

    public void Moved(IEnumerable<(string From, string To)> moves) {
      var follow = new Moves(moves, true);
      var next = items.ConvertAll(item => follow.Path(item.Entry.Path) is string path && path != item.Entry.Path ? new BagItem(Moves.Entry(item.Entry, path), item.Intent, item.Added) : item);
      if (!next.SequenceEqual(items)) Take(next);
    }

    /// <summary>Things that are gone, for example to the recycle bin, with everything inside them.</summary>
    public void Gone(IEnumerable<string> paths) {
      var gone = Moves.Within(paths);
      Keep(item => !gone(item.Entry.Path));
    }

    private void Keep(Predicate<BagItem> stays) {
      var next = items.FindAll(stays);
      if (next.Count < items.Count) Take(next);
    }

    /// <summary>Returns what was left out because a folder in the bag brings it along.</summary>
    private List<Entry> Take(List<BagItem> next) {
      byPath.Clear();
      foreach (var item in next) byPath[item.Entry.Path] = item;
      var covered = new List<Entry>();
      foreach (var item in next) {
        // Links are taken along as links, not with what they lead to.
        var folder = Paths.Parent(item.Entry.Path);
        if (folder != null && Moves.Above(folder, path => byPath.TryGetValue(path, out var other) && !other.Entry.IsLink) != null) covered.Add(item.Entry);
      }
      foreach (var entry in covered) byPath.Remove(entry.Path);
      items = next.FindAll(item => byPath.TryGetValue(item.Entry.Path, out var kept) && kept == item);
      Changed?.Invoke();
      return covered;
    }
  }
}
