using System.Collections.Generic;

namespace NeuroGrid.Core {
  public enum SectorKind { Crates, Shelf }

  /// <summary>A shelf module with files, or a set of crates. Immutable.</summary>
  public sealed class Sector {
    public readonly SectorKind Kind;
    public readonly GroupBy Group;
    /// <summary>The group as Grouping knows it, such as "S". Always "" for crates.</summary>
    public readonly string Key;
    /// <summary>Which part of its group this is, from 0, and how many parts there are. Titles count from 1.</summary>
    public readonly int Index, Of;
    /// <summary>In the order of their places, from left to right and from top to bottom.</summary>
    public readonly IReadOnlyList<Entry> Items;
    /// <summary>Shelves: index in Gallery.Sections. Crates: index in Gallery.Crates, as only one set of them stands in the room at a time.</summary>
    public readonly int Section;
    /// <summary>How many things the whole group has.</summary>
    public readonly int GroupCount;
    private readonly bool byName;

    internal Sector(SectorKind kind, GroupBy group, string key, int index, int of, IReadOnlyList<Entry> items, int section, int groupCount, bool byName) =>
      (Kind, Group, Key, Index, Of, Items, Section, GroupCount, this.byName) = (kind, group, key, index, of, items, section, groupCount, byName);

    /// <summary>Stays the same in all languages and while a folder changes a little. For Gallery.ById.</summary>
    public string Id => $"{(Kind == SectorKind.Crates ? "crates" : Group.ToString())}:{Key}:{Index}";

    /// <summary>For people, in the current language: "S 2/5", "Bilder", "Ordner A–F".</summary>
    public string Title {
      get {
        if (Kind == SectorKind.Shelf) return Of > 1 ? $"{Name} {Index + 1}/{Of}" : Name;
        if (Of < 2) return Name;
        if (!byName) return $"{Name} {Index + 1}/{Of}";
        string first = Grouping.Letter(Items[0].Name), last = Grouping.Letter(Items[Items.Count - 1].Name);
        return $"{Name} {(first == last ? first : $"{first}–{last}")}";
      }
    }

    /// <summary>The group without the number of the part.</summary>
    public string Name => Kind == SectorKind.Crates ? L.T("Ordner", "Folders") : Grouping.Title(Group, Key);
  }

  /// <summary>Shelf modules that stand in the room together. The others wait until the user goes there.</summary>
  public sealed class ShelfSection {
    public readonly int Index;
    public readonly IReadOnlyList<Sector> Modules;
    internal ShelfSection(int index, IReadOnlyList<Sector> modules) => (Index, Modules) = (index, modules);

    /// <summary>For people, in the current language: "A – F", "S 3–14/20".</summary>
    public string Title {
      get {
        Sector first = Modules[0], last = Modules[Modules.Count - 1];
        if (first == last) return first.Title;
        return first.Key != last.Key ? $"{first.Name} – {last.Name}" : first.Index == 0 && last.Index == last.Of - 1 ? first.Name : $"{first.Name} {first.Index + 1}–{last.Index + 1}/{first.Of}";
      }
    }
  }
}
