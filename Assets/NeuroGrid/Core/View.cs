using System;

namespace NeuroGrid.Core {
  public enum GroupBy { Letter, Type, Age, None }
  public enum SortBy { Name, Date, Size, Type }

  /// <summary>How the content of a folder is laid out. Immutable. Changes positions only, never files or the selection.</summary>
  public sealed class View : IEquatable<View> {
    /// <summary>What decides on the shelf. Folders have no groups, they only follow the sorting.</summary>
    public readonly GroupBy Group;
    /// <summary>The order within a group.</summary>
    public readonly SortBy Sort;
    /// <summary>Turns the order within the groups around, not that of the groups.</summary>
    public readonly bool Descending;
    /// <summary>More and smaller things per shelf.</summary>
    public readonly bool Compact;

    public View(GroupBy group = GroupBy.Letter, SortBy sort = SortBy.Name, bool descending = false, bool compact = false) =>
      (Group, Sort, Descending, Compact) = (group, sort, descending, compact);

    /// <summary>The same view with some things changed.</summary>
    public View With(GroupBy? group = null, SortBy? sort = null, bool? descending = null, bool? compact = null) =>
      new View(group ?? Group, sort ?? Sort, descending ?? Descending, compact ?? Compact);

    public bool Equals(View other) => other is object && Group == other.Group && Sort == other.Sort && Descending == other.Descending && Compact == other.Compact;
    public override bool Equals(object other) => Equals(other as View);
    public override int GetHashCode() => (int)Group | (int)Sort << 4 | (Descending ? 256 : 0) | (Compact ? 512 : 0);
    public static bool operator ==(View a, View b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(View a, View b) => !(a == b);

    public static string Name(GroupBy group) => group switch {
      GroupBy.Letter => L.T("Anfangsbuchstabe", "First letter"),
      GroupBy.Type => L.T("Art", "Type"),
      GroupBy.Age => L.T("Zeitraum", "Age"),
      _ => L.T("Ohne", "None"),
    };

    public static string Name(SortBy sort) => sort switch {
      SortBy.Name => L.T("Name", "Name"),
      SortBy.Date => L.T("Datum", "Date"),
      SortBy.Size => L.T("Größe", "Size"),
      _ => L.T("Art", "Type"),
    };
  }
}
