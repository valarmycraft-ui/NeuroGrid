using System;
using System.Collections.Generic;
using System.Linq;
using NeuroGrid.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NeuroGrid.App {
  /// <summary>
  /// The HUD, and which button of the hands and which key does what. In VR the board comes with the free hand when its palm is turned to the eyes, or
  /// stands beside the user after a press of a button, so that nobody has to hold up an arm and one hand is enough. On a screen it belongs to the picture,
  /// together with a narrow bar at the lower edge. Boot creates it last of all parts, as it knows the others.
  ///
  /// Pointing hand: primary = wheel, secondary = closes what is open, or else leads one level up. Other hand: primary = HUD, secondary = DataBag. The user can
  /// put the wheel on another one of the four, see HudKeys. Menu = hub, a click of either stick = HUD.
  /// </summary>
  public sealed class Hud : IHud, IDisposable {
    enum Stance { Hidden, Hand, Placed, Screen }

    /// <summary>The board is made for one metre. Nearer it is smaller, so that it looks the same.</summary>
    const float HandScale = 0.56f, PlacedScale = 0.58f, PlacedFar = 0.62f, PlacedAngle = 33;
    /// <summary>How far the palm has to look at the eyes, and the eyes at the palm. Harder to begin with than to keep.</summary>
    const float PalmOn = 0.72f, PalmOff = 0.45f, GazeOn = 28, GazeOff = 48, PalmFar = 0.75f, PalmNear = 0.18f, OnSeconds = 0.18f, OffSeconds = 0.35f;
    const float FollowRate = 18, AwayDegrees = 75, AwayDistance = 1.6f, ScreenFar = 0.95f, ScreenMargin = 0.02f, TutorialWait = 1.5f, StickPushed = 0.4f, AloneSeconds = 1;

    readonly Commands commands;
    readonly Wheel wheel;
    readonly HudBoard board;
    readonly HudBar bar;
    readonly SettingsBoard settings;
    readonly Tutorial tutorial;
    readonly HudSigns signs;
    readonly Transform holder = new GameObject("HUD").transform, barHolder = new GameObject("Leiste").transform;
    readonly Hotkey space = new Hotkey("space");
    readonly Func<bool> spaceHeld;
    readonly Func<bool>[] wheelHeld;
    /// <summary>What the user meant when the board was open the last time.</summary>
    IReadOnlyList<Entry> knownMeant;
    string room;
    Stance stance;
    float palm, sinceStart, aspect, alone;
    /// <summary>The boards the user opened, and when, also after they were moved.</summary>
    readonly Dictionary<Board, int> opened = new Dictionary<Board, int>();
    /// <summary>Where it was put last. If it is elsewhere, the user took it.</summary>
    Vector3 put;
    bool kept, tutorialDue;
    /// <summary>Sent away while the palm still looks at the eyes. It only comes again after the hand has turned.</summary>
    bool dismissed;

    public Hud() {
      commands = new Commands(this);
      wheel = new Wheel(commands);
      board = new HudBoard(commands);
      bar = new HudBar(commands, () => OpenWheel(Pointing));
      settings = new SettingsBoard();
      tutorial = new Tutorial(this);
      signs = new HudSigns();
      HudKeys.Load();
      board.Board.At.SetParent(holder, false);
      bar.Board.At.SetParent(barHolder, false);
      spaceHeld = () => space.Held(Keyboard.current);
      wheelHeld = new Func<bool>[] { () => HudKeys.Held(HudKey.Wheel, Ng.Rig.Left), () => HudKeys.Held(HudKey.Wheel, Ng.Rig.Right) };
      Ng.Rig.ModeChanged += Rearrange;
      commands.Changed += signs.Say;
      room = Ng.Rooms?.Path;
      if (Ng.Rooms != null) Ng.Rooms.Changed += ChangeRoom;
      Rearrange();
      // Tests of other parts must not begin with a lesson.
      tutorialDue = !Ng.Settings.TutorialDone && !Simulation.Active;

      Simulation.On("hud", line => {
        Show((bool?)line["shown"] ?? true);
        if (line["group"] is { } group) board.Group = (int)group;
      });
      Simulation.On("wheel", line => OpenWheel((string)line["hand"] == "left" ? Ng.Rig.Left : (string)line["hand"] == "right" ? Ng.Rig.Right : Pointing));
      Simulation.On("wheel-button", line => HudKeys.Choose((int)line["place"]));
      Simulation.On("settings-board", line => settings.Show((bool?)line["shown"] ?? true, (int?)line["group"] ?? -1));
      Simulation.On("tutorial", line => tutorial.Show((bool?)line["shown"] ?? true));
      // Texts that lost their middle, to find fixed ones that need shorter words.
      Simulation.Report("cut", () => new JArray(UnityEngine.Object.FindObjectsByType<TMPro.TextMeshPro>(FindObjectsInactive.Exclude).Select(text => text.text).Where(text => (text ?? "").IndexOf('…') is var at && at > 0 && at < text.Length - 1)));
      Simulation.Report("hud", () => new JObject { ["stance"] = stance.ToString(), ["group"] = board.Group, ["tutorial"] = tutorial.Shown ? tutorial.Step : -1 });
    }

    public void Dispose() {
      Ng.Rig.ModeChanged -= Rearrange;
      commands.Changed -= signs.Say;
      if (Ng.Rooms != null) Ng.Rooms.Changed -= ChangeRoom;
      signs.Dispose();
      tutorial.Dispose();
      settings.Dispose();
      wheel.Dispose();
      board.Dispose();
      bar.Dispose();
      commands.Dispose();
      UnityEngine.Object.Destroy(holder.gameObject);
      UnityEngine.Object.Destroy(barHolder.gameObject);
    }

    // --- For others ---

    public bool Shown => stance != Stance.Hidden;
    internal bool WheelShown => wheel.Shown;
    internal bool TutorialShown => tutorial.Shown;
    internal Commands Commands => commands;
    internal void ShowWay(string path) => signs.ShowWay(path);
    /// <summary>The hand that points, which is the other one if the main one is not there.</summary>
    internal static Hand Pointing => Ng.Pointing.Leads(Ng.Rig.Off) ? Ng.Rig.Off : Ng.Rig.Main;

    public void Show(bool shown) {
      if (!shown) {
        dismissed = stance == Stance.Hand;
        Set(Stance.Hidden);
      }
      else if (Ng.Rig.Desktop) Set(Stance.Screen);
      else {
        // Pressing the button while it is in the hand puts it down.
        kept = false;
        wheel.Close();
        Set(Stance.Placed);
        PlaceBeside();
      }
    }

    public void OpenWheel(Hand hand) => wheel.Open(hand);
    public void ShowSettings() => settings.Show(true);
    internal void ShowTutorial() => tutorial.Show(true);

    /// <summary>Something else is about to open. The HUD goes, unless the user put it somewhere on purpose.</summary>
    internal void GiveWay() {
      if (!kept) Set(Stance.Hidden);
    }

    // --- Where it is ---

    void Set(Stance now) {
      if (now == stance) return;
      var before = stance;
      stance = now;
      var plate = board.Board;
      if (now == Stance.Hidden) {
        plate.Show(false);
        return;
      }
      plate.Movable = now != Stance.Screen;
      holder.SetParent(now == Stance.Screen ? Ng.Rig.Head : Ng.Rig.Room, false);
      holder.localScale = Vector3.one * (now == Stance.Hand ? HandScale : PlacedScale);
      if (before != Stance.Hidden) return;
      commands.Look();
      // What can be done with something new is what it was opened for.
      if (commands.Meant.Count > 0 && !ReferenceEquals(commands.Meant, knownMeant)) board.Group = 0;
      knownMeant = commands.Meant;
      board.Update(0);
      plate.Show(true);
      plate.Fit();
      if (now == Stance.Screen) FitScreen();
      Ng.Sound?.Play(Cue.Open, plate.At.position);
    }

    /// <summary>What was open is about the old room, and at the gates of the hub the HUD would stand before the first ones.</summary>
    void ChangeRoom() {
      var now = Ng.Rooms.Path;
      if (now == room) return;
      room = now;
      Hide(Ng.Inspect);
      Hide(Ng.Recycler);
      if (now.Length == 0) Show(false);
    }

    /// <summary>The user changed between headset and screen.</summary>
    void Rearrange() {
      wheel.Close();
      Set(Stance.Hidden);
      barHolder.SetParent(Ng.Rig.Head, false);
      bar.Board.Show(Ng.Rig.Desktop);
      aspect = 0;
    }

    void PlaceBeside() {
      var eye = Look.Eye;
      var side = Ng.Settings.LeftHanded ? 1 : -1;
      var way = Quaternion.Euler(0, Ng.Rig.Yaw + side * PlacedAngle, 0) * Vector3.forward;
      // Its upper edge is as high as the eyes, so that it hides little of what stands farther away.
      Stand(eye.position + way * PlacedFar + Vector3.down * board.Board.Height * PlacedScale / 2, eye.position);
    }

    void Stand(Vector3 at, Vector3 eye) {
      board.Board.At.SetPositionAndRotation(at, Quaternion.LookRotation(at - eye, Vector3.up));
      put = at;
    }

    /// <summary>At the left edge of the picture, or the right one for those who point with the left hand, and never larger than there is space.</summary>
    void FitScreen() {
      var camera = Ng.Rig.Camera;
      aspect = camera.aspect;
      var high = 2 * ScreenFar * Mathf.Tan(camera.fieldOfView / 2 * Mathf.Deg2Rad);
      var wide = high * aspect;
      bar.Board.Fit();
      var barScale = Mathf.Min(0.86f, (wide - 2 * ScreenMargin) / HudBar.Width);
      barHolder.localPosition = new Vector3(0, -high / 2 + ScreenMargin + bar.Board.Height * barScale / 2, ScreenFar);
      barHolder.localRotation = Quaternion.identity;
      barHolder.localScale = Vector3.one * barScale;
      if (stance != Stance.Screen) return;
      var below = bar.Board.Height * barScale + 2 * ScreenMargin;
      var plate = board.Board;
      var scale = Mathf.Min(0.78f, (high - below - 2 * ScreenMargin) / plate.Height, wide * 0.6f / HudBoard.Width);
      var x = (wide / 2 - ScreenMargin - HudBoard.Width * scale / 2) * (Ng.Settings.LeftHanded ? 1 : -1);
      holder.localPosition = new Vector3(x, (below - ScreenMargin) / 2, ScreenFar);
      holder.localRotation = Quaternion.identity;
      holder.localScale = Vector3.one * scale;
      plate.At.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
    }

    // --- The free hand ---

    /// <summary>The way out of the palm. OpenXR: x points out of the left palm and into the right one.</summary>
    static Vector3 Palm(Hand hand) => hand.Grip.right * (hand.Left ? 1 : -1);

    /// <summary>Whether the user looks into the palm of this hand.</summary>
    static bool LooksInto(Hand hand, bool already) {
      if (!hand.Present || hand.Held != null || hand.Teleporting) return false;
      var eye = Look.Eye;
      var way = eye.position - hand.Grip.position;
      var far = way.magnitude;
      if (far > PalmFar || far < PalmNear) return false;
      // Whoever presses something with it is busy, and might look at the hand for that.
      if (!already && (hand.TriggerValue > 0.1f || hand.GripValue > 0.1f || hand.Stick.magnitude > 0.2f)) return false;
      return Vector3.Dot(Palm(hand), way / far) > (already ? PalmOff : PalmOn) && Vector3.Angle(eye.forward, -way) < (already ? GazeOff : GazeOn);
    }

    void FollowHand(float dt) {
      var rig = Ng.Rig;
      var (off, plate) = (rig.Off, board.Board);
      if (stance == Stance.Hidden || stance == Stance.Hand) {
        var looks = !rig.Fading && !wheel.Shown && Ng.Dialogs is not { Open: true } && LooksInto(off, stance == Stance.Hand);
        // Once a hand points at it, turning the wrist a little must not take it away.
        looks |= stance == Stance.Hand && off.Present && (rig.Main.Touching == plate || rig.Main.Pressed == plate);
        if (!looks) dismissed = false;
        looks &= !dismissed;
        palm = looks ? Mathf.Max(0, palm) + dt : Mathf.Min(0, palm) - dt;
        if (stance == Stance.Hidden && palm > OnSeconds) {
          Set(Stance.Hand);
          Stand(HandPlace(off), rig.Head.position);
          off.Buzz(0.3f, 0.02f);
        } else if (stance == Stance.Hand && -palm > OffSeconds) Set(Stance.Hidden);
      }
      if (stance == Stance.Hidden) return;
      if ((plate.At.position - put).sqrMagnitude > 0.0001f) {
        // Somebody pulled it away. It stays where they put it.
        (stance, kept) = (Stance.Placed, true);
        put = plate.At.position;
      }
      var eye = rig.Head.position;
      if (stance == Stance.Hand) {
        if (rig.Main.Held == plate) return;
        var goal = HandPlace(off);
        // The eye does not see the trembling of a hand on it, and quick moves are not dragged behind.
        var gap = Vector3.Distance(goal, put);
        Stand(Vector3.Lerp(put, goal, 1 - Mathf.Exp(-dt * FollowRate * Mathf.Clamp(gap * 25, 0.25f, 2))), eye);
      } else if (!kept) {
        // Left behind, as nobody needs it there.
        var way = put - eye;
        if (way.magnitude > AwayDistance || Vector3.Angle(rig.Head.forward, way) > AwayDegrees) Set(Stance.Hidden);
      }
    }

    /// <summary>Above the hand and towards the middle, so that the fingers do not cover it.</summary>
    Vector3 HandPlace(Hand hand) {
      var rig = Ng.Rig;
      var eye = rig.Head.position;
      var way = (hand.Grip.position - eye).normalized;
      var side = Vector3.Cross(Vector3.up, way).normalized * (hand.Left ? 1 : -1);
      var up = Vector3.Cross(way, Vector3.Cross(Vector3.up, way)).normalized;
      return hand.Grip.position + up * (board.Board.Height * HandScale / 2 + 0.07f) + side * (HudBoard.Width * HandScale * 0.28f);
    }

    // --- Buttons and keys ---

    static bool DialogBusy => Ng.Dialogs is Dialogs dialogs ? dialogs.Open || dialogs.BusyFrame == Time.frameCount : Ng.Dialogs is { Open: true };

    void ReadHand(Hand hand) {
      if (!hand.Present && !Ng.Rig.Desktop) return;
      var leads = Ng.Pointing.Leads(hand);
      if (DialogBusy) {
        if (HudKeys.Down(HudKey.Back, hand, leads)) (Ng.Dialogs as Dialogs)?.Back();
        return;
      }
      // On a crate it opens the miniature. Whoever pushes the stick to move presses it easily without meaning to.
      if (hand.Down(HandButton.StickClick) && !hand.Teleporting && hand.Stick.magnitude < StickPushed && (hand.Held ?? hand.Touching) is not Crate) Show(!Shown);
      if (hand.Down(HandButton.Menu)) commands.Run("hub");
      if (HudKeys.Down(HudKey.Wheel, hand, leads)) {
        if (wheel.Shown) wheel.Confirm();
        else wheel.Open(Pointing, wheelHeld[hand.Left ? 0 : 1]);
      }
      if (HudKeys.Down(HudKey.Back, hand, leads) && !CloseOne() && !StopSelecting()) commands.Run("up");
      if (HudKeys.Down(HudKey.Menu, hand, leads)) Show(stance == Stance.Hand || !Shown);
      if (HudKeys.Down(HudKey.Bag, hand, leads)) commands.Run("bag");
    }

    void ReadKeys() {
      var keys = Keyboard.current;
      if (keys == null || Ng.Rig.Typing || DialogBusy || !keys.wasUpdatedThisFrame) return;
      if (keys.escapeKey.wasPressedThisFrame) StepBack();
      else if (space.Pressed(keys)) {
        if (wheel.Shown) wheel.Confirm();
        else wheel.Open(Pointing, spaceHeld);
      } else if (commands.Pressed(keys) is { } command) {
        wheel.Close();
        commands.Run(command);
      }
    }

    /// <summary>Escape takes away one thing after the other, the latest kind first.</summary>
    void StepBack() {
      if (CloseOne()) return;
      if (commands.Loads) commands.StopLoading();
      else if (!StopSelecting() && Ng.Selection.Count > 0) Ng.Selection.Clear();
    }

    static bool StopSelecting() {
      if (Ng.Rooms is not { SelectMode: true }) return false;
      Ng.Rooms.SelectMode = false;
      return true;
    }

    /// <summary>Closes the wheel, or else the board that was opened last, or else the HUD. Returns whether there was one.</summary>
    bool CloseOne() {
      if (wheel.Shown) wheel.Close();
      else if (opened.OrderByDescending(menu => menu.Value).Select(menu => menu.Key).FirstOrDefault(menu => menu.Shown) is { } board) board.Close();
      else if (settings.Shown) settings.Show(false);
      else if (Hide(Ng.Inspect) || Hide(Ng.Scan) || Hide(Ng.Recycler) || Hide(Ng.Storage) || Hide(Ng.Atlas)) { }
      else if (Shown) Show(false);
      else return false;
      return true;
    }

    /// <summary>For the introduction, which begins with a free view.</summary>
    internal void CloseAll() {
      while (CloseOne()) { }
      Hide(Ng.Flow);
    }

    void NoteOpened() {
      for (var i = 0; i < Ui.Boards.Count; i++) if (Ui.Boards[i].Asked > 0) opened[Ui.Boards[i]] = Ui.Boards[i].Asked;
      foreach (var menu in opened.Keys) {
        if (menu.Shown) continue;
        opened.Remove(menu);
        return;
      }
    }

    /// <summary>Whoever has one hand only finds the wheel on it.</summary>
    void CountHands(float dt) {
      alone = !Ng.Rig.Desktop && Ng.Rig.Left.Present != Ng.Rig.Right.Present ? alone + dt : 0;
      if (HudKeys.Alone == alone > AloneSeconds || wheel.Shown) return;
      HudKeys.Alone = !HudKeys.Alone;
      signs.Say();
      tutorial.Reread();
    }

    static bool Hide(IPart part) {
      if (part is not { Shown: true }) return false;
      part.Show(false);
      return true;
    }

    // --- One frame ---

    public void Update(float dt) {
      commands.Update(dt);
      board.Follow();
      NoteOpened();
      CountHands(dt);
      if (!Ng.Rig.Fading && Ng.Hub is not { Warping: true }) {
        ReadHand(Ng.Rig.Left);
        ReadHand(Ng.Rig.Right);
        ReadKeys();
      }
      wheel.Update(dt);
      if (Ng.Rig.Desktop) {
        if (aspect != Ng.Rig.Camera.aspect || stance == Stance.Screen && leftHanded != Ng.Settings.LeftHanded) FitScreen();
        leftHanded = Ng.Settings.LeftHanded;
        bar.Update(dt);
      } else FollowHand(dt);
      if (Shown) {
        board.Update(dt);
        knownMeant = commands.Meant;
      }
      signs.Update(dt, wheel.Shown);
      settings.Update();
      tutorial.Update(dt);
      if (!tutorialDue || (sinceStart += dt) < TutorialWait || Ng.Rig.Fading) return;
      tutorialDue = false;
      tutorial.Show(true);
    }
    bool leftHanded;
  }
}
