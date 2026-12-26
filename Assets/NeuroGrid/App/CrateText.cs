using System.Collections.Generic;
using NeuroGrid.Core;

namespace NeuroGrid.App {
  /// <summary>What is written on crates and miniatures. What is not known is said to be unknown.</summary>
  static class CrateText {
    public static string Folders(int count) => count == 1 ? L.T("1 Ordner", "1 folder") : L.T(Format.Number(count) + " Ordner", Format.Number(count) + " folders");
    public static string Files(int count) => count == 1 ? L.T("1 Datei", "1 file") : L.T(Format.Number(count) + " Dateien", Format.Number(count) + " files");

    /// <summary>What lies directly in it. "" as long as nobody looked.</summary>
    public static string Inside(Entry entry, CrateInsight insight) {
      if (insight?.Trouble is { } trouble) {
        return trouble.Kind switch {
          Trouble.Denied => L.T("kein Zugriff", "no access"),
          Trouble.NotFound => entry.IsLink ? L.T("Ziel fehlt", "target missing") : L.T("nicht mehr da", "no longer there"),
          Trouble.Unreachable => L.T("nicht erreichbar", "not reachable"),
          _ => L.T("nicht lesbar", "not readable"),
        };
      }
      if (insight?.Glimpse is not { } glimpse) return insight is { Asked: true } ? L.T("wird gelesen …", "reading …") : entry.IsLink ? L.T("Verknüpfung", "link") : "";
      if (glimpse.Folders == 0 && glimpse.Files == 0) return L.T("leer", "empty");
      if (glimpse.Folders == 0) return Files(glimpse.Files);
      return glimpse.Files == 0 ? Folders(glimpse.Folders) : Folders(glimpse.Folders) + "  ·  " + Files(glimpse.Files);
    }

    /// <summary>Only for a measured folder, "" otherwise. `measured` as in Sizes.</summary>
    public static string Weight(Measured measured) {
      if (measured.Bytes < 0) return "";
      if (!measured.Done) return L.T("bisher ", "so far ") + Format.Size(measured.Bytes);
      return (measured.Incomplete ? L.T("mindestens ", "at least ") : "") + Format.Size(measured.Bytes);
    }

    /// <summary>Everything about a crate that is worth telling, for the one the user looks at. In short parts, for Pack.</summary>
    public static List<string> About(Entry entry, CrateInsight insight, bool measured) {
      var inside = Inside(entry, insight);
      if (inside == "") inside = L.T("Inhalt noch unbekannt", "content not known yet");
      if (insight is { Known: true, Glimpse: { Files: > 0 } glimpse }) inside += L.T(" mit ", " with ") + Format.Size(glimpse.Bytes);
      var states = new List<string>();
      if (entry.IsLink && inside != L.T("Verknüpfung", "link")) states.Add(L.T("Verknüpfung", "link"));
      if (entry.Hidden) states.Add(L.T("versteckt", "hidden"));
      if (entry.OnlineOnly) states.Add(L.T("nur in der Cloud", "only in the cloud"));
      var parts = new List<string> { inside };
      if (measured && !entry.IsLink) {
        var weight = Weight(Ng.Sizes.Get(entry.Path));
        parts.Add(L.T("Größe: ", "size: ") + (weight != "" ? weight : L.T("noch nicht gemessen", "not measured yet")));
      }
      parts.AddRange(states);
      parts.Add(L.T("in ", "in ") + FlowText.Place(Paths.Parent(entry.Path) ?? ""));
      if (entry.Modified != default) parts.Add(L.T("geändert ", "changed ") + Format.Date(entry.Modified));
      if (insight is { Known: true, Glimpse: { Files: > 0 } }) {
        var view = Ng.Store.ViewOf(entry.Path);
        parts.Add(Order(view));
        if (view.Compact) parts.Add(L.T("kompakt", "compact"));
      }
      return parts;
    }

    /// <summary>How the shelves inside are arranged.</summary>
    static string Order(View view) {
      var text = view.Group switch {
        GroupBy.Letter => L.T("innen nach Buchstabe", "inside by letter"),
        GroupBy.Type => L.T("innen nach Art", "inside by type"),
        GroupBy.Age => L.T("innen nach Alter", "inside by age"),
        _ => L.T("innen ohne Gruppen", "inside without groups"),
      };
      return text + (view.Descending ? L.T(", absteigend nach ", ", descending by ") : L.T(", sortiert nach ", ", sorted by ")) + (view.Sort == SortBy.Type ? L.T("Art", "type") : View.Name(view.Sort));
    }

    /// <summary>Puts as many parts into each line as fit, `room` in heights of their letters.</summary>
    public static List<string> Pack(List<string> parts, float room) {
      var lines = new List<string>();
      foreach (var part in parts) {
        var longer = lines.Count == 0 ? null : lines[lines.Count - 1] + "  ·  " + part;
        if (longer != null && Look.Width(longer) <= room) lines[lines.Count - 1] = longer;
        else lines.Add(Look.Fit(part.Length == 0 ? "" : char.ToUpper(part[0]) + part.Substring(1), room, 1));
      }
      return lines;
    }
  }
}
