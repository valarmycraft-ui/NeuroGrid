using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>One segment of the wheel: a command, or the way to another page.</summary>
  sealed class WheelItem {
    public Command Command;
    /// <summary>Only for the way to another page.</summary>
    public Func<string> Words;
    public Icon Icon;
    public Action Turn;

    public string Text => Command != null ? Command.ShortTitle : Words();
    public Icon Symbol => Command?.Icon ?? Icon;
    public bool Possible => Command == null || Command.Possible;
    public bool Grave => Command is { Grave: true };
    public bool On => Command?.OnIf?.Invoke() ?? false;
  }

  /// <summary>Draws the wheel and tells which segment is pointed at. What is chosen, and what follows from that, is up to Wheel.</summary>
  sealed class WheelDial : Piece {
    public const float Outer = 0.215f, Inner = 0.088f, Head = 0.062f;
    const float Gap = 1.6f, LabelAt = 0.153f, GrowRate = 10, HeadGap = 0.014f;
    public const float Size = 2 * (Outer + 0.012f);

    readonly Action<int> picked;
    readonly float[] heat = new float[Wheel.Most];
    readonly Letters[] words = new Letters[Wheel.Most];
    readonly Letters[] middle = new Letters[2];
    Letters about;
    IReadOnlyList<WheelItem> items = Array.Empty<WheelItem>();
    string subject = "";
    float refused;
    int over = -1, overFrame;

    public int Chosen = -1;
    /// <summary>What a hand points at in this frame, or -1.</summary>
    public int Over => overFrame >= Time.frameCount - 1 ? over : -1;

    public string Subject => subject;
    public WheelDial(Action<int> picked) => (this.picked, Height) = (picked, Size + Head + HeadGap);

    public override bool Clickable => true;
    Vector2 Middle => new Vector2(Area.center.x, Area.yMin + Size / 2);
    float Step => 360f / Mathf.Max(1, items.Count);

    /// <summary>`subject` tells what all of it is for.</summary>
    public void Set(IReadOnlyList<WheelItem> items, string subject) {
      (this.items, this.subject, Chosen, over) = (items, subject, -1, -1);
      Array.Clear(heat, 0, heat.Length);
      Write();
      Repaint();
    }

    public void Refuse() => refused = 1;

    /// <summary>The segment in a direction from the middle, clockwise from above.</summary>
    public int Toward(Vector2 way) => items.Count == 0 ? -1 : Mathf.RoundToInt(Mathf.Repeat(Mathf.Atan2(way.x, way.y) * Mathf.Rad2Deg, 360) / Step) % items.Count;

    int At(Vector2 at) {
      var way = at - Middle;
      return way.magnitude < Inner * 0.92f || way.magnitude > Outer + 0.03f ? -1 : Toward(way);
    }

    protected internal override void Hover(Vector2 at) => (over, overFrame) = (At(at), Time.frameCount);
    protected internal override void Click(Vector2 at) {
      base.Click(at);
      picked(At(at));
    }

    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      Write();
    }
    protected internal override void Reread() => Write();

    Vector2 Label(int i) {
      var angle = i * Step * Mathf.Deg2Rad;
      return Middle + new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * LabelAt;
    }

    void Write() {
      if (Area.width <= 0) return;
      about ??= Board.NewLetters();
      var line = HeadRect;
      about.Put(line, Look.Fit(subject, line.width - 0.03f, Ui.Size), Ui.Size, Look.White, Side.Middle);
      for (var i = 0; i < words.Length; i++) {
        if (i >= items.Count) {
          words[i]?.Say("");
          continue;
        }
        words[i] ??= Board.NewLetters();
        var at = Label(i);
        // As much room as the segment has at the height of the text.
        const float wide = 0.114f, high = 0.026f;
        var said = items[i].Text;
        var size = Mathf.Clamp(wide / Mathf.Max(0.01f, Look.Width(said)), Ui.Small * 0.8f, Ui.Small);
        words[i].Put(new Rect(at.x - wide / 2, at.y - 0.036f, wide, high), Look.Fit(said, wide + 0.001f, size), size, Ink(i), Side.Middle);
      }
      WriteMiddle();
    }

    int written = -2;
    void WriteMiddle() {
      written = Chosen;
      for (var i = 0; i < 2; i++) middle[i] ??= Board.NewLetters();
      const float wide = Inner * 1.72f;
      var item = Chosen >= 0 && Chosen < items.Count ? items[Chosen] : null;
      if (item == null) {
        middle[0].Put(new Rect(Middle.x - wide / 2, Middle.y - 0.04f, wide, 0.03f), L.T("Wählen", "Choose"), Ui.Small, Look.Quiet, Side.Middle);
        middle[1].Say("");
        return;
      }
      var (title, text) = (item.Command?.Title ?? item.Text, item.Command == null ? "" : item.Possible ? "" : item.Command.Problem);
      if (text.Length == 0) {
        middle[0].Put(new Rect(Middle.x - wide / 2, Middle.y - 0.045f, wide, 0.072f), title, Ui.Small, Look.White, Side.Middle, 3);
        middle[1].Say("");
      } else {
        middle[0].Say("");
        middle[1].Put(new Rect(Middle.x - wide / 2, Middle.y - 0.066f, wide, 0.108f), text, Ui.Small * 0.86f, Color.Lerp(Look.Orange, Look.White, 0.5f), Side.Middle, 6);
      }
    }

    Rect HeadRect {
      get {
        var wide = Mathf.Clamp(Look.Width(subject) * Ui.Size + 0.05f, 0.16f, Size);
        return new Rect(Area.center.x - wide / 2, Area.yMax - Head + 0.012f, wide, Head - 0.018f);
      }
    }

    Color Ink(int i) => !items[i].Possible ? Look.Of(Look.Quiet, 0.5f) : Color.Lerp(items[i].Grave ? Color.Lerp(Look.Red, Look.White, 0.45f) : Look.White, Color.white, heat[i]);

    protected internal override void Tick(float dt) {
      base.Tick(dt);
      if (refused > 0) {
        refused = Mathf.Max(0, refused - dt * 3);
        Repaint();
      }
      for (var i = 0; i < items.Count; i++) {
        var now = Mathf.MoveTowards(heat[i], i == Chosen ? 1 : 0, dt * GrowRate);
        if (now == heat[i]) continue;
        heat[i] = now;
        Repaint();
      }
      if (written != Chosen) WriteMiddle();
    }

    protected internal override void Paint(Paint paint) {
      var tint = Board.Tint;
      var middle = Middle;
      paint.Plate(HeadRect, 0.008f, Look.Of(Look.Black, 0.88f), Look.Of(tint, 0.6f), 0.0012f, 0.15f, 0.01f);
      for (var i = 0; i < items.Count; i++) {
        var item = items[i];
        var color = item.Grave ? Look.Red : tint;
        var (possible, hot) = (item.Possible, heat[i]);
        var grow = 0.009f * hot * (possible ? 1 : 0.3f);
        var fill = Color.Lerp(new Color(0.03f, 0.085f, 0.13f, 0.93f), Look.Of(Color.Lerp(color, Color.black, 0.5f), 0.97f), possible ? hot : hot * 0.25f);
        if (item.On) fill = Color.Lerp(fill, Look.Of(Color.Lerp(color, Color.black, 0.45f), 0.95f), 0.6f);
        if (!possible && i == Chosen) fill = Color.Lerp(fill, Look.Of(Look.Orange, 0.6f), refused * 0.7f);
        paint.Sector(middle, Inner + grow * 0.4f, Outer + grow, i * Step - Step / 2 + Gap / 2, i * Step + Step / 2 - Gap / 2, fill, Look.Of(color, possible ? Mathf.Lerp(0.45f, 1, hot) : 0.16f + 0.3f * hot), 0.0014f, possible ? hot * 0.8f : 0);
        var at = Label(i);
        const float edge = 0.044f;
        var ink = !possible ? Look.Of(Look.Quiet, 0.45f) : Color.Lerp(color, Color.white, hot * 0.6f);
        paint.Icon(new Rect(at.x - edge / 2, at.y - 0.008f, edge, edge), item.Symbol, ink, possible ? 0.25f + hot * 0.5f : 0);
        words[i]?.Tone(Ink(i));
      }
      const float hub = Inner - 0.007f;
      paint.Plate(new Rect(middle.x - hub, middle.y - hub, hub * 2, hub * 2), hub, Look.Of(Look.Black, 0.9f), Look.Of(tint, 0.35f), 0.0012f);
      var chosen = Chosen >= 0 && Chosen < items.Count ? items[Chosen] : null;
      if (chosen != null && !chosen.Possible) return;
      const float symbol = 0.05f;
      paint.Icon(new Rect(middle.x - symbol / 2, middle.y + (chosen == null ? -0.004f : 0.024f), symbol, symbol), chosen?.Symbol ?? Icon.Hand, chosen == null ? Look.Of(Look.Quiet, 0.7f) : chosen.Grave ? Look.Red : tint, 0.3f);
    }

    protected internal override void Hide() => Remove();
    protected internal override void Remove() {
      if (about != null) Board.Drop(about);
      about = null;
      for (var i = 0; i < words.Length; i++) {
        if (words[i] != null) Board.Drop(words[i]);
        words[i] = null;
      }
      for (var i = 0; i < 2; i++) {
        if (middle[i] != null) Board.Drop(middle[i]);
        middle[i] = null;
      }
    }

    protected internal override void AddButtons(List<BoardButton> all) {
      for (var i = 0; i < items.Count; i++) all.Add(Board.Named(items[i].Text, Label(i), items[i].Possible, items[i].On));
    }
  }
}
