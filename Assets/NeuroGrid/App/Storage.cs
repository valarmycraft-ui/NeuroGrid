using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NeuroGrid.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Storage analysis: what takes the most space in the present room, as a ring and a list. Folders are only measured after the user turned that on, and
  /// only those of the room they are in. This part is the one that asks Ng.Sizes; crates only read what it knows.
  /// </summary>
  public sealed class Storage : IPart, IDisposable {
    const int Most = 300;
    const float Again = 0.6f, CountSeconds = 1, CalmSeconds = 3;

    struct Line {
      public Entry Entry;
      public long Bytes;
      public bool Done, Incomplete;
    }

    Board board;
    StorageRing ring;
    ListView list;
    Progress progress;
    IReadOnlyList<Line> lines = Array.Empty<Line>();
    Listing asked, counted;
    string askedFolder;
    bool askedHidden, dirty = true, counting, ended, unsorted;
    /// <summary>Of the present room, as far as known.</summary>
    long total;
    int folders, measured;
    bool incomplete;
    float wait, pressedAt, calm;
    string picked;

    public bool Shown => board is { Shown: true };

    public Storage() {
      if (Ng.Sizes != null) Ng.Sizes.Changed += Hear;
      Simulation.On("storage", line => {
        if ((bool?)line["on"] is { } on) Measure(on);
        Show((bool?)line["show"] ?? true);
      });
      Simulation.Report("storage", () => !Shown ? null : new JObject { ["total"] = total, ["folders"] = folders, ["measured"] = measured, ["lines"] = lines.Count, ["first"] = new JArray(lines.Take(6).Select(line => $"{line.Entry.Name}: {line.Bytes}{(line.Done ? "" : " …")}")), ["status"] = Status(), ["picked"] = picked });
    }

    void Hear() => dirty = true;
    static bool On => Ng.Settings.FoldersMeasured;
    static void Measure(bool on) {
      Ng.Settings.FoldersMeasured = on;
      Ng.Store.Save();
    }
    static bool InRoom => Ng.Rooms?.Listing != null;

    // --- The panel ---

    void Build() {
      board = new Board(() => L.T("Speicheranalyse", "Storage analysis"), 0.94f, 0.72f) { Icon = Icon.Storage };
      board.Closed += () => Show(false);
      board.Head.Add(new Button(Icon.Refresh, (Func<string>)null, () => Task.Run(Ng.Sizes.Reset)) { Width = 0.042f, Name = () => L.T("Neu messen", "Measure again"), EnabledIf = () => On && InRoom });
      board.Body.Add(new Label(() => InRoom ? Paths.IsRoot(Ng.Rooms.Path) ? Ng.Rooms.Path : L.T($"In „{Paths.Name(Ng.Rooms.Path)}“", $"In “{Paths.Name(Ng.Rooms.Path)}”") : L.T("Betritt einen Host oder eine Kiste: Gemessen wird immer der Raum, in dem du bist.", "Enter a host or a crate: what is measured is always the room you are in."), Ui.Size) { Lines = 2 });
      board.Body.Add(new Toggle(() => L.T("Kisten im Raum ausmessen, mit allem darin", "Measure the crates of the room with everything inside"), () => On, Measure));
      progress = board.Body.Progress(0.008f);
      progress.ShownIf = () => On && InRoom && measured < folders;
      board.Body.Add(new Label(Status, Ui.Small, Look.Quiet) { Lines = 2 });
      var row = board.Body.Row(0);
      row.Stretch = true;
      row.ShownIf = () => InRoom;
      ring = row.Add(new StorageRing(() => Format.Size(ring.Lit < 0 ? total : BytesOf(ring.Lit)), () => ring.Lit >= StorageRing.Most ? L.T("alles andere", "everything else") : ring.Lit >= 0 && ring.Lit < lines.Count ? lines[ring.Lit].Entry.Name : On && measured < folders ? L.T("bisher", "so far") : incomplete ? L.T("mindestens", "at least") : L.T("zusammen", "in all")) { Width = 0.3f });
      ring.Pressed = Pick;
      list = row.Add(new ListView(Fill, Press) { RowHeight = 0.046f });
      list.Hovered = index => ring.Lit = index < 0 ? -1 : Math.Min(index, StorageRing.Most);
      list.Empty = () => InRoom ? L.T("Hier ist nichts, was Platz braucht", "Nothing here takes up space") : "";
      row = board.Body.Row();
      row.ShownIf = () => InRoom;
      row.Add(new Button(Icon.Pin, () => L.T("Im Raum zeigen", "Show in room"), () => {
        InspectTools.GoTo(One);
        InspectTools.MakeWay(this, board);
      }) { EnabledIf = () => One != null });
      row.Add(new Button(Icon.Enter, () => L.T("Betreten", "Enter"), () => Ng.Rooms?.Enter(One.Path)) { ShownIf = () => One is { IsFolder: true } });
      row.Add(new Button(Icon.Eye, () => L.T("Ansehen", "View"), () => {
        InspectTools.Aside(board);
        Ng.Inspect?.Inspect(One);
      }) { ShownIf = () => One is { IsFolder: false } });
    }

    string Status() {
      if (!InRoom) return "";
      if (!On) return folders > 0 ? L.T($"{InspectTools.Count(folders, "Kiste ist", "Kisten sind")} noch nicht gemessen. Du siehst nur die Dateien, die direkt hier liegen.", $"{InspectTools.Count(folders, "crate is", "crates are")} not measured yet. You only see the files that lie right here.") : L.T("Hier liegen nur Dateien", "There are only files here");
      if (measured < folders) return L.T($"Misst im Hintergrund: {measured} von {InspectTools.Count(folders, "Kiste", "Kisten")} fertig", $"Measuring in the background: {measured} of {InspectTools.Count(folders, "crate", "crates")} done");
      return incomplete ? L.T("Manches darunter ist nicht lesbar und fehlt in den Zahlen", "Some of what is below cannot be read and is missing in the numbers") : L.T("Verknüpfungen zählen nicht mit", "Links do not count");
    }

    public void Show(bool shown) {
      if (!shown) {
        board?.Show(false);
        return;
      }
      if (Shown) return;
      if (board == null) Build();
      (dirty, wait) = (true, 0);
      board.Reread();
      board.Show(Spot.Front);
    }

    long BytesOf(int part) {
      if (part < StorageRing.Most) return part < lines.Count ? lines[part].Bytes : 0;
      var rest = total;
      for (var i = 0; i < Math.Min(StorageRing.Most, lines.Count); i++) rest -= lines[i].Bytes;
      return rest;
    }

    static readonly Color[] tones = { Look.Cyan, Look.Gold };
    /// <summary>The same in the ring and in the list.</summary>
    Color ColorOf(int index) => index >= StorageRing.Most ? Look.Quiet : Color.Lerp(tones[lines[index].Entry.IsFolder ? 0 : 1], new Color(0.12f, 0.2f, 0.32f), index * 0.075f);

    void Fill(int index, ListRow row) {
      var line = lines[index];
      row.Icon = Icons.For(line.Entry);
      row.IconColor = ColorOf(index);
      row.Text = line.Entry.Name;
      var share = total > 0 ? line.Bytes * 100.0 / total : 0;
      row.Note = (line.Done ? line.Incomplete ? L.T("mind. ", "min. ") : "" : "… ") + Format.Size(line.Bytes) + "  ·  " + (share is > 0 and < 1 ? "< 1" : Math.Round(share).ToString()) + " %";
      row.On = picked == line.Entry.Path;
    }

    Entry One {
      get {
        if (picked == null) return null;
        foreach (var line in lines) if (line.Entry.Path == picked) return line.Entry;
        return null;
      }
    }

    void Pick(int index) {
      if (index >= Math.Min(lines.Count, StorageRing.Most)) return;
      picked = lines[index].Entry.Path;
      list.ScrollTo(index, false, false);
      list.Refill();
    }

    void Press(int index) {
      if (index >= lines.Count) return;
      var entry = lines[index].Entry;
      var again = picked == entry.Path && Time.unscaledTime - pressedAt < Again;
      (picked, pressedAt) = (entry.Path, Time.unscaledTime);
      list.Refill();
      if (!again) return;
      if (entry.IsFolder) {
        Ng.Rooms?.Enter(entry.Path);
        return;
      }
      InspectTools.GoTo(entry);
      InspectTools.MakeWay(this, board);
    }

    // --- Measuring ---

    /// <summary>Asks for the crates of the present room, or for nothing.</summary>
    void Ask() {
      var listing = On ? Ng.Rooms?.Listing : null;
      var hidden = Ng.Settings.ShowHidden;
      if (ReferenceEquals(listing, asked) && hidden == askedHidden) return;
      var before = asked;
      (asked, askedHidden) = (listing, hidden);
      dirty = true;
      if (listing == null) {
        if (before != null) Ng.Sizes.Ask(Array.Empty<string>());
        return;
      }
      // What is behind a link belongs to another place.
      Ng.Sizes.Ask(listing.Folders.Where(folder => !folder.IsLink).Select(folder => folder.Path));
    }

    async Task Count() {
      var (listing, on) = (Ng.Rooms?.Listing, On);
      (counting, dirty, wait) = (true, false, CountSeconds);
      var other = !ReferenceEquals(listing, counted) && !(listing != null && counted != null && Paths.Same(listing.Path, counted.Path));
      counted = listing;
      var sizes = Ng.Sizes;
      // While somebody points at the list, things only change places now and then, otherwise only the numbers.
      Dictionary<string, int> places = null;
      unsorted = !other && list.Over >= 0 && calm > 0 && lines.Count > 0;
      if (!unsorted) calm = CalmSeconds;
      if (unsorted) {
        places = new Dictionary<string, int>(Paths.Comparer);
        for (var i = 0; i < lines.Count; i++) places[lines[i].Entry.Path] = i;
      }
      long sum = 0;
      int all = 0, ready = 0;
      var gaps = false;
      List<Line> found = null;
      try {
        found = await Task.Run(() => {
          var some = new List<Line>();
          if (listing == null) return some;
          foreach (var file in listing.Files) {
            if (file.Size <= 0) continue;
            sum += file.Size;
            some.Add(new Line { Entry = file, Bytes = file.Size, Done = true });
          }
          foreach (var folder in listing.Folders) {
            if (folder.IsLink) continue;
            all++;
            if (!on) continue;
            var size = sizes.Get(folder.Path);
            if (size.Done) ready++;
            gaps |= size.Incomplete;
            if (size.Bytes <= 0) continue;
            sum += size.Bytes;
            some.Add(new Line { Entry = folder, Bytes = size.Bytes, Done = size.Done, Incomplete = size.Incomplete });
          }
          int PlaceOf(Line line) => places != null && places.TryGetValue(line.Entry.Path, out var place) ? place : int.MaxValue;
          some.Sort((a, b) => PlaceOf(a).CompareTo(PlaceOf(b)) is not 0 and var before ? before : b.Bytes.CompareTo(a.Bytes) is not 0 and var order ? order : Paths.Compare(a.Entry.Name, b.Entry.Name));
          if (some.Count > Most) some.RemoveRange(Most, some.Count - Most);
          return some;
        });
      } finally {
        counting = false;
      }
      if (ended || !Shown) return;
      (lines, total, folders, measured, incomplete) = (found, sum, all, ready, gaps);
      if (other) picked = null;
      ring.Clear();
      long rest = sum;
      for (var i = 0; i < Math.Min(StorageRing.Most, lines.Count); i++) {
        ring.Add(sum > 0 ? (float)((double)lines[i].Bytes / sum) : 0, ColorOf(i));
        rest -= lines[i].Bytes;
      }
      if (rest > 0) ring.Add((float)((double)rest / sum), Look.Of(Look.Quiet, 1));
      ring.Done();
      progress.Value = all > 0 && ready > 0 ? (float)ready / all : -1;
      list.Count = lines.Count;
      if (other) list.ScrollTo(0);
      board.Reread();
    }

    public void Update(float dt) {
      Ask();
      if (!Shown) return;
      if (!ReferenceEquals(Ng.Rooms?.Listing, counted)) (dirty, wait) = (true, 0);
      (wait, calm) = (wait - dt, calm - dt);
      if ((dirty || unsorted && (list.Over < 0 || calm <= 0)) && !counting && wait <= 0) _ = Count();
    }

    public void Dispose() {
      ended = true;
      if (Ng.Sizes != null) Ng.Sizes.Changed -= Hear;
      board?.Dispose();
    }
  }
}
