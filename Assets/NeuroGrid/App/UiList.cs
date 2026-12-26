using System;
using System.Collections.Generic;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>What one row of a list shows. Everything is empty when it is handed over for filling.</summary>
  public sealed class ListRow {
    public Icon Icon;
    public Color? IconColor;
    /// <summary>Loses its middle if it is too long, so that endings stay readable.</summary>
    public string Text;
    /// <summary>At the right end, such as a size.</summary>
    public string Note;
    /// <summary>A second, smaller line. The row height should be 0.06 or more then.</summary>
    public string Second;
    /// <summary>Selected: a bar at the side and a check mark.</summary>
    public bool On;
    public bool Dim;
    internal void Reset() => (Icon, IconColor, Text, Note, Second, On, Dim) = (Icon.None, null, null, null, null, false, false);
  }

  /// <summary>
  /// A long list. Only the rows in sight exist and get filled, so its length does not matter. Stick, wheel, pulling and the bar at its side scroll it.
  /// A pull that scrolls does not press anything.
  /// </summary>
  public sealed class ListView : Piece {
    const float PullStart = 0.012f, Bar = 0.02f, StopSpeed = 0.01f, Friction = 3.5f, FollowRate = 16;

    sealed class View {
      public readonly ListRow Row = new ListRow();
      public Letters Text, Note, Second;
      public int Index = -1;
      public float Heat;
    }

    readonly Action<int, ListRow> fill;
    readonly Action<int> pressed;
    readonly List<View> views = new List<View>();
    public float RowHeight = 0.046f;
    /// <summary>Said in the middle while the list is empty.</summary>
    public Func<string> Empty;
    /// <summary>The row a hand points at, or -1.</summary>
    public int Over { get; private set; } = -1;
    /// <summary>Called when that changes.</summary>
    public Action<int> Hovered;

    Letters empty;
    int count, down = -1;
    /// <summary>Metres from the top. Double, because a hundred thousand rows are kilometres.</summary>
    double offset, goal;
    double pullOffset;
    float speed, pullFrom, lastPull, pullSpeed;
    bool pulling, onBar, moved = true;

    public ListView(Action<int, ListRow> fill, Action<int> pressed) => (this.fill, this.pressed) = (fill, pressed);

    /// <summary>Setting it fills all rows again and stays at the same place if that still exists.</summary>
    public int Count {
      get => count;
      set {
        count = Mathf.Max(0, value);
        Refill();
      }
    }

    /// <summary>After what the rows show has changed.</summary>
    public void Refill() {
      foreach (var view in views) view.Index = -1;
      goal = Limit(goal);
      offset = Limit(offset);
      moved = true;
      Repaint();
    }

    /// <summary>Brings a row into sight, or into the middle.</summary>
    public void ScrollTo(int index, bool middle = false, bool now = true) {
      var top = index * (double)RowHeight;
      if (middle) goal = top - (Area.height - RowHeight) / 2;
      else if (top < goal) goal = top;
      else if (top + RowHeight > goal + Area.height) goal = top + RowHeight - Area.height;
      goal = Limit(goal);
      speed = 0;
      if (now) offset = goal;
      moved = true;
      Repaint();
    }
    /// <summary>The first row in sight.</summary>
    public int First => (int)(offset / RowHeight);

    double Limit(double value) => Math.Max(0, Math.Min(value, count * (double)RowHeight - Area.height));
    bool Overflows => count * (double)RowHeight > Area.height + 0.001f;

    public override bool Clickable => true;

    protected internal override float WantedHeight(float width) => Height > 0 ? Height : RowHeight * Mathf.Clamp(count, 1, 8);

    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      Refill();
    }

    int RowAt(Vector2 at) {
      if (at.x > Area.xMax - (Overflows ? Bar : 0)) return -1;
      var index = (int)Math.Floor((offset + Area.yMax - at.y) / RowHeight);
      return index >= 0 && index < count ? index : -1;
    }

    protected internal override void Hover(Vector2 at) => SetOver(pulling || onBar ? -1 : RowAt(at));
    void SetOver(int index) {
      if (index == Over) return;
      Over = index;
      Hovered?.Invoke(index);
      Repaint();
    }

    protected internal override void Press(Vector2 at) {
      base.Press(at);
      (pulling, onBar, down, speed) = (false, Overflows && at.x > Area.xMax - Bar * 1.6f, RowAt(at), 0);
      (pullFrom, lastPull, pullSpeed, pullOffset) = (at.y, at.y, 0, goal = offset);
      if (onBar) Drag(at);
    }

    protected internal override void Drag(Vector2 at) {
      if (onBar) {
        var share = (Area.yMax - at.y - Thumb / 2) / Mathf.Max(0.001f, Area.height - Thumb);
        goal = Limit(share * (count * (double)RowHeight - Area.height));
        return;
      }
      if (!pulling && Mathf.Abs(at.y - pullFrom) < PullStart) return;
      if (!pulling) {
        pulling = true;
        // It does not jump by the way it took to notice.
        pullFrom = at.y;
        SetOver(-1);
      }
      goal = offset = Limit(pullOffset + at.y - pullFrom);
      pullSpeed = Mathf.Lerp(pullSpeed, (at.y - lastPull) / Mathf.Max(Time.unscaledDeltaTime, 0.004f), 0.3f);
      lastPull = at.y;
      moved = true;
    }

    protected internal override void Click(Vector2 at) {
      base.Click(at);
      var index = pulling || onBar ? -1 : RowAt(at);
      LetGo();
      if (index < 0 || index != down) return;
      Ng.Sound?.Play(Cue.Key, Board.At.TransformPoint(at));
      pressed?.Invoke(index);
    }
    protected internal override void Cancel() {
      base.Cancel();
      LetGo();
    }
    void LetGo() {
      if (pulling) speed = Mathf.Clamp(pullSpeed, -4, 4);
      (pulling, onBar) = (false, false);
    }

    /// <summary>`amount` in rows, upwards positive.</summary>
    protected internal override bool Scroll(float amount) {
      if (!Overflows) return false;
      goal = Limit(goal - amount * RowHeight);
      speed = 0;
      return true;
    }

    protected internal override void Tick(float dt) {
      base.Tick(dt);
      if (Heat == 0) SetOver(-1);
      if (speed != 0) {
        goal = offset = Limit(offset + speed * dt);
        speed *= Mathf.Exp(-dt * Friction);
        if (Mathf.Abs(speed) < StopSpeed || goal == 0) speed = 0;
        moved = true;
      } else if (goal != offset) {
        offset += (goal - offset) * (1 - Math.Exp(-dt * FollowRate));
        if (Math.Abs(goal - offset) < 0.0002) offset = goal;
        moved = true;
      }
      foreach (var view in views) {
        var heat = Mathf.MoveTowards(view.Heat, view.Index >= 0 && view.Index == Over ? 1 : 0, dt * 9);
        if (heat == view.Heat) continue;
        view.Heat = heat;
        Repaint();
      }
      if (moved) Lay();
    }

    /// <summary>Puts the rows where they belong and fills those that came into sight.</summary>
    void Lay() {
      moved = false;
      if (Area.height <= 0) return;
      if (count == 0 && Empty != null) {
        empty ??= Board.NewLetters();
        empty.Put(Area, Look.Fit(Empty(), Area.width, Ui.Size), Ui.Size, Look.Quiet, Side.Middle);
      } else empty?.Say("");
      var wanted = Mathf.CeilToInt(Area.height / RowHeight) + 1;
      while (views.Count < wanted) views.Add(new View());
      var first = First;
      var right = Area.xMax - (Overflows ? Bar + 0.006f : 0.006f);
      for (var i = 0; i < views.Count; i++) {
        // Every row stays with its view while it is in sight.
        var index = first + (int)Mathf.Repeat(i - first % views.Count, views.Count);
        var view = views[i];
        if (index >= count || index >= first + wanted) {
          if (view.Index != -1 || view.Row.Text != null) Blank(view);
          continue;
        }
        if (view.Index != index) {
          if (view.Index >= 0) view.Heat = 0;
          view.Index = index;
          view.Row.Reset();
          fill(index, view.Row);
        }
        Write(view, right);
      }
      Repaint();
    }

    Rect Place(int index) => new Rect(Area.xMin, Area.yMax - (float)((index + 1) * (double)RowHeight - offset), Area.width, RowHeight);

    void Write(View view, float right) {
      var row = view.Row;
      var place = Place(view.Index);
      var left = place.xMin + (row.Icon == Icon.None ? 0.012f : Mathf.Min(RowHeight, 0.05f) + 0.008f);
      if (row.On) right -= 0.032f;
      var ink = row.Dim ? Look.Of(Look.Quiet, 0.55f) : Look.White;
      var y = place.y;
      var high = RowHeight;
      // On the bright plate of a chosen row the quiet colour would be hard to read.
      var quiet = Look.Of(row.On ? Color.Lerp(Look.Quiet, Look.White, 0.75f) : Look.Quiet, row.Dim ? 0.5f : 1);
      if (row.Second != null) {
        view.Second ??= Board.NewLetters();
        y += RowHeight * 0.36f;
        high = RowHeight * 0.58f;
        view.Second.Put(new Rect(left, place.y + RowHeight * 0.08f, right - left, RowHeight * 0.34f), Look.Fit(row.Second, right - left, Ui.Small), Ui.Small, quiet);
        view.Second.Clip(Area.yMin, Area.yMax);
      } else view.Second?.Say("");
      if (!string.IsNullOrEmpty(row.Note)) {
        view.Note ??= Board.NewLetters();
        var wide = Mathf.Min(Look.Width(row.Note) * Ui.Small + 0.001f, (right - left) * 0.5f);
        view.Note.Put(new Rect(right - wide, y, wide, high), Look.Fit(row.Note, wide, Ui.Small), Ui.Small, quiet, Side.Right);
        view.Note.Clip(Area.yMin, Area.yMax);
        right -= wide + 0.012f;
      } else view.Note?.Say("");
      view.Text ??= Board.NewLetters();
      view.Text.Put(new Rect(left, y, right - left, high), Look.Fit(row.Text, right - left, Ui.Size), Ui.Size, ink);
      view.Text.Clip(Area.yMin, Area.yMax);
    }

    static void Blank(View view) {
      view.Index = -1;
      view.Row.Reset();
      view.Text?.Say("");
      view.Note?.Say("");
      view.Second?.Say("");
    }

    float Thumb => Mathf.Max(0.03f, Area.height * (float)(Area.height / (count * (double)RowHeight)));

    protected internal override void Paint(Paint paint) {
      paint.Plate(new Rect(Area.x - 0.003f, Area.y - 0.003f, Area.width + 0.006f, Area.height + 0.006f), 0.007f, new Color(0.01f, 0.035f, 0.055f, 0.5f), Look.Of(Board.Tint, 0.2f));
      paint.Clip(Area.yMin, Area.yMax);
      var width = Area.width - (Overflows ? Bar + 0.002f : 0);
      foreach (var view in views) {
        if (view.Index < 0) continue;
        var row = view.Row;
        var place = Place(view.Index);
        var plate = new Rect(place.x + 0.001f, place.y + 0.001f, width - 0.002f, place.height - 0.002f);
        var push = view.Index == down ? Push : 0;
        if (row.On || view.Heat > 0) {
          paint.Plate(plate, 0.005f, Look.Of(Board.Tint, (row.On ? 0.2f : 0) + 0.18f * view.Heat + 0.3f * push), Look.Of(Board.Tint, Mathf.Max(row.On ? 0.55f : 0, view.Heat)), 0.0012f, view.Heat * 0.4f);
        } else paint.Line(plate.xMin + 0.006f, plate.xMax - 0.006f, place.yMin, Look.Of(Look.Quiet, 0.13f), 0.001f);
        if (row.On) {
          paint.Plate(new Rect(plate.xMin + 0.002f, plate.yMin + plate.height * 0.22f, 0.003f, plate.height * 0.56f), 0.0015f, Board.Tint, default, 0, 0.5f);
          paint.Icon(new Rect(plate.xMax - 0.031f, place.center.y - 0.013f, 0.026f, 0.026f), Icon.Check, Board.Tint, 0.3f, 0.25f);
        }
        if (row.Icon == Icon.None) continue;
        var edge = Mathf.Min(RowHeight, 0.05f) * 0.74f;
        var color = row.IconColor ?? Look.Gold;
        paint.Icon(new Rect(place.x + 0.009f, place.center.y - edge / 2, edge, edge), row.Icon, row.Dim ? Look.Of(color, 0.4f) : color, 0.2f + 0.4f * view.Heat);
      }
      paint.EndClip();
      if (!Overflows) return;
      var share = (float)(offset / (count * (double)RowHeight - Area.height));
      var thumb = Thumb;
      var x = Area.xMax - Bar * 0.6f;
      paint.Plate(new Rect(x - 0.001f, Area.yMin + 0.004f, 0.002f, Area.height - 0.008f), 0.001f, Look.Of(Look.Quiet, 0.25f), default, 0);
      paint.Plate(new Rect(x - 0.004f, Area.yMax - thumb - share * (Area.height - thumb), 0.008f, thumb), 0.004f, Look.Of(Board.Tint, onBar ? 1 : 0.65f), default, 0, onBar ? 0.6f : 0.2f);
    }

    protected internal override void Reread() => Refill();
    protected internal override void Hide() {
      foreach (var view in views) Blank(view);
      empty?.Say("");
      moved = true;
    }
    protected internal override void Remove() {
      foreach (var view in views) {
        foreach (var letters in new[] { view.Text, view.Note, view.Second }) if (letters != null) Board.Drop(letters);
      }
      if (empty != null) Board.Drop(empty);
      empty = null;
      views.Clear();
    }
    protected internal override void AddButtons(List<BoardButton> all) {
      foreach (var view in views) {
        if (view.Index < 0) continue;
        var middle = Place(view.Index).center;
        // Rows that stick out can be pressed where they are seen.
        if (middle.y > Area.yMin && middle.y < Area.yMax) all.Add(Board.Named(view.Row.Text, middle, Enabled, view.Row.On));
      }
    }
  }
}
