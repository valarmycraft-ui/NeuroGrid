using System;
using System.Collections.Generic;
using System.Linq;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// The DataBag: an open crate at the height of the hips, beside what the user looks at. In its left half lies what is to be copied, in its right
  /// half what is to be moved. Hands put things in, take single cards out and drop them on folders. It belongs to the body, not to the head: it stays
  /// where it is while the user looks around, and only comes along once they have turned or walked away from it.
  /// </summary>
  public sealed class BagView : IPart, IDisposable {
    const float Wide = 0.52f, High = 0.13f, Deep = 0.3f, CardWidth = 0.064f, CardHeight = 0.084f, SideMiddle = 0.127f;
    const int Across = 3, Rows = 3, PerSide = Across * Rows;
    /// <summary>Where it stands, from the feet: to the side of the hand that points, away, and how high for which height of the eyes. Lower than half of it for those who sit.</summary>
    const float Angle = 52, Away = 0.56f, HipShare = 0.72f, HipOffset = 0.38f, Lowest = 0.48f, Lean = 56;
    const float YawSlack = 42, WaySlack = 0.3f, Patience = 0.45f, FollowRate = 4.5f, CrateNear = 0.34f, CrateAway = 0.42f, WatchAngle = 35, SeenAngle = 48, CardRate = 11, EmptySeconds = 1.6f, FoldedAway = 2;
    static readonly Color Glass = new Color(0.72f, 0.66f, 1);

    /// <summary>A card on its way to its slot, or on its way out.</summary>
    sealed class Card {
      public BagItem Item;
      public Vector3 At, Goal;
      public Quaternion Turn = Quaternion.identity, GoalTurn = Quaternion.identity;
      public float Size, GoalSize = 1;
    }

    readonly Transform root;
    readonly Boxes body, inner, wall, cards;
    readonly Board board, content;
    readonly ListView list;
    readonly Thing thing;
    readonly List<Card> shown = new List<Card>();
    readonly Dictionary<string, Pose> expected = new Dictionary<string, Pose>(Paths.Comparer);
    readonly int[] first = new int[2];
    IReadOnlyList<BagItem>[] sides = { Array.Empty<BagItem>(), Array.Empty<BagItem>() };
    string picked, hovered;
    int count;
    bool settling = true, visible, pinned, hinted, warm;
    float appear, open, emptyFor, pulse, hint0, hint1;

    // Where the body is, relative to the floor the user stands on.
    Vector3 stand;
    float yaw, restless;
    bool following, placed;
    /// <summary>Where the user has put it, relative to where it would be. The y of the rotation is an angle.</summary>
    Vector3 moved;
    float turned;
    Hand holder;
    Vector3 heldAt;

    /// <summary>What hands meet. Takes everything that can be carried.</summary>
    internal IDropTarget Target => thing;
    public bool Shown => visible;

    public BagView() {
      root = new GameObject("DataBag").transform;
      body = new Boxes(Make.Crate, 1, root);
      body.Add(new Box(Vector3.zero, new Vector3(Wide, High, Deep), Glass) { Ink = Look.Gold, Icon = Icon.Bag, Open = 0 });
      inner = new Boxes(Make.Block, 2, root);
      foreach (var side in new[] { -1, 1 }) inner.Add(new Box(new Vector3(side * SideMiddle, 0.014f, 0), new Vector3(Wide / 2 - 0.028f, 0.007f, Deep - 0.05f), side < 0 ? Look.CopyColor : Look.MoveColor, -0.55f));
      wall = new Boxes(Make.Glass, 1, root);
      wall.Add(new Box(new Vector3(0, 0.014f, 0), new Vector3(0.007f, 0.085f, Deep - 0.05f), Glass, 0.4f));
      cards = new Boxes(Make.Card, PerSide * 2, root);
      thing = new Thing(this);

      board = new Board((string)null, 0.6f, 0, false) { Movable = false, Level = 9, Tint = Look.Violet };
      board.At.SetParent(root, false);
      var heads = board.Body.Row(0.03f);
      heads.Add(new Label(() => Heading(0), Ui.Small * 1.08f, Look.White) { Icon = Icon.Copy, IconColor = Look.CopyColor });
      heads.Add(new Label(() => Heading(1), Ui.Small * 1.08f, Look.White) { Icon = Icon.Move, IconColor = Look.MoveColor });
      board.Body.Text(Info, Ui.Small * 1.08f, Look.Quiet);
      Actions(board.Body, true);

      content = new Board(() => L.T("DataBag – Inhalt", "DataBag – content"), 0.62f, 0.66f) { Icon = Icon.Bag, Tint = Look.Violet };
      content.Body.Text(() => L.T("Hier liegen nur Verweise. Die Dateien bleiben, wo sie sind, bis du sie ablegst.", "These are only references. The files stay where they are until you put them down."), Ui.Small, Look.Quiet).Lines = 2;
      list = content.Body.List(Fill, index => Pick(Ng.Bag.Items[index].Entry.Path), 0.062f);
      list.Empty = () => L.T("Die DataBag ist leer", "The DataBag is empty");
      Actions(content.Body, false);

      root.gameObject.SetActive(false);
      ShowBoxes(false);
      Ng.Bag.Changed += Changed;
      Ng.Rig.ModeChanged += Forget;
      Changed();
      Simulation.On("bag", line => {
        if (line["show"] != null) Show((bool)line["show"]);
        if (line["list"] != null) content.Show(Spot.Front);
        if (line["pick"] != null) Pick((string)line["pick"]);
      });
      Simulation.Report("bagView", () => new Newtonsoft.Json.Linq.JObject { ["shown"] = visible, ["picked"] = picked, ["cards"] = shown.Count, ["at"] = root.position.ToString("0.00") });
    }

    /// <summary>What can be done with the picked card, or with everything if none is picked.</summary>
    void Actions(Stack to, bool onBag) {
      var all = to.Row(0.05f);
      all.ShownIf = () => picked == null;
      all.Add(new Button(Icon.Paste, () => L.T("Hier ablegen", "Put down here"), () => Ng.Transfers?.Place(Ng.Rooms?.Path)) { EnabledIf = () => count > 0 && InFolder, Size = Ui.Small * 1.1f });
      if (onBag) all.Add(new Button(Icon.Menu, () => L.T("Liste", "List"), () => content.Show(Spot.Front)) { Size = Ui.Small * 1.1f, Share = 0.62f });
      all.Add(new Button(Icon.Minus, () => L.T("Leeren", "Empty"), Empty) { EnabledIf = () => count > 0, Size = Ui.Small * 1.1f, Share = 0.72f });
      if (onBag) all.Add(new Button(Icon.Cross, (Func<string>)null, () => Show(false)) { Width = 0.05f, Quiet = true, Name = () => L.T("DataBag ausblenden", "Hide DataBag") });

      var one = to.Row(0.05f);
      one.ShownIf = () => picked != null;
      one.Add(new Button(Icon.Paste, () => L.T("Nur das ablegen", "Put only this"), () => {
        if (Ng.Bag.Find(picked) is { } item) Ng.Transfers?.Place(Ng.Rooms?.Path, new[] { item });
      }) { EnabledIf = () => InFolder, Size = Ui.Small * 1.1f, Share = 1.25f });
      one.Add(new Button(Icon.Refresh, () => Ng.Bag.Find(picked)?.Intent == Intent.Copy ? L.T("Verschieben", "Move") : L.T("Kopieren", "Copy"), Switch) { Size = Ui.Small * 1.1f });
      one.Add(new Button(Icon.Minus, () => L.T("Entnehmen", "Take out"), () => {
        var path = picked;
        Pick(null);
        Ng.Bag.Remove(path);
        Ng.Sound?.Play(Cue.Unbag, root.position);
      }) { Size = Ui.Small * 1.1f });
    }

    static bool InFolder => !string.IsNullOrEmpty(Ng.Rooms?.Path);

    void Switch() {
      if (!(Ng.Bag.Find(picked) is { } item)) return;
      Ng.Bag.Put(new[] { item.Entry }, item.Intent == Intent.Copy ? Intent.Move : Intent.Copy);
      Ng.Sound?.Play(Cue.Bag, root.position);
    }

    void Empty() {
      void Do() {
        Pick(null);
        Ng.Bag.Clear();
        Ng.Sound?.Play(Cue.Unbag, root.position);
      }
      if (count <= 5 || Ng.Dialogs == null) Do();
      else Ng.Dialogs.Ask(L.T("DataBag leeren?", "Empty the DataBag?"), L.T($"{FlowText.Items(count)} sind dann nicht mehr vorgemerkt. An den Dateien ändert das nichts.", $"{FlowText.Items(count)} will no longer be noted. This does not change the files."), new Answer(L.T("Leeren", "Empty"), Do), new Answer(L.T("Abbrechen", "Cancel")));
    }

    // --- Shown or not ---

    public void Show(bool shown) {
      pinned = shown;
      Appear(shown);
      if (!shown) content.Show(false);
      Ng.Sound?.Play(shown ? Cue.Open : Cue.Leave, root.position);
    }

    void Appear(bool shown) {
      if (shown == visible) return;
      visible = shown;
      emptyFor = 0;
      if (!shown) {
        Pick(null);
        holder = null;
        board.Show(false);
        Ng.Pointing.Remove(thing);
        return;
      }
      placed = false;
      root.gameObject.SetActive(true);
      ShowBoxes(true);
      Ng.Pointing.Add(thing);
      board.Show(true);
      settling = true;
    }

    void ShowBoxes(bool shown) => body.Shown = inner.Shown = wall.Shown = cards.Shown = shown;
    /// <summary>The headset came or went, and with it another place for the bag.</summary>
    void Forget() => (placed, moved, turned) = (false, default, 0);

    // --- What is in it ---

    static int SideOf(Intent intent) => intent == Intent.Copy ? 0 : 1;

    void Changed() {
      var before = count;
      count = Ng.Bag.Count;
      sides = new[] { Ng.Bag.With(Intent.Copy), Ng.Bag.With(Intent.Move) };
      if (picked != null && Ng.Bag.Find(picked) == null) Pick(null);
      if (count > before) {
        pulse = 1;
        // On a screen it would cover the crates one wants to go to next. There the bar below tells how much is in it, and shows it.
        if (!Ng.Rig.Desktop) Appear(true);
        // What came last is what the user wants to see.
        for (var side = 0; side < 2; side++) if (sides[side].Count > 0 && sides[side][sides[side].Count - 1].Added > DateTime.UtcNow.AddSeconds(-1)) first[side] = LastFirst(side);
      }
      Arrange();
      list.Count = count;
      board.Reread();
    }

    int LastFirst(int side) => Mathf.Max(0, (sides[side].Count - PerSide + Across - 1) / Across * Across);

    /// <summary>From where the next ones fly into their slots.</summary>
    internal void Expect(IReadOnlyList<Entry> entries, Pose from) {
      expected.Clear();
      foreach (var entry in entries.Take(PerSide * 2)) expected[entry.Path] = from;
      // The bag itself does not change if it only goes back.
      Arrange();
    }

    /// <summary>Gives every card that is in sight its slot. Those that stay slide there.</summary>
    void Arrange() {
      var old = new Dictionary<string, Card>(Paths.Comparer);
      foreach (var card in shown) if (card.GoalSize > 0) old[card.Item.Entry.Path] = card;
      shown.RemoveAll(card => card.GoalSize > 0);
      for (var side = 0; side < 2; side++) {
        first[side] = Mathf.Clamp(first[side], 0, LastFirst(side));
        for (var i = 0; i < PerSide && first[side] + i < sides[side].Count; i++) {
          var item = sides[side][first[side] + i];
          var path = item.Entry.Path;
          if (IsCarried(path)) continue;
          var (row, column) = (i / Across, i % Across);
          var isNew = !old.TryGetValue(path, out var card);
          if (isNew) card = new Card();
          old.Remove(path);
          card.Item = item;
          card.Goal = new Vector3((side == 0 ? -1 : 1) * SideMiddle + (column - 1) * (CardWidth + 0.009f), 0.024f + row * 0.024f, -0.082f + row * 0.07f);
          card.GoalTurn = Quaternion.Euler(24, 0, 0);
          if (isNew) {
            if (expected.TryGetValue(path, out var from)) (card.At, card.Turn, card.Size) = (root.InverseTransformPoint(from.position) - Vector3.up * CardHeight / 2, Quaternion.Inverse(root.rotation) * from.rotation, 1.2f);
            else (card.At, card.Turn, card.Size) = (card.Goal + Vector3.up * 0.12f, card.GoalTurn, 0.01f);
          }
          shown.Add(card);
        }
      }
      expected.Clear();
      foreach (var card in old.Values) {
        if (IsCarried(card.Item.Entry.Path)) continue;
        (card.GoalSize, card.Goal) = (0, card.At + Vector3.up * 0.05f);
        shown.Add(card);
      }
      // The boxes have to match right away, hands ask for them before the next picture.
      Settle(0);
      settling = true;
    }

    readonly HashSet<string> carried = new HashSet<string>(Paths.Comparer);
    bool IsCarried(string path) => carried.Contains(path);

    void Settle(float dt) {
      var step = Look.Reduced && dt > 0 ? 1 : 1 - Mathf.Exp(-dt * CardRate);
      settling = false;
      for (var i = shown.Count - 1; i >= 0; i--) {
        var card = shown[i];
        card.At = Vector3.Lerp(card.At, card.Goal, step);
        card.Turn = Quaternion.Slerp(card.Turn, card.GoalTurn, step);
        card.Size = Mathf.Lerp(card.Size, card.GoalSize, step);
        if ((card.At - card.Goal).sqrMagnitude < 1e-7f && Mathf.Abs(card.Size - card.GoalSize) < 0.01f) {
          if (card.GoalSize == 0) {
            shown.RemoveAt(i);
            continue;
          }
          (card.At, card.Turn, card.Size) = (card.Goal, card.GoalTurn, 1);
        } else settling = true;
      }
      cards.Count = shown.Count;
      for (var i = 0; i < shown.Count; i++) {
        var card = shown[i];
        var box = Box.Card(card.At, card.Turn, new Vector3(CardWidth, CardHeight, 0.004f) * card.Size, Icons.For(card.Item.Entry));
        box.Marks = MarksOf(card);
        cards[i] = box;
      }
    }

    Mark MarksOf(Card card) {
      var path = card.Item.Entry.Path;
      return (card.Item.Intent == Intent.Copy ? Mark.Copy : Mark.Move) | (path == picked ? Mark.Meant : 0) | (path == hovered ? Mark.Hot : 0);
    }
    void ShowMarks() {
      if (settling) return;
      for (var i = 0; i < shown.Count; i++) cards.SetMarks(i, MarksOf(shown[i]));
    }

    // --- What it says ---

    string Heading(int side) {
      var text = (side == 0 ? L.T("Kopieren", "Copy") : L.T("Verschieben", "Move")) + " · " + Format.Number(sides[side].Count);
      return sides[side].Count > PerSide && sides[side].Count < 1000 ? text + $"  ({first[side] + 1}–{Mathf.Min(first[side] + PerSide, sides[side].Count)})" : text;
    }

    string Info() {
      if (Ng.Bag.Find(hovered ?? picked) is { } item) return FlowText.Name(item.Entry.Name) + (item.Entry.IsFolder ? "" : " · " + Format.Size(item.Entry.Size)) + L.T(" · aus ", " · from ") + FlowText.Place(Paths.Parent(item.Entry.Path));
      if (count == 0) return L.T("Leer. Leg Dateien oder Kisten hinein.", "Empty. Put files or crates in.");
      var folders = Ng.Bag.Items.Count(entry => entry.Entry.IsFolder);
      return "DataBag: " + FlowText.Amount(count - folders, folders, Ng.Bag.Bytes);
    }

    void Fill(int index, ListRow row) {
      var item = Ng.Bag.Items[index];
      (row.Icon, row.IconColor, row.Text) = (Icons.For(item.Entry), Icons.Ink(Icons.For(item.Entry)), item.Entry.Name);
      row.Note = item.Intent == Intent.Copy ? L.T("Kopieren", "Copy") : L.T("Verschieben", "Move");
      row.Second = (item.Entry.IsFolder ? "" : Format.Size(item.Entry.Size) + " · ") + FlowText.Short(Paths.Parent(item.Entry.Path) ?? "");
      row.On = item.Entry.Path == picked;
    }

    void Pick(string path) {
      if (path == picked) return;
      picked = path;
      if (path != null) Ng.Sound?.Play(Cue.Select, root.position);
      ShowMarks();
      board.Reread();
      board.Rest();
      list.Refill();
      content.Reread();
    }

    void Over(string path) {
      if (path == hovered) return;
      hovered = path;
      ShowMarks();
      board.Reread();
    }

    // --- One frame ---

    public void Update(float dt) {
      var carry = Ng.Carry as Carry;
      var brings = carry != null && carry.BringsSomething || CrateComes();
      if (brings) Appear(true);
      if (carried.Count > 0 && (carry == null || !carry.Any)) {
        carried.Clear();
        Arrange();
      }
      if (visible && !pinned && (count == 0 || Ng.Rig.Desktop) && !brings) {
        emptyFor += dt;
        if (emptyFor > EmptySeconds && holder == null) Appear(false);
      } else emptyFor = 0;
      if (!visible && appear == 0) return;
      // Whoever carries something needs a free view and a free ray, and no buttons.
      var buttons = visible && (carry == null || !carry.Any);
      if (board.Shown != buttons) board.Show(buttons);

      var before = appear;
      appear = Look.Reduced ? (visible ? 1 : 0) : Mathf.MoveTowards(appear, visible ? 1 : 0, dt * 5);
      if (appear != before) root.localScale = Vector3.one * Mathf.Max(0.001f, 1 - (1 - appear) * (1 - appear));
      if (appear == 0) {
        root.gameObject.SetActive(false);
        ShowBoxes(false);
        return;
      }
      Follow(dt);
      if (settling) Settle(dt);
      Shine(dt, carry);
      Notice();
    }

    /// <summary>Whether rays meet the bag.</summary>
    bool noticed;

    /// <summary>
    /// The bag hangs between the hands and the crates. A ray that goes through it means what is behind it, unless the user looks more at the
    /// bag than at that.
    /// </summary>
    void Notice() {
      noticed = Ng.Rig.Desktop;
      board.Enabled = false;
      foreach (var hand in hands) noticed |= hand.Held == thing || hand.Pressed == thing || hand.Pressed == board || hand.Points && Means(hand);
      board.Enabled = noticed;
    }

    bool Means(Hand hand) {
      var ray = hand.Ray;
      var distance = float.PositiveInfinity;
      if (thing.Hit(ray, out var away)) distance = away;
      if (board.Meets(ray, out away)) distance = Mathf.Min(distance, away);
      if (float.IsInfinity(distance)) return false;
      if (Ng.Pointing.Pick(ray, out var behind, thing) == null) return true;
      var gaze = FromGaze(ray.GetPoint(distance));
      return gaze < FromGaze(ray.GetPoint(behind)) && (gaze < SeenAngle || Ng.Carry?.Carries(hand) == true);
    }

    static float FromGaze(Vector3 at) => Vector3.Angle(Ng.Rig.Head.forward, at - Ng.Rig.Head.position);

    /// <summary>The lid, and the light of the half something would fall into.</summary>
    void Shine(float dt, Carry carry) {
      var step = Look.Reduced ? 1 : dt * 6;
      var near = thing.Side;
      var (goal0, goal1) = (hinted && near == 0 ? 1 : 0, hinted && near == 1 ? 1 : 0);
      var (open2, pulse2) = (Mathf.MoveTowards(open, visible ? FoldedAway : 0, dt * 4), Mathf.MoveTowards(pulse, 0, dt * 2.6f));
      if (Look.Reduced) (open2, pulse2) = (visible ? FoldedAway : 0, 0);
      var (next0, next1) = (Mathf.MoveTowards(hint0, goal0, step), Mathf.MoveTowards(hint1, goal1, step));
      if (open2 == open && pulse2 == pulse && next0 == hint0 && next1 == hint1 && warm) return;
      (open, pulse, hint0, hint1, warm) = (open2, pulse2, next0, next1, true);
      var box = body[0];
      // The lid turns up and then folds into its hinge, so that it stands before nothing.
      box.Open = open < 1 ? Mathf.SmoothStep(0, 1, open) : 1 + Mathf.SmoothStep(0, 1, open - 1);
      box.Glow = 0.1f + pulse * 0.9f + Mathf.Max(hint0, hint1) * 0.5f;
      body[0] = box;
      for (var side = 0; side < 2; side++) {
        var plate = inner[side];
        plate.Glow = -0.5f + (side == 0 ? hint0 : hint1) * 1.9f + pulse * 0.5f;
        inner[side] = plate;
      }
    }

    void Follow(float dt) {
      var rig = Ng.Rig;
      if (root.parent != rig.Room) root.SetParent(rig.Room, false);
      if (rig.Desktop) {
        // On a screen there is no body to look down at: it keeps its corner of the picture.
        var turn = Quaternion.Inverse(rig.Room.rotation) * rig.Head.rotation;
        var side = Ng.Settings.LeftHanded ? -1 : 1;
        var wide = Mathf.Tan(rig.Camera.fieldOfView / 2 * Mathf.Deg2Rad) * rig.Camera.aspect;
        var corner = new Vector3(side * Mathf.Max(0, wide * 1.12f - 0.4f), -0.5f, 1.2f) + moved;
        Put(rig.Room.InverseTransformPoint(rig.Head.position) + turn * corner, turn * Quaternion.Euler(-24, 0, 0), 30);
        return;
      }
      var head = rig.Room.InverseTransformPoint(rig.Head.position);
      var facing = Mathf.DeltaAngle(0, rig.Yaw - rig.Room.eulerAngles.y);
      if (!placed) {
        (stand, yaw, placed) = (head, facing, true);
        following = false;
      } else if (rig.Tracked && holder == null && !InUse()) {
        var far = Mathf.Abs(Mathf.DeltaAngle(yaw, facing)) > YawSlack || new Vector2(head.x - stand.x, head.z - stand.z).magnitude > WaySlack || Mathf.Abs(head.y - stand.y) > 0.16f;
        restless = far ? restless + dt : 0;
        following |= restless > Patience;
        if (following) {
          var step = Look.Reduced ? 1 : 1 - Mathf.Exp(-dt * FollowRate);
          yaw = Mathf.LerpAngle(yaw, facing, step);
          stand = Vector3.Lerp(stand, head, step);
          if (Mathf.Abs(Mathf.DeltaAngle(yaw, facing)) < 1.5f && (stand - head).sqrMagnitude < 0.0004f) following = false;
        }
      }
      var body = Quaternion.Euler(0, yaw + Angle * (Ng.Settings.LeftHanded ? -1 : 1), 0);
      // It gives way a little when something falls into it.
      var at = Hips(stand, yaw) + Vector3.down * (0.014f * Mathf.Sin(pulse * Mathf.PI));
      Put(at, body * Quaternion.Euler(-9, turned, 0), Lean);
    }

    /// <summary>`lean`: how far the board at its back leans away, so that it faces the eyes.</summary>
    void Put(Vector3 at, Quaternion turn, float lean) {
      if (root.localPosition != at || root.localRotation != turn) root.SetLocalPositionAndRotation(at, turn);
      var leaning = Quaternion.Euler(lean, 0, 0);
      var place = new Vector3(0, High + 0.02f, Deep / 2 + 0.005f) + leaning * new Vector3(0, board.Height / 2, 0);
      if (board.At.localPosition != place) board.At.SetLocalPositionAndRotation(place, leaning);
    }

    Vector3 Hips(Vector3 eyes, float side) => new Vector3(eyes.x, Mathf.Max(Lowest, eyes.y * HipShare - HipOffset), eyes.z) + Quaternion.Euler(0, side + Angle * (Ng.Settings.LeftHanded ? -1 : 1), 0) * (new Vector3(0, 0, Away) + moved);

    /// <summary>
    /// Whether a crate is brought to where the bag is or would be. Crates are mostly held to turn them or to open them, so the bag only comes for
    /// those that one hand holds to it.
    /// </summary>
    bool CrateComes() {
      var rig = Ng.Rig;
      if (rig.Desktop) return false;
      foreach (var hand in hands) {
        if (hand.Present && hand.Held is Crate { Brought: true } && FromHips(hand) < CrateNear) return true;
      }
      return false;
    }

    /// <summary>How far a hand is from where the bag is or would be.</summary>
    float FromHips(Hand hand) {
      var rig = Ng.Rig;
      var hips = visible ? root.localPosition : Hips(rig.Room.InverseTransformPoint(rig.Head.position), Mathf.DeltaAngle(0, rig.Yaw - rig.Room.eulerAngles.y));
      return Vector3.Distance(rig.Room.InverseTransformPoint(hand.Grip.position), hips);
    }

    /// <summary>Hands often work right beside the bag. Only one that was clearly somewhere else can bring something to it.</summary>
    internal bool IsAwayFrom(Hand hand) => Ng.Rig.Desktop || FromHips(hand) > CrateAway;

    /// <summary>Whether a crate this hand holds goes into the bag: the hand has to be in it, not only above it or pointing at it. A mouse can only point.</summary>
    internal bool Takes(Hand hand) => visible && (Ng.Rig.Desktop ? hand.Touching == thing || hand.Touching == board : Holds(hand, 0, 0.03f));

    /// <summary>Nobody wants to reach for something that moves away.</summary>
    bool InUse() {
      foreach (var hand in hands) if (hand.Present && (Holds(hand) || hand.Touching == thing || hand.Touching == board || hand.Held == thing)) return true;
      return false;
    }
    readonly Hand[] hands = { Ng.Rig.Left, Ng.Rig.Right };

    // --- For what is carried ---

    /// <summary>Whether a hand is in the bag or right above it.</summary>
    internal bool Holds(Hand hand) => Holds(hand, 0.07f, 0.14f);
    bool Holds(Hand hand, float beside, float above) {
      if (!visible || !hand.Present || Ng.Rig.Desktop) return false;
      var at = root.InverseTransformPoint(hand.Grip.position);
      return Mathf.Abs(at.x) < Wide / 2 + beside && Mathf.Abs(at.z) < Deep / 2 + beside && at.y > -0.04f && at.y < High + above;
    }

    /// <summary>A card on its way out does not count as touched any more, but it can go back where it came from.</summary>
    internal bool Catches(Hand hand) => visible && hand.Held == thing && hand.Points && thing.Meets(hand.Ray, out var away) && (hand.Touching == null || hand.Touching.Layer == 0 && away < Vector3.Distance(hand.Ray.origin, hand.TouchPoint));

    /// <summary>The half of the bag a hand is over: left to copy, right to move.</summary>
    internal Intent IntentAt(Hand hand) {
      var over = Holds(hand) ? hand.Grip.position : thing.Meets(hand.Ray, out var away) ? hand.Ray.GetPoint(away) : hand.TouchPoint;
      var at = root.InverseTransformPoint(over);
      return thing.Decide(at.x) == 0 ? Intent.Copy : Intent.Move;
    }

    public void Dispose() {
      Ng.Bag.Changed -= Changed;
      Ng.Rig.ModeChanged -= Forget;
      Ng.Pointing.Remove(thing);
      board.Dispose();
      content.Dispose();
      foreach (var boxes in new[] { body, inner, wall, cards }) boxes.Dispose();
      if (root) UnityEngine.Object.Destroy(root.gameObject);
    }

    /// <summary>What hands meet: the cards, and the crate around them.</summary>
    sealed class Thing : Pointable, IDropTarget, INamed {
      readonly BagView bag;
      /// <summary>0 left, 1 right. Changes a little later than the middle, so that it does not flicker there.</summary>
      public int Side { get; private set; }

      public Thing(BagView bag) => this.bag = bag;

      public string DropFolder => bag.visible ? "" : null;
      public void DropHint(bool over) => bag.hinted = over;
      public int Decide(float x) {
        if (Mathf.Abs(x) > 0.02f) Side = x < 0 ? 0 : 1;
        return Side;
      }

      static bool Carries(Hand hand) => Ng.Carry != null && Ng.Carry.Carries(hand);

      int CardAt(Ray ray, out float distance) {
        var found = bag.cards.Meets(ray, out distance);
        return found >= 0 && found < bag.shown.Count && bag.shown[found].GoalSize > 0 ? found : -1;
      }

      public override bool Meets(Ray ray, out float distance) {
        distance = float.PositiveInfinity;
        return bag.noticed && Hit(ray, out distance);
      }

      public bool Hit(Ray ray, out float distance) {
        if (CardAt(ray, out distance) >= 0) return true;
        if (bag.body.Meets(ray, out distance) < 0) return false;
        // A hand that hangs beside the hips begins its ray in here. It still wants to point at the room.
        return distance > 0.001f || Ng.Carry is Carry { Any: true } || bag.CrateComes();
      }

      public override void Hover(Hand hand, Vector3 at) {
        var card = Carries(hand) ? -1 : CardAt(hand.Ray, out _);
        bag.Over(card < 0 ? null : bag.shown[card].Item.Entry.Path);
      }
      public override void Leave(Hand hand) => bag.Over(null);

      public override void Release(Hand hand, bool inside) {
        if (!inside) return;
        var card = CardAt(hand.Ray, out _);
        var path = card < 0 ? null : bag.shown[card].Item.Entry.Path;
        bag.Pick(path == bag.picked ? null : path);
      }

      int Closest(Vector3 hand, out float distance) {
        var found = -1;
        distance = float.PositiveInfinity;
        for (var i = 0; i < bag.shown.Count; i++) {
          if (bag.shown[i].GoalSize == 0) continue;
          var away = Vector3.Distance(hand, bag.cards.Point(i, new Vector3(0, 0.6f, 0))) - 0.02f;
          if (away < distance) (found, distance) = (i, away);
        }
        return found;
      }

      /// <summary>The card a hand takes: the one closest to the palm or the fingers. In the middle of the bag it need not be exact, at the rim the bag itself is meant.</summary>
      int Within(Hand hand) {
        var palm = Closest(hand.Grip.position, out var away);
        var tip = Closest(hand.Aim.position + hand.Aim.forward * 0.03f, out var tipAway);
        if (tipAway < away) (palm, away) = (tip, tipAway);
        var at = bag.root.InverseTransformPoint(hand.Grip.position);
        var inside = Mathf.Abs(at.x) < Wide / 2 - 0.02f && Mathf.Abs(at.z) < Deep / 2 - 0.02f;
        return away < (inside ? 0.12f : 0.055f) ? palm : -1;
      }

      /// <summary>A hand beside the bag that points at something else, such as the crate the other hand holds already, and a user who looks elsewhere.</summary>
      bool MeansOther(Hand hand) {
        if (hand.Touching == null || hand.Touching == this || hand.Touching == bag.board || bag.Holds(hand, 0, 0.03f)) return false;
        return hand.Touching == Ng.Rig.Other(hand).Held || FromGaze(bag.root.position) > WatchAngle;
      }

      public override float Distance(Vector3 hand) {
        Closest(hand, out var card);
        var at = bag.root.InverseTransformPoint(hand);
        var outside = new Vector3(Mathf.Max(0, Mathf.Abs(at.x) - Wide / 2), Mathf.Max(0, Mathf.Abs(at.y - High / 2) - High / 2), Mathf.Max(0, Mathf.Abs(at.z) - Deep / 2)).magnitude;
        return Mathf.Max(0, Mathf.Min(card, outside + 0.03f));
      }

      public override bool Grab(Hand hand, bool near) {
        if (near && MeansOther(hand)) return false;
        var card = near ? Within(hand) : CardAt(hand.Ray, out _);
        if (card >= 0 && Ng.Carry is Carry carry && !carry.Carries(hand)) {
          var item = bag.shown[card].Item;
          var from = new Pose(bag.cards.Point(card, new Vector3(0, 0.5f, 0)), bag.root.rotation * bag.shown[card].Turn);
          carry.Begin(hand, new[] { item.Entry }, new[] { item }, from);
          bag.carried.Add(item.Entry.Path);
          bag.Over(null);
          bag.Arrange();
          return true;
        }
        if (bag.holder != null) return false;
        bag.holder = hand;
        bag.heldAt = hand.Anchor.InverseTransformPoint(bag.root.position);
        return true;
      }

      public override void Hold(Hand hand) {
        if (hand != bag.holder) return;
        var room = Ng.Rig.Room;
        var goal = room.InverseTransformPoint(hand.Anchor.TransformPoint(bag.heldAt));
        var delta = goal - bag.root.localPosition;
        var turn = Ng.Rig.Desktop ? Quaternion.Inverse(room.rotation) * Ng.Rig.Head.rotation : Quaternion.Euler(0, bag.yaw + Angle * (Ng.Settings.LeftHanded ? -1 : 1), 0);
        var to = bag.moved + Quaternion.Inverse(turn) * delta;
        // Never out of reach, never in the face.
        bag.moved = new Vector3(Mathf.Clamp(to.x, -0.9f, 0.9f), Mathf.Clamp(to.y, -0.35f, 0.25f), Mathf.Clamp(to.z, -0.15f, 0.5f));
        // It turns towards the user wherever they put it.
        if (!Ng.Rig.Desktop) bag.turned = Mathf.Atan2(bag.moved.x, Away + bag.moved.z) * Mathf.Rad2Deg;
      }

      public override void Drop(Hand hand) {
        if (hand == bag.holder) bag.holder = null;
      }

      /// <summary>Leafs through what does not fit in, three cards at a time.</summary>
      public override bool Scroll(Hand hand, float amount) {
        var side = bag.root.InverseTransformPoint(hand.TouchPoint).x < 0 ? 0 : 1;
        if (bag.sides[side].Count <= PerSide) return false;
        rolled += amount * (hand.Wheel != 0 ? 1 : 0.5f);
        var rows = (int)rolled;
        if (rows == 0) return true;
        rolled -= rows;
        var before = bag.first[side];
        bag.first[side] = Mathf.Clamp(before - rows * Across, 0, bag.LastFirst(side));
        if (bag.first[side] == before) return true;
        hand.Buzz(0.15f, 0.01f);
        bag.Arrange();
        bag.board.Reread();
        return true;
      }
      float rolled;

      public void Names(Action<string, Vector3> tell) {
        for (var i = 0; i < bag.shown.Count; i++) if (bag.shown[i].GoalSize > 0) tell(bag.shown[i].Item.Entry.Name, bag.cards.Point(i, new Vector3(0, 0.6f, -0.5f)));
        tell("DataBag: kopieren", bag.root.TransformPoint(-SideMiddle, 0.03f, 0));
        tell("DataBag: verschieben", bag.root.TransformPoint(SideMiddle, 0.03f, 0));
        tell("DataBag-Rand", bag.root.TransformPoint(0, 0.03f, -Deep / 2));
      }
      public override string ToString() => "DataBag";
    }
  }
}
