using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  /// <summary>
  /// A picture to look at closely: the stick or wheel makes it larger where the hand points, pulling moves it. It is cut off at its frame. The texture
  /// belongs to whoever sets it. Without a picture there is a symbol, and with `Levels` bars that move with the sound.
  /// </summary>
  public sealed class InspectView : Piece {
    public const float MaxZoom = 12;
    const float ZoomRate = 14, PullStart = 0.008f, BarsShare = 0.26f;
    static readonly int Test = Shader.PropertyToID("_Test");

    Texture texture;
    MeshRenderer renderer;
    Material material;
    Mesh mesh;
    readonly Vector3[] corners = new Vector3[4];
    readonly Vector2[] places = new Vector2[4];
    int turn;
    bool upsideDown, pulling;
    float zoom = 1, goal = 1;
    /// <summary>Where the middle of the picture is, seen from the middle of the frame.</summary>
    Vector2 shift, pressedAt, pressedShift, anchor;

    public Icon Icon = Icon.None;
    public Color IconColor = Look.Gold;
    /// <summary>How loud each pitch is, 0 to 1. Null for no bars. Call Repaint after changing them.</summary>
    public float[] Levels;
    /// <summary>Pressed without pulling.</summary>
    public Action Pressed;
    public float Zoom => goal;
    public bool HasPicture => texture != null;

    /// <summary>`turn` in degrees clockwise. A picture of the same shape keeps its zoom with `keep`.</summary>
    public void Show(Texture picture, bool upsideDown = false, int turn = 0, bool keep = false) {
      (texture, this.upsideDown, this.turn) = (picture, upsideDown, (turn % 360 + 360) % 360);
      if (!keep) Reset(true);
      Put();
      Repaint();
    }

    public void Reset(bool now = false) {
      goal = 1;
      anchor = default;
      if (now) (zoom, shift) = (1, default);
    }
    public void ZoomBy(float factor) => ZoomAt(factor, default);
    void ZoomAt(float factor, Vector2 at) {
      if (texture == null) return;
      goal = Mathf.Clamp(goal * factor, 1, MaxZoom);
      anchor = at;
    }
    public new void Repaint() => base.Repaint();

    Rect Frame {
      get {
        var area = Area;
        if (Levels != null) area.yMin += area.height * BarsShare;
        return new Rect(area.x + 0.004f, area.y + 0.004f, Mathf.Max(0, area.width - 0.008f), Mathf.Max(0, area.height - 0.008f));
      }
    }

    /// <summary>Size of the whole picture on the board.</summary>
    Vector2 Extent(Rect frame) {
      var size = turn % 180 == 0 ? new Vector2(texture.width, texture.height) : new Vector2(texture.height, texture.width);
      return size * (Mathf.Min(frame.width / size.x, frame.height / size.y) * zoom);
    }

    void Put() {
      var frame = Frame;
      if (!Shown || texture == null || frame.width <= 0 || frame.height <= 0) {
        if (renderer != null) renderer.gameObject.SetActive(false);
        return;
      }
      if (renderer == null) {
        material = Look.Material("Flat");
        material.SetFloat(Test, (float)CompareFunction.Always);
        renderer = Board.NewPicture(material);
        mesh = new Mesh { name = "Bild" };
        mesh.MarkDynamic();
        mesh.vertices = corners;
        mesh.uv = places;
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
      }
      var size = Extent(frame);
      // It never leaves a gap it could fill.
      shift.x = Mathf.Clamp(shift.x, -Mathf.Max(0, (size.x - frame.width) / 2), Mathf.Max(0, (size.x - frame.width) / 2));
      shift.y = Mathf.Clamp(shift.y, -Mathf.Max(0, (size.y - frame.height) / 2), Mathf.Max(0, (size.y - frame.height) / 2));
      var whole = new Rect(frame.center + shift - size / 2, size);
      var seen = Rect.MinMaxRect(Mathf.Max(whole.xMin, frame.xMin), Mathf.Max(whole.yMin, frame.yMin), Mathf.Min(whole.xMax, frame.xMax), Mathf.Min(whole.yMax, frame.yMax));
      for (var i = 0; i < 4; i++) {
        var at = new Vector2(i < 2 ? seen.xMin : seen.xMax, i == 1 || i == 2 ? seen.yMax : seen.yMin);
        corners[i] = at;
        // As if it was seen upright, then back to how it lies in the texture.
        var u = (at.x - whole.xMin) / whole.width;
        var v = (at.y - whole.yMin) / whole.height;
        (u, v) = turn switch { 90 => (1 - v, u), 180 => (1 - u, 1 - v), 270 => (v, 1 - u), _ => (u, v) };
        places[i] = new Vector2(u, upsideDown ? 1 - v : v);
      }
      mesh.vertices = corners;
      mesh.uv = places;
      mesh.bounds = new Bounds(seen.center, seen.size);
      material.mainTexture = texture;
      renderer.gameObject.SetActive(true);
    }

    public override bool Clickable => texture != null || Pressed != null;

    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      Put();
    }

    protected internal override void Press(Vector2 at) {
      base.Press(at);
      (pressedAt, pressedShift, pulling) = (at, shift, false);
    }
    protected internal override void Drag(Vector2 at) {
      if (texture == null || zoom <= 1.001f || !pulling && (at - pressedAt).magnitude < PullStart) return;
      if (!pulling) (pulling, pressedAt) = (true, at);
      shift = pressedShift + at - pressedAt;
      Put();
    }
    protected internal override void Click(Vector2 at) {
      base.Click(at);
      if (!pulling) Pressed?.Invoke();
      pulling = false;
    }
    protected internal override void Cancel() {
      base.Cancel();
      pulling = false;
    }

    Vector2 pointed;
    protected internal override void Hover(Vector2 at) => pointed = at - Frame.center;
    protected internal override bool Scroll(float amount) {
      if (texture == null) return false;
      ZoomAt(Mathf.Exp(amount * 0.14f), Heat > 0 ? pointed : default);
      return true;
    }

    protected internal override void Tick(float dt) {
      base.Tick(dt);
      if (zoom == goal) return;
      var next = Mathf.Lerp(zoom, goal, 1 - Mathf.Exp(-dt * ZoomRate));
      if (Mathf.Abs(next - goal) < 0.001f) next = goal;
      // What the hand points at stays under it.
      shift = anchor + (shift - anchor) * (next / zoom);
      zoom = next;
      Put();
    }

    protected internal override void Paint(Paint paint) {
      paint.Plate(Area, 0.006f, new Color(0.01f, 0.03f, 0.05f, 0.7f), Look.Of(Board.Tint, 0.25f));
      var frame = Frame;
      if (texture == null && Icon != Icon.None) {
        var edge = Mathf.Min(frame.width, frame.height) * 0.42f;
        paint.Icon(new Rect(frame.center.x - edge / 2, frame.center.y - edge / 2, edge, edge), Icon, Look.Of(IconColor, 0.75f), 0.4f);
      }
      if (Levels == null) return;
      var wide = (Area.width - 0.04f) / Levels.Length;
      var high = Area.height * BarsShare - 0.03f;
      for (var i = 0; i < Levels.Length; i++) {
        var bar = new Rect(Area.xMin + 0.02f + i * wide + wide * 0.15f, Area.yMin + 0.014f, wide * 0.7f, 0.003f + high * Levels[i]);
        paint.Plate(bar, 0.0015f, Look.Of(Color.Lerp(Look.Violet, Look.Cyan, (float)i / Levels.Length), 0.85f), default, 0);
      }
    }

    protected internal override void Hide() {
      if (renderer != null) renderer.gameObject.SetActive(false);
    }
    protected internal override void Remove() {
      if (renderer != null) Board.Drop(renderer);
      if (material != null) Object.Destroy(material);
      if (mesh != null) Object.Destroy(mesh);
      (renderer, material, mesh) = (null, null, null);
    }
    protected internal override void AddButtons(List<BoardButton> all) => all.Add(Board.Named(L.T("Vorschaubild", "Preview picture"), Frame.center, Enabled, false));

    // --- Textures ---

    /// <summary>The picture and all its smaller versions behind each other. For a background thread.</summary>
    internal static byte[] Shrink(Picture picture, out int levels) {
      var (width, height) = (picture.Width, picture.Height);
      levels = 1;
      var length = width * height * 4;
      for (int w = width, h = height; w > 1 || h > 1; levels++) {
        (w, h) = (Mathf.Max(1, w / 2), Mathf.Max(1, h / 2));
        length += w * h * 4;
      }
      var all = new byte[length];
      Buffer.BlockCopy(picture.Rgba, 0, all, 0, width * height * 4);
      var (from, to) = (0, width * height * 4);
      while (width > 1 || height > 1) {
        var (w, h) = (Mathf.Max(1, width / 2), Mathf.Max(1, height / 2));
        var (stepX, stepY) = (width > 1 ? 4 : 0, height > 1 ? width * 4 : 0);
        for (var y = 0; y < h; y++) {
          var row = from + y * (height > 1 ? 2 : 1) * width * 4;
          for (var x = 0; x < w; x++, row += width > 1 ? 8 : 4) {
            for (var c = 0; c < 4; c++) all[to++] = (byte)(all[row + c] + all[row + c + stepX] + all[row + c + stepY] + all[row + c + stepX + stepY] + 2 >> 2);
          }
        }
        from += width * height * 4;
        (width, height) = (w, h);
      }
      return all;
    }

    internal static Texture2D Load(byte[] all, int width, int height, int levels) {
      var texture = new Texture2D(width, height, TextureFormat.RGBA32, levels, false, true) { name = "Vorschau", wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
      texture.LoadRawTextureData(all);
      // The copy in main memory is not needed any more.
      texture.Apply(false, true);
      return texture;
    }
  }
}
