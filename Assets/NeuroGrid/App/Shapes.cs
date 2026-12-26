using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NeuroGrid.App {
  /// <summary>Meshes made of numbers instead of files.</summary>
  public static class Shapes {
    static readonly Bounds everywhere = new Bounds(Vector3.zero, Vector3.one * 100000);

    /// <summary>A thing in the scene that shows a mesh.</summary>
    public static MeshRenderer Show(string name, Mesh mesh, Material material, Transform parent = null, int order = 0) {
      var thing = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
      thing.transform.SetParent(parent, false);
      thing.GetComponent<MeshFilter>().sharedMesh = mesh;
      var renderer = thing.GetComponent<MeshRenderer>();
      renderer.sharedMaterial = material;
      renderer.sortingOrder = order;
      renderer.shadowCastingMode = ShadowCastingMode.Off;
      renderer.receiveShadows = false;
      return renderer;
    }

    /// <summary>The dark cathedral of data around everything. It has no place, only directions.</summary>
    public static MeshRenderer Sky(Transform parent = null) {
      var mesh = Ball(10, 48, 32);
      mesh.bounds = everywhere;
      return Show("Himmel", mesh, Look.Material("Sky"), parent);
    }

    /// <summary>The polished ground with its lines, at the height of its transform. `_Center` of its material: x, z, radius of the room and light of its rim.</summary>
    public static MeshRenderer Floor(Transform parent = null, float reach = 120) => Show("Boden", Plate(reach * 2), Look.Material("Floor"), parent);

    static Mesh board, plate;
    /// <summary>Upright, facing -z, one metre wide and high, around its middle.</summary>
    public static Mesh Board() => board != null ? board : board = Quad(new Vector3(-0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f), new Vector3(0.5f, -0.5f));
    /// <summary>Lying, facing up, one metre wide.</summary>
    public static Mesh Plate() => plate != null ? plate : plate = Plate(1);
    static Mesh Plate(float side) {
      var half = side / 2;
      return Quad(new Vector3(-half, 0, -half), new Vector3(-half, 0, half), new Vector3(half, 0, half), new Vector3(half, 0, -half));
    }

    static Mesh Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) {
      var mesh = new Mesh { vertices = new[] { a, b, c, d }, uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) }, triangles = new[] { 0, 1, 2, 0, 2, 3 } };
      mesh.RecalculateNormals();
      return mesh;
    }

    /// <summary>Like the tube without light of its own in the shader "Metal".</summary>
    public static Mesh Ball(float radius, int around, int down) {
      var corners = new List<Vector3>();
      var normals = new List<Vector3>();
      var index = new List<int>();
      for (var y = 0; y <= down; y++) {
        for (var x = 0; x <= around; x++) {
          var (a, b) = (x * 2 * Mathf.PI / around, y * Mathf.PI / down);
          var way = new Vector3(Mathf.Cos(a) * Mathf.Sin(b), Mathf.Cos(b), Mathf.Sin(a) * Mathf.Sin(b));
          corners.Add(way * radius);
          normals.Add(way);
          if (x == around || y == down) continue;
          var v = y * (around + 1) + x;
          index.AddRange(new[] { v, v + 1, v + around + 1, v + around + 1, v + 1, v + around + 2 });
        }
      }
      return new Mesh { vertices = corners.ToArray(), normals = normals.ToArray(), colors = new Color[corners.Count], triangles = index.ToArray() };
    }

    /// <summary>Open tube along the y axis, from 0 to 1. uv.y runs along it.</summary>
    public static Mesh Tube(float top, float bottom, int sides) {
      var corners = new List<Vector3>();
      var normals = new List<Vector3>();
      var along = new List<Vector2>();
      var index = new List<int>();
      for (var i = 0; i <= sides; i++) {
        var angle = i * 2 * Mathf.PI / sides;
        var way = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
        corners.Add(way * bottom);
        corners.Add(way * top + Vector3.up);
        normals.Add(way);
        normals.Add(way);
        along.Add(new Vector2(i / (float)sides, 0));
        along.Add(new Vector2(i / (float)sides, 1));
        if (i == sides) continue;
        var v = i * 2;
        index.AddRange(new[] { v, v + 1, v + 2, v + 2, v + 1, v + 3 });
      }
      return new Mesh { vertices = corners.ToArray(), normals = normals.ToArray(), uv = along.ToArray(), colors = new Color[corners.Count], triangles = index.ToArray() };
    }

    // --- Architecture, for the shader "Metal". The alpha of the vertex colour tells how much a place shines. ---

    /// <summary>
    /// A pointed arch as in a cathedral, open below, standing on its origin and facing -z. `width` and `height` are those of the opening;
    /// the frame is `frame` wide around it and `depth` deep. Lines of light follow its steps. Use Opening for what is inside.
    /// </summary>
    public static Mesh Arch(float width, float height, float frame = 0.22f, float depth = 0.36f) {
      // From the inner edge outwards: how far from the opening, how deep, and whether the strip that begins here shines.
      var f = frame;
      var d = depth / 2;
      var profile = new (float Out, float Z, float Light)[] {
        (0, d * 0.4f, 0), (0, -d * 0.35f, 0), (f * 0.09f, -d * 0.35f, 1), (f * 0.15f, -d * 0.35f, 0), (f * 0.2f, -d * 0.62f, 0), (f * 0.36f, -d * 0.62f, 0), (f * 0.42f, -d * 0.7f, 0),
        (f * 0.5f, -d, 0), (f * 0.68f, -d, 1), (f * 0.73f, -d, 0), (f * 0.86f, -d, 0), (f, -d * 0.72f, 0), (f, d, 0), (f * 0.5f, d, 0), (0, d * 0.4f, 0),
      };
      var path = ArchPath(width, height, 14);
      var made = new Builder();
      for (var i = 0; i + 1 < path.Count; i++) {
        for (var k = 0; k + 1 < profile.Length; k++) {
          var (p, q) = (profile[k], profile[k + 1]);
          Vector3 On((Vector2 At, Vector2 Out) step, (float Out, float Z, float Light) edge) => new Vector3(step.At.x + step.Out.x * edge.Out, step.At.y + step.Out.y * edge.Out, edge.Z);
          made.Face(On(path[i], p), On(path[i], q), On(path[i + 1], q), On(path[i + 1], p), p.Light);
        }
      }
      return made.Mesh();
    }

    /// <summary>The surface within an Arch, for the shader "Portal". uv: metres from the middle of the threshold.</summary>
    public static Mesh Opening(float width, float height) {
      var path = ArchPath(width, height, 14);
      var corners = new List<Vector3> { new Vector3(0, height * 0.4f, 0) };
      var index = new List<int>();
      foreach (var (at, _) in path) corners.Add(at);
      for (var i = 1; i < path.Count; i++) index.AddRange(new[] { 0, i, i + 1 });
      index.AddRange(new[] { 0, path.Count, 1 });
      var uv = new Vector2[corners.Count];
      for (var i = 0; i < uv.Length; i++) uv[i] = corners[i];
      var mesh = new Mesh { vertices = corners.ToArray(), uv = uv, triangles = index.ToArray() };
      mesh.RecalculateNormals();
      return mesh;
    }

    /// <summary>From the left foot over the point to the right foot, and at each place the way outwards.</summary>
    static List<(Vector2 At, Vector2 Out)> ArchPath(float width, float height, int steps) {
      var half = width / 2;
      // Every side is part of a circle around the foot of the other one, or a little further out for flatter arches.
      var rise = Mathf.Min(width * 0.9f, height * 0.6f);
      var radius = (half * half + rise * rise) / width;
      var foot = height - rise;
      var path = new List<(Vector2, Vector2)> { (new Vector2(-half, 0), Vector2.left), (new Vector2(-half, foot), Vector2.left) };
      var middle = new Vector2(-half + radius, foot);
      var last = Mathf.Atan2(rise, radius - half);
      for (var i = 1; i <= steps; i++) {
        var angle = last * i / steps;
        var way = new Vector2(-Mathf.Cos(angle), Mathf.Sin(angle));
        // At the point both sides meet, so the frame has to reach further there.
        path.Add((middle + way * radius, i == steps ? Vector2.up / Mathf.Max(0.3f, way.y) : way));
      }
      for (var i = path.Count - 2; i >= 0; i--) path.Add((new Vector2(-path[i].Item1.x, path[i].Item1.y), new Vector2(-path[i].Item2.x, path[i].Item2.y)));
      return path;
    }

    /// <summary>A bundle of round shafts with base and capital, standing on its origin. Lines of light run up between the shafts.</summary>
    public static Mesh Column(float radius, float height) {
      const int sides = 48, shafts = 8;
      // Height, how wide, how deep the grooves between the shafts are.
      var rings = new (float Y, float Wide, float Groove)[] {
        (0, 1.55f, 0), (0.1f, 1.55f, 0), (0.14f, 1.42f, 0), (0.24f, 1.42f, 0.02f), (0.34f, 1.12f, 0.1f), (0.4f, 1, 0.2f), (height - 0.62f, 1, 0.2f), (height - 0.58f, 1.12f, 0.06f), (height - 0.5f, 1.12f, 0.06f),
        (height - 0.46f, 1, 0.12f), (height - 0.12f, 1.5f, 0.05f), (height - 0.1f, 1.6f, 0), (height, 1.6f, 0),
      };
      var made = new Builder();
      Vector3 On((float Y, float Wide, float Groove) ring, int side) {
        var angle = side * 2 * Mathf.PI / sides;
        var bulge = Mathf.Abs(Mathf.Sin(angle * shafts / 2));
        return new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (radius * ring.Wide * (1 - ring.Groove * (1 - bulge))) + Vector3.up * ring.Y;
      }
      for (var k = 0; k + 1 < rings.Length; k++) {
        for (var i = 0; i < sides; i++) {
          var groove = i % (sides / shafts) == 0 && rings[k].Groove >= 0.2f && (i / (sides / shafts)) % 2 == 0;
          made.Face(On(rings[k], i), On(rings[k + 1], i), On(rings[k + 1], i + 1), On(rings[k], i + 1), groove ? 1 : 0);
        }
      }
      return made.Mesh();
    }

    sealed class Builder {
      readonly List<Vector3> corners = new List<Vector3>(), normals = new List<Vector3>();
      readonly List<Color> light = new List<Color>();
      readonly List<Vector2> places = new List<Vector2>();
      readonly List<int> index = new List<int>();

      /// <summary>Clockwise from outside.</summary>
      public void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float shine) {
        var normal = Vector3.Cross(b - a, c - a);
        if (normal.sqrMagnitude < 1e-12f) normal = Vector3.Cross(c - a, d - a);
        normal.Normalize();
        var v = corners.Count;
        corners.AddRange(new[] { a, b, c, d });
        for (var i = 0; i < 4; i++) {
          normals.Add(normal);
          light.Add(new Color(1, 1, 1, shine));
        }
        places.AddRange(new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) });
        index.AddRange(new[] { v, v + 1, v + 2, v, v + 2, v + 3 });
      }
      public Mesh Mesh() {
        var mesh = new Mesh { indexFormat = corners.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16, vertices = corners.ToArray(), normals = normals.ToArray(), colors = light.ToArray(), uv = places.ToArray(), triangles = index.ToArray() };
        mesh.RecalculateBounds();
        return mesh;
      }
    }

    // --- For Boxes. A corner is a share of the size of the box plus some metres, so fittings and edges keep their size on large boxes. ---

    /// <summary>What a part is, for the shaders. Lid turns with the lid.</summary>
    const float PartFrame = 0, PartFitting = 1, PartLatch = 2, PartSeam = 3, PartPane = 4, PartMouth = 5, PartRing = 6, PartCheck = 7, PartSign = 8, PartLidPane = 9, Lid = 100;

    sealed class Parts {
      readonly List<Vector3> units = new List<Vector3>(), normals = new List<Vector3>();
      readonly List<Vector4> offsets = new List<Vector4>(), shares = new List<Vector4>(), lengths = new List<Vector4>(), corners = new List<Vector4>();
      readonly List<int>[] index = { new List<int>(), new List<int>() };

      static readonly Vector3[] ways = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };

      /// <summary>From one corner to the opposite one. `faces` picks some of right, left, up, down, back, front.</summary>
      public void Box(Vector3 fromUnit, Vector3 from, Vector3 toUnit, Vector3 to, float part, int group = 0, string faces = "rludbf", bool inside = false) {
        for (var f = 0; f < 6; f++) {
          if (faces.IndexOf("rludbf"[f]) < 0) continue;
          var normal = ways[f];
          var u = new Vector3(normal.y, normal.z, normal.x);
          var v = Vector3.Cross(normal, u);
          var first = units.Count;
          for (var i = 0; i < 4; i++) {
            var way = (normal + u * (i == 1 || i == 2 ? 1 : -1) + v * (i < 2 ? -1 : 1) + Vector3.one) / 2;
            var corner = new Vector3(Mathf.Round(Mathf.Clamp01(way.x)), Mathf.Round(Mathf.Clamp01(way.y)), Mathf.Round(Mathf.Clamp01(way.z)));
            Vector3 Mix(Vector3 a, Vector3 b) => new Vector3(corner.x > 0 ? b.x : a.x, corner.y > 0 ? b.y : a.y, corner.z > 0 ? b.z : a.z);
            var offset = Mix(from, to);
            units.Add(Mix(fromUnit, toUnit));
            normals.Add(inside ? -normal : normal);
            offsets.Add(new Vector4(offset.x, offset.y, offset.z, part));
            var (share, length) = (toUnit - fromUnit, to - from);
            shares.Add(new Vector4(share.x, share.y, share.z, 0));
            lengths.Add(new Vector4(length.x, length.y, length.z, 0));
            corners.Add(corner);
          }
          index[group].AddRange(inside ? new[] { first, first + 2, first + 1, first, first + 3, first + 2 } : new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
        }
      }

      /// <summary>One flat piece with corners of its own.</summary>
      public void Piece(Vector3 normal, float part, int group, params (Vector3 Unit, Vector3 Offset)[] points) {
        var first = units.Count;
        foreach (var (unit, offset) in points) {
          units.Add(unit);
          normals.Add(normal);
          offsets.Add(new Vector4(offset.x, offset.y, offset.z, part));
          shares.Add(default);
          lengths.Add(default);
          corners.Add(default);
        }
        for (var i = 2; i < points.Length; i++) index[group].AddRange(new[] { first, first + i - 1, first + i });
      }

      public Mesh Mesh() {
        var mesh = new Mesh { vertices = units.ToArray(), normals = normals.ToArray(), subMeshCount = index[1].Count > 0 ? 2 : 1 };
        mesh.SetUVs(0, offsets);
        mesh.SetUVs(1, shares);
        mesh.SetUVs(2, lengths);
        mesh.SetUVs(3, corners);
        for (var i = 0; i < mesh.subMeshCount; i++) mesh.SetTriangles(index[i], i, false);
        mesh.bounds = everywhere;
        return mesh;
      }
    }

    static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

    /// <summary>A box with slanted edges. Part 0: faces, 1: edges.</summary>
    internal static Mesh Block() {
      const float b = 0.008f;
      var made = new Parts();
      var (low, high) = (V(-0.5f, 0, -0.5f), V(0.5f, 1, 0.5f));
      for (var axis = 0; axis < 3; axis++) {
        // The faces across this axis reach to the edges, those of the other two axes begin a little inside.
        var cut = Vector3.one * b;
        cut[axis] = 0;
        made.Box(low, cut, high, -cut, 0, 0, new[] { "rl", "ud", "bf" }[axis]);
      }
      // Twelve edges.
      for (var axis = 0; axis < 3; axis++) {
        var (p, q) = ((axis + 1) % 3, (axis + 2) % 3);
        for (var i = 0; i < 4; i++) {
          var (sp, sq) = (i % 2 * 2 - 1, i / 2 * 2 - 1);
          Vector3 unitA = default, a = default, c = default;
          unitA[p] = sp > 0 ? high[p] : low[p];
          unitA[q] = sq > 0 ? high[q] : low[q];
          var unitB = unitA;
          (unitA[axis], unitB[axis]) = (low[axis], high[axis]);
          a[q] = -sq * b;
          c[p] = -sp * b;
          var (a0, a1, c0, c1) = (a, a, c, c);
          (a0[axis], c0[axis], a1[axis], c1[axis]) = (b, b, -b, -b);
          Vector3 normal = default;
          (normal[p], normal[q]) = (sp * 0.7071f, sq * 0.7071f);
          if (sp * sq > 0) made.Piece(normal, 1, 0, (unitA, a0), (unitA, c0), (unitB, c1), (unitB, a1));
          else made.Piece(normal, 1, 0, (unitA, c0), (unitA, a0), (unitB, a1), (unitB, c1));
        }
      }
      // Eight corners.
      for (var i = 0; i < 8; i++) {
        var (sx, sy, sz) = (i % 2 * 2 - 1, i / 2 % 2 * 2 - 1, i / 4 * 2 - 1);
        var unit = V(sx * 0.5f, sy > 0 ? 1 : 0, sz * 0.5f);
        var (x, y, z) = (V(0, -sy * b, -sz * b), V(-sx * b, 0, -sz * b), V(-sx * b, -sy * b, 0));
        var normal = V(sx, sy, sz) * 0.5774f;
        if (sx * sy * sz > 0) made.Piece(normal, 1, 0, (unit, x), (unit, z), (unit, y));
        else made.Piece(normal, 1, 0, (unit, x), (unit, y), (unit, z));
      }
      return made.Mesh();
    }

    /// <summary>
    /// A crate with frame, fittings at the corners, latches and a lid: solid parts first, then its panes, signs and the ring on the floor.
    /// Must match Crate.shader, CrateGlass.shader and CrateLid in Boxes.hlsl.
    /// </summary>
    internal static Mesh Crate() {
      const float beam = 0.024f, corner = 0.082f, thick = 0.007f, lid = 0.092f, seam = 0.006f, over = 0.01f, pane = 0.012f;
      var made = new Parts();
      foreach (var x in new[] { -1, 1 }) {
        foreach (var z in new[] { -1, 1 }) {
          var (ux, uz) = (x * 0.5f, z * 0.5f);
          Vector3 Low(float ax, float ay, float az) => V(x < 0 ? 0 : -ax, ay, z < 0 ? 0 : -az);
          Vector3 High(float ax, float ay, float az) => V(x < 0 ? ax : 0, ay, z < 0 ? az : 0);
          // Upright beams, and fittings below, above and on the lid.
          made.Box(V(ux, 0, uz), Low(beam, corner, beam), V(ux, 1, uz), High(beam, -lid - corner, beam), PartFrame, 0, "rlbf");
          made.Box(V(ux, 0, uz), Vector3.Min(Low(corner, 0, corner), Low(corner, 0, corner) + V(x * thick, 0, z * thick)), V(ux, 0, uz), Vector3.Max(High(corner, corner, corner), High(corner, corner, corner) + V(x * thick, 0, z * thick)), PartFitting);
          made.Box(V(ux, 1, uz), Vector3.Min(Low(corner, -lid - seam - corner * 0.8f, corner), Low(corner, -lid - seam - corner * 0.8f, corner) + V(x * thick, 0, z * thick)), V(ux, 1, uz), Vector3.Max(High(corner, -lid - seam, corner), High(corner, -lid - seam, corner) + V(x * thick, 0, z * thick)), PartFitting);
          var grown = V(x * (over + thick), 0, z * (over + thick));
          made.Box(V(ux, 1, uz), Vector3.Min(Low(corner * 1.15f, -lid, corner * 1.15f), Low(corner * 1.15f, -lid, corner * 1.15f) + grown), V(ux, 1, uz), Vector3.Max(High(corner * 1.15f, thick, corner * 1.15f), High(corner * 1.15f, thick, corner * 1.15f) + grown), PartFitting + Lid);
        }
        // Beams from front to back.
        var side = x * 0.5f;
        float From(float a) => x < 0 ? 0 : -a;
        float To(float a) => x < 0 ? a : 0;
        made.Box(V(side, 0, -0.5f), V(From(beam), 0, corner), V(side, 0, 0.5f), V(To(beam), beam, -corner), PartFrame, 0, "rlu");
        made.Box(V(side, 1, -0.5f), V(From(beam), -lid - seam - beam, corner), V(side, 1, 0.5f), V(To(beam), -lid - seam, -corner), PartFrame, 0, "rlud");
        made.Box(V(side, 1, -0.5f), V(From(beam * 1.3f) + x * over, -lid, corner), V(side, 1, 0.5f), V(To(beam * 1.3f) + x * over, 0, -corner), PartFrame + Lid, 0, "rlud");
      }
      foreach (var z in new[] { -1, 1 }) {
        // Beams from left to right.
        var side = z * 0.5f;
        float From(float a) => z < 0 ? 0 : -a;
        float To(float a) => z < 0 ? a : 0;
        made.Box(V(-0.5f, 0, side), V(corner, 0, From(beam)), V(0.5f, 0, side), V(-corner, beam, To(beam)), PartFrame, 0, "ubf");
        made.Box(V(-0.5f, 1, side), V(corner, -lid - seam - beam, From(beam)), V(0.5f, 1, side), V(-corner, -lid - seam, To(beam)), PartFrame, 0, "udbf");
        made.Box(V(-0.5f, 1, side), V(corner, -lid, From(beam * 1.3f) + z * over), V(0.5f, 1, side), V(-corner, 0, To(beam * 1.3f) + z * over), PartFrame + Lid, 0, "udbf");
      }
      // Two latches in front.
      foreach (var x in new[] { -0.27f, 0.27f }) {
        made.Box(V(x, 1, -0.5f), V(-0.026f, -lid - 0.045f, -0.016f), V(x, 1, -0.5f), V(0.026f, -lid * 0.45f, 0.004f), PartLatch, 0, "rludf");
        made.Box(V(x, 1, -0.5f), V(-0.012f, -lid - 0.052f, -0.022f), V(x, 1, -0.5f), V(0.012f, -lid * 0.8f, -0.012f), PartLatch, 0, "rludf");
      }
      // The light between body and lid.
      made.Box(V(-0.5f, 1, -0.5f), V(0.008f, -lid - seam, 0.008f), V(0.5f, 1, 0.5f), V(-0.008f, -lid, -0.008f), PartSeam, 0, "rlbf");

      // What can be looked through. Only the faces towards the eye count, except for the lid, which is seen from below when it is open.
      made.Box(V(-0.5f, 0, -0.5f), V(pane, pane, pane), V(0.5f, 1, 0.5f), V(-pane, -lid - seam, -pane), PartPane, 1, "rlbf");
      made.Box(V(-0.5f, 0, -0.5f), V(pane, pane, pane), V(0.5f, 1, 0.5f), V(-pane, -lid - seam - beam * 0.5f, -pane), PartMouth, 1, "u");
      made.Box(V(-0.5f, 1, -0.5f), V(beam, -lid, beam), V(0.5f, 1, 0.5f), V(-beam, -pane, -beam), PartLidPane + Lid, 1, "u");
      made.Box(V(-0.5f, 1, -0.5f), V(beam, -lid, beam), V(0.5f, 1, 0.5f), V(-beam, -pane, -beam), PartLidPane + Lid, 1, "u", true);
      made.Box(V(-0.5f, 0, -0.5f), V(-0.2f, 0.004f, -0.2f), V(0.5f, 0, 0.5f), V(0.2f, 0.004f, 0.2f), PartRing, 1, "u");
      // Signs stand a little in front, above left the check mark and above right what is going to happen to it.
      const float sign = 0.115f, up = 0.03f;
      made.Box(V(-0.5f, 1, -0.5f), V(-0.02f, -sign + up, -0.05f), V(-0.5f, 1, -0.5f), V(-0.02f + sign, up, -0.05f), PartCheck, 1, "f");
      made.Box(V(0.5f, 1, -0.5f), V(0.02f - sign, -sign + up, -0.05f), V(0.5f, 1, -0.5f), V(0.02f, up, -0.05f), PartSign, 1, "f");
      return made.Mesh();
    }

    /// <summary>A file: a plate with one corner cut off. Part 0: front, 1: edge, 2: back.</summary>
    internal static Mesh Card() {
      var made = new Parts();
      // Clockwise from the lower left corner, seen from the front. The shader moves the cut according to the size.
      var points = new[] { V(-0.5f, 0, 0), V(-0.5f, 1, 0), V(0.5f, 1, 0), V(0.5f, 1, 0), V(0.5f, 0, 0) };
      var cuts = new[] { V(0, 0, 0), V(0, 0, 0), V(-1, 0, 0), V(0, -1, 0), V(0, 0, 0) };
      (Vector3, Vector3) At(int i, float z) => (points[i] + V(0, 0, z), cuts[i]);
      made.Piece(Vector3.back, 0, 0, At(0, -0.5f), At(1, -0.5f), At(2, -0.5f), At(3, -0.5f), At(4, -0.5f));
      made.Piece(Vector3.forward, 2, 0, At(4, 0.5f), At(3, 0.5f), At(2, 0.5f), At(1, 0.5f), At(0, 0.5f));
      var normals = new[] { Vector3.left, Vector3.up, V(0.7071f, 0.7071f, 0), Vector3.right, Vector3.down };
      for (var i = 0; i < 5; i++) {
        var next = (i + 1) % 5;
        made.Piece(normals[i], 1, 0, At(i, -0.5f), At(i, 0.5f), At(next, 0.5f), At(next, -0.5f));
      }
      return made.Mesh();
    }
  }
}
