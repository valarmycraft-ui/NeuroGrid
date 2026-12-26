using System;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// DataCollapse: leaves a room by folding it. The room can be held by two handles beside the entrance, or anywhere both hands grip into empty
  /// air for a moment. When they come together, the room appears between them as a miniature and becomes the crate the user came in through,
  /// which then stands before them in the folder above. Letting go early changes nothing. Pulling the trigger twice on a handle does the same
  /// with one hand.
  /// </summary>
  sealed class Collapse : IDisposable {
    const float GripSeconds = 0.22f, TwiceSeconds = 0.6f, CloseSeconds = 0.35f;
    const float Aside = 0.62f, Before = 0.32f, High = 1.02f, HighSeated = 0.82f, Sideways = 50;

    readonly Crates crates;
    readonly Handle left, right;
    readonly Boxes bars = new Boxes(Make.Block, 8), crate = new Boxes(Make.Crate, 1);
    readonly Fold fold = new Fold();
    readonly Tag hint;
    Miniature miniature;
    float gripped, open, width, pressedAt = -10;
    int teeth;
    bool seated, shown;
    /// <summary>
    /// The hands that have taken hold of this room itself: their grip went down here, on a handle or in empty air. One that was still closed on
    /// arrival, or that has held or carried something, has to open first.
    /// </summary>
    bool leftHolds, rightHolds;
    /// <summary>The folder being left, while the way out is prepared, and where its crate is relative to the floor below the user.</summary>
    string leaving;
    Pose held;
    float waited;

    public Collapse(Crates crates) {
      this.crates = crates;
      (left, right) = (new Handle(this, true), new Handle(this, false));
      hint = new Tag("", default) { Size = 0.024f, Weight = 5, MaxWidth = 0.9f, Over = true, Shown = false };
      bars.Count = 7;
    }

    /// <summary>A question has to be answered first. Folding the room would take it away.</summary>
    static bool Asked => Ng.Dialogs is { Open: true };
    static bool Possible => !Asked && Ng.Rooms is { Busy: false } rooms && !string.IsNullOrEmpty(rooms.Path) && Ng.Pointing.Enabled && !Ng.Rig.Fading;
    static bool Holds(Hand hand, bool already) => !Asked && hand.Squeeze && (already || Possible && hand.Down(HandButton.Squeeze)) && (hand.Held == null || hand.Held is Handle) && Ng.Carry?.Carries(hand) != true;
    static bool Ready(Hand hand) => hand.Present && !hand.Teleporting;

    public void Update(float dt) {
      var rig = Ng.Rig;
      // Neither the room the user leaves nor the one they come to is there in the warp.
      ShowHandles(!string.IsNullOrEmpty(Ng.Rooms?.Path) && !rig.Desktop && !(Ng.Hub is { Warping: true }));
      // Whoever has turned to the side has one of them before the hands that reach for the crates there.
      left.Enabled = right.Enabled = shown && !Asked && (Mathf.Abs(Mathf.DeltaAngle(rig.Yaw, 0)) < Sideways || rig.Left.Held is Handle || rig.Right.Held is Handle);
      (leftHolds, rightHolds) = (Holds(rig.Left, leftHolds), Holds(rig.Right, rightHolds));
      if (leaving != null) {
        Leave(dt);
        return;
      }
      var both = leftHolds && rightHolds && Possible && Ready(rig.Left) && Ready(rig.Right);
      gripped = both ? gripped + dt : 0;
      if (gripped >= GripSeconds) {
        var apart = Vector3.Distance(rig.Left.Grip.position, rig.Right.Grip.position);
        if (!fold.Active) {
          fold.Begin(apart);
          Buzz(0.3f, 0.03f);
          Ng.Sound?.Play(Cue.Grab);
        }
        if (fold.Move(apart, dt)) {
          Done();
          return;
        }
        Hold(apart);
      } else if (fold.Active) {
        fold.End();
        ShowGrips(false);
      }
      open = Mathf.MoveTowards(open, fold.Active ? Mathf.Clamp01(fold.Progress * 2.5f) : 0, dt / CloseSeconds);
      ShowRoom();
    }

    static void Buzz(float strength, float seconds) {
      Ng.Rig.Left.Buzz(strength, seconds);
      Ng.Rig.Right.Buzz(strength, seconds);
    }

    /// <summary>The room is in the hands.</summary>
    void Hold(float apart) {
      var rig = Ng.Rig;
      var (a, b) = (rig.Left.Grip.position, rig.Right.Grip.position);
      var middle = (a + b) / 2;
      var way = middle - rig.Head.position;
      way.y = 0;
      var turn = Quaternion.LookRotation(way.sqrMagnitude > 0.01f ? way : rig.Room.forward);
      width = Mathf.Clamp(apart * 0.8f, 0.2f, 0.9f);
      var floor = rig.Room;
      // Its middle is between the hands, not its bottom.
      var at = middle - Vector3.up * (width * 0.16f);
      held = new Pose(floor.InverseTransformPoint(at), Quaternion.Inverse(floor.rotation) * turn);
      ShowGrips(true);
      hint.Text = !fold.Armed ? L.T("Hände erst weiter auseinander", "Move your hands further apart first") : L.T("▸ Zusammenführen: Raum verlassen ◂", "▸ Bring together: leave the room ◂");
      hint.At = middle + Vector3.up * (0.1f + width * 0.34f);
      hint.Shown = true;
      var tooth = (int)(fold.Progress * 8);
      if (tooth != teeth && fold.Progress > 0) Buzz(0.1f + 0.3f * fold.Progress, 0.012f);
      teeth = tooth;
    }

    void Done() {
      leaving = Ng.Rooms.Path;
      (waited, leftHolds, rightHolds) = (0, false, false);
      ShowGrips(false);
      Buzz(0.8f, 0.1f);
      Ng.Sound?.Play(Cue.Leave);
      fold.End();
      crates.Expect(leaving, held);
      Ng.Rooms.Up();
    }

    /// <summary>The crate waits between the hands until the room above is there. If that fails, the user is still where they were.</summary>
    void Leave(float dt) {
      open = Mathf.MoveTowards(open, 0, dt / CloseSeconds);
      width = Mathf.MoveTowards(width, 0.42f, dt * 0.9f);
      ShowRoom();
      waited = Ng.Rooms is { Busy: true } || Ng.Rig.Fading ? 0 : waited + dt;
      if (waited < 0.6f && Ng.Rooms != null && Paths.Same(Ng.Rooms.Path, leaving)) return;
      if (Ng.Rooms != null && Paths.Same(Ng.Rooms.Path, leaving)) crates.Forget();
      Stop();
    }

    /// <summary>Nothing of it is left, such as when another room is shown.</summary>
    public void Stop() {
      (leaving, open, gripped, leftHolds, rightHolds) = (null, 0, 0, false, false);
      fold.End();
      ShowGrips(false);
      ShowRoom();
    }

    void ShowRoom() {
      if (open <= 0 && leaving == null) {
        if (miniature == null) return;
        miniature.Dispose();
        miniature = null;
        crate.Clear();
        return;
      }
      if (miniature == null) {
        miniature = new Miniature();
        miniature.Fill(Ng.Rooms?.Gallery is { } gallery ? MiniatureContent.Of(gallery) : null);
        crate.Count = 1;
      }
      var floor = Ng.Rig.Room;
      var at = new Pose(floor.TransformPoint(held.position), floor.rotation * held.rotation);
      crate[0] = CrateShape.Draw(at, width, open, 0.4f, Icon.Folder);
      miniature.Place(at, width, CrateShape.World(open), false);
    }

    // --- What can be held ---

    /// <summary>Bars in both hands and a line of light between them.</summary>
    void ShowGrips(bool shown) {
      if (!shown) {
        if (bars[6].Size == default) return;
        for (var i = 4; i < 7; i++) bars[i] = default;
        hint.Shown = false;
        return;
      }
      var (a, b) = (Ng.Rig.Left.Grip, Ng.Rig.Right.Grip);
      var glow = fold.Armed ? 0.6f + fold.Progress : -0.3f;
      bars[4] = Bar(a.position, a.rotation, fold.Armed ? Look.Gold : Look.Violet, glow);
      bars[5] = Bar(b.position, b.rotation, fold.Armed ? Look.Gold : Look.Violet, glow);
      var way = b.position - a.position;
      var turn = way.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(way) : Quaternion.identity;
      bars[6] = new Box((a.position + b.position) / 2 - turn * new Vector3(0, 0.002f, 0), new Vector3(0.004f, 0.004f, way.magnitude), fold.Armed ? Look.Gold : Look.Violet, glow) { Turn = turn };
    }

    static Box Bar(Vector3 at, Quaternion turn, Color tint, float glow) {
      // The grip pose has its thumb along z.
      turn *= Quaternion.Euler(90, 0, 0);
      return new Box(at - turn * new Vector3(0, 0.08f, 0), new Vector3(0.022f, 0.16f, 0.022f), tint, glow) { Turn = turn };
    }

    void ShowHandles(bool wanted) {
      if (wanted == shown && (!wanted || seated == Ng.Settings.Seated && !left.Stale && !right.Stale)) return;
      shown = wanted;
      seated = Ng.Settings.Seated;
      var high = seated ? HighSeated : High;
      left.Put(wanted, new Vector3(-Aside, high, Before));
      right.Put(wanted, new Vector3(Aside, high, Before));
      Show(left, 0);
      Show(right, 2);
      void Show(Handle handle, int from) {
        var hot = handle.Hot;
        bars[from] = !wanted ? default : new Box(handle.At - new Vector3(0, 0.09f, 0), new Vector3(0.026f, 0.18f, 0.026f), hot ? Look.Gold : Look.Violet, hot ? 0.9f : 0.1f);
        bars[from + 1] = !wanted ? default : new Box(handle.At - new Vector3(0, 0.112f, 0), new Vector3(0.085f, 0.014f, 0.085f), Look.Violet, hot ? 0.5f : -0.2f);
      }
    }

    void Press() {
      var again = Time.unscaledTime - pressedAt < TwiceSeconds;
      pressedAt = again ? -10 : Time.unscaledTime;
      if (again && Possible) Ng.Rooms.Up();
      else Ng.Sound?.Play(Cue.Select);
    }

    public void Dispose() {
      Stop();
      left.Dispose();
      right.Dispose();
      hint.Dispose();
      bars.Dispose();
      crate.Dispose();
    }

    /// <summary>One of the two handles beside the entrance.</summary>
    sealed class Handle : Pointable, INamed, IDisposable {
      const float Radius = 0.1f;
      readonly Collapse owner;
      readonly Tag tag;
      int pointed;
      bool wasNear;
      public Vector3 At { get; private set; }
      public bool Hot { get; private set; }

      public Handle(Collapse owner, bool left) {
        this.owner = owner;
        Enabled = false;
        tag = new Tag(() => L.T("Raum falten", "Fold the room"), default) { Size = 0.021f, MaxWidth = 0.5f, Range = 2.2f, Shown = false };
        this.left = left;
        Ng.Pointing?.Add(this);
      }
      readonly bool left;
      public override string ToString() => left ? "Raumgriff links" : "Raumgriff rechts";

      /// <summary>Looks different from what is shown.</summary>
      public bool Stale {
        get {
          var near = Ng.Rig.Left.Near == this || Ng.Rig.Right.Near == this || Ng.Rig.Left.Held == this || Ng.Rig.Right.Held == this;
          return (pointed != 0 || near) != Hot || near != wasNear;
        }
      }

      public void Put(bool shown, Vector3 at) {
        wasNear = Ng.Rig.Left.Near == this || Ng.Rig.Right.Near == this || Ng.Rig.Left.Held == this || Ng.Rig.Right.Held == this;
        (At, Hot) = (at, shown && (pointed != 0 || wasNear));
        tag.At = at + Vector3.up * (Hot ? 0.2f : 0.15f);
        tag.NoteWords = Hot ? () => Ng.Rig.Desktop ? L.T("Doppelklick: eine Ebene höher", "Double-click: one level up") : L.T("Beide Griffe fassen und zusammenführen.\nZweimal auslösen: eine Ebene höher", "Take both handles and bring them together.\nTrigger twice: one level up") : (Func<string>)null;
        tag.Shown = shown;
      }

      public override bool Meets(Ray ray, out float distance) {
        var way = At - ray.origin;
        distance = Vector3.Dot(way, ray.direction);
        var miss = (way - ray.direction * distance).sqrMagnitude;
        if (distance < 0 || miss > Radius * Radius) return false;
        distance = Mathf.Max(0, distance - Mathf.Sqrt(Radius * Radius - miss));
        return true;
      }
      public override float Distance(Vector3 hand) => Mathf.Max(0, Vector3.Distance(hand, At) - 0.06f);
      public override void Hover(Hand hand, Vector3 at) => pointed |= hand.Left ? 1 : 2;
      public override void Leave(Hand hand) => pointed &= ~(hand.Left ? 1 : 2);
      public override void Press(Hand hand, Vector3 at) => owner.Press();
      /// <summary>What the other hand holds already is meant, even if this one closes beside the handle.</summary>
      public override bool Grab(Hand hand, bool near) => !near || hand.Touching == null || hand.Touching != Ng.Rig.Other(hand).Held;
      public void Names(Action<string, Vector3> tell) => tell(ToString(), At);

      public void Dispose() {
        Ng.Pointing?.Remove(this);
        tag.Dispose();
      }
    }
  }
}
