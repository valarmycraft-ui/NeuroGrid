using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NeuroGrid.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Spatial Atlas: a holographic map of the branch the user is in. Above them the folders that lead here, below them what is in this room, and for
  /// the folder they choose also what is in that one. Never more levels, and only what is shown is read. It tells where one is and is a short way
  /// to somewhere else; what is in a single crate is the business of its miniature. Either a tree or floors above each other.
  /// </summary>
  public sealed class Atlas : IAtlas, IDisposable {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    const float TwiceSeconds = 0.6f, BarWidth = 0.56f;
#else
    const float TwiceSeconds = 0.6f, BarWidth = 0.66f;
#endif
    /// <summary>The map is laid out larger than it is shown. It stands within reach, in front of the crates of the room, so it has to be small.</summary>
    const float Scale = 0.74f;
    const int PerRow = 6, PerPage = Gallery.CratesPerSector, MaxAbove = 3, MaxBelow = 16;
    /// <summary>Heights between the levels, and the size of what stands on them.</summary>
    const float Rise = 0.112f, Fall = 0.09f, Across = 0.158f, Child = 0.056f, Parent = 0.068f, Here = 0.11f;

    enum Kind { Hub, Above, Here, Inside, Below, More }

    sealed class Node {
      public Kind Kind;
      /// <summary>"" for the hub, null for a sign that only tells how many there are besides.</summary>
      public string Path;
      public Func<string> Name;
      public Icon Icon;
      public Vector3 At;
      public float Size;
      public Tag Tag;
      public Mark Marks;
    }

    readonly Transform root;
    readonly Boxes crates, lines;
    readonly MeshRenderer veil;
    static readonly int SizeId = Shader.PropertyToID("_Size");
    readonly List<Node> nodes = new List<Node>();
    readonly Board bar;
    readonly Map map;
    readonly CrateInsights insights = new CrateInsights();
    readonly Button enter;
    List<Host> hosts;
    CancellationTokenSource asking;
    /// <summary>Where the user is, what they chose last, and the folder of this room that also shows what is in it.</summary>
    string here, chosen, opened;
    Node hovered;
    int page, pages = 1;
    bool floors, stale, english;
    float pressedAt = -10, bottom;

    public bool Shown { get; private set; }

    public Atlas() {
      root = new GameObject("Atlas").transform;
      crates = new Boxes(Make.Crate, 64, root);
      lines = new Boxes(Make.Block, 64, root);
      veil = Shapes.Show("Schleier", Shapes.Board(), Look.Material("AtlasVeil"), root);
      veil.enabled = false;
      bar = new Board(() => L.T("Spatial Atlas", "Spatial Atlas"), BarWidth) { Icon = Icon.Atlas, Tint = Look.Violet, Level = 9 };
      bar.Closed += () => Show(false);
      bar.Body.Text(() => Told?.Name() ?? "", Ui.Size, Look.White);
      bar.Body.Text(Where, Ui.Small, Look.Quiet);
      bar.Body.Text(What, Ui.Small, Look.Cyan);
      var row = bar.Body.Row(0.052f);
      enter = row.Button(Icon.Enter, () => L.T("Betreten", "Enter"), Enter);
      enter.EnabledIf = () => chosen != null && !Paths.Same(chosen, here);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      row.Button(Icon.Up, () => L.T("Ebene hoch", "Level up"), () => Ng.Rooms?.Up()).EnabledIf = () => !string.IsNullOrEmpty(here);
#else
      var upBtn = row.Button(Icon.Up, () => L.T("Ebene hoch", "Level up"), () => Ng.Rooms?.Up());
      upBtn.EnabledIf = () => !string.IsNullOrEmpty(here);
      upBtn.Share = 1.4f;
#endif
      row.Button(Icon.Group, () => floors ? L.T("Als Baum", "As a tree") : L.T("Als Etagen", "As floors"), () => {
        floors = !floors;
        stale = true;
        bar.Reread();
      });
      var turn = bar.Body.Row(0.046f);
      turn.ShownIf = () => pages > 1;
      turn.Button(Icon.Left, () => L.T("Vorige", "Previous"), () => Turn(-1)).EnabledIf = () => page > 0;
      turn.Text(() => L.T($"Ordner {page * PerPage + 1} bis {Math.Min(Count, (page + 1) * PerPage)} von {Count}", $"Folders {page * PerPage + 1} to {Math.Min(Count, (page + 1) * PerPage)} of {Count}"), Ui.Small, Look.White, Side.Middle).Share = 1.5f;
      turn.Button(Icon.Right, () => L.T("Nächste", "Next"), () => Turn(1)).EnabledIf = () => page < pages - 1;
      root.SetParent(bar.At, false);
      root.localScale = Vector3.one * Scale;
      // Behind the bar, so that it does not cover the lowest level for eyes above it.
      root.localPosition = new Vector3(0, 0, 0.13f);
      map = new Map(this) { Enabled = false };
      Ng.Pointing?.Add(map);
      ShowBoxes(false);
      if (Ng.Rooms != null) Ng.Rooms.Changed += Stale;
      insights.Changed += Learned;
      Ng.Store.Changed += SettingsChanged;
      english = L.English;
      Simulation.On("atlas", line => {
        if (line["show"] != null) Show((bool)line["show"]);
        if (line["floors"] != null) (floors, stale) = ((bool)line["floors"], true);
        if (line["choose"] != null) Choose((string)line["choose"]);
      });
      Simulation.Report("atlas", () => new JObject { ["shown"] = Shown, ["here"] = here, ["chosen"] = chosen, ["floors"] = floors, ["page"] = page, ["pages"] = pages, ["nodes"] = nodes.Count });
    }

    void Stale() => stale = true;
    void Learned(string folder) => stale |= Paths.Same(folder, opened);
    void SettingsChanged() {
      if (english == L.English) return;
      english = L.English;
      stale = true;
    }

    /// <summary>The bar tells about the one that is pointed at, else the chosen one, else where the user is.</summary>
    Node Told => hovered ?? (chosen == null ? null : nodes.Find(node => node.Path != null && Paths.Same(node.Path, chosen))) ?? nodes.Find(node => node.Kind == Kind.Here);
    string Where() => Told is not { } told ? "" : told.Path == "" ? L.T("Alle Hosts deines Rechners", "All hosts of your computer") : told.Path;
    string What() {
      if (Told is not { } told) return "";
      if (told.Kind == Kind.Here) return L.T("Du bist hier", "You are here");
      var inside = told.Kind == Kind.Inside && here != "" && Paths.Same(told.Path, opened) ? CrateText.Inside(new Entry { Path = told.Path, IsFolder = true }, insights.Of(told.Path)) : "";
      return (inside == "" ? "" : inside + "  ·  ") + (Ng.Rig.Desktop ? L.T("Doppelklick: betreten", "double-click: enter") : L.T("zweimal auslösen: betreten", "trigger twice: enter"));
    }

    void ShowBoxes(bool shown) {
      crates.Shown = lines.Shown = veil.enabled = shown;
      crates.Appear(shown);
      lines.Appear(shown);
    }

    public void Show(bool shown) {
      if (shown == Shown) return;
      Shown = shown;
      map.Enabled = shown;
      if (shown) {
        (page, chosen, opened, hosts) = (0, null, null, null);
        crates.AppearAt(0);
        lines.AppearAt(0);
        // It would stand in the map, or the map in it.
        Ng.Hud?.Show(false);
        Build();
        bar.Show(true);
        Stand();
      } else {
        bar.Show(false);
        insights.Cancel();
        asking?.Cancel();
        asking = null;
        Clear();
      }
      ShowBoxes(shown);
      Ng.Sound?.Play(shown ? Cue.Open : Cue.Leave);
    }

    /// <summary>Low in front of the user, so that they look over it into the room.</summary>
    void Stand() {
      var rig = Ng.Rig;
      var eye = rig.Head.position;
      bar.At.SetParent(rig.Room, true);
      bar.Fit();
      var forward = Vector3.forward;
      var at = eye;
      // Beside a miniature rather than in it, as far as one can still turn to it easily. The view on a screen does not turn by itself.
      // The side of the main hand comes last, as bag and overview are there.
      var free = Ng.Settings.LeftHanded ? 50 : -50;
      foreach (var aside in rig.Desktop ? new[] { 0 } : new[] { 0, free, -free, 0 }) {
        forward = Quaternion.Euler(0, rig.Yaw + aside, 0) * Vector3.forward;
        at = eye + forward * (rig.Desktop ? 1.15f : 0.66f);
        if (Ng.Crates is not Crates crates || !crates.HasMiniatureAt(at + forward * 0.3f, 0.75f)) break;
      }
      at.y = rig.Room.position.y + Mathf.Max(0.5f, rig.EyeHeight - (rig.Desktop ? 0.44f : 0.8f));
      bar.At.SetPositionAndRotation(at, Quaternion.LookRotation(forward));
      stale = true;
    }

    // --- What is on it ---

    int Count => string.IsNullOrEmpty(here) ? hosts?.Count ?? 0 : Ng.Rooms?.Gallery?.Folders ?? 0;

    void Turn(int by) {
      page = Mathf.Clamp(page + by, 0, pages - 1);
      chosen = opened = null;
      stale = true;
      bar.Reread();
    }

    void Clear() {
      foreach (var node in nodes) node.Tag?.Dispose();
      nodes.Clear();
      crates.Clear();
      lines.Clear();
      hovered = null;
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    static string NameOf(string path) => path == "" ? "Matrix Hub" : Paths.IsRoot(path) ? path.TrimEnd('\\') : Paths.Name(path);
#else
    static string NameOf(string path) => path == "" ? "Matrix Hub" : Paths.IsRoot(path) ? (path == "/" ? "/" : path.TrimEnd('/')) : Paths.Name(path);
#endif

    void Build() {
      stale = false;
      var now = Ng.Rooms?.Path ?? "";
      if (here == null || !Paths.Same(here, now)) (here, page, chosen, opened) = (now, 0, null, null);
      Clear();
      pages = Mathf.Max(1, (Count + PerPage - 1) / PerPage);
      page = Mathf.Min(page, pages - 1);
      var inside = Inside();
      var rows = (inside.Count + PerRow - 1) / PerRow;
      var glimpse = opened != null && inside.Any(one => Paths.Same(one.Path, opened)) ? insights.Of(opened) : null;
      var below = glimpse?.Glimpse?.FolderNames.Take(MaxBelow).ToArray() ?? Array.Empty<string>();
      var belowRows = (below.Length + PerRow - 1) / PerRow;

      // The lowest level is always the same distance above the bar, so nothing the user looks at moves down into it.
      bottom = bar.Height / 2 / Scale + 0.1f;
      var step = floors ? 0.17f : Fall;
      var depth = floors ? 0.11f : 0.055f;
      var insideAt = bottom + (floors ? step : 2 * step + 0.05f);
      var hereAt = insideAt + (floors ? step + 0.02f : 3 * step + 0.05f);

      var above = new List<string>();
      if (here != "") {
        for (var up = Paths.Parent(here); up != null; up = Paths.Parent(up)) above.Add(up);
        above.Add("");
      }
      var self = Put(Kind.Here, here, () => NameOf(now), here == "" ? Icon.Home : IconOf(here), new Vector3(0, hereAt, floors ? 0 : 0.02f), Here);
      // The nearest ones, and always the hub at the top.
      var last = self;
      var shown = above.Count <= MaxAbove + 1 ? above : above.Take(MaxAbove).Append("").ToList();
      for (var i = 0; i < shown.Count; i++) {
        var gap = shown != above && i == shown.Count - 1 ? above.Count - shown.Count : 0;
        var at = new Vector3(0, hereAt + Rise * (i + 1) + 0.075f, floors ? 0 : 0.02f + 0.035f * (i + 1));
        var path = shown[i];
        var node = Put(path == "" ? Kind.Hub : Kind.Above, path, () => NameOf(path), path == "" ? Icon.Home : IconOf(path), at, Parent);
        Join(last, node, Look.Violet, gap > 0);
        if (gap > 0) Sign(() => L.T($"… {gap} weitere Ebenen", $"… {gap} more levels"), (last.At + node.At) / 2 + new Vector3(0.17f, 0.035f, 0));
        last = node;
      }

      Node parent = null;
      for (var i = 0; i < inside.Count; i++) {
        var (path, name, icon) = inside[i];
        var at = Spread(i, inside.Count, insideAt + (floors ? 0 : (rows - 1) * step), step, depth, Across);
        var node = Put(Kind.Inside, path, () => name, icon, at, Child);
        if (!floors) Join(self, node, Look.Cyan, false);
        if (opened != null && Paths.Same(path, opened)) parent = node;
      }
      if (inside.Count == 0) Sign(() => here == "" && hosts == null ? L.T("Hosts werden gesucht …", "Looking for hosts …") : L.T("Keine Unterordner", "No subfolders"), new Vector3(0, insideAt, 0));

      if (parent != null) {
        for (var i = 0; i < below.Length; i++) {
          var name = below[i];
          var at = Spread(i, below.Length, bottom + (floors ? 0 : (belowRows - 1) * step * 0.8f), step * 0.8f, depth, Across * 0.97f);
          if (!floors) at.z -= rows * depth;
          Join(parent, Put(Kind.Below, Paths.Join(opened, name), () => name, Icon.Folder, at, Child * 0.72f), Look.Gold, false);
        }
        if (glimpse.Glimpse != null && glimpse.Glimpse.Folders > below.Length) {
          var more = glimpse.Glimpse.Folders - below.Length;
          Sign(() => "+ " + CrateText.Folders(more), new Vector3(0, bottom - 0.03f, -rows * depth - 0.05f));
        }
      }
      if (floors) {
        // Only as wide as what stands on them, so that nobody has to look through the ones above.
        Floor(hereAt, 2, Look.Violet, 0.4f);
        for (var i = 0; i < shown.Count; i++) Floor(hereAt + Rise * (i + 1) + 0.075f, 1.2f, Look.Violet, -0.2f);
        if (inside.Count > 0) Floor(insideAt, Mathf.Min(PerRow, inside.Count), Look.Cyan, 0);
        if (below.Length > 0) Floor(bottom, Mathf.Min(PerRow, below.Length), Look.Gold, -0.1f);
        // The shaft that leads through all floors.
        var top = hereAt + Rise * shown.Count + 0.075f;
        lines.Add(new Box(new Vector3(0, bottom, 0.2f), new Vector3(0.012f, top - bottom, 0.012f), Look.Violet, 0.5f));
      }
      placed = default;
      Mark();
      // Behind everything, and larger than that, as the nearer rows look wider and lower.
      float deep = 0, low = bottom, high = bottom;
      foreach (var node in nodes) (deep, low, high) = (Mathf.Max(deep, node.At.z), Mathf.Min(low, node.At.y), Mathf.Max(high, node.At.y));
      (low, high) = (low - 0.3f, high + 0.14f);
      var size = new Vector2(PerRow * Across * 1.5f + 0.16f, high - low);
      veil.transform.localPosition = new Vector3(0, (low + high) / 2, deep + 0.09f);
      veil.transform.localScale = new Vector3(size.x, size.y, 1);
      veil.sharedMaterial.SetVector(SizeId, size * Scale);
    }

    /// <summary>In rows from left to right, each one a little lower and nearer than the one behind it, or all on one floor.</summary>
    Vector3 Spread(int index, int count, float high, float step, float depth, float across) {
      var (row, column) = (index / PerRow, index % PerRow);
      var inRow = Mathf.Min(PerRow, count - row * PerRow);
      var x = (column - (inRow - 1) / 2f) * across;
      // Bent a little around the user.
      var z = -x * x * 0.22f;
      return floors ? new Vector3(x, high, 0.09f - row * depth) : new Vector3(x, high - row * step, z - (row + 1) * depth);
    }

    void Floor(float high, float columns, Color tint, float glow) {
      var deep = columns > 2 ? 0.4f : 0.16f;
      lines.Add(new Box(new Vector3(0, high - 0.012f, columns > 2 ? 0 : 0.03f), new Vector3(columns * Across + 0.02f, 0.006f, deep), tint, glow - 0.4f));
    }

    List<(string Path, string Name, Icon Icon)> Inside() {
      var list = new List<(string, string, Icon)>();
      if (here == "") {
        if (hosts == null) FindHosts();
        else foreach (var host in hosts.Skip(page * PerPage).Take(PerPage)) list.Add((host.Path, NameOf(host.Path) + (string.IsNullOrEmpty(host.Label) ? "" : "  " + host.Label), Icons.For(host.Kind)));
      } else if (Ng.Rooms?.Gallery is { } gallery) {
        // In the order of the room.
        foreach (var entry in gallery.Crates.SelectMany(sector => sector.Items).Skip(page * PerPage).Take(PerPage)) list.Add((entry.Path, entry.Name, entry.IsLink ? Icon.Link : Icon.Folder));
      }
      return list;
    }

    void FindHosts() {
      if (asking != null) return;
      var stop = asking = new CancellationTokenSource();
      Disk.Hosts(Ng.Settings.Shares.ToArray(), stop.Token).ContinueWith(task => Main.Post(() => {
        if (stop.IsCancellationRequested) return;
        asking = null;
        hosts = task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? task.Result.Where(host => host.Ready).ToList() : new List<Host>();
        stale = true;
      }));
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    static Icon IconOf(string path) => !Paths.IsRoot(path) ? Icon.FolderOpen : path[0] == '\\' ? Icon.Share : Icon.Drive;
#else
    static Icon IconOf(string path) => !Paths.IsRoot(path) ? Icon.FolderOpen : Icon.Drive;
#endif

    Node Put(Kind kind, string path, Func<string> name, Icon icon, Vector3 at, float size) {
      var box = Box.Crate(at, Quaternion.identity, CrateShape.Closed(size));
      (box.Icon, box.Glow) = (icon, kind == Kind.Here ? 0.8f : 0);
      if (kind == Kind.Here || kind == Kind.Above || kind == Kind.Hub) box.Tint = Look.ToneOf(path);
      // What can be entered keeps its colour and stands on the light its room will have.
      else lines.Add(new Box(at - Vector3.up * 0.007f, new Vector3(size * 1.1f, 0.005f, size * CrateShape.Depth * 1.05f), Look.ToneOf(path), 0.6f));
      crates.Add(box);
      var here = kind == Kind.Here;
      var tag = new Tag(name, default) {
        Size = Scale * (here ? 0.026f : kind == Kind.Below ? 0.0175f : kind == Kind.Inside ? 0.02f : 0.022f), MaxWidth = Scale * (here ? 0.6f : kind == Kind.Inside || kind == Kind.Below ? Across - 0.026f : 0.4f),
        Range = 3.5f, Weight = here ? 5 : 2, Color = here ? Look.Gold : Look.White,
      };
      if (here) tag.NoteWords = () => L.T("Du bist hier", "You are here");
      var node = new Node { Kind = kind, Path = path, Name = name, Icon = icon, At = at, Size = size, Tag = tag };
      nodes.Add(node);
      return node;
    }

    void Sign(Func<string> words, Vector3 at) =>
      nodes.Add(new Node { Kind = Kind.More, At = at, Name = words, Tag = new Tag(words, default) { Size = Scale * 0.02f, MaxWidth = Scale * 0.5f, Plate = false, Color = Look.Quiet, Range = 3.5f } });

    void Join(Node a, Node b, Color tint, bool faint) {
      var (from, to) = (a.At + Vector3.up * a.Size * 0.35f, b.At + Vector3.up * b.Size * 0.35f);
      var way = to - from;
      var turn = Quaternion.LookRotation(way, Mathf.Abs(way.normalized.y) > 0.99f ? Vector3.forward : Vector3.up);
      lines.Add(new Box((from + to) / 2 - turn * new Vector3(0, 0.0012f, 0), new Vector3(0.0024f, 0.0024f, way.magnitude), tint, faint ? -0.6f : -0.15f) { Turn = turn });
    }

    // --- Using it ---

    void Hover(Node node) {
      if (hovered == node) return;
      hovered = node;
      if (node != null) Ng.Sound?.Play(Cue.Hover);
      Mark();
    }

    void Mark() {
      var index = 0;
      foreach (var node in nodes) {
        if (node.Kind == Kind.More) continue;
        var marks = node == hovered ? App.Mark.Hot : App.Mark.None;
        if (chosen != null && Paths.Same(node.Path, chosen)) marks |= App.Mark.Meant;
        crates.SetMarks(index++, marks);
      }
      bar.Reread();
    }

    void Press(Node node, Vector3 at) {
      if (node.Path == null) return;
      var again = chosen != null && Paths.Same(chosen, node.Path) && Time.unscaledTime - pressedAt < TwiceSeconds;
      pressedAt = again ? -10 : Time.unscaledTime;
      if (again) {
        Enter();
        return;
      }
      Ng.Sound?.Play(Cue.Select, at);
      Choose(node.Path, node.Kind);
    }

    void Choose(string path) {
      var node = nodes.Find(one => one.Path != null && (one.Path == path || one.Name() == path));
      if (node != null) Choose(node.Path, node.Kind);
    }

    /// <summary>A folder of this room also shows what is in it. One of the level below stays chosen without that, or the map would never end.</summary>
    void Choose(string path, Kind kind) {
      chosen = path;
      if (kind == Kind.Inside && here != "") {
        opened = path;
        insights.Ask(path);
        stale = true;
      } else Mark();
    }

    void Enter() {
      if (chosen == null || Paths.Same(chosen, here) || Ng.Rooms == null) return;
      Ng.Sound?.Play(Cue.Enter);
      if (chosen == "") Ng.Rooms.EnterHub();
      else Ng.Rooms.Enter(chosen);
    }

    public void Update(float dt) {
      if (!Shown) return;
      if (stale) Build();
      // Letters are not part of the map's transform. They only move when it does.
      var place = root.localToWorldMatrix;
      if (place == placed) return;
      placed = place;
      foreach (var node in nodes) node.Tag.At = root.TransformPoint(node.At + new Vector3(0, node.Kind == Kind.More ? 0 : node.Kind == Kind.Here ? node.Size * CrateShape.High + 0.05f : floors ? 0.006f : node.Kind == Kind.Inside || node.Kind == Kind.Below ? -0.022f : -0.012f, node.Kind == Kind.More ? 0 : -node.Size * 0.45f - (floors ? 0.02f : 0)));
    }
    Matrix4x4 placed;

    public void Dispose() {
      Show(false);
      if (Ng.Rooms != null) Ng.Rooms.Changed -= Stale;
      Ng.Store.Changed -= SettingsChanged;
      Ng.Pointing?.Remove(map);
      insights.Dispose();
      crates.Dispose();
      lines.Dispose();
      bar.Dispose();
    }

    /// <summary>Everything on the map for the hands. Holding it moves map and bar together.</summary>
    sealed class Map : Pointable, INamed {
      readonly Atlas atlas;
      Hand holder;
      Vector3 at;
      Quaternion turn;
      public Map(Atlas atlas) => this.atlas = atlas;
      public override string ToString() => "Atlas: " + atlas.hovered?.Name();

      Node Find(Ray ray, out float distance) {
        var index = atlas.crates.Meets(ray, out distance, 0.014f);
        if (index < 0) return null;
        foreach (var node in atlas.nodes) if (node.Kind != Kind.More && index-- == 0) return node;
        return null;
      }

      /// <summary>In front of the crates of the room, which may stand nearer than the map.</summary>
      public override int Layer => 8;
      public override bool Meets(Ray ray, out float distance) => Find(ray, out distance) != null;
      public override void Hover(Hand hand, Vector3 _) => atlas.Hover(Find(hand.Ray, out var _));
      public override void Leave(Hand hand) => atlas.Hover(null);
      public override void Press(Hand hand, Vector3 at) {
        if (Find(hand.Ray, out _) is { } node) atlas.Press(node, at);
      }

      public override bool Grab(Hand hand, bool near) {
        if (holder != null) return false;
        holder = hand;
        var board = atlas.bar.At;
        at = Quaternion.Inverse(hand.Anchor.rotation) * (board.position - hand.Anchor.position);
        turn = Quaternion.Inverse(hand.Anchor.rotation) * board.rotation;
        return true;
      }
      public override void Hold(Hand hand) {
        var forward = hand.Anchor.rotation * turn * Vector3.forward;
        forward.y = 0;
        if (forward.magnitude < 0.1f) return;
        atlas.bar.At.SetPositionAndRotation(hand.Anchor.position + hand.Anchor.rotation * at, Quaternion.LookRotation(forward));
      }
      public override void Drop(Hand hand) => holder = null;

      public void Names(Action<string, Vector3> tell) {
        foreach (var node in atlas.nodes) if (node.Kind != Kind.More) tell("Atlas " + node.Name(), atlas.root.TransformPoint(node.At + Vector3.up * node.Size * 0.4f));
      }
    }
  }
}
