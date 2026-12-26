using System;
using System.Collections.Generic;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Short notes a little below where the user looks, and on a screen above the bar at its lower edge, where neither the sign of the room nor another board
  /// is, and crates and shelves only if there is no other place. They go by themselves, and nothing can be pressed on them or is kept from being pressed by them.
  /// </summary>
  sealed class DialogNotes : IDisposable {
    const int Most = 3, Remembered = 40, MostWaiting = 6;
    const float Far = 0.92f, Aside = 38, Farthest = 1.7f, Nearest = 0.4f, Seconds = 3.2f, PerLetter = 0.05f, Longest = 12, Spacing = 0.012f, Narrow = 0.26f, Wide = 0.62f, Follow = 9, LookSeconds = 0.25f;
    /// <summary>Where they may be, the best place first: degrees to the side, and of their upper edge from the level of the eyes. Above 0 it is the lower edge.</summary>
    static readonly (float Side, float Edge)[] places = { (0, -8), (15, -8), (-15, -8), (0, -20), (28, -8), (-28, -8), (0, -30), (28, -20), (-28, -20), (0, 21) };

    sealed class Note {
      public Board Board;
      public Label Words;
      public string Text = "";
      public NoticeKind Kind;
      public float Left;
      public string Room;
    }

    readonly List<Note> shown = new List<Note>(), free = new List<Note>();
    readonly Queue<(string Text, NoticeKind Kind, string Room)> waiting = new Queue<(string, NoticeKind, string)>();
    /// <summary>The last ones, for tests.</summary>
    public readonly List<string> Past = new List<string>();
    /// <summary>Middle of all of them, relative to Space.</summary>
    Vector3 anchor;
    /// <summary>Where the eyes were when the user got the first one, and the direction they looked in.</summary>
    Vector3 stood;
    float yaw, wait;
    string room = "";
    int place = Nowhere;
    const int Nowhere = -2;
    /// <summary>What it costs to hide a board, the crate that is meant, and to stand above the eyes, where the sign of the room is. To hide other things from edge to edge costs 1, and each place a little more than the one before it.</summary>
    const float HidesBoard = 100, HidesMeant = 40, Above = 2, Later = 0.05f;
    /// <summary>From here on they look for another place. Things farther away than this do not count.</summary>
    const float TooMuch = 5, ThingsFar = 6;
    /// <summary>How many rays look for what is behind them, across and down.</summary>
    const int Across = 5, Down = 3;

    public void Add(string text, NoticeKind kind) {
      if (string.IsNullOrWhiteSpace(text)) return;
      Past.Add(text);
      if (Past.Count > Remembered) Past.RemoveAt(0);
      foreach (var note in shown) {
        if (note.Text != text) continue;
        note.Left = Time(text, kind);
        return;
      }
      // What went wrong does not wait for what went well.
      var least = kind == NoticeKind.Bad && shown.Count >= Most ? shown.Find(note => note.Kind != NoticeKind.Bad) : null;
      if (least != null) Take(least);
      if (shown.Count < Most) Show(text, kind, Here);
      else if (waiting.Count < MostWaiting || kind == NoticeKind.Bad) waiting.Enqueue((text, kind, Here));
    }

    static float Time(string text, NoticeKind kind) => Mathf.Min(Longest, (Seconds + text.Length * PerLetter) * (kind == NoticeKind.Bad ? 1.5f : 1));

    static string Here => Ng.Rooms?.Path ?? "";
    static bool OnScreen => Ng.Rig is { Desktop: true };
    /// <summary>In VR they stand in the room, on a screen they belong to the picture.</summary>
    static Transform Space => Ng.Rig == null ? Look.Eye : OnScreen ? Ng.Rig.Head : Ng.Rig.Room;

    void Show(string text, NoticeKind kind, string where) {
      if (Look.Eye == null) return;
      var note = free.Count > 0 ? free[free.Count - 1] : Make();
      free.Remove(note);
      (note.Text, note.Kind, note.Left, note.Room) = (text, kind, Time(text, kind), where);
      var color = kind == NoticeKind.Good ? Look.Green : kind == NoticeKind.Bad ? Look.Red : Look.Cyan;
      note.Board.Tint = color;
      (note.Words.Icon, note.Words.IconColor) = (kind == NoticeKind.Good ? Icon.Check : kind == NoticeKind.Bad ? Icon.Warning : Icon.Info, color);
      note.Words.Say(text);
      note.Board.SetWidth(Mathf.Clamp(Look.Width(text) * Ui.Size + 0.105f, Narrow, Wide));
      note.Board.At.SetParent(Space, false);
      note.Board.Fit();
      if (shown.Count == 0) Aim();
      shown.Add(note);
      place = Nowhere;
      FindPlace();
      note.Board.Show(true);
      Arrange(1);
      if (kind == NoticeKind.Bad) Ng.Sound?.Play(Cue.Error);
    }

    void Take(Note note) {
      note.Board.Show(false);
      shown.Remove(note);
      free.Add(note);
    }

    static Note Make() {
      var board = new Board((string)null, Wide, 0, false) { Level = 30, Movable = false, Enabled = false };
      var words = board.Body.Text("");
      words.Lines = 5;
      return new Note { Board = board, Words = words };
    }

    void Aim() {
      place = Nowhere;
      var eye = Look.Eye;
      stood = Space.InverseTransformPoint(eye.position);
      yaw = OnScreen ? 0 : (Ng.Rig?.Yaw ?? eye.eulerAngles.y) - Space.eulerAngles.y;
    }

    float High {
      get {
        var high = -Spacing;
        foreach (var note in shown) high += note.Board.Height + Spacing;
        return high;
      }
    }

    /// <summary>The first place where they hide nothing, or else the one where they hide the least.</summary>
    void FindPlace() {
      wait = LookSeconds;
      var half = Mathf.Atan(High / 2 / Far) * Mathf.Rad2Deg;
      var wide = 0f;
      foreach (var note in shown) wide = Mathf.Max(wide, Mathf.Atan(note.Board.Width / 2 / Far) * Mathf.Rad2Deg);
      // They do not wander while they are in nobody's way.
      if (place == Nowhere || Hides(place, wide, half) > TooMuch) {
        var least = float.PositiveInfinity;
        for (var i = OnScreen ? -1 : 0; i < places.Length && least > i * Later; i++) {
          var cost = Hides(i, wide, half);
          if (cost < least) (place, least) = (i, cost);
        }
      }
      var (side, up) = Middle(place, half);
      anchor = stood + Quaternion.Euler(-up, yaw + side, 0) * Vector3.forward * Far;
    }

    static (float Side, float Up) Middle(int place, float half) {
      // The bar at the lower edge of the picture is about as high as this.
      if (place < 0) return (0, -Ng.Rig.Camera.fieldOfView / 2 + 7.5f + half);
      var (side, edge) = places[place];
      return (side, edge > 0 ? edge + half : edge - half);
    }

    float Hides(int place, float wide, float half) {
      var (side, up) = Middle(place, half);
      var cost = (up > 0 ? Above : 0) + Mathf.Max(0, place) * Later;
      foreach (var board in Ui.Boards) {
        if (board.Level == Ui.Note) continue;
        var to = Space.InverseTransformPoint(board.At.position) - stood;
        var away = to.magnitude;
        if (away > 2.5f || away < 0.05f) continue;
        // Boards face the user, so their size does not change with the angle, but their scale may.
        var scale = board.At.lossyScale.x / away * Mathf.Rad2Deg;
        var at = Quaternion.LookRotation(to).eulerAngles;
        if (Mathf.Abs(Mathf.DeltaAngle(at.y, yaw + side)) < wide + board.Width / 2 * scale && Mathf.Abs(-Mathf.DeltaAngle(0, at.x) - up) < half + board.Height / 2 * scale) cost += HidesBoard;
      }
      if (Ng.Pointing is not { } pointing) return cost;
      for (var i = 0; i < pointing.All.Count; i++) {
        var thing = pointing.All[i];
        if (!thing.Enabled || thing is not INamed) continue;
        var weight = thing is Crate crate && Ng.Rooms is Rooms rooms && rooms.IsPointed(crate.Folder) ? HidesMeant : 1f / (Across * Down);
        for (var ray = 0; ray < Across * Down; ray++) {
          var (x, y) = (ray % Across / (Across - 1f) * 2 - 1, ray / Across / (Down - 1f) * 2 - 1);
          var way = Quaternion.Euler(-up - y * half, yaw + side + x * wide, 0) * Vector3.forward;
          if (!thing.Meets(new Ray(Space.TransformPoint(stood), Space.TransformDirection(way)), out var distance) || distance > ThingsFar) continue;
          cost += weight;
          if (weight == HidesMeant) break;
        }
      }
      return cost;
    }

    void Arrange(float part) {
      var way = Quaternion.LookRotation(anchor - stood);
      var down = -High / 2;
      for (var i = 0; i < shown.Count; i++) {
        var board = shown[i].Board;
        var goal = anchor - way * Vector3.up * (down + board.Height / 2);
        // A new one is at its place at once, the others move up calmly.
        var at = i == shown.Count - 1 && part == 1 ? goal : Vector3.Lerp(board.At.localPosition, goal, part == 1 ? 0 : part);
        board.At.SetLocalPositionAndRotation(at, Quaternion.LookRotation(at - stood));
        down += board.Height + Spacing;
      }
    }

    /// <summary>What did not work in the old room is no news in the next one. What was told on arrival stays.</summary>
    void ChangeRoom() {
      room = Here;
      for (var i = shown.Count - 1; i >= 0; i--) if (Old(shown[i].Kind, shown[i].Room)) Take(shown[i]);
      for (var i = waiting.Count; i > 0; i--) {
        var next = waiting.Dequeue();
        if (!Old(next.Kind, next.Room)) waiting.Enqueue(next);
      }
    }
    bool Old(NoticeKind kind, string where) => kind == NoticeKind.Bad && where != room;

    public void Update(float dt) {
      if (room != Here) ChangeRoom();
      if (shown.Count == 0) {
        if (waiting.Count == 0) return;
      } else {
        for (var i = shown.Count - 1; i >= 0; i--) {
          var note = shown[i];
          if ((note.Left -= dt) > 0) continue;
          Take(note);
        }
        if (shown.Count == 0) return;
        if (!OnScreen) {
          var (eye, at) = (Look.Eye, Space.TransformPoint(anchor));
          var away = Vector3.Distance(eye.position, at);
          if (Mathf.Abs(Mathf.DeltaAngle(eye.eulerAngles.y, Space.eulerAngles.y + yaw)) > Aside || away > Farthest || away < Nearest) {
            Aim();
            wait = 0;
          }
        }
        // Another board may have opened there.
        if ((wait -= dt) <= 0) FindPlace();
        Arrange(1 - Mathf.Exp(-dt * Follow));
      }
      if (shown.Count >= Most || waiting.Count == 0) return;
      var next = waiting.Dequeue();
      Show(next.Text, next.Kind, next.Room);
    }

    public void Dispose() {
      foreach (var note in shown) note.Board.Dispose();
      foreach (var note in free) note.Board.Dispose();
    }
  }
}
