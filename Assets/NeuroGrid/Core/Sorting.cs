using System;
using System.Collections.Generic;

namespace NeuroGrid.Core {
  /// <summary>The order within a group. What is alike is in the order of the names, whatever the direction. What is unknown comes last.</summary>
  public static class Sorting {
    /// <summary>Sorts the list itself. For the background if it may be large.</summary>
    public static void Sort(List<Entry> entries, View view) {
      var order = Order(view);
      // Folders are read in the order of names. Comparing them is slow, so this is worth a look.
      var sorted = true;
      for (var i = 1; i < entries.Count && sorted; i++) sorted = order(entries[i - 1], entries[i]) <= 0;
      if (!sorted) entries.Sort(order);
    }

    public static Comparison<Entry> Order(View view) {
      var way = view.Descending ? -1 : 1;
      switch (view.Sort) {
        case SortBy.Name: return (a, b) => way * Paths.Compare(a.Name, b.Name);
        case SortBy.Date: return (a, b) => Then(Known(a.Modified != default, b.Modified != default, way * a.Modified.CompareTo(b.Modified)), a, b);
        // The size of a folder is not known here.
        case SortBy.Size: return (a, b) => Then(Known(Sized(a), Sized(b), way * a.Size.CompareTo(b.Size)), a, b);
        default: return (a, b) => Then(way * string.Compare(Extension(a), Extension(b), StringComparison.OrdinalIgnoreCase), a, b);
      }
    }

    private static bool Sized(Entry entry) => entry.Size >= 0 && !entry.IsFolder;
    private static int Known(bool a, bool b, int order) => a && b ? order : a ? -1 : b ? 1 : 0;
    private static int Then(int order, Entry a, Entry b) => order != 0 ? order : Paths.Compare(a.Name, b.Name);
    private static string Extension(Entry entry) => entry.IsFolder ? "" : Kinds.Extension(entry.Name);
  }
}
