using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NeuroGrid.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  /// <summary>
  /// The desk before the user, a flat arc in two steps: in front the folders of the user, behind them the favourites, and nearest to the user
  /// the board that says what is meant and what can be done with it.
  /// </summary>
  sealed class HubDesk : IDisposable {
    /// <summary>In a window it stands farther away, or the bar at its lower edge would cover it.</summary>
    public static float Ahead => Ng.Rig.Desktop ? 0.55f : 0;
    /// <summary>Where the desk is, for walking around it.</summary>
    public const float Inner = 0.85f, Outer = 2.1f, HalfAngle = 56;
    public const float TextWidth = 0.86f, AboutSize = 0.026f;
    const int PerRow = 8;
    const float CrateSize = 0.25f, FrontRadius = 1.48f, BackRadius = 1.84f, FrontTop = 0.86f, BackTop = 1.06f, SeatedLower = 0.3f;

    readonly Hub hub;
    readonly Transform at, boardAt;
    readonly Boxes slabs, crates, cards;
    readonly List<HubCrate> front = new List<HubCrate>(), back = new List<HubCrate>();
    readonly Tag favorites, none;
    Label title;
    readonly Board board;
    readonly CancellationTokenSource stop = new CancellationTokenSource();
    Button second;
    List<string> wanted = new List<string>();
    int page, asked;
    float ahead;
    bool seated, shown, stale;

    public HubDesk(Hub hub, Transform parent) {
      this.hub = hub;
      at = new GameObject("Pult").transform;
      at.SetParent(parent, false);
      slabs = new Boxes(Make.Block, 32, at);
      crates = new Boxes(Make.Crate, 16, at);
      cards = new Boxes(Make.Card, 8, at);
      favorites = new Tag(() => L.T("Favoriten", "Favourites") + (Pages > 1 ? $" {page + 1}/{Pages}" : ""), default) {
        Facing = false, Plate = false, Size = 0.034f, Color = Look.Quiet, Weight = 2, MaxWidth = 2.4f,
      };
      none = new Tag(() => L.T("Noch keine. Mach in einem Raum eine Kiste zum Favoriten, dann steht sie hier.", "None yet. Make a crate a favourite in a room, and it will stand here."), default) {
        Facing = false, Plate = false, Size = 0.042f, Weight = 2, MaxWidth = 2.4f, Shown = false,
      };
      boardAt = new GameObject("Konsole").transform;
      boardAt.SetParent(parent, false);
      board = MakeBoard();
      board.At.SetParent(boardAt, false);
      Build();
    }

    static Quaternion Yaw(float angle) => Quaternion.Euler(0, angle, 0);
    /// <summary>The angle of a place in a row of `count`, the middle being ahead.</summary>
    static float Angle(int i, int count, float radius) => (i - (count - 1) / 2f) * 0.345f / radius * Mathf.Rad2Deg;

    void Build() {
      (seated, ahead) = (Ng.Settings.Seated, Ahead);
      at.localPosition = new Vector3(0, seated ? -SeatedLower : 0, ahead);
      slabs.Clear();
      foreach (var (radius, top, deep) in new[] { (FrontRadius, FrontTop, 0.33f), (BackRadius, BackTop, 0.33f) }) {
        const int pieces = 8;
        for (var i = 0; i < pieces; i++) {
          var turn = Yaw(Angle(i, pieces, radius));
          slabs.Add(new Box(turn * Vector3.forward * radius + Vector3.up * (top - 0.035f), new Vector3(0.345f * (radius + deep / 2) / radius, 0.035f, deep), Look.Cyan, -0.25f) { Turn = turn });
        }
      }
      // What carries it.
      var floor = seated ? SeatedLower : 0;
      foreach (var angle in new[] { -33f, 0, 33f }) slabs.Add(new Box(Yaw(angle) * Vector3.forward * 1.68f + Vector3.up * floor, new Vector3(0.09f, FrontTop - 0.03f - floor, 0.34f), Look.Violet, -0.1f) { Turn = Yaw(angle) });
      // As high as it can be without covering the crates, seen from the middle.
      var eyes = seated ? 1.2f : 1.62f;
      var edge = Mathf.Atan2(eyes - FrontTop - at.localPosition.y, FrontRadius - 0.11f + ahead) * Mathf.Rad2Deg;
      var away = 1.28f + ahead * 0.87f;
      var place = new Vector3(0, eyes, 0) + Quaternion.Euler(edge + (Ng.Rig.Desktop ? 0.197f : 0.17f) / away * Mathf.Rad2Deg, 0, 0) * Vector3.forward * away;
      boardAt.localPosition = place;
      boardAt.localRotation = Quaternion.LookRotation(place - new Vector3(0, eyes, 0));
      // A window has fewer pixels for it than a headset, and it is farther away there.
      boardAt.localScale = Vector3.one * (Ng.Rig.Desktop ? 1.15f : 1);
    }

    // --- The board ---

    HubThing Chosen => hub.Chosen;

    Board MakeBoard() {
      // Below the menus of the others, so that it does not take their place.
      var board = new Board((Func<string>)null, 0.94f, 0, false) { Movable = false, Level = 5 };
      title = board.Body.Text(() => Chosen?.Title ?? L.T("Matrix Hub (deine Laufwerke und Ordner)", "Matrix Hub (your drives and folders)"), Ui.Big);
      var about = board.Body.Text(() => Chosen?.About ?? hub.Summary, AboutSize, Look.Quiet);
      about.Lines = 2;
      var row = board.Body.Row(0.058f);
      var enter = row.Button(Icon.Enter, () => hub.EnterWords, hub.Enter);
      (enter.Size, enter.EnabledIf, enter.OnIf, enter.Cue) = (Ui.Big, () => Chosen != null && !hub.Leaving, () => Chosen != null, Cue.Select);
      second = row.Button(Icon.None, () => hub.SecondWords, hub.Second);
      (second.ShownIf, second.Share) = (() => hub.SecondWords != null, 0.8f);
      var tools = board.Body.Row(0.05f);
      tools.Button(Icon.Refresh, () => L.T("Neu suchen", "Look again"), () => hub.Refresh(true));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      tools.Button(Icon.Share, () => L.T("Netzwerkordner", "Network folder"), hub.AskShare);
#endif
      tools.Button(Icon.Power, () => "Jack Out", hub.JackOut).Tint = Look.Red;
      var more = board.Body.Row(0.05f);
      more.ShownIf = () => hub.Pages > 1 || Pages > 1;
      var gates = more.Button(Icon.Right, () => L.T($"Weitere Tore ({hub.Page + 1}/{hub.Pages})", $"More gates ({hub.Page + 1}/{hub.Pages})"), hub.TurnPage);
      gates.ShownIf = () => hub.Pages > 1;
      var stars = more.Button(Icon.Star, () => L.T($"Weitere Favoriten ({page + 1}/{Pages})", $"More favourites ({page + 1}/{Pages})"), () => {
        page = (page + 1) % Pages;
        FillBack();
      });
      stars.ShownIf = () => Pages > 1;
      return board;
    }

    /// <summary>After something else is meant or is known about it.</summary>
    public void Say() => stale = true;

    // --- The crates ---

    int Pages => Mathf.Max(1, (wanted.Count + PerRow - 1) / PerRow);

    public void Set(List<HubPlaces.Place> places) {
      Clear(front);
      foreach (var place in places.Take(PerRow)) front.Add(new HubCrate(hub, place.Entry, place.Title, place.Icon));
      Arrange();
    }

    /// <summary>Takes over the favourites if they are others than before.</summary>
    public void ReadFavorites() {
      if (Ng.Settings.Seated != seated || Ahead != ahead) {
        Build();
        Arrange();
      }
      if (wanted.SequenceEqual(Ng.Settings.Favorites)) return;
      wanted = new List<string>(Ng.Settings.Favorites);
      page = Mathf.Min(page, Pages - 1);
      FillBack();
    }

    void FillBack() {
      Clear(back);
      var row = wanted.Skip(page * PerRow).Take(PerRow).ToList();
      foreach (var path in row) {
        var name = Paths.Name(path);
        // As many of the folders it is in as it takes to tell it from others of the same name.
        var (within, deep) = (Within(path, 1), 1);
        while (row.Exists(other => !Paths.Same(other, path) && Paths.Same(Paths.Name(other), name) && Paths.Same(Within(other, deep), within)) && Within(path, deep + 1) != within) within = Within(path, ++deep);
        // Until it was looked at, it is taken for a folder unless its name speaks against it.
        back.Add(new HubCrate(hub, new Entry { Path = path, Name = name, IsFolder = Kinds.Extension(name) == "" }, () => name, Icon.StarFull, within == "" ? null : () => "in " + within) { Favorite = true });
      }
      Arrange();
      var round = ++asked;
      foreach (var crate in back.ToArray()) Examine(crate, round);
    }

    /// <summary>The last `count` folders something is in.</summary>
    static string Within(string path, int count) {
      var folders = "";
      for (var parent = Paths.Parent(path); parent != null && count > 0; parent = Paths.Parent(parent), count--) folders = folders == "" ? Paths.Name(parent) : Paths.Name(parent).TrimEnd(Paths.Sep) + Paths.SepText + folders;
      return folders;
    }

    /// <summary>Whether something that was missing is there again.</summary>
    public void Again(HubCrate crate) => Examine(crate, asked);

    async void Examine(HubCrate crate, int round) {
      Entry entry = null;
      string problem = null;
      try {
        entry = await Disk.Stat(crate.Entry.Path);
      } catch (FileTrouble trouble) {
        problem = trouble.Kind == Trouble.NotFound ? L.T("Nicht mehr da", "Gone") : trouble.Kind == Trouble.Denied ? L.T("Kein Zugriff", "No access") : L.T("Nicht erreichbar", "Cannot be reached");
      }
      Main.Post(() => {
        if (round != asked || stop.IsCancellationRequested || !back.Contains(crate)) return;
        var other = entry != null && entry.IsFolder != crate.Entry.IsFolder;
        crate.Know(entry, problem);
        if (other) Arrange();
        Say();
      });
    }

    void Clear(List<HubCrate> row) {
      foreach (var crate in row) {
        if (shown) Ng.Pointing.Remove(crate);
        hub.Forget(crate);
        crate.Dispose();
      }
      row.Clear();
    }

    void Arrange() {
      crates.Clear();
      cards.Clear();
      foreach (var (row, radius, top) in new[] { (front, FrontRadius, FrontTop), (back, BackRadius, BackTop) }) {
        for (var i = 0; i < row.Count; i++) {
          var turn = Yaw(Angle(i, row.Count, radius));
          row[i].Place(at, row[i].Entry.IsFolder ? crates : cards, turn * Vector3.forward * radius + Vector3.up * top, turn, CrateSize);
          if (shown) Ng.Pointing.Add(row[i]);
          row[i].Hide(!shown);
        }
      }
      favorites.Words = () => L.T("Favoriten", "Favourites") + (Pages > 1 ? $" {page + 1}/{Pages}" : "");
      // Behind the crates and above them, or on the empty desk together with what there is to know.
      var empty = back.Count == 0;
      favorites.Size = empty ? 0.05f : 0.038f;
      favorites.Turn = Quaternion.Euler(empty ? 25 : 12, 0, 0);
      favorites.At = at.TransformPoint(0, BackTop + (empty ? 0.12f : 0.31f), BackRadius + (empty ? 0 : 0.12f));
      none.Turn = Quaternion.Euler(25, 0, 0);
      none.At = at.TransformPoint(0, BackTop + 0.055f, BackRadius - 0.03f);
      none.Shown = shown && empty;
      Say();
    }

    public HubThing Find(string path) {
      foreach (var row in new[] { front, back }) foreach (var crate in row) if (Paths.Same(crate.Entry.Path, path)) return crate;
      return null;
    }

    // --- Shown or not ---

    public void Show(bool shown) {
      this.shown = shown;
      slabs.Shown = crates.Shown = cards.Shown = shown;
      favorites.Shown = shown;
      none.Shown = shown && back.Count == 0;
      foreach (var row in new[] { front, back }) {
        foreach (var crate in row) {
          if (shown) Ng.Pointing.Add(crate);
          else Ng.Pointing.Remove(crate);
          crate.Hide(!shown);
        }
      }
      board.Show(shown);
    }

    public void ShowBoard(bool shown) => board.Show(shown);

    public void Update(float dt) {
      foreach (var crate in front) crate.Update(dt);
      foreach (var crate in back) crate.Update(dt);
      if (!stale) return;
      stale = false;
      title.Icon = Chosen?.Icon ?? Icon.Home;
      board.Reread();
    }

    public void Dispose() {
      stop.Cancel();
      Clear(front);
      Clear(back);
      favorites.Dispose();
      none.Dispose();
      board.Dispose();
      slabs.Dispose();
      crates.Dispose();
      cards.Dispose();
      Object.Destroy(at.gameObject);
      Object.Destroy(boardAt.gameObject);
    }
  }

  /// <summary>A small crate on the desk, or a card if it is a file.</summary>
  sealed class HubCrate : HubThing {
    readonly Func<string> title, note;
    public override Icon Icon { get; }
    readonly Tag name;
    Boxes boxes;
    int index;
    float size;
    Mark marks;
    string problem, counted;

    /// <summary>Chosen by the user, so it can be taken away again.</summary>
    public bool Favorite;
    /// <summary>As it is in the settings, even if the real spelling is another.</summary>
    public readonly string FavoritePath;

    public HubCrate(Hub hub, Entry entry, Func<string> title, Icon icon, Func<string> note = null) : base(hub) {
      (Entry, FavoritePath, this.title, this.note, Icon) = (entry, entry.Path, title, note, icon);
      name = new Tag(title, default) { NoteWords = note, Facing = false, Plate = note != null, NoteSize = 0.85f, Size = 0.03f, Weight = 3 };
    }

    public override string Title => title();
    public override bool Ready => problem == null;
    public override string About => App.Look.Fit(Entry.Path, HubDesk.TextWidth, HubDesk.AboutSize) + (problem != null ? "\n" + problem : counted != null ? "\n" + counted : "");
    protected override Vector3 Middle => boxes == null ? default : boxes.Point(index, new Vector3(0, 0.5f, 0));

    public void Know(Entry entry, string problem) {
      if (entry != null) Entry = entry;
      this.problem = problem;
      Shine();
    }
    public void Count(Glimpse glimpse) => counted = Counted(glimpse.Folders, glimpse.Files);

    public void Place(Transform parent, Boxes boxes, Vector3 at, Quaternion turn, float size) {
      (this.boxes, this.size) = (boxes, size);
      var folder = Entry.IsFolder;
      var box = folder ? Box.Crate(at, turn, new Vector3(size * 1.12f, size * 0.86f, size * 0.9f)) : Box.Card(at, turn, new Vector3(size * 0.72f, size * 0.9f, 0.02f), Icons.For(Entry));
      if (folder) box.Icon = Icon;
      index = boxes.Add(box);
      marks = default;
      name.MaxWidth = size * (folder ? 1.05f : 1.2f);
      name.Size = !folder ? 0.028f : note != null ? 0.036f : 0.03f;
      name.Turn = parent.rotation * turn;
      name.At = folder ? boxes.Point(index, new Vector3(0, note != null ? 0.26f : 0.24f, -0.5f)) - parent.rotation * turn * Vector3.forward * 0.004f : boxes.Point(index, new Vector3(0, note != null ? 0.14f : 0.13f, -0.5f)) - parent.rotation * turn * Vector3.forward * 0.006f;
      Shine();
    }

    void Shine() {
      var now = (Hot ? Mark.Hot : 0) | (IsMeant ? Mark.Meant : 0) | (problem != null ? Mark.Trouble | Mark.Dim : 0);
      name.Color = problem != null ? Look.Quiet : Look.White;
      if (now == marks || boxes == null) return;
      marks = now;
      boxes.SetMarks(index, now);
    }

    public override bool Meets(Ray ray, out float distance) {
      distance = float.PositiveInfinity;
      if (boxes == null) return false;
      // A little larger than it looks, up to its neighbours.
      var back = Quaternion.Inverse(boxes[index].Turn);
      var middle = boxes.Point(index, new Vector3(0, 0.5f, 0));
      var box = new Bounds(Vector3.zero, boxes[index].Size + new Vector3(0.05f, 0.03f, 0));
      return box.IntersectRay(new Ray(back * (ray.origin - middle), back * ray.direction), out distance);
    }

    public void Update(float dt) => Shine();

    public void Hide(bool hidden) {
      name.Shown = !hidden;
      if (hidden) Rest();
    }

    public override void Dispose() => name.Dispose();
  }
}
