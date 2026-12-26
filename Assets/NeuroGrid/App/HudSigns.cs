using System;
using System.Linq;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>What the HUD shows outside of its boards: a sign at the pointing hand while the trigger marks, and the way to something new that is out of sight.</summary>
  sealed class HudSigns : IDisposable {
    const float WaitSeconds = 0.7f, SearchSeconds = 5, ShowSeconds = 4, InSight = 28, Speck = 0.02f, Wave = 1.4f, Before = 0.42f, Aside = 0.15f, Letter = 0.018f;
    const int Specks = 16;

    readonly Tag mode = new Tag("", default) { Over = true, MaxWidth = 9, Weight = 100, Range = 40, Shown = false, Color = Look.White };
    readonly Boxes trail = new Boxes(Make.Block, Specks) { Shown = false };
    string wanted;
    float since, left;
    Vector3 goal;

    public HudSigns() {
      mode.Words = Mode;
      trail.Count = Specks;
      Simulation.Report("way", () => left > 0 ? wanted : null);
    }

    public void Dispose() {
      mode.Dispose();
      trail.Dispose();
    }

    public void Say() {
      // Setting the words writes them again.
      if (mode.Shown) mode.Words = Mode;
    }
    static string Mode() => L.T("Auswahlmodus  ·  ", "Selection mode  ·  ") + (Ng.Selection.Count > 0 ? HudBoard.Marked() + "  ·  " : "") + L.T($"{HudKeys.Letter(HudKey.Back)} beendet", $"{HudKeys.Letter(HudKey.Back)} ends it");

    /// <summary>Something new is in the room. If the user does not see it, they learn where it is.</summary>
    public void ShowWay(string path) => (wanted, since, left) = (path, 0, 0);

    public void Update(float dt, bool wheel) {
      var hand = Hud.Pointing;
      // On a screen the bar says it. The wheel would cover half of it.
      mode.Shown = !wheel && !Ng.Rig.Desktop && hand.Present && Ng.Rooms is { SelectMode: true } && !Ng.Rig.Fading;
      if (mode.Shown) Follow(hand);
      if (wanted == null) return;
      if (!Paths.Same(Paths.Parent(wanted), Ng.Rooms?.Path)) {
        Stop();
        return;
      }
      if (left > 0) {
        if ((left -= dt) > 0) Draw();
        else Stop();
        return;
      }
      if (Ng.Rig.Fading || (since += dt) < WaitSeconds) return;
      if (since > SearchSeconds) Stop();
      else if (Find(wanted) is { } at) {
        goal = at;
        var eye = Look.Eye;
        if (Vector3.Angle(eye.forward, goal - eye.position) < InSight) {
          Stop();
          return;
        }
        left = ShowSeconds;
        trail.Shown = true;
        Ng.Dialogs?.Notice(L.T($"„{Paths.Name(wanted)}“ ist {Where(true)}.", $"“{Paths.Name(wanted)}” is {Where(false)}."));
      }
    }

    /// <summary>Beside the ray, near the hand: there it is in sight, and below everything one could point at with it. On the inner side, which is never behind the hand.</summary>
    void Follow(Hand hand) {
      var at = hand.Aim.position + hand.Aim.forward * Before;
      var far = Vector3.Distance(at, Look.Eye.position);
      mode.At = at + Vector3.Cross(Vector3.up, at - Look.Eye.position).normalized * (hand.Left ? Aside : -Aside) * far;
      mode.Size = far * Letter;
    }

    void Stop() {
      (wanted, left) = (null, 0);
      trail.Shown = false;
    }

    static Vector3? Find(string path) {
      if (Ng.Crates?.PlaceOf(path) is { } crate) return crate + Vector3.up * 0.3f;
      Vector3? found = null;
      var name = Paths.Name(path);
      foreach (var thing in Ng.Pointing.All.ToArray()) {
        if (!thing.Enabled || thing is Crate || thing is not INamed named || thing is not IDropTarget target || !Paths.Same(target.DropFolder, Paths.Parent(path))) continue;
        named.Names((each, at) => {
          if (each == name) found = at;
        });
      }
      return found;
    }

    string Where(bool german) {
      var eye = Look.Eye;
      var way = goal - eye.position;
      var angle = Mathf.DeltaAngle(Ng.Rig.Yaw, Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg);
      var (much, right) = (Mathf.Abs(angle), angle > 0);
      if (much < InSight) return german ? "vor dir" : "in front of you";
      if (much > 155) return german ? "hinter dir" : "behind you";
      var side = german ? right ? "rechts" : "links" : right ? "right" : "left";
      if (much > 115) return german ? $"{side} hinter dir" : $"behind you on the {side}";
      if (much > 65) return german ? $"{side} neben dir" : $"to your {side}";
      return german ? $"{side} vor dir" : $"in front of you on the {side}";
    }

    /// <summary>Specks of light from before the user around to the thing, never through them.</summary>
    void Draw() {
      var eye = Look.Eye.position;
      var to = goal - eye;
      var (from, turn) = (Ng.Rig.Yaw, Mathf.DeltaAngle(Ng.Rig.Yaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg));
      var far = new Vector2(to.x, to.z).magnitude;
      var strength = Mathf.Clamp01(left * 2);
      for (var i = 0; i < Specks; i++) {
        var part = (i + 1f) / Specks;
        var at = eye + Quaternion.Euler(0, from + turn * part, 0) * Vector3.forward * Mathf.Lerp(Mathf.Min(1, far), far, part * part) + Vector3.up * Mathf.Lerp(-0.35f, to.y, part);
        // Light runs along it towards the goal. With fewer effects it only stands there.
        var glow = Look.Reduced ? 1 : Mathf.Max(0, 1 - 4 * Mathf.Repeat((ShowSeconds - left) * Wave - part, 1)) * 2 + 0.3f;
        // As large to the eye far away as near.
        var size = Speck * Vector3.Distance(at, eye) * strength;
        trail[i] = new Box(at - Vector3.up * size / 2, Vector3.one * size, Look.Gold, glow);
      }
    }
  }
}
