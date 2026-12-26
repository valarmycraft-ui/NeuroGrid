using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>The plate above the crates: which ones stand there, with small signs beside it to see others or to mark them.</summary>
  sealed class RoomHead : Pointable, INamed, IDisposable {
    const float Width = 0.96f, Height = 0.32f, Edge = 0.17f, Step = 0.2f;

    sealed class Sign {
      public Icon Icon;
      public Func<string> Words;
      public Action Run;
      public Func<bool> On;
      public bool Enabled;
      public float X;
    }

    readonly Boxes plate = new Boxes(Make.Block, 4), cards = new Boxes(Make.Card, 8);
    readonly Tag title, count, hint;
    readonly List<Sign> signs = new List<Sign>();
    Vector3 at;
    Quaternion turn = Quaternion.identity;
    int over = -1;

    public RoomHead() {
      title = new Tag("", default) { Facing = false, Plate = false, Size = 0.1f, MaxWidth = Width - 0.1f, Range = 20, Weight = 5 };
      count = new Tag("", default) { Facing = false, Plate = false, Size = 0.054f, MaxWidth = Width - 0.1f, Range = 8, Color = Look.Quiet };
      hint = new Tag("", default) { Over = true, Size = 0.03f, MaxWidth = 1.4f, Weight = 90, Shown = false };
      Enabled = false;
      Ng.Pointing.Add(this);
    }
    public void Dispose() {
      Ng.Pointing.Remove(this);
      foreach (var tag in new[] { title, count, hint }) tag.Dispose();
      plate.Dispose();
      cards.Dispose();
    }

    public void Hide() {
      Enabled = title.Shown = count.Shown = hint.Shown = plate.Shown = cards.Shown = false;
      over = -1;
    }

    public void Set(Pose pose, Func<string> words, Func<string> note) {
      (at, turn) = (pose.position, pose.rotation);
      Enabled = title.Shown = count.Shown = plate.Shown = cards.Shown = true;
      hint.Shown = false;
      over = -1;
      signs.Clear();
      cards.Clear();
      plate.Clear();
      plate.Add(new Box(at, new Vector3(Width, Height, 0.05f), Look.Cyan, 0.1f) { Turn = turn });
      (title.Words, count.Words, title.Turn, count.Turn) = (words, note, turn, turn);
      title.At = World(0, Height * 0.66f, -0.032f);
      count.At = World(0, Height * 0.23f, -0.032f);
    }

    Vector3 World(float x, float y, float z) => at + turn * new Vector3(x, y, z);

    /// <summary>`place`: 1 is the first one to the right of the plate, -1 the first one to the left.</summary>
    public void Add(int place, Icon icon, Func<string> words, Action run, Func<bool> on = null, bool enabled = true) {
      var sign = new Sign { Icon = icon, Words = words, Run = run, On = on, Enabled = enabled, X = Mathf.Sign(place) * (Width / 2 + 0.115f + (Mathf.Abs(place) - 1) * Step) };
      signs.Add(sign);
      cards.Add(new Box(World(sign.X, 0.06f, 0), new Vector3(Edge, Edge, 0.02f), Look.Cyan, 0.1f) { Turn = turn, Ink = Look.Cyan, Icon = icon });
      Refresh();
    }

    public void Refresh() {
      for (var i = 0; i < signs.Count; i++) cards.SetMarks(i, (i == over ? Mark.Hot : 0) | (signs[i].On?.Invoke() == true ? Mark.Chosen : 0) | (signs[i].Enabled ? 0 : Mark.Dim));
    }

    public override bool Meets(Ray ray, out float distance) {
      distance = float.PositiveInfinity;
      var back = Quaternion.Inverse(turn);
      var (from, way) = (back * (ray.origin - at), back * ray.direction);
      if (way.z < 0.01f || from.z > 0) return false;
      distance = -from.z / way.z;
      var hit = from + way * distance;
      return hit.y > 0 && hit.y < Height && Mathf.Abs(hit.x) < Width / 2 + 0.115f + Step * 1.5f && (Mathf.Abs(hit.x) < Width / 2 || SignAt(hit) >= 0);
    }

    int SignAt(Vector3 local) => signs.FindIndex(sign => Mathf.Abs(local.x - sign.X) < Edge * 0.56f);
    int SignOver(Vector3 world) => SignAt(Quaternion.Inverse(turn) * (world - at));

    public override void Hover(Hand hand, Vector3 at) => Over(hand, SignOver(at));
    public override void Leave(Hand hand) => Over(hand, -1);

    void Over(Hand hand, int index) {
      if (index == over) return;
      over = index;
      Refresh();
      hint.Shown = index >= 0;
      if (index < 0) return;
      hint.Words = signs[index].Words;
      hint.At = World(signs[index].X, Height + 0.03f, -0.1f);
      hand.Buzz(0.08f, 0.008f);
      Ng.Sound?.Play(Cue.Hover, at);
    }

    public override void Press(Hand hand, Vector3 at) {
      var index = SignOver(at);
      if (index >= 0 && signs[index].Enabled) signs[index].Run();
    }

    public void Names(Action<string, Vector3> tell) {
      foreach (var sign in signs) if (sign.Enabled) tell(sign.Words(), World(sign.X, 0.06f + Edge / 2, -0.001f));
    }
    public override string ToString() => "Kistenschild";
  }
}
