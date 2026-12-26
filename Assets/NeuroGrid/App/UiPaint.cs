using System.Collections.Generic;
using System.Runtime.InteropServices;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace NeuroGrid.App {
  public enum Side { Left, Middle, Right }

  /// <summary>Draws plates, symbols and bars of a board into one mesh. Later ones cover earlier ones. Letters and pictures always come above them. Metres from the middle of the board.</summary>
  public sealed class Paint {
    /// <summary>As Board.shader expects it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Corner {
      public Vector3 At;
      /// <summary>Place within the shape and half its size.</summary>
      public Vector4 Place;
      /// <summary>Radius, width of the edge, glow, kind.</summary>
      public Vector4 Style;
      /// <summary>Two more numbers of the kind, lowest and highest visible y.</summary>
      public Vector4 More;
      public Color32 Fill, Edge;
    }

    const float KindPlate = 0, KindGlass = 1, KindHalo = 2, KindIcon = 3, KindSector = 4, KindStripes = 5;
    static readonly VertexAttributeDescriptor[] layout = {
      new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
      new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
      new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
      new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 4),
      new VertexAttributeDescriptor(VertexAttribute.TexCoord3, VertexAttributeFormat.UNorm8, 4),
      new VertexAttributeDescriptor(VertexAttribute.TexCoord4, VertexAttributeFormat.UNorm8, 4),
    };
    const MeshUpdateFlags Quick = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontResetBoneBounds | MeshUpdateFlags.DontNotifyMeshUsers;

    internal readonly Mesh Mesh = new Mesh { name = "Tafel" };
    readonly List<Corner> corners = new List<Corner>();
    int capacity;
    float low = float.NegativeInfinity, high = float.PositiveInfinity;

    readonly bool bare;

    internal Paint(bool bare) {
      this.bare = bare;
      Mesh.MarkDynamic();
    }

    internal void Begin() => corners.Clear();

    internal void End() {
      var quads = corners.Count / 4;
      if (quads > capacity) {
        capacity = Mathf.NextPowerOfTwo(Mathf.Max(16, quads));
        var index = new int[capacity * 6];
        for (var i = 0; i < capacity; i++) {
          var (to, v) = (i * 6, i * 4);
          (index[to], index[to + 1], index[to + 2], index[to + 3], index[to + 4], index[to + 5]) = (v, v + 1, v + 2, v, v + 2, v + 3);
        }
        Mesh.SetVertexBufferParams(capacity * 4, layout);
        Mesh.SetIndexBufferParams(index.Length, IndexFormat.UInt32);
        Mesh.SetIndexBufferData(index, 0, 0, index.Length, Quick);
        Mesh.subMeshCount = 1;
      }
      var bounds = new Bounds();
      foreach (var corner in corners) bounds.Encapsulate(corner.At);
      if (quads > 0) Mesh.SetVertexBufferData(corners, 0, 0, corners.Count, 0, Quick);
      Mesh.SetSubMesh(0, new SubMeshDescriptor(0, quads * 6) { bounds = bounds, vertexCount = corners.Count }, Quick);
      Mesh.bounds = bounds;
    }

    /// <summary>What is drawn from now on is cut off above and below. For things that scroll.</summary>
    public void Clip(float from, float to) => (low, high) = (from, to);
    public void EndClip() => Clip(float.NegativeInfinity, float.PositiveInfinity);

    void Quad(Rect rect, float margin, float radius, float edge, float glow, float kind, Color fill, Color line, float a = 0, float b = 0) {
      var (x, y) = (rect.width / 2 + margin, rect.height / 2 + margin);
      var middle = rect.center;
      if (middle.y - y > high || middle.y + y < low) return;
      var corner = new Corner { Style = new Vector4(radius, edge, glow, kind), More = new Vector4(a, b, Mathf.Max(low, -100), Mathf.Min(high, 100)), Fill = fill, Edge = line };
      for (var i = 0; i < 4; i++) {
        var (px, py) = (i < 2 ? -x : x, i == 1 || i == 2 ? y : -y);
        corner.At = new Vector3(middle.x + px, middle.y + py, 0);
        corner.Place = new Vector4(px, py, rect.width / 2, rect.height / 2);
        corners.Add(corner);
      }
    }

    /// <summary>A plate with round corners and an edge of light. `cut` slants off the corner above right and the one below left. `glow` 0 to 1 lets the edge shine around it.</summary>
    public void Plate(Rect rect, float radius, Color fill, Color edge, float width = 0.0012f, float glow = 0, float cut = 0) {
      // What is almost solid has no glass below it here that would hide the letters behind it.
      if (bare && fill.a > 0.8f) fill.a = 1;
      Quad(rect, glow > 0 ? 0.012f : 0.002f, radius, width, glow, KindPlate, fill, edge, cut);
    }

    internal void Glass(Rect rect, Color edge) {
      Quad(rect, 0.05f, 0.012f, 0, 1, KindHalo, default, edge, 0.03f);
      Quad(rect, 0.001f, 0.012f, 0.0016f, 0, KindGlass, Look.Black, edge, 0.03f);
    }

    /// <summary>`pen` makes the lines bolder, 0 is normal.</summary>
    public void Icon(Rect rect, Icon icon, Color color, float glow = 0, float pen = 0) {
      if (icon != App.Icon.None) Quad(rect, 0, (float)icon, pen, glow, KindIcon, color, color);
    }

    public void Line(float from, float to, float y, Color color, float width = 0.0012f) => Plate(new Rect(from, y - width / 2, to - from, width), 0, color, default, 0);

    /// <summary>A piece of a ring for wheels. Angles in degrees, clockwise from above.</summary>
    public void Sector(Vector2 middle, float inner, float outer, float from, float to, Color fill, Color edge, float width = 0.0014f, float glow = 0) =>
      Quad(new Rect(middle.x - outer, middle.y - outer, outer * 2, outer * 2), 0.012f, inner, width, glow, KindSector, fill, edge, (from + to) / 2 * Mathf.Deg2Rad, (to - from) / 2 * Mathf.Deg2Rad);

    /// <summary>Stripes that wander while something works without anybody knowing how long.</summary>
    public void Stripes(Rect rect, float radius, Color color) => Quad(rect, 0.002f, radius, 0, 0, KindStripes, color, default);
  }

  /// <summary>One text on a board.</summary>
  public sealed class Letters {
    static readonly int FadeId = Shader.PropertyToID("_Fade"), ClipId = Shader.PropertyToID("_Clip");
    static readonly Vector4 everything = new Vector4(-100, -100, 100, 100);
    readonly TextMeshPro text;
    readonly MeshRenderer renderer;
    readonly MaterialPropertyBlock look = new MaterialPropertyBlock();
    Vector4 clip = everything;
    float fade = 1;
    int order;
    bool more;

    public Rect Area { get; private set; }
    public string Shown { get; private set; } = "";

    internal Letters(Transform parent) {
      text = Look.Text(parent, Ui.Size, true);
      renderer = text.GetComponent<MeshRenderer>();
    }

    public void Put(Rect area, string words, float size, Color color, Side side = Side.Left, int lines = 1) {
      if (area.size != Area.size) text.rectTransform.sizeDelta = area.size;
      if (area != Area) {
        text.transform.localPosition = area.center;
        if (clip != everything) SendClip();
      }
      Area = area;
      if (text.fontSize != size * 10) text.fontSize = size * 10;
      if (text.color != color) text.color = color;
      var wanted = lines == 1
        ? side == Side.Left ? TextAlignmentOptions.Left : side == Side.Right ? TextAlignmentOptions.Right : TextAlignmentOptions.Center
        : side == Side.Left ? TextAlignmentOptions.TopLeft : side == Side.Right ? TextAlignmentOptions.TopRight : TextAlignmentOptions.Top;
      if (text.alignment != wanted) text.alignment = wanted;
      var wrap = lines == 1 ? TextWrappingModes.NoWrap : TextWrappingModes.Normal;
      if (text.textWrappingMode != wrap) text.textWrappingMode = wrap;
      // On its own, as measuring turns on the wrapping before.
      var over = lines == 1 ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis;
      if (text.overflowMode != over) text.overflowMode = over;
      Say(words);
    }

    public void Say(string words) {
      words ??= "";
      if (words == Shown) return;
      Shown = words;
      text.text = words;
      var foreign = more;
      foreach (var letter in words) foreign |= letter > 0x24f;
      if (!foreign) return;
      // Letters of other fonts have renderers of their own, which exist only now.
      more = true;
      text.ForceMeshUpdate();
      SetOrder(order);
      Send();
    }

    public void Tone(Color color) {
      if (text.color != color) text.color = color;
    }

    /// <summary>How high the text gets at this width.</summary>
    internal float Measure(string words, float width, float size) {
      text.fontSize = size * 10;
      text.textWrappingMode = TextWrappingModes.Normal;
      return text.GetPreferredValues(words, width, 0).y;
    }

    public void Clip(float from, float to) {
      clip = new Vector4(-100, from, 100, to);
      SendClip();
    }
    void SendClip() {
      var middle = Area.center.y;
      look.SetVector(ClipId, new Vector4(-100, clip.y - middle, 100, clip.w - middle));
      Send();
    }

    /// <summary>Seen through everything, or hidden by what is nearer.</summary>
    internal void Over(bool all) => text.fontSharedMaterial = all ? Look.TextOnTop : Look.TextInside;

    internal void Fade(float value) {
      if (value == fade) return;
      look.SetFloat(FadeId, fade = value);
      Send();
    }

    void Send() {
      renderer.SetPropertyBlock(look);
      if (!more) return;
      foreach (var other in text.GetComponentsInChildren<MeshRenderer>()) other.SetPropertyBlock(look);
    }

    internal void SetOrder(int value) {
      order = value;
      text.sortingOrder = value;
      if (!more) return;
      foreach (var other in text.GetComponentsInChildren<MeshRenderer>()) other.sortingOrder = value;
    }

    internal void Dispose() => Object.Destroy(text.gameObject);
  }
}
