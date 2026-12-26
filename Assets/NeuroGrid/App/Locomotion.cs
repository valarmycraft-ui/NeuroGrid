using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  /// <summary>
  /// How the user gets around. Either hand: push the stick forward, aim the arc, let go to teleport; push it aside to turn in steps.
  /// Settings.SmoothMove lets the stick of the hand with the HUD glide instead, Settings.SmoothTurn turns evenly.
  /// The picture never moves by itself, and while gliding its edges get dark.
  /// </summary>
  public sealed class Locomotion : IDisposable {
    const float Push = 0.65f, Release = 0.35f, TurnPush = 0.7f, TurnRelease = 0.4f, DeadZone = 0.2f;
    const float GlideSpeed = 2, TurnSpeed = 80, StepLength = 0.2f;
    /// <summary>Speed and fall of the arc. It reaches about nine metres.</summary>
    const float Throw = 8.5f, Fall = 9.8f, StepSeconds = 0.05f;
    const int Steps = 36;
    /// <summary>Aiming this close beside the floor still counts.</summary>
    const float Forgiving = 0.8f;

    static readonly Vector4 Cyan = Look.Linear(Look.Cyan), Red = Look.Linear(Look.Red);
    static readonly int Tint = Shader.PropertyToID("_Line"), Bad = Shader.PropertyToID("_Bad");

    readonly Rig rig;
    readonly MeshRenderer arc, spot;
    readonly Mesh ribbon;
    readonly Vector3[] corners = new Vector3[(Steps + 1) * 2];
    readonly bool[] turned = new bool[2];
    Hand aiming;
    bool allowed;
    Vector3 goal;

    /// <summary>False while the sticks shall not move the user, as during a warp.</summary>
    public bool Enabled = true;

    internal Locomotion(Rig rig) {
      this.rig = rig;
      ribbon = new Mesh { bounds = new Bounds(Vector3.zero, Vector3.one * 1000) };
      ribbon.MarkDynamic();
      var along = new Vector2[corners.Length];
      var index = new int[Steps * 6];
      for (var i = 0; i <= Steps; i++) {
        along[i * 2] = new Vector2(-1, i / (float)Steps);
        along[i * 2 + 1] = new Vector2(1, i / (float)Steps);
        if (i == Steps) continue;
        var (v, t) = (i * 2, i * 6);
        (index[t], index[t + 1], index[t + 2], index[t + 3], index[t + 4], index[t + 5]) = (v, v + 2, v + 1, v + 1, v + 2, v + 3);
      }
      ribbon.vertices = corners;
      ribbon.uv = along;
      ribbon.triangles = index;
      ribbon.bounds = new Bounds(Vector3.zero, Vector3.one * 1000);
      arc = Rig.Shape("Bogen", ribbon, null, Look.Material("RigArc"), Look.Order.Hands);
      spot = Rig.Shape("Ziel", RigShapes.Plate(false), null, Look.Material("RigSpot"), 0);
      Show(false);
    }

    void Show(bool shown) => arc.enabled = spot.enabled = shown;

    /// <summary>Returns whether the user is gliding, which is the part of moving that can make people sick.</summary>
    internal bool Update(float dt) {
      if (aiming != null) Aim();
      if (!Enabled || rig.Fading) return false;
      return Read(rig.Left, dt) | Read(rig.Right, dt);
    }

    bool Read(Hand hand, float dt) {
      var stick = hand.Stick;
      var side = Mathf.Abs(stick.x);
      ref var done = ref turned[hand.Left ? 0 : 1];
      if (side < TurnRelease) done = false;
      if (hand.StickTaken || hand == aiming) return false;
      var settings = Ng.Settings;
      // With only one hand there is no other one to turn and teleport with.
      if (settings.SmoothMove && hand == rig.Off && rig.Main.Present) {
        if (stick.magnitude < DeadZone) return false;
        Walk(stick * (stick.magnitude * GlideSpeed * dt));
        return true;
      }
      if (side > Mathf.Abs(stick.y)) {
        if (settings.SmoothTurn) {
          if (side < DeadZone) return false;
          rig.Turn(stick.x * side * TurnSpeed * dt, false);
          return true;
        }
        if (side < TurnPush || done) return false;
        done = true;
        Turn(Mathf.Sign(stick.x));
        hand.Buzz(0.2f, 0.02f);
      } else if (stick.y > Push && aiming == null && hand.Present) {
        aiming = hand;
        hand.Teleporting = true;
        Aim();
      }
      return false;
    }

    /// <summary>One step to the right, or with -1 to the left.</summary>
    public void Turn(float side) {
      rig.Turn(side * Mathf.Clamp(Ng.Settings.TurnStep, 10, 90));
      Ng.Sound?.Play(Cue.Turn);
    }

    // --- Teleport ---

    void Aim() {
      var hand = aiming;
      var stopped = !Enabled || rig.Fading || !hand.Present || hand.StickTaken || hand.Down(HandButton.Trigger);
      if (stopped || hand.Stick.magnitude < Release) {
        aiming = null;
        hand.Teleporting = false;
        // So that a stick that is still pushed does not start over right away.
        hand.StickTaken = true;
        Show(false);
        if (!stopped && allowed) Go();
        return;
      }
      var before = allowed;
      Bend(hand.Ray);
      if (allowed && !before) hand.Buzz(0.15f, 0.015f);
      Show(true);
    }

    void Go() {
      var (places, to) = (rig.Places, goal);
      rig.Fade(() => {
        // The user has left the room in the meantime.
        if (places == rig.Places) rig.Put(to, rig.Yaw, false);
      });
      Ng.Sound?.Play(Cue.Teleport);
    }

    void Bend(Ray ray) {
      var floor = rig.Room.position.y;
      var (at, speed) = (ray.origin, ray.direction * Throw);
      var across = Vector3.Cross(Vector3.up, ray.direction);
      across = (across.sqrMagnitude < 0.0001f ? rig.Room.right : across.normalized) * 0.012f;
      var landed = false;
      for (var i = 0; i <= Steps; i++) {
        corners[i * 2] = at - across;
        corners[i * 2 + 1] = at + across;
        if (landed) continue;
        var next = at + speed * StepSeconds;
        speed += Vector3.down * (Fall * StepSeconds);
        if (next.y <= floor) {
          next = Vector3.Lerp(at, next, at.y <= floor ? 0 : (at.y - floor) / (at.y - next.y));
          landed = true;
        }
        at = next;
      }
      ribbon.vertices = corners;
      goal = new Vector3(at.x, floor, at.z);
      allowed = landed && Reach();
      foreach (var part in new[] { arc, spot }) {
        part.sharedMaterial.SetVector(Tint, allowed ? Cyan : Red);
        part.sharedMaterial.SetFloat(Bad, allowed ? 0 : 1);
      }
      // The arrow shows where the user will look, which is where they look now.
      spot.transform.SetPositionAndRotation(goal + Vector3.up * 0.01f, Quaternion.Euler(0, rig.Yaw, 0));
      spot.transform.localScale = Vector3.one * 0.8f;
    }

    /// <summary>Takes the goal back towards the user until it is on allowed ground, but only a little.</summary>
    bool Reach() {
      if (Free(goal)) return true;
      var back = rig.Feet - goal;
      back.y = 0;
      var far = Mathf.Min(Forgiving, back.magnitude);
      back.Normalize();
      for (var step = 0.1f; step <= far; step += 0.1f) {
        if (!Free(goal + back * step)) continue;
        goal += back * step;
        return true;
      }
      return false;
    }

    bool Free(Vector3 at) => rig.Walkable == null || rig.Walkable(at);

    // --- Walking ---

    /// <summary>
    /// Moves the user over the floor, relative to where they look: x to the right, y ahead, in metres. Slides along what is in the way.
    /// Someone who already stands where nobody may be can always leave.
    /// </summary>
    internal void Walk(Vector2 way) {
      var move = Quaternion.Euler(0, rig.Yaw, 0) * new Vector3(way.x, 0, way.y);
      // Small steps, so that a slow frame does not carry anyone through a wall.
      var steps = Mathf.Max(1, Mathf.CeilToInt(move.magnitude / StepLength));
      move /= steps;
      for (var i = 0; i < steps; i++) {
        var at = rig.Feet;
        var lost = !Free(at);
        if (move.x != 0 && (lost || Free(at + new Vector3(move.x, 0, 0)))) at.x += move.x;
        if (move.z != 0 && (lost || Free(at + new Vector3(0, 0, move.z)))) at.z += move.z;
        rig.Slide(at - rig.Feet);
      }
    }

    public void Dispose() {
      Object.Destroy(arc.gameObject);
      Object.Destroy(spot.gameObject);
    }
  }
}
