using System;
using System.Collections.Generic;
using System.Linq;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// What stands on the HUD: the path, the ways, five groups of commands of which one is shown, how much is marked and carried, and a line that explains
  /// what the hand points at. The groups all have the same height, so that nothing moves away under the hand.
  /// </summary>
  sealed class HudBoard : IDisposable {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    public const float Width = 0.6f;
#else
    public const float Width = 0.70f;
#endif
    const float Tile = 0.072f, Content = 0.28f, Line = 0.04f;
    const int Remembered = 30;

    public readonly Board Board = new Board((string)null, Width, 0, false) { Level = 11 };
    readonly Commands commands;
    readonly HudPath path;
    readonly Label hint, subject;
    readonly Button working;
    readonly Tabs tabs;
    readonly ListView places;
    readonly List<string> been = new List<string>(), listed = new List<string>();
    int favorites;
    string here = "";
    Command pointed, hinted;
    int pointedFrame;
    string markedText = "", carriedText = "", workingText = "", subjectText = "";
    float wait;
    bool stale = true;

    /// <summary>Which group is shown.</summary>
    public int Group { get => tabs.Chosen; set => tabs.Chosen = value; }

    public HudBoard(Commands commands) {
      this.commands = commands;
      var body = Board.Body;
      path = body.Add(new HudPath(commands.Go));
      var ways = body.Row(0.062f);
      // As wide as their words need.
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      foreach (var (id, share) in new[] { ("back", 0.95f), ("forward", 1.1f), ("up", 0.75f), ("hub", 1.4f) }) Upright(ways, id).Share = share;
#else
      foreach (var (id, share) in new[] { ("back", 1.1f), ("forward", 0.9f), ("up", 0.85f), ("hub", 1.6f) }) Upright(ways, id).Share = share;
#endif
      foreach (var (id, loads) in new[] { ("refresh", false), ("cancel", true) }) {
        var button = Upright(ways, id);
        (button.Share, button.ShownIf) = (1.4f, () => commands.Loads == loads);
      }
      Upright(ways, "search").Share = 1.25f;
      tabs = body.Tabs(_ => { }, () => L.T("Aktion", "Action"), () => L.T("Raum", "Room"), () => L.T("Ansicht", "View"), () => L.T("Orte", "Places"), () => L.T("Mehr", "More"));

      var action = Page(0);
      subject = action.Text(() => subjectText, Ui.Size, Look.White);
      subject.Height = 0.028f;
      Tiles(action, "open", "inspect", "copy", "move", "rename", "trash", "miniature", "favorite", "pack", "unpack", "windows", "mark");

      var room = Page(1);
      Tiles(room, "place", "placeInto", "newFolder", "newText", "selectMode", "selectAll", "invert", "selectNone");
      Lines(room, "resetCrate", "resetRoom", "storage", "recenter");

      var view = Page(2);
      Choice(view, () => L.T("Gruppieren", "Group"), value => commands.Run("group" + (GroupBy)value), () => (int)(Ng.Rooms?.View?.Group ?? 0),
        () => Commands.Named(GroupBy.Letter), () => Commands.Named(GroupBy.Type), () => Commands.Named(GroupBy.Age), () => Commands.Named(GroupBy.None));
      Choice(view, () => L.T("Sortieren", "Sort"), value => commands.Run("sort" + (SortBy)value), () => (int)(Ng.Rooms?.View?.Sort ?? 0),
        () => Commands.Named(SortBy.Name), () => Commands.Named(SortBy.Date), () => Commands.Named(SortBy.Size), () => Commands.Named(SortBy.Type));
      Tiles(view, "descending", "compact", "overview", "atlas");
      // With their whole names, as "reset" alone could be taken for something that changes files.
      Lines(view, "hidden", "resetRoom", "undoReset", "resetAll");

      var ground = Page(3);
      var keep = ground.Row(0.046f);
      keep.Add(new HudButton(commands, "keepRoom", Point, true) { Height = 0.046f });
      keep.Add(new HudButton(commands, "goto", Point, true) { Height = 0.046f });
      places = ground.List(FillPlace, index => {
        if (index < listed.Count) commands.Go(listed[index]);
      }, 0.044f);
      places.Empty = () => L.T("Noch nichts. Hier stehen Räume, die du merkst.", "Nothing yet. Rooms you keep are found here.");

      var more = Page(4);
      more.Text(() => L.T("Werkzeuge und Programm", "Tools and program"), Ui.Small, Look.Quiet).Height = 0.028f;
      Tiles(more, "undo", "bag", "flow", "recycler", "settings", "help", "wheel", "atlas", "overview", "quit");

      body.Line();
      var state = body.Row(0.042f);
      Chip(state, Icon.Select, () => markedText, () => {
        commands.UseMarked();
        tabs.Chosen = Ng.Selection.Count > 0 ? 0 : 1;
      }).OnIf = () => commands.MeansMarked;
      Chip(state, Icon.Bag, () => carriedText, () => commands.Run("bag")).OnIf = commands["bag"].OnIf;
      working = Chip(state, Icon.Flow, () => workingText, () => commands.Run("flow"));
      working.ShownIf = () => workingText.Length > 0;
      state.Add(new HudButton(commands, "wheel", Point) { Width = 0.05f, Height = 0.042f }.Bare());
      hint = body.Text(Hint, Ui.Small, Look.Quiet);
      (hint.Lines, hint.Height) = (2, 0.048f);

      commands.Changed += Touch;
      Ng.Store.Changed += Touch;
    }

    public void Dispose() {
      commands.Changed -= Touch;
      Ng.Store.Changed -= Touch;
      Board.Dispose();
    }

    void Touch() => stale = true;

    HudButton Upright(Stack into, string id) => into.Add(new HudButton(commands, id, Point) { Upright = true, Height = 0.062f });

    Stack Page(int index) {
      var page = Board.Body.Column();
      page.Height = Content;
      page.ShownIf = () => tabs.Chosen == index;
      page.Shown = index == 0;
      return page;
    }

    void Tiles(Stack into, params string[] ids) {
      var grid = into.Grid(4, Tile);
      foreach (var id in ids) {
        var tile = Upright(grid, id);
        if (id == "copy") tile.Tint = Look.CopyColor;
        if (id == "move") tile.Tint = Look.MoveColor;
      }
    }

    void Lines(Stack into, params string[] ids) {
      var grid = into.Grid(2, Line);
      foreach (var id in ids) grid.Add(new HudButton(commands, id, Point, true) { Height = Line, Size = Ui.Small });
    }

    static void Choice(Stack into, Func<string> words, Action<int> choose, Func<int> chosen, params Func<string>[] each) {
      var row = into.Row(0.044f);
      row.Text(words, Ui.Small, Look.Quiet).Width = 0.095f;
      var tabs = row.Tabs(choose, each);
      tabs.ChosenIf = chosen;
      tabs.EnabledIf = () => !string.IsNullOrEmpty(Ng.Rooms?.Path);
    }

    static Button Chip(Stack into, Icon icon, Func<string> words, Action click) {
      var chip = into.Button(icon, words, click);
      (chip.Height, chip.Size) = (0.042f, Ui.Small);
      return chip;
    }

    // --- Places ---

    void ListPlaces() {
      listed.Clear();
      foreach (var favorite in Ng.Settings.Favorites) listed.Add(favorite);
      favorites = listed.Count;
      foreach (var place in been) if (!Ng.Settings.IsFavorite(place) && !Paths.Same(place, commands.Path)) listed.Add(place);
      places.Count = listed.Count;
    }

    void FillPlace(int index, ListRow row) {
      if (index >= listed.Count) return;
      var place = listed[index];
      row.Text = Paths.Name(place);
      var above = Paths.Parent(place);
      row.Note = above == null ? "" : Look.Fit(Paths.Name(above), 0.17f, Ui.Small);
      (row.Icon, row.IconColor) = index < favorites ? (Icon.StarFull, Look.Gold) : (Icon.Clock, Look.Quiet);
      row.On = Paths.Same(place, commands.Path);
    }

    void Remember() {
      if (commands.Path == here) return;
      if (here.Length > 0) {
        been.RemoveAll(other => Paths.Same(other, here));
        been.Insert(0, here);
        if (been.Count > Remembered) been.RemoveAt(been.Count - 1);
      }
      here = commands.Path;
    }

    // --- Texts ---

    void Point(Command command) => (pointed, pointedFrame) = (command, Time.frameCount);

    string Hint() {
      if (path.Over is { } place) return place.Length == 0 ? commands["hub"].About() : place;
      if (hinted != null) return hinted.Hint(Ng.Rig is { Desktop: true });
      return commands.Loads ? L.T("Der nächste Raum wird vorbereitet. Bis dahin bleibst du hier.", "The next room is being prepared. Until then you stay here.") : "";
    }

    public static string Counted(int folders, int files) {
      var crates = folders == 0 ? "" : folders == 1 ? L.T("1 Kiste", "1 crate") : L.T($"{Format.Number(folders)} Kisten", $"{Format.Number(folders)} crates");
      var rest = files == 0 ? "" : files == 1 ? L.T("1 Datei", "1 file") : L.T($"{Format.Number(files)} Dateien", $"{Format.Number(files)} files");
      return crates.Length > 0 && rest.Length > 0 ? crates + ", " + rest : crates + rest;
    }

    public static string Carried() => Ng.Bag.Count == 0 ? L.T("DataBag leer", "DataBag empty") : $"DataBag: {Format.Number(Ng.Bag.Count)}";
    public static string Marked() => Ng.Selection.Count == 0 ? L.T("Nichts markiert", "Nothing marked") : L.T($"{Format.Number(Ng.Selection.Count)} markiert", $"{Format.Number(Ng.Selection.Count)} marked");

    /// <summary>What the first job does and how far it is, "" if there is none.</summary>
    public static string Working() {
      var job = Ng.Jobs.Current;
      if (job == null) return "";
      return job.TotalBytes > 0 ? $"{Math.Min(99, job.DoneBytes * 100 / job.TotalBytes)} %" : L.T("Läuft …", "Running …");
    }

    void Tell() {
      stale = false;
      var one = commands.One;
      (subject.Icon, subject.IconColor) = one != null ? (Icons.For(one), Look.Gold) : (commands.Meant.Count > 0 ? Icon.Select : Icon.Hand, Look.Quiet);
      subjectText = one != null ? one.Name + (one.Size >= 0 ? "  ·  " + Format.Size(one.Size) : "")
        : commands.Meant.Count > 0 ? Counted(commands.Folders, commands.Files) + L.T(" markiert", " marked") : L.T("Noch nichts gemeint", "Nothing meant yet");
      (markedText, carriedText) = (Marked(), Carried());
      path.Show(commands.Path);
      Remember();
      ListPlaces();
      Board.Reread();
    }

    /// <summary>Called in every frame while it is shown, and once before that.</summary>
    public void Update(float dt) {
      if (stale) Tell();
      var over = pointedFrame >= Time.frameCount - 1 ? pointed : null;
      if (over != hinted) {
        hinted = over;
        hint.Color = over is { Possible: false } ? Color.Lerp(Look.Orange, Look.White, 0.4f) : Look.Of(Look.White, 0.85f);
        hint.Reread();
      }
      if ((wait -= dt) > 0) return;
      wait = 0.25f;
      hint.Reread();
      var now = Working();
      if (now == workingText) return;
      workingText = now;
      working.Reread();
    }

    /// <summary>Follows where the user is, also while nobody sees it.</summary>
    public void Follow() => Remember();
  }

  /// <summary>On a screen: the most important things of the HUD as a narrow bar at the lower edge.</summary>
  sealed class HudBar : IDisposable {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    public const float Width = 1.16f;
#else
    public const float Width = 1.24f;
#endif
    public readonly Board Board = new Board((string)null, Width, 0, false) { Level = 11, Movable = false };
    readonly Commands commands;
    readonly HudPath path;
    readonly Button working;
    string markedText = "", carriedText = "", workingText = "";
    float wait;
    bool stale = true;

    public HudBar(Commands commands, Action wheel) {
      this.commands = commands;
      // As high as the bar allows with the usual space around it.
      var row = Board.Body.Row(0.046f);
      void Ignore(Command command) { }
      row.Add(new HudButton(commands, "menu", Ignore) { Width = 0.13f, Height = 0.046f });
      foreach (var id in new[] { "back", "up" }) row.Add(new HudButton(commands, id, Ignore) { Width = 0.046f, Height = 0.046f }.Bare());
      path = row.Add(new HudPath(commands.Go));
      var mode = Chip(row, Icon.Cross, () => L.T("Auswahl beenden", "End selecting"), () => commands.Run("selectMode"));
      (mode.ShownIf, mode.OnIf, mode.Width) = (() => Ng.Rooms is { SelectMode: true }, () => true, 0.2f);
      Chip(row, Icon.Select, () => markedText, () => {
        commands.UseMarked();
        wheel();
      }).OnIf = () => commands.MeansMarked;
      Chip(row, Icon.Bag, () => carriedText, () => commands.Run("bag"));
      working = Chip(row, Icon.Flow, () => workingText, () => commands.Run("flow"));
      working.ShownIf = () => workingText.Length > 0;
      commands.Changed += Touch;
      Ng.Bag.Changed += Touch;
      Ng.Selection.Changed += Touch;
    }

    static Button Chip(Stack into, Icon icon, Func<string> words, Action click) {
      var chip = into.Button(icon, words, click);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      (chip.Height, chip.Size, chip.Width) = (0.046f, Ui.Small, 0.17f);
#else
      (chip.Height, chip.Size, chip.Width) = (0.046f, Ui.Small, 0.21f);
#endif
      return chip;
    }

    void Touch() => stale = true;
    public void Dispose() {
      commands.Changed -= Touch;
      Ng.Bag.Changed -= Touch;
      Ng.Selection.Changed -= Touch;
      Board.Dispose();
    }

    public void Update(float dt) {
      if (stale) {
        stale = false;
        (markedText, carriedText) = (HudBoard.Marked(), HudBoard.Carried());
        path.Show(commands.Path);
        Board.Reread();
      }
      if ((wait -= dt) > 0) return;
      wait = 0.25f;
      var now = HudBoard.Working();
      if (now == workingText) return;
      workingText = now;
      working.Reread();
    }
  }
}
