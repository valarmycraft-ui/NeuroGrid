using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  /// <summary>
  /// DataInspect: what a file is and what is in it. Pictures can be enlarged, texts read, sound and films played. Nothing plays or opens by itself.
  /// While it is open it follows what the user points out in the room.
  /// </summary>
  public sealed class Inspect : IInspect, IDisposable {
    /// <summary>Someone running through files does not need to see every one of them.</summary>
    const float Delay = 0.13f, PatienceForNote = 0.45f;
    const int FirstPixels = 1280, Bars = 40;
    const float SmallestText = 0.0155f, LargestText = 0.036f;

    enum Way { Nothing, Picture, Text }

    Board board;
    InspectView view;
    InspectPage text, facts;
    Tabs tabs;
    readonly InspectPlayer player = new InspectPlayer();
    readonly float[] levels = new float[Bars];

    Entry entry;
    IReadOnlyList<Entry> among = Array.Empty<Entry>();
    Gallery amongOf;
    int index = -1;
    /// <summary>Counts up with everything shown, so that late answers are ignored.</summary>
    int turn;
    CancellationTokenSource stop;
    Texture2D picture;
    bool pictureIsIcon, sharper, waiting, ended;
    Way way;
    float delay = -1, waited;
    Func<string> note = () => "";
    string summary = "", lastMeant;
    bool english, page;

    public bool Shown => board is { Shown: true };
    public Entry Entry => entry;

    public Inspect() {
      if (Ng.Rooms != null) Ng.Rooms.Changed += Follow;
      if (Ng.Jobs != null) Ng.Jobs.Changed += HearJobs;
      player.Changed += PlayerChanged;
      Simulation.On("inspect", line => _ = LookUp((string)line["path"]));
      Simulation.Report("inspect", () => !Shown ? null : new JObject {
        ["path"] = entry?.Path, ["way"] = way.ToString(), ["note"] = note(), ["summary"] = summary, ["index"] = index, ["of"] = among.Count, ["zoom"] = view.Zoom,
        ["picture"] = picture == null ? null : $"{picture.width}x{picture.height}", ["player"] = player.State.ToString(), ["position"] = player.Position, ["length"] = player.Length, ["textures"] = Textures,
      });
    }

    /// <summary>For tests: how many previews are in memory.</summary>
    static int Textures => Resources.FindObjectsOfTypeAll<Texture2D>().Count(each => each.name == "Vorschau");

    static async Task LookUp(string path) {
      try {
        Ng.Inspect?.Inspect(await Disk.Stat(path));
      } catch (FileTrouble trouble) {
        Debug.LogError(trouble.Message);
      }
    }

    // --- The panel ---

    void Build() {
      board = new Board(() => entry?.Name ?? "DataInspect", 0.86f, 0.84f) { Icon = Icon.Eye };
      board.Closed += () => Show(false);
      board.Head.Add(new Label(() => index >= 0 && among.Count > 1 ? $"{Format.Number(index + 1)} / {Format.Number(among.Count)}" : "", Ui.Small, Look.Quiet, Side.Right) { Width = 0.13f });
      board.Head.Add(new Button(Icon.Left, (Func<string>)null, () => Step(-1)) { Width = 0.042f, Name = () => L.T("Vorherige Datei", "Previous file"), EnabledIf = () => index > 0 });
      board.Head.Add(new Button(Icon.Right, (Func<string>)null, () => Step(1)) { Width = 0.042f, Name = () => L.T("Nächste Datei", "Next file"), EnabledIf = () => index >= 0 && index < among.Count - 1 });

      var top = board.Body.Row(0.05f);
      tabs = top.Tabs(chosen => { page = chosen == 1; Arrange(); }, () => L.T("Vorschau", "Preview"), () => L.T("Eigenschaften", "Properties"));
      bool CanZoom() => !page && (way == Way.Text || way == Way.Picture && view.HasPicture && !pictureIsIcon);
      top.Add(new Button(Icon.Minus, (Func<string>)null, () => Zoom(1 / 1.4f)) { Width = 0.05f, Name = () => L.T("Kleiner", "Smaller"), EnabledIf = () => CanZoom() && (way == Way.Text ? text.Size > SmallestText : view.Zoom > 1) });
      top.Add(new Button(Icon.Plus, (Func<string>)null, () => Zoom(1.4f)) { Width = 0.05f, Name = () => L.T("Größer", "Larger"), EnabledIf = () => CanZoom() && (way == Way.Text ? text.Size < LargestText : view.Zoom < InspectView.MaxZoom) });
      top.Add(new Button(Icon.Reset, (Func<string>)null, () => { view.Reset(); text.Size = Ui.Small * 1.1f; }) { Width = 0.05f, Name = () => L.T("Einpassen", "Fit"), EnabledIf = () => CanZoom() && (way == Way.Text || view.Zoom > 1) });

      view = board.Body.Add(new InspectView { Stretch = true });
      text = board.Body.Add(new InspectPage { Stretch = true });
      facts = board.Body.Add(new InspectPage { Stretch = true, Size = Ui.Size * 0.95f });
      board.Body.Add(new Label(() => page ? "" : note(), Ui.Small, Look.Quiet, Side.Middle) { Lines = 2 });

      var play = board.Body.Row(0.074f);
      play.ShownIf = () => !page && CanPlay;
      play.Add(new Button(Icon.Play, (Func<string>)null, Play) { Width = 0.09f, Name = () => player.State == PlayerState.Playing ? L.T("Pause", "Pause") : L.T("Wiedergabe", "Play") });
      playButton = (Button)play.Parts[0];
      play.Add(new Button(Icon.Stop, (Func<string>)null, player.Stop) { Width = 0.06f, Name = () => L.T("Stopp", "Stop"), EnabledIf = () => player.State != PlayerState.Off });
      play.Add(new Slider(() => L.T("Position", "Position"), 0, 1, 0, () => player.Share, value => player.Share = value, _ => player.Clock) { Share = 3, EnabledIf = () => player.CanSeek });
      play.Add(new Slider(() => L.T("Ton", "Volume"), 0, 1, 0.05f, () => player.Volume, value => player.Volume = value, value => $"{Mathf.RoundToInt(value * 100)} %") { Share = 1.3f, EnabledIf = () => player.HasSound });

      board.Body.Add(new Label(() => summary, Ui.Small, Look.Quiet, Side.Middle));
      var row = board.Body.Row();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      row.Add(new Button(Icon.Program, () => L.T("In Windows öffnen", "Open in Windows"), () => InspectTools.OpenOutside(entry)) { Share = 1.5f, ShownIf = () => entry is { IsFolder: false } && !Recycled });
#else
      row.Add(new Button(Icon.Program, () => L.T("Im Programm öffnen", "Open in app"), () => InspectTools.OpenOutside(entry)) { Share = 1.5f, ShownIf = () => entry is { IsFolder: false } && !Recycled });
#endif
      row.Add(new Button(Icon.Enter, () => L.T("Betreten", "Enter"), () => Ng.Rooms?.Enter(entry.Path)) { ShownIf = () => entry is { IsFolder: true } && !Recycled });
      row.Add(new Button(Icon.Archive, () => L.T("Archiv öffnen", "Open archive"), () => Ng.Archive?.Open(entry)) { Share = 1.3f, ShownIf = () => !Recycled && Compressor.IsZip(entry) });
      row.Add(new Button(Icon.Pin, () => Here ? L.T("Zeigen", "Show") : L.T("Hingehen", "Go there"), () => {
        InspectTools.GoTo(entry);
        InspectTools.MakeWay(this, board);
      }) { Share = 0.95f, ShownIf = () => entry != null && !Recycled });
      row.Add(new Button(Icon.Copy, () => L.T("In die DataBag", "To the DataBag"), () => InspectTools.Collect(new[] { entry }, Intent.Copy)) { Share = 1.5f, Tint = Look.CopyColor, ShownIf = () => entry != null && !Recycled });
      row.ShownIf = () => entry != null && !Recycled && !gone;
      board.Body.Add(new Label(() => Recycled ? L.T("Liegt im Papierkorb", "Is in the recycle bin") : "", Ui.Small, Look.Orange) { Icon = Icon.Trash, ShownIf = () => Recycled });
      Arrange();
    }
    Button playButton;
    /// <summary>What is shown was moved or deleted meanwhile.</summary>
    bool gone;

    bool Recycled => entry != null && InspectTools.IsRecycled(entry.Path);
    bool Here => entry != null && Ng.Rooms?.Listing != null && Paths.Same(Paths.Parent(entry.Path) ?? "", Ng.Rooms.Path);
    bool CanPlay => !gone && entry is { IsFolder: false, IsLink: false, OnlineOnly: false, Size: not 0 } && Kinds.Of(entry) is FileKind.Film or FileKind.Sound && way == Way.Picture;

    void Arrange() {
      tabs.Chosen = page ? 1 : 0;
      view.Shown = !page && way != Way.Text;
      text.Shown = !page && way == Way.Text;
      facts.Shown = page;
      board.Reread();
    }

    public void Show(bool shown) {
      if (!shown) {
        if (board == null) return;
        board.Show(false);
        Release();
        return;
      }
      if (Shown) return;
      var meant = Ng.Rooms?.Meant;
      if (meant is { Count: > 0 }) Open(meant[0]);
      else if (entry != null) Open(entry);
      else {
        if (board == null) Build();
        Say(() => L.T("Zeige auf eine Datei und drücke ab: Hier siehst du, was darin ist.", "Point at a file and pull the trigger: here you see what is in it."));
        view.Icon = Icon.Eye;
        view.IconColor = Look.Cyan;
        board.Show(Spot.Front);
      }
    }

    /// <summary>There is nothing to see of an archive but what is in it, and that has a panel of its own.</summary>
    void IInspect.Inspect(Entry entry) {
      if (Ng.Archive != null && Compressor.IsZip(entry) && !InspectTools.IsRecycled(entry.Path)) Ng.Archive.Open(entry);
      else Open(entry);
    }
    /// <summary>The panel, if it shows this at the moment.</summary>
    internal Board Showing(Entry wanted) => Shown && entry != null && Paths.Same(entry.Path, wanted.Path) ? board : null;

    /// <summary>`among` is what the arrows lead through; without it the files or crates of the present room. `instead` of another panel it begins with the properties.</summary>
    public void Open(Entry wanted, IReadOnlyList<Entry> among = null, Board instead = null) {
      if (wanted == null) return;
      if (board == null) Build();
      amongOf = null;
      if (among != null) this.among = among;
      else FindNeighbours(wanted);
      index = -1;
      for (var i = 0; i < this.among.Count && index < 0; i++) if (ReferenceEquals(this.among[i], wanted) || Paths.Same(this.among[i].Path, wanted.Path)) index = i;
      page = wanted.IsFolder || Compressor.IsZip(wanted) || instead != null;
      Take(wanted);
      if (instead != null) board.Replace(instead);
      else board.Show(Spot.Front);
    }

    /// <summary>In the order of the shelves.</summary>
    void FindNeighbours(Entry wanted) {
      var gallery = Ng.Rooms?.Gallery;
      among = Array.Empty<Entry>();
      if (gallery == null || !gallery.Find(wanted.Path, out _, out _)) return;
      amongOf = gallery;
      among = (wanted.IsFolder ? gallery.Crates : gallery.Shelves).SelectMany(sector => sector.Items).ToList();
    }

    void Step(int by) {
      if (index < 0 || index + by < 0 || index + by >= among.Count) return;
      index += by;
      if (among[index].IsFolder != entry.IsFolder) page = among[index].IsFolder;
      Take(among[index]);
    }

    void Zoom(float factor) {
      if (way == Way.Text) text.Size = Mathf.Clamp(text.Size * Mathf.Sqrt(factor), SmallestText, LargestText);
      else view.ZoomBy(factor);
    }

    // --- What is shown ---

    void Release() {
      turn++;
      stop?.Cancel();
      stop = null;
      delay = -1;
      waiting = false;
      player.Stop();
      Show((Texture2D)null, false);
      text?.Clear();
    }

    /// <summary>The texture belongs to this class from now on.</summary>
    void Show(Texture2D texture, bool icon, bool keep = false) {
      var before = picture;
      picture = texture;
      pictureIsIcon = icon;
      view?.Show(texture, true, 0, keep);
      if (before != null) Object.Destroy(before);
    }

    void Take(Entry wanted) {
      Release();
      entry = wanted;
      gone = false;
      english = L.English;
      sharper = false;
      way = Way.Picture;
      waited = 0;
      var kind = Icons.For(entry);
      (view.Icon, view.IconColor) = (kind, Icons.Ink(kind));
      view.Levels = Kinds.Of(entry) == FileKind.Sound ? levels : null;
      view.Pressed = CanPlay ? Play : (Action)null;
      Array.Clear(levels, 0, Bars);
      summary = Summary(null);
      facts.Clear();
      note = () => "";
      delay = Delay;
      board.Icon = kind;
      Arrange();
    }

    string Summary(List<(string Name, string Value)> known) {
      if (entry == null) return "";
      var parts = new List<string> { known?.FirstOrDefault(each => each.Name == L.T("Art", "Type")).Value ?? (entry.IsFolder ? L.T("Ordner", "Folder") : Kinds.Title(Kinds.Of(entry))) };
      foreach (var name in new[] { L.T("Maße", "Dimensions"), L.T("Dauer", "Length") }) if (known?.FirstOrDefault(each => each.Name == name).Value is { } value) parts.Add(value);
      if (!entry.IsFolder && entry.Size >= 0) parts.Add(Format.Size(entry.Size));
      if (entry.Modified != default) parts.Add(Format.Date(entry.Modified));
      return string.Join("  ·  ", parts);
    }

    void Say(Func<string> what) {
      waiting = false;
      note = what;
      board.Reread();
    }

    async Task Load() {
      var mine = ++turn;
      stop = new CancellationTokenSource();
      var token = stop.Token;
      var wanted = entry;
      waiting = true;
      waited = 0;
      _ = LoadFacts(wanted, mine, token);
      try {
        if (wanted.IsFolder) {
          Say(() => "");
          return;
        }
        if (Previews.Problem(wanted) != "") {
          Say(() => Previews.Problem(wanted));
          return;
        }
        var kind = Kinds.Of(wanted);
        // What describes itself as a picture is asked for one first. For everything else the beginning of its text tells more than a symbol.
        var pictureFirst = kind is FileKind.Picture or FileKind.Film or FileKind.Sound or FileKind.Pdf or FileKind.Document or FileKind.Archive || kind == FileKind.Program && wanted.Size > 1 << 20 && await Previews.IsRiskyAsync(wanted.Path);
        if (mine != turn) return;
        if (!pictureFirst && await TryText(wanted, mine, token)) return;
        if (mine != turn) return;
        if (await TryPicture(wanted, mine, token)) return;
        if (mine != turn) return;
        // Such as SVG, which Windows does not draw.
        if (kind == FileKind.Picture && await TryText(wanted, mine, token)) return;
        if (mine != turn) return;
        if (kind is FileKind.Film or FileKind.Sound) {
          Say(() => "");
          return;
        }
        Say(() => Compressor.IsZip(wanted) && !Recycled ? L.T("„Archiv öffnen“ zeigt, was darin ist.", "“Open archive” shows what is in it.") : kind is FileKind.Picture or FileKind.Pdf
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
          ? L.T("Windows kann hiervon kein Bild zeigen: Die Datei ist beschädigt oder das Format unbekannt.", "Windows cannot show a picture of this: the file is damaged or its format unknown.")
#else
          ? (kind == FileKind.Pdf ? L.T("Keine PDF-Vorschau verfügbar (pdftoppm/ffmpeg prüfen oder Datei beschädigt).", "No PDF preview available (check pdftoppm/ffmpeg or damaged file).")
            : L.T("Hiervon lässt sich kein Bild zeigen (ffmpeg prüfen oder Datei beschädigt).", "Cannot show a picture of this (check ffmpeg or damaged file)."))
#endif
          : L.T("Keine Vorschau für diesen Dateityp", "No preview for this type of file"));
        var symbol = await Previews.Icon(wanted.Path, 128, token);
        if (mine == turn && symbol != null) await Put(symbol, true, mine);
      } catch (FileTrouble trouble) {
        if (mine != turn || trouble.Kind == Trouble.Cancelled) return;
        Say(() => L.T("Vorschau nicht möglich: ", "No preview: ") + trouble.Message);
      } catch (Exception error) {
        Debug.LogException(error);
        if (mine == turn) Say(() => L.T("Vorschau nicht möglich: ", "No preview: ") + error.Message);
      }
    }

    async Task<bool> TryText(Entry wanted, int mine, CancellationToken token) {
      var found = await Previews.Text(wanted, token);
      if (mine != turn || found == null) return false;
      way = Way.Text;
      text.Show(found);
      Arrange();
      var cut = wanted.Size > Previews.TextBytes;
      Say(() => cut ? L.T($"Nur der Anfang: {Format.Size(Previews.TextBytes)} von {Format.Size(wanted.Size)}", $"Only the beginning: {Format.Size(Previews.TextBytes)} of {Format.Size(wanted.Size)}") : "");
      return true;
    }

    async Task<bool> TryPicture(Entry wanted, int mine, CancellationToken token) {
      var found = await Previews.Picture(wanted, FirstPixels, token);
      if (mine != turn || found == null) return false;
      await Put(found, false, mine);
      if (mine != turn) return true;
      sharper = Math.Max(found.Width, found.Height) >= FirstPixels - 1;
      var isPdf = Kinds.Of(wanted) == FileKind.Pdf;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Say(() => isPdf ? L.T("Erste Seite. Zum Weiterlesen in Windows öffnen.", "First page. Open it in Windows to read on.") : "");
#else
      Say(() => isPdf ? L.T("Erste Seite. Zum Weiterlesen im Programm öffnen.", "First page. Open it in an app to read on.") : "");
#endif
      return true;
    }

    async Task Put(Picture found, bool icon, int mine, bool keep = false) {
      var levels = 0;
      var all = await Task.Run(() => InspectView.Shrink(found, out levels));
      if (mine != turn) return;
      Show(InspectView.Load(all, found.Width, found.Height, levels), icon, keep);
      if (player.State != PlayerState.Off) PlayerChanged();
    }

    /// <summary>Once somebody looks more closely, it is worth fetching more.</summary>
    async Task Sharpen() {
      sharper = false;
      var mine = turn;
      try {
        var found = await Previews.Picture(entry, Previews.MaxPixels, stop.Token);
        if (mine == turn && found != null && picture != null && found.Width > picture.width) await Put(found, false, mine, true);
      } catch (FileTrouble) { }
    }

    async Task LoadFacts(Entry wanted, int mine, CancellationToken token) {
      try {
        var list = await Previews.Properties(wanted, token);
        if (mine != turn) return;
        if (Recycled) {
          list[0] = (list[0].Name, wanted.Name);
          list.RemoveAll(each => each.Value == Paths.Parent(wanted.Path));
        }
        summary = Summary(list);
        facts.Show(list);
        board.Reread();
        if (!wanted.IsFolder || wanted.IsLink) return;
        var glimpse = await Disk.Glimpse(wanted.Path, token, Ng.Settings.ShowHidden);
        if (mine != turn) return;
        list.Add((L.T("Direkt darin", "Directly inside"), InspectTools.Count(glimpse.Folders, L.T("Ordner", "folder"), L.T("Ordner", "folders")) + ", " + InspectTools.Count(glimpse.Files, L.T("Datei", "file"), L.T("Dateien", "files")) + $" ({Format.Size(glimpse.Bytes)})"));
        var measured = Ng.Sizes?.Get(wanted.Path) ?? new Measured(-1, false, false);
        list.Add((L.T("Mit allem darunter", "With everything below"), measured.Done ? (measured.Incomplete ? L.T("mindestens ", "at least ") : "") + Format.Size(measured.Bytes) : L.T("nicht gemessen (siehe Speicheranalyse)", "not measured (see storage analysis)")));
        facts.Show(list, true);
      } catch (FileTrouble trouble) {
        if (mine != turn || trouble.Kind == Trouble.Cancelled) return;
        facts.Show(new[] { (L.T("Name", "Name"), wanted.Name), (L.T("Ort", "Location"), Paths.Parent(wanted.Path) ?? wanted.Path), (L.T("Problem", "Problem"), trouble.Message) });
      }
    }

    // --- Sound and films ---

    void Play() {
      if (!CanPlay) return;
      if (player.State == PlayerState.Off) player.Play(entry.Path, entry.Size, Kinds.Of(entry) == FileKind.Film);
      else player.Toggle();
    }

    void PlayerChanged() {
      if (board == null || entry == null) return;
      playButton.Icon = player.State is PlayerState.Playing or PlayerState.Opening ? Icon.Pause : Icon.Play;
      if (player.Texture != null) view.Show(player.Texture, false, player.Turn);
      else if (way == Way.Picture) view.Show(picture, true);
      if (player.State == PlayerState.Off) {
        Array.Clear(levels, 0, Bars);
        view.Repaint();
      }
      if (player.State == PlayerState.Opening) Say(() => L.T("Wird geöffnet …", "Opening …"));
      else if (player.Problem != null) Say(player.Problem);
      else Say(() => "");
    }

    // --- What happens elsewhere ---

    void HearJobs() => Main.Post(() => {
      if (ended || entry == null || player.State == PlayerState.Off) return;
      // Windows does not move or delete what is being played.
      foreach (var job in Ng.Jobs.Queue) {
        if (job.Kind is JobKind.Copy or JobKind.Zip or JobKind.Unzip or JobKind.New) continue;
        foreach (var path in job.Sources) if (Paths.Same(path, entry.Path) || Paths.IsInside(entry.Path, path)) player.Stop();
      }
    });

    void Follow() {
      if (ended || !Shown) return;
      var gallery = Ng.Rooms.Gallery;
      if (amongOf != null && gallery != null && gallery != amongOf && entry != null && !Ng.Rooms.Busy) {
        if (gallery.Find(entry.Path, out var sector, out var slot)) {
          FindNeighbours(entry);
          index = -1;
          for (var i = 0; i < among.Count && index < 0; i++) if (Paths.Same(among[i].Path, entry.Path)) index = i;
          var now = sector.Items[slot];
          // The file has changed on the disk.
          if ((now.Size != entry.Size || now.Modified != entry.Modified) && player.State == PlayerState.Off) Take(now);
        } else if (Here) {
          Release();
          gone = true;
          index = -1;
          (amongOf, among) = (null, Array.Empty<Entry>());
          way = Way.Picture;
          Arrange();
          Say(() => L.T("Diese Datei gibt es hier nicht mehr", "This file is not here any more"));
        }
        board.Reread();
      }
      if (player.State != PlayerState.Off) return;
      var meant = Ng.Rooms.Meant;
      if (meant.Count != 1 || meant[0].Path == lastMeant) return;
      lastMeant = meant[0].Path;
      if (entry == null || !Paths.Same(lastMeant, entry.Path)) Open(meant[0]);
    }

    public void Update(float dt) {
      player.Update();
      if (!Shown) return;
      if (delay >= 0 && (delay -= dt) < 0) _ = Load();
      if (waiting && (waited += dt) > PatienceForNote) Say(() => L.T("Wird gelesen …", "Reading …"));
      if (english != L.English) {
        english = L.English;
        if (entry != null && stop != null) {
          summary = Summary(null);
          _ = LoadFacts(entry, turn, stop.Token);
        }
      }
      if (sharper && view.Zoom > 1.2f && player.Texture == null) _ = Sharpen();
      if (player.State == PlayerState.Playing && view.Levels != null && !page && !Look.Reduced) {
        player.Hear(levels, dt);
        view.Repaint();
      }
      if (Ng.Rig is { Desktop: true, Typing: false } && Ng.Dialogs is not { Open: true } && Keyboard.current is { } keys && !keys.altKey.isPressed && !keys.ctrlKey.isPressed) {
        if (keys.leftArrowKey.wasPressedThisFrame) Step(-1);
        if (keys.rightArrowKey.wasPressedThisFrame) Step(1);
      }
    }

    public void Dispose() {
      ended = true;
      if (Ng.Rooms != null) Ng.Rooms.Changed -= Follow;
      if (Ng.Jobs != null) Ng.Jobs.Changed -= HearJobs;
      Release();
      player.Dispose();
      board?.Dispose();
    }
  }
}
