using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Marking by sweeping: the first thing decides whether marks are set or taken away, and everything the ray crosses until the trigger is let
  /// go gets the same. Works across shelves and crates, and never does anything else than marking.
  /// </summary>
  sealed class SelectSweep {
    /// <summary>Degrees between two looks at what is there, so that a quick hand leaves nothing out.</summary>
    const float Fine = 0.8f;
    const int MaxSteps = 24;

    readonly Func<Ray, Entry> find;
    Hand hand;
    /// <summary>Null as long as nothing was crossed yet.</summary>
    bool? on;
    Ray last;
    readonly HashSet<string> done = new HashSet<string>(Paths.Precise);

    public SelectSweep(Func<Ray, Entry> find) => this.find = find;

    public bool Active => hand != null;

    /// <summary>`entry` null: it begins in the empty space next to things.</summary>
    public void Begin(Hand hand, Entry entry) {
      (this.hand, last, on) = (hand, hand.Ray, null);
      done.Clear();
      if (entry != null) Mark(entry);
    }

    public void End() => hand = null;

    public void Update() {
      if (hand == null) return;
      if (!hand.Trigger || !hand.Present) {
        End();
        return;
      }
      var ray = hand.Ray;
      // Boards are in front of everything, whatever lies behind them is not meant.
      if (hand.Touching is Board) {
        last = ray;
        return;
      }
      var steps = Mathf.Clamp(Mathf.CeilToInt(Vector3.Angle(last.direction, ray.direction) / Fine), 1, MaxSteps);
      for (var i = 1; i <= steps; i++) {
        var t = i / (float)steps;
        if (find(new Ray(Vector3.Lerp(last.origin, ray.origin, t), Vector3.Slerp(last.direction, ray.direction, t))) is { } entry) Mark(entry);
      }
      last = ray;
    }

    void Mark(Entry entry) {
      if (!done.Add(entry.Path)) return;
      on ??= !Ng.Selection.Has(entry.Path);
      if (Ng.Selection.Has(entry.Path) == on) return;
      if (on == true) Ng.Selection.Add(entry);
      else Ng.Selection.Remove(entry.Path);
      hand?.Buzz(0.25f, 0.015f);
      Ng.Sound?.Play(on == true ? Cue.Select : Cue.Deselect);
    }
  }
}
