using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace NeuroGrid.App {
  /// <summary>
  /// Block: dark metal with bevelled, glowing edges, for shelves, pillars, floors and what is in miniatures.
  /// Glass: the same, but see-through. Crate: a folder, with fittings, a lid and light inside. Card: a file, golden, with its symbol.
  /// </summary>
  public enum Make { Block, Glass, Crate, Card }

  /// <summary>What crates and cards show besides themselves, each with another sign and not only another colour.</summary>
  [Flags]
  public enum Mark {
    None = 0,
    /// <summary>A hand points at it.</summary>
    Hot = 1,
    /// <summary>Selected with DataSelect: a check mark.</summary>
    Chosen = 2,
    /// <summary>The one the user means: a frame that breathes.</summary>
    Meant = 4,
    /// <summary>In the DataBag, to be copied or moved, or it cannot be read: a small sign.</summary>
    Copy = 8, Move = 16, Trouble = 32,
    /// <summary>Hidden, or not part of a filter.</summary>
    Dim = 64,
  }

  public struct Box {
    /// <summary>Centre of its underside.</summary>
    public Vector3 At;
    /// <summary>The front looks along -z, towards somebody who looks along +z.</summary>
    public Quaternion Turn;
    public Vector3 Size;
    /// <summary>Colour of the edges, and of the light inside a crate or on a card.</summary>
    public Color Tint, Ink;
    /// <summary>More light, from -1 (off) over 0 (normal) to about 2.</summary>
    public float Glow;
    /// <summary>Crates: how much is inside, 0 to 1. Below 0 if that is not known.</summary>
    public float Fill;
    /// <summary>Crates: how far the lid is open, 0 to 1. From there to 2 it folds away, for what is taller than the crate.</summary>
    public float Open;
    public Icon Icon;
    public Mark Marks;

    public Box(Vector3 at, Vector3 size, Color tint, float glow = 0) {
      this = default;
      (At, Size, Tint, Ink, Glow, Turn, Fill) = (at, size, tint, tint, glow, Quaternion.identity, -1);
    }
    public static Box Crate(Vector3 at, Quaternion turn, Vector3 size, float fill = -1) => new Box(at, size, Look.Cyan) { Turn = turn, Fill = fill, Ink = Look.Gold, Icon = Icon.Folder };
    public static Box Card(Vector3 at, Quaternion turn, Vector3 size, Icon icon) => new Box(at, size, Look.Gold) { Turn = turn, Ink = Icons.Ink(icon), Icon = icon };
  }

  /// <summary>
  /// Many boxes of one make, drawn at once. Changing one only sends that one to the graphics card, and marks fade in and out by themselves.
  /// Positions are relative to `parent`, which may move, turn and be scaled evenly.
  /// </summary>
  public sealed class Boxes : IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct Sent {
      public Vector3 At; public float Glow;
      public Vector3 Size; public float Fill;
      public Quaternion Turn;
      public Vector3 Tint; public float Open;
      public Vector3 Ink; public float Icon;
      public float Hot, Chosen, Meant, Sign;
    }

    const float FadeRate = 14, AppearSeconds = 0.5f;
    static readonly int BoxesId = Shader.PropertyToID("_Boxes"), OrderId = Shader.PropertyToID("_Order"), ToWorld = Shader.PropertyToID("_ToWorld"), AppearId = Shader.PropertyToID("_Appear"), Sorted = Shader.PropertyToID("_Sorted");
    static readonly Material[] materials = new Material[5];
    static readonly Mesh[] meshes = new Mesh[4];

    public readonly Make Make;
    public bool Shown = true;
    /// <summary>Not drawn at all if nothing of it is nearer than this, in metres.</summary>
    public float Range = 80;

    readonly Transform parent;
    readonly MaterialPropertyBlock look = new MaterialPropertyBlock();
    readonly List<int> fading = new List<int>();
    Box[] boxes;
    Sent[] sent;
    bool[] isFading;
    int[] order;
    float[] away;
    GraphicsBuffer buffer, orderBuffer;
    int count, first = int.MaxValue, last = -1;
    float appear = 1, appearGoal = 1;
    Bounds bounds;
    bool boundsStale = true;

    public Boxes(Make make, int capacity = 64, Transform parent = null) {
      Make = make;
      this.parent = parent;
      Resize(Mathf.Max(4, capacity));
      Heart.Beat += Draw;
    }

    static Material MaterialOf(int index) => materials[index] != null ? materials[index] : materials[index] = Look.Material(new[] { "Block", "Glass", "Crate", "Card", "CrateGlass" }[index]);
    static Mesh MeshOf(Make make) {
      ref var mesh = ref meshes[(int)make];
      if (mesh == null) mesh = make == Make.Crate ? Shapes.Crate() : make == Make.Card ? Shapes.Card() : Shapes.Block();
      return mesh;
    }

    void Resize(int capacity) {
      Array.Resize(ref boxes, capacity);
      Array.Resize(ref sent, capacity);
      Array.Resize(ref isFading, capacity);
      order = new int[capacity];
      away = new float[capacity];
      for (var i = 0; i < capacity; i++) order[i] = i;
      buffer?.Dispose();
      orderBuffer?.Dispose();
      buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, Marshal.SizeOf<Sent>());
      orderBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, sizeof(int));
      orderBuffer.SetData(order);
      look.SetBuffer(BoxesId, buffer);
      look.SetBuffer(OrderId, orderBuffer);
      look.SetFloat(Sorted, 0);
      (first, last) = (0, count - 1);
    }

    /// <summary>New ones have no size until they are set.</summary>
    public int Count {
      get => count;
      set {
        if (value > boxes.Length) Resize(Mathf.Max(value, boxes.Length * 2));
        for (var i = count; i < value; i++) (boxes[i], sent[i]) = (default, default);
        if (value > count) Touch(count, value - 1);
        count = value;
        boundsStale = true;
        for (var i = 0; i < order.Length; i++) order[i] = i;
        look.SetFloat(Sorted, 0);
      }
    }

    public Box this[int index] {
      get => index < count ? boxes[index] : throw new IndexOutOfRangeException();
      set => Set(index, value, false);
    }

    public int Add(in Box box) {
      Count = count + 1;
      Set(count - 1, box, true);
      return count - 1;
    }

    public void Clear() => Count = 0;

    /// <summary>Only the marks. They fade.</summary>
    public void SetMarks(int index, Mark marks) {
      if (this[index].Marks == marks) return;
      boxes[index].Marks = marks;
      Write(index);
      Fade(index);
    }

    /// <summary>Lets the boxes rise out of their places one after the other, or sink back. `now` skips the way.</summary>
    public void Appear(bool shown, bool now = false) {
      appearGoal = shown ? 1 : 0;
      if (now || Look.Reduced) appear = appearGoal;
    }
    /// <summary>For something else that decides how far, such as hands that pull a crate open.</summary>
    public void AppearAt(float share) => appear = appearGoal = Mathf.Clamp01(share);
    public bool Appearing => appear != appearGoal;

    void Set(int index, in Box box, bool now) {
      if (index >= count) throw new IndexOutOfRangeException();
      now |= boxes[index].Size == default;
      var marks = boxes[index].Marks;
      boxes[index] = box;
      boundsStale = true;
      Write(index);
      if (now) Settle(index, 1);
      else if (marks != box.Marks) Fade(index);
    }

    void Write(int index) {
      ref var box = ref boxes[index];
      ref var to = ref sent[index];
      var dim = (box.Marks & Mark.Dim) != 0 ? 0.3f : 1;
      (to.At, to.Glow, to.Size, to.Fill, to.Open, to.Icon) = (box.At, box.Glow, box.Size, box.Fill, box.Open, (float)box.Icon);
      // All zero, as from new Box(), would turn it into nothing.
      to.Turn = box.Turn.x == 0 && box.Turn.y == 0 && box.Turn.z == 0 && box.Turn.w == 0 ? Quaternion.identity : box.Turn;
      to.Tint = (Vector3)Look.Linear(box.Tint) * dim;
      to.Ink = (Vector3)Look.Linear(box.Ink) * dim;
      to.Sign = (box.Marks & Mark.Trouble) != 0 ? 3 : (box.Marks & Mark.Move) != 0 ? 2 : (box.Marks & Mark.Copy) != 0 ? 1 : 0;
      Touch(index, index);
    }

    void Touch(int from, int to) => (first, last) = (Mathf.Min(first, from), Mathf.Max(last, to));

    void Fade(int index) {
      if (isFading[index]) return;
      isFading[index] = true;
      fading.Add(index);
    }

    /// <summary>Moves the light of the marks towards where it belongs. Tells whether it is there.</summary>
    bool Settle(int index, float step) {
      ref var to = ref sent[index];
      var marks = boxes[index].Marks;
      var done = true;
      float Go(float now, Mark mark) {
        var goal = (marks & mark) != 0 ? 1 : 0;
        now = Mathf.Lerp(now, goal, step);
        if (Mathf.Abs(now - goal) < 0.01f) return goal;
        done = false;
        return now;
      }
      (to.Hot, to.Chosen, to.Meant) = (Go(to.Hot, Mark.Hot), Go(to.Chosen, Mark.Chosen), Go(to.Meant, Mark.Meant));
      Touch(index, index);
      return done;
    }

    // --- Where they are ---

    Matrix4x4 Place => parent != null ? parent.localToWorldMatrix : Matrix4x4.identity;

    /// <summary>A place on a box in the world. `unit` goes from -0.5 to 0.5 sideways and in depth, and from 0 to 1 upwards.</summary>
    public Vector3 Point(int index, Vector3 unit) {
      var box = this[index];
      return Place.MultiplyPoint3x4(box.At + box.Turn * Vector3.Scale(unit, box.Size));
    }

    /// <summary>The nearest box a ray meets, or -1. `margin` makes them larger, in their own metres.</summary>
    public int Meets(Ray ray, out float distance, float margin = 0) {
      distance = float.PositiveInfinity;
      if (!Shown || count == 0) return -1;
      if (boundsStale) Measure();
      var place = Place;
      var back = place.inverse;
      var (from, way) = (back.MultiplyPoint3x4(ray.origin), back.MultiplyVector(ray.direction));
      if (!Through(from, way, bounds.center, bounds.extents + Vector3.one * margin, out _)) return -1;
      var found = -1;
      for (var i = 0; i < count; i++) {
        ref var box = ref boxes[i];
        if (box.Size.y == 0) continue;
        var turn = Quaternion.Inverse(box.Turn);
        var middle = new Vector3(0, box.Size.y / 2, 0);
        if (!Through(turn * (from - box.At), turn * way, middle, box.Size / 2 + Vector3.one * margin, out var hit) || hit >= distance) continue;
        (distance, found) = (hit, i);
      }
      // `way` is as long as one metre of the world, so distances need not be converted.
      return found;
    }

    static bool Through(Vector3 from, Vector3 way, Vector3 middle, Vector3 half, out float near) {
      near = 0;
      var far = float.PositiveInfinity;
      for (var i = 0; i < 3; i++) {
        var o = middle[i] - from[i];
        if (Mathf.Abs(way[i]) < 1e-9f) {
          if (Mathf.Abs(o) > half[i]) return false;
          continue;
        }
        var (a, b) = ((o - half[i]) / way[i], (o + half[i]) / way[i]);
        near = Mathf.Max(near, Mathf.Min(a, b));
        far = Mathf.Min(far, Mathf.Max(a, b));
      }
      return near <= far;
    }

    void Measure() {
      boundsStale = false;
      var any = false;
      for (var i = 0; i < count; i++) {
        ref var box = ref boxes[i];
        if (box.Size == default) continue;
        // Large enough for any turn, for an open lid and the ring around a crate.
        var half = box.Size.magnitude * (Make == Make.Crate ? 1 : 0.5f) + 0.05f;
        var one = new Bounds(box.At + box.Turn * new Vector3(0, box.Size.y / 2, 0), Vector3.one * half * 2);
        if (any) bounds.Encapsulate(one);
        else bounds = one;
        any = true;
      }
      if (!any) bounds = default;
    }

    // --- One frame ---

    void Draw(float dt) {
      for (var i = fading.Count - 1; i >= 0; i--) {
        var index = fading[i];
        if (index < count && !Settle(index, 1 - Mathf.Exp(-dt * FadeRate))) continue;
        isFading[index] = false;
        fading.RemoveAt(i);
      }
      appear = Mathf.MoveTowards(appear, appearGoal, dt / AppearSeconds);
      if (!Shown || count == 0 || appear <= 0) return;
      if (boundsStale) Measure();
      var place = Place;
      var scale = place.lossyScale.x;
      var middle = place.MultiplyPoint3x4(bounds.center);
      var world = new Bounds(middle, bounds.size.magnitude * scale * Vector3.one);
      var eye = Look.Eye;
      if (eye != null && world.SqrDistance(eye.position) > Range * Range) return;
      last = Mathf.Min(last, count - 1);
      if (last >= first) buffer.SetData(sent, first, first, last - first + 1);
      (first, last) = (int.MaxValue, -1);
      if ((Make == Make.Crate || Make == Make.Glass) && eye != null && count > 1) Sort(place.inverse.MultiplyPoint3x4(eye.position));

      look.SetMatrix(ToWorld, place);
      look.SetFloat(AppearId, appear);
      var how = new RenderParams(MaterialOf((int)Make)) { matProps = look, worldBounds = world, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
      Graphics.RenderMeshPrimitives(how, MeshOf(Make), 0, count);
      if (Make != Make.Crate) return;
      how.material = MaterialOf(4);
      Graphics.RenderMeshPrimitives(how, MeshOf(Make), 1, count);
    }

    /// <summary>What is far away comes first, or glass would hide the glass behind it. Hardly anything changes from one frame to the next.</summary>
    void Sort(Vector3 eye) {
      for (var i = 0; i < count; i++) away[i] = (boxes[i].At + boxes[i].Turn * new Vector3(0, boxes[i].Size.y / 2, 0) - eye).sqrMagnitude;
      var changed = false;
      for (var i = 1; i < count; i++) {
        var one = order[i];
        var k = i;
        for (; k > 0 && away[order[k - 1]] < away[one]; k--) order[k] = order[k - 1];
        if (k == i) continue;
        order[k] = one;
        changed = true;
      }
      if (!changed) return;
      orderBuffer.SetData(order, 0, 0, count);
      look.SetFloat(Sorted, 1);
    }

    public void Dispose() {
      Heart.Beat -= Draw;
      buffer?.Dispose();
      orderBuffer?.Dispose();
      (buffer, orderBuffer, count) = (null, null, 0);
    }
  }
}
