using System;
using System.Collections.Generic;

namespace NeuroGrid.Core {
  /// <summary>
  /// The content of a folder in order: which crates and files stand together and at which place. Knows nothing of metres.
  /// Immutable, so it can be built in the background, which is advisable for large folders.
  /// </summary>
  public sealed class Gallery {
    public const int CratesPerSector = 24, FilesPerShelf = 30, FilesPerCompactShelf = 48, ShelvesPerSection = 12;

    public readonly Listing Listing;
    public readonly View View;
    /// <summary>Sets of at most 24 crates. Empty without folders.</summary>
    public readonly IReadOnlyList<Sector> Crates;
    /// <summary>Shelf modules of at most 30 files, 48 if compact. Every group begins a new one.</summary>
    public readonly IReadOnlyList<Sector> Shelves;
    public readonly IReadOnlyList<ShelfSection> Sections;
    /// <summary>Folders and files that are left out because Windows hides them.</summary>
    public readonly int Hidden;
    /// <summary>Where to begin: indices in Crates and Sections, as remembered from the last visit. 0 if there is nothing to begin with.</summary>
    public readonly int CrateStart, SectionStart;
    /// <summary>How many folders and files there are, without the hidden ones.</summary>
    public readonly int Folders, Files;
    private readonly Dictionary<string, (Sector Sector, int Slot)> places;
    /// <summary>In a folder made for Linux, the places of names that differ only in upper and lower case. Otherwise null.</summary>
    private Dictionary<string, (Sector Sector, int Slot)> twins;

    private Gallery(Listing listing, View view, FolderMemory memory, bool showHidden, DateTime now) {
      (Listing, View) = (listing, view);
      List<Entry> folders = Visible(listing.Folders, showHidden), files = Visible(listing.Files, showHidden);
      (Folders, Files) = (folders.Count, files.Count);
      Hidden = listing.Folders.Count + listing.Files.Count - Folders - Files;
      places = new Dictionary<string, (Sector, int)>(Folders + Files, Paths.Comparer);

      Sorting.Sort(folders, view);
      var crates = new List<Sector>();
      Split(folders, CratesPerSector, (index, of, items) => Add(crates, new Sector(SectorKind.Crates, view.Group, "", index, of, items, index, Folders, view.Sort == SortBy.Name)));
      Crates = crates;

      var groups = new Dictionary<string, List<Entry>>();
      foreach (var file in files) {
        var key = Grouping.KeyOf(file, view.Group, now);
        if (!groups.TryGetValue(key, out var group)) groups[key] = group = new List<Entry>();
        group.Add(file);
      }
      var keys = new List<string>(groups.Keys);
      keys.Sort((a, b) => Grouping.Compare(view.Group, a, b));
      var shelves = new List<Sector>();
      foreach (var key in keys) {
        var group = groups[key];
        Sorting.Sort(group, view);
        Split(group, view.Compact ? FilesPerCompactShelf : FilesPerShelf, (index, of, items) =>
          Add(shelves, new Sector(SectorKind.Shelf, view.Group, key, index, of, items, shelves.Count / ShelvesPerSection, group.Count, false)));
      }
      Shelves = shelves;

      var sections = new List<ShelfSection>();
      for (var i = 0; i < shelves.Count; i += ShelvesPerSection) sections.Add(new ShelfSection(sections.Count, shelves.GetRange(i, Math.Min(ShelvesPerSection, shelves.Count - i))));
      Sections = sections;

      CrateStart = ById(memory?.CrateSector)?.Section ?? 0;
      SectionStart = ById(memory?.ShelfSector)?.Section ?? 0;
    }

    /// <summary>`memory` tells where the user was the last time. `now` is only for tests.</summary>
    public static Gallery Build(Listing listing, View view, FolderMemory memory = null, bool showHidden = false, DateTime? now = null) =>
      new Gallery(listing, view, memory, showHidden, now ?? DateTime.UtcNow);

    /// <summary>The sector something is in and its place in Sector.Items. False if it is not here, or hidden.</summary>
    public bool Find(string path, out Sector sector, out int slot) {
      (Sector, int) place = default;
      var found = twins != null && twins.TryGetValue(path ?? "", out place) || places.TryGetValue(path ?? "", out place);
      (sector, slot) = found ? place : (null, -1);
      return found;
    }

    /// <summary>The sector with this Id, or if its group has become smaller, the last of the group. Null if there is no such group.</summary>
    public Sector ById(string id) {
      if (string.IsNullOrEmpty(id)) return null;
      Sector last = null;
      var end = id.LastIndexOf(':');
      if (end < 0 || !int.TryParse(id.Substring(end + 1), out var index)) return null;
      foreach (var list in new[] { Crates, Shelves })
        foreach (var sector in list) {
          var own = sector.Id;
          if (sector.Index <= index && own.LastIndexOf(':') == end && string.CompareOrdinal(own, 0, id, 0, end) == 0) last = sector;
        }
      return last;
    }

    /// <summary>Everything in the group of a sector, also what stands on its other modules. For selecting a whole letter.</summary>
    public IEnumerable<Entry> GroupOf(Sector sector) {
      foreach (var other in sector.Kind == SectorKind.Crates ? Crates : Shelves)
        if (other.Key == sector.Key)
          foreach (var entry in other.Items) yield return entry;
    }

    /// <summary>Everything that is not hidden, in order: folders first.</summary>
    public IEnumerable<Entry> All {
      get {
        foreach (var sector in Crates) foreach (var entry in sector.Items) yield return entry;
        foreach (var sector in Shelves) foreach (var entry in sector.Items) yield return entry;
      }
    }

    private void Add(List<Sector> list, Sector sector) {
      list.Add(sector);
      for (var i = 0; i < sector.Items.Count; i++) {
        var path = sector.Items[i].Path;
        if (places.TryAdd(path, (sector, i))) continue;
        twins ??= new Dictionary<string, (Sector, int)>(Paths.Precise);
        twins[path] = (sector, i);
      }
    }

    private static List<Entry> Visible(IReadOnlyList<Entry> entries, bool showHidden) {
      var visible = new List<Entry>(entries.Count);
      foreach (var entry in entries) if (showHidden || !entry.Hidden) visible.Add(entry);
      return visible;
    }

    private static void Split(List<Entry> items, int size, Action<int, int, IReadOnlyList<Entry>> add) {
      var of = (items.Count + size - 1) / size;
      for (var i = 0; i < of; i++) add(i, of, items.GetRange(i * size, Math.Min(size, items.Count - i * size)));
    }
  }
}
