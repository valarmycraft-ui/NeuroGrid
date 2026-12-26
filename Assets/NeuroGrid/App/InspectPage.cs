using System;
using System.Collections.Generic;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// A text to read, or names and values below each other. Lines are broken where the board ends. Stick, wheel and pulling scroll it. Only the
  /// lines in sight have letters, so its length does not matter.
  /// </summary>
  public sealed class InspectPage : Piece {
    const float Edge = 0.014f, Bar = 0.02f, NameWidth = 0.15f, FollowRate = 16, Friction = 3.5f, StopSpeed = 0.01f;

    /// <summary>One line on the board: a piece of a paragraph.</summary>
    struct Line { public int Paragraph, From, Length; }
    sealed class View {
      public Letters Name, Text;
      public int Index = -1;
    }

    readonly List<(string Name, string Text)> paragraphs = new List<(string, string)>();
    readonly List<Line> lines = new List<Line>();
    readonly List<View> views = new List<View>();
    float size = Ui.Small * 1.1f, brokenWidth, brokenSize;
    float offset, goal, speed, pullFrom, pullOffset, lastPull, pullSpeed;
    bool facts, onBar, stale = true, moved = true;

    /// <summary>Height of the letters.</summary>
    public float Size {
      get => size;
      set {
        if (value == size) return;
        // The same place of the text stays at the top.
        var share = Total > 0 ? offset / Total : 0;
        size = value;
        stale = true;
        Break();
        offset = goal = Limit(share * Total);
      }
    }
    public bool IsEmpty => paragraphs.Count == 0;

    public void Show(string text) {
      paragraphs.Clear();
      facts = false;
      foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ").Split('\n')) paragraphs.Add((null, line));
      Begin();
    }

    /// <summary>`keep` stays at the same place, for more of the same.</summary>
    public void Show(IEnumerable<(string Name, string Value)> list, bool keep = false) {
      paragraphs.Clear();
      facts = true;
      foreach (var (name, value) in list) paragraphs.Add((name, value.Replace('\n', ' ').Replace('\r', ' ')));
      Begin(keep);
    }

    public void Clear() {
      paragraphs.Clear();
      Begin();
    }

    void Begin(bool keep = false) {
      stale = true;
      if (!keep) offset = goal = 0;
      speed = 0;
      Break();
      offset = goal = Limit(offset);
    }

    float LineHeight => size * (facts ? 1.6f : 1.32f);
    float Total => lines.Count * LineHeight;
    float Inside => Area.height - 2 * Edge * 0.6f;
    float Limit(float value) => Mathf.Clamp(value, 0, Mathf.Max(0, Total - Inside));
    bool Overflows => Total > Inside + 0.001f;
    float TextLeft => Edge + (facts ? NameWidth : 0);

    /// <summary>Finds out where each line ends.</summary>
    void Break() {
      var width = Area.width - TextLeft - Edge - Bar;
      if (width <= 0 || !stale && width == brokenWidth && size == brokenSize) return;
      (stale, brokenWidth, brokenSize) = (false, width, size);
      lines.Clear();
      var room = width / size;
      for (var i = 0; i < paragraphs.Count; i++) {
        var text = paragraphs[i].Text;
        var from = 0;
        do {
          int at = from, space = -1;
          for (var used = 0f; at < text.Length; at++) {
            used += Look.Width(text[at]);
            if (used > room && at > from) break;
            if (text[at] == ' ' || text[at] == '\\' || text[at] == '-') space = at;
          }
          if (at < text.Length) {
            if (space > from) at = space + 1;
            else if (char.IsLowSurrogate(text[at]) && at - 1 > from) at--;
          }
          lines.Add(new Line { Paragraph = i, From = from, Length = at - from });
          from = at;
        } while (from < text.Length);
      }
      foreach (var view in views) view.Index = -1;
      moved = true;
      Repaint();
    }

    public override bool Clickable => true;
    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      Break();
      offset = goal = Limit(offset);
      foreach (var view in views) view.Index = -1;
      moved = true;
    }

    protected internal override void Press(Vector2 at) {
      base.Press(at);
      (onBar, speed, pullFrom, lastPull, pullSpeed, pullOffset) = (Overflows && at.x > Area.xMax - Bar * 1.6f, 0, at.y, at.y, 0, goal = offset);
    }
    protected internal override void Drag(Vector2 at) {
      if (onBar) {
        goal = Limit((Area.yMax - at.y - Thumb / 2) / Mathf.Max(0.001f, Area.height - Thumb) * (Total - Inside));
        return;
      }
      goal = offset = Limit(pullOffset + at.y - pullFrom);
      pullSpeed = Mathf.Lerp(pullSpeed, (at.y - lastPull) / Mathf.Max(Time.unscaledDeltaTime, 0.004f), 0.3f);
      lastPull = at.y;
      moved = true;
    }
    protected internal override void Click(Vector2 at) {
      base.Click(at);
      LetGo();
    }
    protected internal override void Cancel() {
      base.Cancel();
      LetGo();
    }
    void LetGo() {
      if (!onBar) speed = Mathf.Clamp(pullSpeed, -4, 4);
      onBar = false;
    }

    protected internal override bool Scroll(float amount) {
      if (!Overflows) return false;
      goal = Limit(goal - amount * LineHeight * 1.5f);
      speed = 0;
      return true;
    }

    protected internal override void Tick(float dt) {
      base.Tick(dt);
      if (speed != 0) {
        goal = offset = Limit(offset + speed * dt);
        speed *= Mathf.Exp(-dt * Friction);
        if (Mathf.Abs(speed) < StopSpeed) speed = 0;
        moved = true;
      } else if (goal != offset) {
        offset += (goal - offset) * (1 - Mathf.Exp(-dt * FollowRate));
        if (Mathf.Abs(goal - offset) < 0.0002f) offset = goal;
        moved = true;
      }
      if (moved) Lay();
    }

    void Lay() {
      moved = false;
      if (Area.height <= 0) return;
      var high = LineHeight;
      var wanted = Mathf.CeilToInt(Inside / high) + 1;
      while (views.Count < wanted) views.Add(new View());
      var first = (int)(offset / high);
      var top = Area.yMax - Edge * 0.6f;
      for (var i = 0; i < views.Count; i++) {
        var view = views[i];
        var index = first + (int)Mathf.Repeat(i - first % views.Count, views.Count);
        if (index >= lines.Count || index >= first + wanted) {
          Blank(view);
          continue;
        }
        var y = top - (index + 1) * high + offset;
        view.Text ??= Board.NewLetters();
        var line = lines[index];
        var (name, text) = paragraphs[line.Paragraph];
        var place = new Rect(Area.xMin + TextLeft, y, Area.width - TextLeft - Edge, high);
        view.Text.Put(place, view.Index == index ? view.Text.Shown : text.Substring(line.From, line.Length), size, Look.White);
        view.Text.Clip(top - Inside, top);
        if (facts && line.From == 0 && name != null) {
          view.Name ??= Board.NewLetters();
          view.Name.Put(new Rect(Area.xMin + Edge, y, NameWidth - 0.01f, high), Look.Fit(name, NameWidth - 0.01f, size), size, Look.Quiet);
          view.Name.Clip(top - Inside, top);
        } else view.Name?.Say("");
        view.Index = index;
      }
      Repaint();
    }

    static void Blank(View view) {
      view.Index = -1;
      view.Text?.Say("");
      view.Name?.Say("");
    }

    float Thumb => Mathf.Max(0.03f, Area.height * Inside / Total);

    protected internal override void Paint(Paint paint) {
      paint.Plate(Area, 0.007f, new Color(0.01f, 0.035f, 0.055f, 0.6f), Look.Of(Board.Tint, 0.2f));
      if (!Overflows) return;
      var thumb = Thumb;
      var x = Area.xMax - Bar * 0.6f;
      paint.Plate(new Rect(x - 0.001f, Area.yMin + 0.004f, 0.002f, Area.height - 0.008f), 0.001f, Look.Of(Look.Quiet, 0.25f), default, 0);
      paint.Plate(new Rect(x - 0.004f, Area.yMax - thumb - offset / (Total - Inside) * (Area.height - thumb), 0.008f, thumb), 0.004f, Look.Of(Board.Tint, onBar ? 1 : 0.65f), default, 0, onBar ? 0.6f : 0.2f);
    }

    protected internal override void Hide() {
      foreach (var view in views) Blank(view);
      moved = true;
    }
    protected internal override void Remove() {
      foreach (var view in views) {
        if (view.Name != null) Board.Drop(view.Name);
        if (view.Text != null) Board.Drop(view.Text);
      }
      views.Clear();
    }
  }
}
