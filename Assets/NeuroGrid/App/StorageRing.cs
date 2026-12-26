using System;
using System.Collections.Generic;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>Shares of a whole as pieces of a ring, the first one on top and the others clockwise. Folders are cyan, files gold, both paler the smaller they are.</summary>
  sealed class StorageRing : Piece {
    public const int Most = 10;
    const float Thick = 0.3f, Least = 1.2f;

    readonly Func<string> middle, below;
    readonly List<(float Share, Color Color)> parts = new List<(float, Color)>();
    Letters big, small;
    int over = -1;

    /// <summary>The piece a hand points at, here or in a list, or -1.</summary>
    public int Lit {
      get => over;
      set {
        if (value == over) return;
        over = value;
        Reread();
      }
    }
    public Action<int> Pressed;

    public StorageRing(Func<string> middle, Func<string> below) => (this.middle, this.below) = (middle, below);

    public void Clear() => parts.Clear();
    public void Add(float share, Color color) => parts.Add((share, color));
    public void Done() => Reread();

    public override bool Clickable => parts.Count > 0;
    float Radius => Mathf.Min(Area.width, Area.height) / 2 - 0.006f;

    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      Reread();
    }
    protected internal override void Reread() {
      if (Area.width <= 0) return;
      big ??= Board.NewLetters();
      small ??= Board.NewLetters();
      var wide = Radius * (1 - Thick) * 1.7f;
      var c = Area.center;
      big.Put(new Rect(c.x - wide / 2, c.y - 0.006f, wide, 0.036f), Look.Fit(middle(), wide, Ui.Big), Ui.Big, Look.White, Side.Middle);
      small.Put(new Rect(c.x - wide / 2, c.y - 0.034f, wide, 0.024f), Look.Fit(below(), wide, Ui.Small), Ui.Small, Look.Quiet, Side.Middle);
      Repaint();
    }

    int At(Vector2 at) {
      var way = at - Area.center;
      if (way.magnitude > Radius + 0.01f || way.magnitude < Radius * (1 - Thick) - 0.01f) return -1;
      var angle = Mathf.Repeat(Mathf.Atan2(way.x, way.y) * Mathf.Rad2Deg, 360);
      var from = 0f;
      for (var i = 0; i < parts.Count; i++) {
        from += parts[i].Share * 360;
        if (angle < from) return i;
      }
      return -1;
    }

    protected internal override void Hover(Vector2 at) {
      (pointed, Lit) = (true, At(at));
    }
    protected internal override void Click(Vector2 at) {
      base.Click(at);
      if (At(at) is >= 0 and var index) Pressed?.Invoke(index);
    }
    protected internal override void Tick(float dt) {
      base.Tick(dt);
      if (pointed && Heat <= 0) (pointed, Lit) = (false, -1);
    }
    bool pointed;

    protected internal override void Paint(Paint paint) {
      var (outer, inner) = (Radius, Radius * (1 - Thick));
      paint.Sector(Area.center, inner, outer, 0, 359.9f, new Color(0.02f, 0.05f, 0.08f, 0.8f), Look.Of(Look.Quiet, 0.3f));
      var from = 0f;
      for (var i = 0; i < parts.Count; i++) {
        var to = from + parts[i].Share * 360;
        // Thin gaps keep neighbours of nearly the same colour apart.
        if (to - from > Least) {
          var lit = i == over;
          paint.Sector(Area.center, inner - (lit ? 0.004f : 0), outer + (lit ? 0.004f : 0), from + 0.5f, to - 0.5f, Look.Of(parts[i].Color, lit ? 0.95f : 0.6f), Look.Of(Color.Lerp(parts[i].Color, Color.white, lit ? 0.6f : 0.1f), 0.95f), 0.0014f, lit ? 0.6f : 0);
        }
        from = to;
      }
    }

    protected internal override void Hide() {
      big?.Say("");
      small?.Say("");
    }
    protected internal override void Remove() {
      if (big != null) Board.Drop(big);
      if (small != null) Board.Drop(small);
      (big, small) = (null, null);
    }
  }
}
