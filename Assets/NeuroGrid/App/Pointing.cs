using System.Collections.Generic;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Finds out what the hands point at, press and grab, and tells those things. The ray of the main hand is always there, that of the other
  /// one only while its trigger or grip is touched. If only one hand can be seen, that one points.
  /// </summary>
  public sealed class Pointing {
    /// <summary>How far away a thing can be to be taken with the hand itself.</summary>
    public const float Reach = 0.12f;
    const float Far = 100, IdleLength = 1.6f, ClosestHold = 0.25f, FarthestHold = 12;
    /// <summary>A trigger or grip this far down shows the ray of the other hand, which stays for a while.</summary>
    const float Touch = 0.08f, Linger = 2;
    /// <summary>Nobody means what they could not see yet: the first pull only shows where the other hand points.</summary>
    const float SeenSeconds = 0.12f;
    /// <summary>For this long a hand that is out of sight keeps what it holds, and its place as the one that points.</summary>
    const float LostSeconds = 1;
    const float Push = 0.3f, RowsPerSecond = 9;

    static readonly int Tint = Shader.PropertyToID("_Line"), Length = Shader.PropertyToID("_Length"), Down = Shader.PropertyToID("_Down");
    static readonly Vector4 Cyan = Look.Linear(Look.Cyan), Gold = Look.Linear(Look.Gold);

    enum Use { Free, Scrolls, Moves }

    sealed class Side {
      public Hand Hand;
      public MeshRenderer Line, Dot;
      public float Shown, Linger, Lost = LostSeconds, HoldLength;
      public bool HeldFar;
      public Use Stick;
      public Pointable Hovered;
    }

    readonly Rig rig;
    readonly List<Pointable> all = new List<Pointable>();
    readonly List<(float Away, Pointable Thing)> close = new List<(float, Pointable)>();
    readonly Side[] sides;

    /// <summary>False while nothing shall react, as during a warp. What is held or pressed is let go.</summary>
    public bool Enabled = true;

    /// <summary>Everything that can be pointed at, for the simulation.</summary>
    public IReadOnlyList<Pointable> All => all;

    internal Pointing(Rig rig) {
      this.rig = rig;
      var tube = RigShapes.Tube(1, 8);
      // It gets its width in the shader.
      tube.bounds = new Bounds(new Vector3(0, 0, 0.5f), new Vector3(0.05f, 0.05f, 1));
      var plate = RigShapes.Plate(true);
      Side Make(Hand hand) => new Side {
        Hand = hand,
        Line = Rig.Shape("Linie", tube, hand.Aim, Look.Material("RigRay"), Look.Order.Ray),
        Dot = Rig.Shape("Zeiger", plate, rig.Room, Look.Material("RigDot"), Look.Order.Cursor),
      };
      sides = new[] { Make(rig.Left), Make(rig.Right) };
    }

    public void Add(Pointable thing) {
      if (!all.Contains(thing)) all.Add(thing);
    }

    /// <summary>For something that goes away. It is not told any more what happens to it.</summary>
    public void Remove(Pointable thing) {
      all.Remove(thing);
      foreach (var side in sides) {
        var hand = side.Hand;
        if (side.Hovered == thing) side.Hovered = null;
        if (hand.Touching == thing) hand.Touching = null;
        if (hand.Pressed == thing) hand.Pressed = null;
        if (hand.Held == thing) hand.Held = null;
        if (hand.Near == thing) hand.Near = null;
      }
    }

    /// <summary>What a ray meets first, highest layer before all others. For example while something is dragged over other things.</summary>
    public Pointable Pick(Ray ray, out float distance, Pointable except = null) {
      Pointable best = null;
      distance = Far;
      for (var i = 0; i < all.Count; i++) {
        var thing = all[i];
        if (!thing.Enabled || thing == except || best != null && thing.Layer < best.Layer) continue;
        if (!thing.Meets(ray, out var away) || !(away >= 0) || away > Far) continue;
        if (best != null && thing.Layer == best.Layer && away >= distance) continue;
        (best, distance) = (thing, away);
      }
      return best;
    }

    /// <summary>Whether this hand is the one that points at the moment.</summary>
    public bool Leads(Hand hand) => hand == rig.Main || Of(rig.Main).Lost >= LostSeconds;
    Side Of(Hand hand) => sides[hand.Left ? 0 : 1];

    internal void Update(float dt) {
      foreach (var side in sides) side.Lost = side.Hand.Present ? 0 : side.Lost + dt;
      foreach (var side in sides) Update(side, dt);
    }

    void Update(Side side, float dt) {
      var hand = side.Hand;
      var ready = Enabled && !rig.Fading;
      if (Enabled && !hand.Present && side.Lost < LostSeconds && (hand.Held != null || ready && hand.Pressed != null)) {
        // Only out of sight for a moment. The buttons still tell when it lets go.
        Show(side, false, 0);
        if (hand.Held != null && hand.Squeeze || hand.Pressed != null && hand.Trigger) return;
      }
      ready &= hand.Present;
      side.Linger = hand.TriggerValue > Touch || hand.GripValue > Touch || hand.Held != null ? Linger : side.Linger - dt;
      hand.Points = ready && !hand.Teleporting && (Leads(hand) || side.Linger > 0);
      side.Shown = hand.Points ? side.Shown + dt : 0;

      var distance = 0f;
      var target = hand.Points ? Pick(hand.Ray, out distance, hand.Held) : null;
      hand.Touching = target;
      hand.TouchPoint = target == null ? default : hand.Ray.GetPoint(distance);
      // While something is dragged, nothing else shall look as if it was meant.
      var hovered = hand.Pressed != null && target != hand.Pressed ? null : target;
      if (side.Hovered != hovered) {
        var left = side.Hovered;
        side.Hovered = hovered;
        left?.Leave(hand);
      }
      side.Hovered?.Hover(hand, hand.TouchPoint);

      var seen = Leads(hand) || side.Shown > SeenSeconds;
      Press(hand, target, ready && seen);
      Grab(side, hand.Touching, distance, ready, seen, dt);
      Scroll(side, hand.Touching, dt);
      Show(side, hand.Points, hand.Touching != null ? distance : -1);
    }

    void Press(Hand hand, Pointable target, bool ready) {
      if (hand.Pressed is { } pressed) {
        if (ready && hand.Trigger && pressed.Enabled) pressed.Drag(hand, hand.Ray);
        else {
          hand.Pressed = null;
          pressed.Release(hand, ready && pressed.Enabled && target == pressed);
        }
      }
      if (hand.Pressed != null || !ready || target == null || !hand.Down(HandButton.Trigger)) return;
      // Hovering may have made it disappear.
      if (hand.Touching != target || !target.Enabled) return;
      hand.Pressed = target;
      hand.Buzz(0.25f, 0.015f);
      target.Press(hand, hand.TouchPoint);
    }

    void Grab(Side side, Pointable target, float distance, bool ready, bool seen, float dt) {
      var hand = side.Hand;
      // The mouse has no place in the room of its own.
      var near = ready && hand.Held == null && !rig.Desktop ? Closest(hand) : null;
      if (near != null && near != hand.Near) hand.Buzz(0.1f, 0.01f);
      hand.Near = near;
      if (hand.Held == null && ready && hand.Down(HandButton.Squeeze)) {
        side.HeldFar = false;
        hand.Anchor.SetPositionAndRotation(hand.Grip.position, hand.Grip.rotation);
        for (var i = 0; near != null && i < close.Count && hand.Held == null; i++) if (close[i].Thing.Grab(hand, true)) hand.Held = close[i].Thing;
        // What the other hand holds already is meant, even if this ray was not to be seen before.
        if (hand.Held == null && target != null && (seen || target == rig.Other(hand).Held)) {
          side.HeldFar = true;
          side.HoldLength = Mathf.Clamp(distance, ClosestHold, FarthestHold);
          Lead(side);
          if (target.Grab(hand, false)) hand.Held = target;
        }
        if (hand.Held == null) return;
        hand.Near = null;
        hand.Buzz(0.4f, 0.03f);
        return;
      }
      if (!(hand.Held is { } held)) return;
      if (side.HeldFar) {
        var stick = Mathf.Abs(hand.Stick.y) > Push && Mathf.Abs(hand.Stick.y) > Mathf.Abs(hand.Stick.x) && side.Stick != Use.Moves ? hand.Stick.y : 0;
        if (stick != 0) (side.Stick, hand.StickTaken) = (Use.Scrolls, true);
        side.HoldLength = Mathf.Clamp(side.HoldLength * Mathf.Exp(stick * dt * 1.8f + hand.Wheel * 0.12f), ClosestHold, FarthestHold);
        Lead(side);
      } else hand.Anchor.SetPositionAndRotation(hand.Grip.position, hand.Grip.rotation);
      // It comes along through a teleport, unlike everything that needs a ray.
      if (Enabled && hand.Present && hand.Squeeze && held.Enabled) held.Hold(hand);
      else {
        hand.Held = null;
        held.Drop(hand);
      }
    }

    static void Lead(Side side) {
      var ray = side.Hand.Ray;
      side.Hand.Anchor.SetPositionAndRotation(ray.GetPoint(side.HoldLength), side.Hand.Aim.rotation);
    }

    /// <summary>Everything within reach goes to `close`, the closest first.</summary>
    Pointable Closest(Hand hand) {
      close.Clear();
      var at = hand.Grip.position;
      for (var i = 0; i < all.Count; i++) {
        if (!all[i].Enabled) continue;
        var away = all[i].Distance(at);
        if (!(away < Reach)) continue;
        var place = close.Count;
        while (place > 0 && close[place - 1].Away > away) place--;
        close.Insert(place, (away, all[i]));
      }
      return close.Count > 0 ? close[0].Thing : null;
    }

    /// <summary>
    /// What a push of the stick is for is decided when it begins, so that nobody stops on the way because their ray passes a list,
    /// and nobody starts walking at the end of one.
    /// </summary>
    void Scroll(Side side, Pointable target, float dt) {
      var hand = side.Hand;
      if (hand.Held != null && side.HeldFar) return;
      if (hand.Wheel != 0) target?.Scroll(hand, hand.Wheel);
      var stick = hand.Stick;
      if (stick.magnitude < Push) {
        side.Stick = Use.Free;
        return;
      }
      if (side.Stick == Use.Moves || hand.StickTaken && side.Stick == Use.Free) return;
      var used = target != null && Mathf.Abs(stick.y) > Mathf.Abs(stick.x) && target.Scroll(hand, stick.y * Mathf.Abs(stick.y) * RowsPerSecond * dt);
      if (side.Stick == Use.Free) side.Stick = used ? Use.Scrolls : Use.Moves;
      if (side.Stick == Use.Scrolls) hand.StickTaken = true;
    }

    // --- What can be seen of it ---

    /// <summary>`length` is negative if the ray meets nothing.</summary>
    void Show(Side side, bool shown, float length) {
      var hand = side.Hand;
      // The mouse pointer already shows where.
      side.Line.enabled = shown && !rig.Desktop;
      side.Dot.enabled = shown && length >= 0;
      if (!shown) return;
      var hit = length >= 0;
      var color = hand.Trigger || hand.Held != null ? Gold : Cyan;
      if (side.Line.enabled) {
        side.Line.transform.localScale = new Vector3(1, 1, hit ? length : IdleLength);
        side.Line.sharedMaterial.SetVector(Tint, new Vector4(color.x, color.y, color.z, hit ? 0.85f : 0.4f));
        side.Line.sharedMaterial.SetFloat(Length, hit ? 0 : 1);
      }
      if (!hit) return;
      var dot = side.Dot.transform;
      var way = hand.TouchPoint - rig.Head.position;
      dot.SetPositionAndRotation(hand.TouchPoint, Quaternion.LookRotation(way.sqrMagnitude > 0.0001f ? way : rig.Head.forward));
      dot.localScale = Vector3.one * Mathf.Max(0.008f, way.magnitude * 0.016f);
      side.Dot.sharedMaterial.SetVector(Tint, color);
      side.Dot.sharedMaterial.SetFloat(Down, hand.Trigger ? 1 : 0);
    }
  }
}
