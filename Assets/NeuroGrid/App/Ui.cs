using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  public enum Spot { Front, Left, Right, Hand }

  /// <summary>A button as the simulation sees it.</summary>
  public struct BoardButton {
    public string Text;
    public Vector3 At;
    public bool Enabled, On;
    public Board Board;
  }

  /// <summary>What all boards have in common: sizes, where they stand and in which order they are drawn.</summary>
  public static class Ui {
    /// <summary>Heights of letters in metres. At one metre a line of Small is 1.3 degrees high, one of Size 1.6.</summary>
    public const float Small = 0.0185f, Size = 0.0225f, Big = 0.029f, Huge = 0.046f;
    /// <summary>Space around the content of a board, between its parts, and the usual height of a button.</summary>
    public const float Pad = 0.026f, Gap = 0.01f, Row = 0.056f;

    const float Reach = 0.95f, HandReach = 0.62f, SideAngle = 50, LowerFront = 0.1f, LowerSide = 0.16f, LowestEdge = 0.35f;

    /// <summary>Boards up to Standing belong to the room and are hidden by what is nearer. How dark all others get while a question waits for its answer.</summary>
    internal const int Standing = 5, Question = 20, Note = 30;
    const int OrderStanding = -90;
    const float Dimmed = 0.3f, DimRate = 6;

    static readonly List<Board> boards = new List<Board>();
    static readonly Comparison<Board> farFirst = (a, b) => a.Layer != b.Layer ? a.Layer.CompareTo(b.Layer) : b.Away.CompareTo(a.Away);
    static bool listening, english;

    /// <summary>All boards that are shown.</summary>
    public static IReadOnlyList<Board> Boards => boards;

    /// <summary>Everything that can be pressed at the moment. Makes a new list, meant for the simulation.</summary>
    public static List<BoardButton> Buttons {
      get {
        var all = new List<BoardButton>();
        foreach (var board in boards) board.AddButtons(all);
        return all;
      }
    }

    internal static void Enter(Board board) {
      if (!boards.Contains(board)) boards.Add(board);
      if (listening) return;
      listening = true;
      english = L.English;
      Heart.Beat += Tick;
    }
    internal static void Leave(Board board) => boards.Remove(board);

    static void Tick(float dt) {
      if (english != L.English) {
        english = L.English;
        foreach (var board in boards) board.Reread();
      }
      var eye = Look.Eye;
      var asked = false;
      foreach (var board in boards) asked |= board.Level >= Question && board.Level < Note;
      // Boards may close themselves or others meanwhile.
      for (var i = boards.Count - 1; i >= 0; i--) {
        if (i >= boards.Count) continue;
        var board = boards[i];
        // At the end the scene goes before those who own the boards.
        if (!board.At) {
          boards.RemoveAt(i);
          continue;
        }
        board.Dim(asked && board.Level < Question ? Dimmed : 1, dt * DimRate);
        if (eye != null) board.Away = (board.At.position - eye.position).sqrMagnitude;
        board.Tick(Mathf.Min(dt, 0.05f));
      }
      if (boards.Count > 1) SortBoards();
      for (var i = 0; i < boards.Count; i++) boards[i].SetOrder((boards[i].Level <= Standing ? OrderStanding : Look.Order.Boards) + i * Board.Orders);
    }

    /// <summary>List.Sort is not used because it would forget the order of equal ones, and boards would flicker.</summary>
    static void SortBoards() {
      for (var i = 1; i < boards.Count; i++) {
        var one = boards[i];
        var k = i;
        for (; k > 0 && farFirst(boards[k - 1], one) > 0; k--) boards[k] = boards[k - 1];
        boards[k] = one;
      }
    }

    /// <summary>
    /// Stands a board where the user sees it well, for their height and the direction they look in now. It stays there relative to their room
    /// and does not follow the head. What stood in front before makes room for a new front board, at the sides the new one looks for a free place.
    /// Front boards may cover each other when `over`.
    /// </summary>
    public static void Place(Board board, Spot spot = Spot.Front, bool over = false) {
      var eye = Look.Eye;
      if (eye == null) return;
      var rig = Ng.Rig;
      if (rig != null && board.At.parent != rig.Room) board.At.SetParent(rig.Room, true);
      board.Fit();
      var forward = eye.forward;
      if (Mathf.Abs(forward.y) > 0.95f) forward = eye.up * -Mathf.Sign(forward.y);
      var yaw = rig?.Yaw ?? Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
      var floor = rig != null ? rig.Room.position.y : 0;
      var leftHanded = Ng.Store != null && Ng.Settings.LeftHanded;

      if (spot == Spot.Hand && rig?.Off is { Present: true } hand) {
        // Beside and above the hand, so that neither covers the other.
        var inward = Quaternion.Euler(0, yaw, 0) * Vector3.right * (hand.Left ? 1 : -1);
        var near = hand.Grip.position + Vector3.up * (board.Height / 2 + 0.05f) + inward * (board.Width / 2 - 0.05f);
        var way = near - eye.position;
        Stand(board, eye.position + way.normalized * Mathf.Max(way.magnitude, HandReach), eye.position);
        return;
      }
      // Without a second hand the board stands where that would be.
      if (spot == Spot.Hand) spot = leftHanded ? Spot.Right : Spot.Left;
      // On a screen nobody turns their head for a board, so it stands far enough away to fit in beside the front one.
      var desktop = rig is { Desktop: true };
      var half = Half(board, desktop);
      var side = Mathf.Max(SideAngle, 30 + half);
      if (desktop) side = Mathf.Atan(Mathf.Tan(rig.Camera.fieldOfView / 2 * Mathf.Deg2Rad) * rig.Camera.aspect) * Mathf.Rad2Deg - half - 1;
      if (spot != Spot.Front) {
        side *= spot == Spot.Left ? -1 : 1;
        StandAt(over ? side : Free(board, yaw, side, half, eye.position), LowerSide, board);
        return;
      }
      var angle = 0f;
      if (!over) {
        // On the side of the pointing hand, as the HUD is on the other one.
        var way = leftHanded ? -1 : 1;
        for (var i = boards.Count - 1; i >= 0; i--) {
          var other = boards[i];
          if (other == board || other.Level != board.Level || !Meet(other, yaw, half, eye.position)) continue;
          var others = Half(other, desktop);
          // On a screen both have to fit in beside each other.
          if (desktop && angle == 0) angle = -way * (others + 1);
          StandAt(Free(other, yaw, desktop ? way * (half + 1) : way * (half + others + 2), others, eye.position, board), LowerFront, other);
        }
      }
      StandAt(angle, LowerFront, board);

      void StandAt(float angle, float lower, Board board) {
        var height = Mathf.Max(eye.position.y - lower, floor + LowestEdge + board.Height / 2);
        var to = Quaternion.Euler(0, yaw + angle, 0) * Vector3.forward * Away(board, desktop);
        Stand(board, new Vector3(eye.position.x + to.x, height, eye.position.z + to.z), eye.position);
      }
    }

    static float Away(Board board, bool desktop) => Mathf.Max(Reach, board.Width * 1.05f) * (desktop ? 1.35f : 1);
    static float Half(Board board, bool desktop) => Mathf.Atan2(board.Width / 2, Away(board, desktop)) * Mathf.Rad2Deg;

    static void Stand(Board board, Vector3 at, Vector3 eye) => board.At.SetPositionAndRotation(at, Quaternion.LookRotation(at - eye, Vector3.up));

    /// <summary>Whether it stands where something `half` as wide as given would be, seen from the user. Those in the back or far away do not matter.</summary>
    static bool Meet(Board other, float yaw, float half, Vector3 eye) {
      var to = other.At.position - eye;
      var flat = new Vector2(to.x, to.z).magnitude;
      if (flat > 2.5f || flat < 0.1f) return false;
      return Mathf.Abs(Mathf.DeltaAngle(yaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg)) < half + Mathf.Atan2(other.Width / 2, flat) * Mathf.Rad2Deg + 1;
    }

    /// <summary>The nearest angle to the wanted one, away from the front, where no other board stands. `but` is about to move.</summary>
    static float Free(Board board, float yaw, float wanted, float half, Vector3 eye, Board but = null) {
      for (var angle = wanted; Mathf.Abs(angle) <= 125; angle += 8 * Mathf.Sign(wanted)) {
        var free = true;
        foreach (var other in boards) free &= other == board || other == but || other.Level != board.Level || !Meet(other, yaw + angle, half, eye);
        if (free) return angle;
      }
      return wanted;
    }

    static int asked;
    /// <summary>The user opened a menu. With more than two nobody finds their way, so the one that waits longest goes. Where the user put one it stays.</summary>
    internal static void Opened(Board board) {
      board.Asked = ++asked;
      Board oldest = null;
      var count = 0;
      foreach (var other in boards) {
        if (other == board || other.Asked == 0) continue;
        count++;
        if (oldest == null || other.Asked < oldest.Asked) oldest = other;
      }
      if (count > 1) oldest.Close();
    }
  }

  /// <summary>
  /// A board of dark glass with a title and parts below each other. Metres everywhere. Create it once and show or hide it.
  /// Every text can be a function; it is asked again when the language changes, on Reread, and four times a second if the board is Live.
  /// The hand moves it by the grip anywhere, or by the trigger on the title or the bar below.
  /// </summary>
  public sealed class Board : Pointable, IDisposable {
    /// <summary>Glass, pictures, letters.</summary>
    internal const int Orders = 3;
    const float HeadHeight = 0.058f, BarBelow = 0.026f, BarHeight = 0.012f, BarWidth = 0.2f, FadeRate = 14, RestSeconds = 0.35f, LiveSeconds = 0.25f, NearEdge = 0.07f;
    static readonly int Fade = Shader.PropertyToID("_Fade"), Bright = Shader.PropertyToID("_Bright");
    static Material glass, standing;

    struct Pointer {
      public Hand Hand;
      public Piece Over, Down;
      public Vector2 At;
      public bool Moving;
      /// <summary>How far away and beside the ray the board was when it was taken.</summary>
      public float Far;
      public Vector3 Beside;
    }

    public readonly Transform At;
    /// <summary>Everything below the title, from top to bottom.</summary>
    public readonly Stack Body;
    /// <summary>Beside the title, for a few small buttons.</summary>
    public readonly Stack Head;
    public Func<string> Title;
    public Icon Icon;
    /// <summary>Colour of the edge and of what is active.</summary>
    public Color Tint = Look.Cyan;
    /// <summary>Texts are asked again four times a second.</summary>
    public bool Live;
    public bool Movable = true;
    /// <summary>Without glass, title and edge, for things that draw themselves, such as a wheel.</summary>
    public readonly bool Bare;
    /// <summary>5 for what stands in the room and may be hidden by what is nearer, 10 for menus, 20 for dialogs.</summary>
    public int Level {
      get => level;
      set {
        level = value;
        var stands = level <= Ui.Standing;
        if (stands && standing == null) {
          standing = Look.Material("Board");
          standing.SetFloat("_Test", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
          // So that its own letters, which lie on it, are not hidden by it.
          standing.SetFloat("_Back", 1);
        }
        plate.sharedMaterial = stands ? standing : glass;
        foreach (var each in letters) each.Over(!stands);
      }
    }
    int level = 10;
    public override int Layer => level <= Ui.Standing ? 0 : level;
    /// <summary>The user closed it with the cross. It is hidden already.</summary>
    public event Action Closed;
    public bool Shown { get; private set; }
    public float Width { get; private set; }
    public float Height { get; private set; }

    internal float Away;
    /// <summary>When the user opened it as a menu, 0 if it came by itself or the user put it somewhere.</summary>
    internal int Asked;
    readonly float fixedHeight;
    readonly bool closable;
    readonly Paint paint;
    readonly MeshRenderer plate;
    readonly MaterialPropertyBlock look = new MaterialPropertyBlock();
    readonly List<Letters> letters = new List<Letters>();
    readonly List<MeshRenderer> pictures = new List<MeshRenderer>();
    readonly Pointer[] pointers = new Pointer[2];
    readonly Letters title;
    readonly Button cross;
    readonly Stack head;
    int order = -1;
    float fade, bright = 1, rest, wait, grabHeat;
    bool added, stale = true, unfit = true;
    Hand holder;
    Vector3 held;

    public Board(string title, float width, float height = 0, bool closable = true, bool bare = false) : this(title == null ? null : () => title, width, height, closable, bare) { }
    /// <summary>`height` 0 lets the content decide. Without title and cross there is no head.</summary>
    public Board(Func<string> title, float width, float height = 0, bool closable = true, bool bare = false) {
      (Title, Width, fixedHeight, Height, this.closable, Bare) = (title, width, height, height, closable, bare);
      paint = new Paint(bare);
      At = new GameObject("Tafel").transform;
      var thing = new GameObject("Glas", typeof(MeshFilter), typeof(MeshRenderer));
      thing.transform.SetParent(At, false);
      thing.GetComponent<MeshFilter>().sharedMesh = paint.Mesh;
      plate = thing.GetComponent<MeshRenderer>();
      plate.sharedMaterial = glass != null ? glass : glass = Look.Material("Board");
      plate.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
      Body = new Stack(false) { Board = this };
      if (title != null || closable) {
        head = new Stack(true) { Board = this, Height = 0.042f };
        head.Add(new Gap());
        Head = head.Add(new Stack(true) { Tight = true });
        if (closable) cross = head.Add(new Button(Icon.Cross, (Func<string>)null, Close) { Width = 0.042f, Quiet = true, Name = () => L.T("Schließen", "Close") });
        this.title = NewLetters();
      }
      At.gameObject.SetActive(false);
    }

    // --- Shown or not ---

    public void Show(bool shown) {
      if (shown == Shown) return;
      Shown = shown;
      if (shown) {
        Ui.Enter(this);
        rest = RestSeconds;
        fade = Look.Reduced ? 1 : 0;
        Reread();
        ShowFade();
        At.gameObject.SetActive(true);
      } else {
        Ui.Leave(this);
        if (added) Ng.Pointing.Remove(this);
        added = false;
        holder = null;
        for (var i = 0; i < 2; i++) {
          pointers[i].Down?.Cancel();
          pointers[i].Over?.SetHot(false);
          pointers[i] = default;
        }
        Asked = 0;
        At.gameObject.SetActive(false);
      }
    }

    /// <summary>As the cross does it.</summary>
    internal void Close() {
      Show(false);
      Closed?.Invoke();
    }

    /// <summary>Shows it at a good place. Boards that are shown already only move if they are out of sight.</summary>
    public void Show(Spot spot) {
      var stays = Shown && Look.Eye is { } eye && Vector3.Angle(eye.forward, At.position - eye.position) < 45 && Vector3.Distance(eye.position, At.position) < 1.8f;
      Show(true);
      if (closable && Level == 10) Ui.Opened(this);
      if (!stays) Ui.Place(this, spot);
    }

    /// <summary>Goes on where another one stands, which disappears.</summary>
    internal void Replace(Board other) {
      var at = other.At;
      other.Show(false);
      Show(true);
      if (closable && Level == 10) Ui.Opened(this);
      At.SetParent(at.parent, true);
      At.SetPositionAndRotation(at.position, at.rotation);
    }

    public void Dispose() {
      Show(false);
      Body.Clear();
      UnityEngine.Object.Destroy(paint.Mesh);
      UnityEngine.Object.Destroy(At.gameObject);
    }

    /// <summary>After parts were added, removed or changed their size. Happens by itself for everything the parts offer.</summary>
    public void Refit() => unfit = stale = true;
    public void Repaint() => stale = true;
    /// <summary>For a short time nothing can be pressed, because other buttons took the place of the old ones and a second pull must not hit them.</summary>
    public void Rest() => rest = RestSeconds;

    /// <summary>Asks for all texts again.</summary>
    public void Reread() {
      Body.Reread();
      head?.Reread();
      Refit();
    }

    // --- Layout ---

    /// <summary>Lays everything out now, for those who need Width and Height at once.</summary>
    public void Fit() {
      if (!unfit) return;
      Body.ReadFirst();
      head?.ReadFirst();
      unfit = false;
      var pad = Bare ? 0 : Ui.Pad;
      var top = head != null ? HeadHeight : 0;
      var inside = Width - 2 * pad;
      Height = fixedHeight > 0 ? fixedHeight : Body.WantedHeight(inside) + 2 * pad + top;
      if (head != null) {
        var (left, right) = (-Width / 2 + pad, Width / 2 - pad * 0.6f);
        head.Arrange(new Rect(left, Height / 2 - top - 0.002f, right - left, 0.042f));
        var from = left + (Icon == Icon.None ? 0 : 0.044f);
        var room = Head.Area.width > 0 ? Head.Area.xMin - from : right - from - 0.05f;
        title.Put(new Rect(from, head.Area.yMin, room, head.Area.height), Look.Fit(Title?.Invoke(), room, Ui.Big), Ui.Big, Look.White, Side.Left);
      }
      Body.Arrange(new Rect(-Width / 2 + pad, -Height / 2 + pad, inside, Height - 2 * pad - top));
    }

    public void SetWidth(float width) {
      if (width == Width) return;
      Width = width;
      Refit();
    }

    // --- One frame ---

    internal void Tick(float dt) {
      if (!added && Ng.Pointing != null) {
        Ng.Pointing.Add(this);
        added = true;
      }
      rest -= dt;
      if (Live && (wait -= dt) <= 0) {
        wait = LiveSeconds;
        Body.Reread();
        head?.Reread();
        if (title != null && Title != null && !unfit) title.Say(Look.Fit(Title(), title.Area.width, Ui.Big));
      }
      if (fade < 1) {
        fade = Mathf.Min(1, fade + dt * FadeRate / 2);
        ShowFade();
      }
      Body.Tick(dt);
      head?.Tick(dt);
      if (!Shown) return;
      var hot = holder != null || pointers[0].Moving || pointers[1].Moving || Movable && (OnBar(pointers[0]) || OnBar(pointers[1]));
      var heat = Mathf.MoveTowards(grabHeat, hot ? 1 : 0, dt * 8);
      if (heat != grabHeat) stale = true;
      grabHeat = heat;
      Fit();
      if (stale) Draw();
    }

    /// <summary>Lets it step back behind a question.</summary>
    internal void Dim(float to, float most) {
      if (to == bright) return;
      bright = Mathf.MoveTowards(bright, to, most);
      ShowFade();
    }

    void ShowFade() {
      look.SetFloat(Fade, fade);
      look.SetFloat(Bright, bright);
      plate.SetPropertyBlock(look);
      foreach (var each in letters) each.Fade(fade * bright);
      look.SetFloat(Fade, fade * bright);
      foreach (var picture in pictures) picture.SetPropertyBlock(look);
      At.localScale = Vector3.one * Mathf.Lerp(0.94f, 1, 1 - (1 - fade) * (1 - fade));
    }

    void Draw() {
      stale = false;
      paint.Begin();
      if (!Bare) {
        var all = new Rect(-Width / 2, -Height / 2, Width, Height);
        paint.Glass(all, Tint);
        if (head != null) {
          var line = Height / 2 - HeadHeight - 0.004f;
          if (Icon != Icon.None) paint.Icon(new Rect(-Width / 2 + Ui.Pad - 0.004f, head.Area.y + 0.002f, 0.038f, 0.038f), Icon, Tint, 0.5f);
          paint.Line(-Width / 2 + Ui.Pad, Width / 2 - Ui.Pad, line, Look.Of(Tint, 0.4f));
        }
        if (Movable) {
          var bar = new Rect(-BarWidth / 2 * (1 + grabHeat * 0.15f), -Height / 2 - BarBelow - BarHeight / 2, BarWidth * (1 + grabHeat * 0.15f), BarHeight);
          paint.Plate(bar, BarHeight / 2, Look.Of(Color.Lerp(Look.Quiet, Tint, grabHeat), 0.45f + 0.5f * grabHeat), default, 0, grabHeat);
        }
      }
      head?.Paint(paint);
      Body.Paint(paint);
      paint.End();
    }

    internal void SetOrder(int value) {
      if (value == order) return;
      order = value;
      plate.sortingOrder = value;
      foreach (var picture in pictures) picture.sortingOrder = value + 1;
      foreach (var each in letters) each.SetOrder(value + 2);
    }

    internal Letters NewLetters() {
      var made = new Letters(At);
      if (level <= Ui.Standing) made.Over(false);
      made.SetOrder(order + 2);
      made.Fade(fade * bright);
      letters.Add(made);
      return made;
    }
    internal void Drop(Letters one) {
      if (letters.Remove(one)) one.Dispose();
    }

    internal MeshRenderer NewPicture(Material material) {
      var renderer = Shapes.Show("Bild", Shapes.Board(), material, At, order + 1);
      renderer.SetPropertyBlock(look);
      pictures.Add(renderer);
      return renderer;
    }
    internal void Drop(MeshRenderer picture) {
      if (pictures.Remove(picture)) UnityEngine.Object.Destroy(picture.gameObject);
    }

    // --- Hands ---

    /// <summary>A place on the board, from its middle.</summary>
    public Vector2 Spot(Vector3 world) => At.InverseTransformPoint(world);

    public override bool Meets(Ray ray, out float distance) {
      distance = float.PositiveInfinity;
      if (!Shown || !new Plane(At.forward, At.position).Raycast(ray, out var away)) return false;
      var at = Spot(ray.GetPoint(away));
      var below = Movable && !Bare ? BarBelow + BarHeight * 2 : 0;
      if (Mathf.Abs(at.x) > Width / 2 || at.y > Height / 2 || at.y < -Height / 2 - below) return false;
      distance = away;
      return true;
    }

    static int Index(Hand hand) => hand.Left ? 0 : 1;

    bool OnBar(in Pointer pointer) => pointer.Hand != null && pointer.Over == null && !Bare && (pointer.At.y < -Height / 2 || head != null && pointer.At.y > Height / 2 - HeadHeight);

    public override void Hover(Hand hand, Vector3 at) {
      ref var pointer = ref pointers[Index(hand)];
      pointer.Hand = hand;
      pointer.At = Spot(at);
      var over = pointer.At.y < -Height / 2 ? null : head?.Find(pointer.At) ?? Body.Find(pointer.At);
      if (over != pointer.Over) {
        var before = pointer.Over;
        pointer.Over = over;
        if (before != null && !IsOver(before)) before.SetHot(false);
        if (over != null) {
          over.SetHot(true);
          if (over.Clickable && pointer.Down == null && rest <= 0) {
            hand.Buzz(0.12f, 0.01f);
            Ng.Sound?.Play(Cue.Hover, at);
          }
        }
      }
      over?.Hover(pointer.At);
    }

    bool IsOver(Piece piece) => pointers[0].Over == piece || pointers[1].Over == piece;

    public override void Leave(Hand hand) {
      ref var pointer = ref pointers[Index(hand)];
      var over = pointer.Over;
      pointer.Over = null;
      if (pointer.Down == null && !pointer.Moving) pointer.Hand = null;
      pointer.At = new Vector2(float.PositiveInfinity, 0);
      if (over != null && !IsOver(over)) over.SetHot(false);
    }

    public override void Press(Hand hand, Vector3 at) {
      Hover(hand, at);
      ref var pointer = ref pointers[Index(hand)];
      if (Movable && OnBar(pointer)) {
        var ray = hand.Ray;
        pointer.Moving = true;
        pointer.Far = Vector3.Dot(at - ray.origin, ray.direction);
        pointer.Beside = At.position - ray.GetPoint(pointer.Far);
        hand.Buzz(0.3f, 0.02f);
        return;
      }
      if (rest > 0 || pointer.Over is not { Clickable: true } over) return;
      pointer.Down = over;
      hand.Buzz(0.35f, 0.02f);
      over.Press(pointer.At);
    }

    public override void Drag(Hand hand, Ray ray) {
      ref var pointer = ref pointers[Index(hand)];
      if (pointer.Moving) {
        MoveTo(ray.GetPoint(pointer.Far) + pointer.Beside);
        return;
      }
      if (pointer.Down?.Board == this && new Plane(At.forward, At.position).Raycast(ray, out var away)) pointer.Down.Drag(Spot(ray.GetPoint(away)));
    }

    public override void Release(Hand hand, bool inside) {
      ref var pointer = ref pointers[Index(hand)];
      var down = pointer.Down;
      var clicked = inside && down?.Board == this && pointer.Over == down;
      (pointer.Down, pointer.Moving) = (null, false);
      // Last, because it may close the board or replace everything on it.
      if (down == null) return;
      if (clicked && down.Usable) down.Click(pointer.At);
      else down.Cancel();
    }

    public override bool Scroll(Hand hand, float amount) {
      ref var pointer = ref pointers[Index(hand)];
      // One notch of a mouse wheel is worth three rows.
      if (hand.Wheel != 0) amount *= 3;
      return pointer.Over != null && pointer.Over.Scroll(amount) || Body.Scroll(amount);
    }

    /// <summary>Hands take it by its lower edge.</summary>
    public override float Distance(Vector3 hand) {
      if (!Shown || !Movable) return float.PositiveInfinity;
      var at = At.InverseTransformPoint(hand);
      var away = new Vector3(Mathf.Max(0, Mathf.Abs(at.x) - Width / 2), at.y + Height / 2 + BarBelow, at.z).magnitude;
      return away < NearEdge ? away : float.PositiveInfinity;
    }

    public override bool Grab(Hand hand, bool near) {
      if (!Movable || holder != null) return false;
      holder = hand;
      held = hand.Anchor.InverseTransformPoint(At.position);
      return true;
    }
    public override void Hold(Hand hand) {
      if (hand == holder) MoveTo(hand.Anchor.TransformPoint(held));
    }
    public override void Drop(Hand hand) {
      if (hand == holder) holder = null;
    }

    /// <summary>Always turned to the user, or it could end up where nobody can read it.</summary>
    void MoveTo(Vector3 at) {
      if (Look.Eye is not { } eye) return;
      var way = at - eye.position;
      if (way.magnitude < 0.25f) return;
      Asked = 0;
      At.SetPositionAndRotation(at, Quaternion.LookRotation(way, Vector3.up));
    }

    // --- For the simulation ---

    public List<BoardButton> Buttons {
      get {
        var all = new List<BoardButton>();
        AddButtons(all);
        return all;
      }
    }
    internal void AddButtons(List<BoardButton> all) {
      Fit();
      head?.AddButtons(all);
      Body.AddButtons(all);
    }
    internal BoardButton Named(string text, Vector2 at, bool enabled, bool on) => new BoardButton { Text = text, At = At.TransformPoint(at), Enabled = enabled && rest <= 0, On = on, Board = this };
  }
}
