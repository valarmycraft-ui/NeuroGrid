using System.Collections.Generic;
using NeuroGrid.Core;

namespace NeuroGrid.App {
  /// <summary>Texts about files and folders that several parts of a room use, in the current language.</summary>
  public static class RoomText {
    public static string Files(int count) => count == 1 ? L.T("1 Datei", "1 file") : $"{Format.Number(count)} {L.T("Dateien", "files")}";
    public static string Folders(int count) => count == 1 ? L.T("1 Ordner", "1 folder") : $"{Format.Number(count)} {L.T("Ordner", "folders")}";
    public static string Things(int count) => count == 1 ? L.T("1 Eintrag", "1 item") : $"{Format.Number(count)} {L.T("Einträge", "items")}";

    /// <summary>What a folder is called: its name, or that of the host for its root.</summary>
    public static string NameOf(string folder) => string.IsNullOrEmpty(folder) ? "Matrix Hub" : Paths.Name(folder);

    /// <summary>What stands above a shelf of a gallery: its group, or if that has many shelves, where it begins and ends: "Tal – Tan".</summary>
    public static string HeadOf(IReadOnlyList<Sector> shelves, int index, View view) {
      var shelf = shelves[index];
      if (shelf.Of == 1) return shelf.Name;
      if (view.Sort != SortBy.Name) return shelf.Title;
      var before = shelf.Index > 0 ? shelves[index - 1].Items : null;
      var after = shelf.Index < shelf.Of - 1 ? shelves[index + 1].Items : null;
      return Range(before?[before.Count - 1].Name, shelf.Items[0].Name, shelf.Items[shelf.Items.Count - 1].Name, after?[0].Name) ?? shelf.Title;
    }
    /// <summary>And below that: "12 Dateien", "T 2/9 · 30 von 257".</summary>
    public static string CountOf(IReadOnlyList<Sector> shelves, int index, View view) {
      var shelf = shelves[index];
      if (shelf.Of == 1) return Files(shelf.Items.Count);
      var share = L.T($"{Format.Number(shelf.Items.Count)} von {Format.Number(shelf.GroupCount)}", $"{Format.Number(shelf.Items.Count)} of {Format.Number(shelf.GroupCount)}");
      return HeadOf(shelves, index, view) == shelf.Title ? share : $"{shelf.Title}  ·  {share}";
    }

    /// <summary>
    /// As few letters as tell both names apart, and also from their neighbours on the shelves before and after, or a name would seem to be on two
    /// shelves: "Tal – Tan". Names that only differ in their numbers give those: "0030 – 0059". Null if they differ so late that it would tell nothing.
    /// </summary>
    static string Range(string before, string first, string last, string after) {
      (before, first, last, after) = (Plain(before ?? ""), Plain(first), Plain(last), Plain(after ?? ""));
      int same = Same(first, last), low = Same(before, first), high = Same(last, after);
      if (same > 1 && (same >= 4 || same < first.Length && char.IsDigit(first[same]))) {
        var start = same;
        while (start > 0 && char.IsDigit(first[start - 1])) start--;
        string a = Number(first, start), b = Number(last, start);
        if (a != "" && b != "" && a != b && Fits(before, low, a) && Fits(after, high, b)) return $"{a} – {b}";

        // The number alone says enough only if the neighbour is called the same but for another number.
        bool Fits(string beside, int alike, string own) => beside == "" || alike >= start && Number(beside, start) != own;
      }
      string from = Start(first, System.Math.Max(same, low) + 1), to = Start(last, System.Math.Max(same, high) + 1);
      return from.Length > 12 || to.Length > 12 ? null : from == to ? from : $"{from} – {to}";
    }
    static int Same(string a, string b) {
      var same = 0;
      while (same < a.Length && same < b.Length && char.ToUpperInvariant(a[same]) == char.ToUpperInvariant(b[same])) same++;
      return same;
    }
    /// <summary>Without accents, as they are sorted: whoever looks for Ä finds it among A.</summary>
    static string Plain(string name) {
      var plain = new System.Text.StringBuilder();
      try {
        name = name.Normalize(System.Text.NormalizationForm.FormD);
      } catch (System.ArgumentException) {
        // Windows allows halves of characters in names.
      }
      foreach (var letter in name)
        if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(letter) != System.Globalization.UnicodeCategory.NonSpacingMark) plain.Append(letter);
      return plain.ToString();
    }
    /// <summary>At least two letters, and no number without its end.</summary>
    static string Start(string name, int length) {
      length = System.Math.Min(System.Math.Max(2, length), name.Length);
      while (length < name.Length && char.IsDigit(name[length - 1]) && char.IsDigit(name[length])) length++;
      if (length < name.Length && char.IsHighSurrogate(name[length - 1])) length++;
      return name.Substring(0, length).Trim();
    }
    static string Number(string name, int start) {
      var end = start;
      while (end < name.Length && char.IsDigit(name[end])) end++;
      return end - start > 8 ? "" : name.Substring(start, end - start);
    }

    /// <summary>"Bilder · 1,5 MB · 24.12.2026, 18:05", and what is special about it.</summary>
    public static string About(Entry entry) {
      var text = Kinds.Title(Kinds.Of(entry));
      if (entry.Size >= 0) text += "  ·  " + Format.Size(entry.Size);
      if (entry.Modified != default) text += "  ·  " + Format.Date(entry.Modified);
      if (entry.IsLink) text += "\n" + L.T("Verknüpfung", "Link");
      if (entry.OnlineOnly) text += "\n" + L.T("Liegt nur in der Cloud", "Only in the cloud");
      if (IsLeftover(entry)) text += "\n" + L.T("Eine Kopie, die nie fertig wurde", "A copy that was never finished");
      if (entry.Hidden) text += "\n" + L.T("Versteckt", "Hidden");
      return text;
    }

    /// <summary>What Jobs.Leftovers tells about at the start. Copies that are being made right now are not listed at all.</summary>
    static bool IsLeftover(Entry entry) => entry.Name.StartsWith(".neurogrid-", System.StringComparison.Ordinal) && entry.Name.EndsWith(".tmp", System.StringComparison.Ordinal);

    /// <summary>A long name in as many lines as it needs, `width` in heights of its letters. Breaks after spaces and the like if it can.</summary>
    public static string[] Lines(string name, float width) {
      var lines = new List<string>();
      while (name.Length > 0 && lines.Count < 6) {
        if (name.Length * 0.2f < width && Look.Width(name) <= width) break;
        var end = 0;
        for (var sum = 0f; end < name.Length; end++) {
          sum += Look.Width(name[end].ToString());
          if (sum > width) break;
        }
        end = System.Math.Max(1, end);
        var good = name.LastIndexOfAny(new[] { ' ', '-', '_', '.', ',' }, end - 1);
        if (good > end / 2) end = good + 1;
        else if (end < name.Length && char.IsLowSurrogate(name[end])) end = System.Math.Max(1, end - 1);
        lines.Add(name.Substring(0, end));
        name = name.Substring(end);
      }
      if (name.Length > 0 || lines.Count == 0) lines.Add(name);
      return lines.ToArray();
    }
  }
}
