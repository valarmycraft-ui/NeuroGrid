using System;
using System.Collections.Generic;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// A window in a board, behind which a path leads from one stack of data through a portal to another one. Everything that moves in it moves on the
  /// graphics card; from here come only how much has arrived and whether something flows. See FlowScene.shader.
  /// </summary>
  sealed class FlowScene : Piece {
    static readonly int Share = Shader.PropertyToID("_Share"), Travel = Shader.PropertyToID("_Travel"), Flows = Shader.PropertyToID("_Flow"), End = Shader.PropertyToID("_End"),
      Window = Shader.PropertyToID("_Window"), Way = Shader.PropertyToID("_Way"), WayCount = Shader.PropertyToID("_WayCount");

    const float Hole = 0, Block = 1, Path = 2, Packet = 3, Portal = 4, Ground = 5, Leader = 6;
    /// <summary>One tile. The tiles lie on their corners, so that steps along them go up and down in the picture.</summary>
    const float Tile = 0.0318f;
    const float Tilt = 31, Low = 0.007f, Deck = 0.037f, LabelHeight = 0.05f;
    const int Packets = 16;

    /// <summary>Corners of the path in tiles: to the right and towards the eye, to the right and away from it. The height in metres.</summary>
    static readonly Vector3[] corners = {
      new Vector3(-1.4f, Low, 0.6f), new Vector3(2.4f, Low, 0.6f), new Vector3(2.4f, Low, 3.2f), new Vector3(2.4f, Deck, 3.2f), new Vector3(3.8f, Deck, 3.2f),
      new Vector3(3.8f, Deck, 5.4f), new Vector3(5.4f, Deck, 5.4f), new Vector3(5.4f, Low, 5.4f), new Vector3(7.6f, Low, 5.4f), new Vector3(7.6f, Low, 8.4f),
    };
    /// <summary>The portal stands across the leg that begins with this corner, this far along it.</summary>
    const int PortalLeg = 4;
    const float PortalAt = 0.55f;
    /// <summary>What is in the middle of the picture, in tiles.</summary>
    static readonly Vector2 middle = new Vector2(3.1f, 4.0f);

    /// <summary>Where it comes from and where it goes, two lines each.</summary>
    public Func<(string Host, string Path)> From, To;

    Mesh mesh;
    Material material;
    MeshRenderer renderer;
    Letters fromHost, fromPath, toHost, toPath;
    float share = -1, end, flow, flowGoal, travel, speed;

    public FlowScene(float height) => Height = height;

    /// <summary>`share` from 0 to 1, below 0 if unknown. `end` 0 under way, 1 done, 2 failed, 3 stopped by the user, 4 partly done. `speed` in lengths of the path per second, 0 if nothing flows.</summary>
    public void Set(float share, int end, float speed) {
      (flowGoal, this.speed) = (speed > 0 ? 1 : 0, speed);
      if (share == this.share && end == this.end) return;
      (this.share, this.end) = (share, end);
      if (material == null) return;
      material.SetFloat(Share, share);
      material.SetFloat(End, end);
    }

    protected internal override void Tick(float dt) {
      base.Tick(dt);
      if (material == null || flow == flowGoal && flow == 0) return;
      if (flow != flowGoal) material.SetFloat(Flows, flow = Mathf.MoveTowards(flow, flowGoal, dt * 2.5f));
      if (Look.Reduced) return;
      travel = Mathf.Repeat(travel + dt * speed, 1);
      material.SetFloat(Travel, travel);
    }

    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      if (area.width <= 0) return;
      if (renderer == null) {
        material = Look.Material("FlowScene");
        renderer = Board.NewPicture(material);
        renderer.name = "Fluss";
      }
      if (mesh == null || mesh.bounds.size.x != area.width * 2) Build(area.size);
      renderer.gameObject.SetActive(true);
      renderer.transform.localPosition = area.center;
      Write();
    }

    void Write() {
      if (Area.width <= 0) return;
      fromHost ??= Board.NewLetters();
      fromPath ??= Board.NewLetters();
      toHost ??= Board.NewLetters();
      toPath ??= Board.NewLetters();
      var half = Area.width / 2 - 0.012f;
      void Say(Letters host, Letters path, Side side, (string Host, string Path) words) {
        var x = side == Side.Left ? Area.xMin + 0.008f : Area.center.x + 0.004f;
        host.Put(new Rect(x, Area.yMax - 0.031f, half, 0.026f), Look.Fit(words.Host, half, Ui.Small * 1.1f), Ui.Small * 1.1f, Look.White, side);
        path.Put(new Rect(x, Area.yMax - 0.053f, half, 0.022f), Look.Fit(words.Path, half, Ui.Small * 0.92f), Ui.Small * 0.92f, Look.Quiet, side);
      }
      Say(fromHost, fromPath, Side.Left, From?.Invoke() ?? default);
      Say(toHost, toPath, Side.Right, To?.Invoke() ?? default);
    }

    protected internal override void Reread() => Write();
    protected internal override void Paint(Paint paint) => paint.Plate(Area, 0.006f, new Color(0.008f, 0.02f, 0.04f, 0.6f), Look.Of(Board.Tint, 0.22f));

    protected internal override void Hide() {
      if (renderer != null) renderer.gameObject.SetActive(false);
      foreach (var letters in new[] { fromHost, fromPath, toHost, toPath }) letters?.Say("");
    }
    protected internal override void Remove() {
      if (renderer != null) Board.Drop(renderer);
      if (material != null) UnityEngine.Object.Destroy(material);
      if (mesh != null) UnityEngine.Object.Destroy(mesh);
      foreach (var letters in new[] { fromHost, fromPath, toHost, toPath }) if (letters != null) Board.Drop(letters);
      (renderer, material, mesh, fromHost, fromPath, toHost, toPath) = (null, null, null, null, null, null, null);
    }

    // --- The world behind the window ---

    readonly List<Vector3> at = new List<Vector3>(), normals = new List<Vector3>();
    readonly List<Vector4> faces = new List<Vector4>(), more = new List<Vector4>();
    readonly List<int> index = new List<int>();
    Quaternion tilt;
    Vector3 foot;

    /// <summary>From tiles to the window.</summary>
    Vector3 On(float a, float b, float y) {
      var flat = new Vector3((a - middle.x + b - middle.y) * 0.7071f * Tile, y, (b - middle.y - a + middle.x) * 0.7071f * Tile);
      return foot + tilt * flat;
    }
    Vector3 On(Vector3 corner) => On(corner.x, corner.z, corner.y);

    void Quad(Vector3 center, Vector3 right, Vector3 up, Vector3 normal, Vector4 what) {
      var first = at.Count;
      var half = new Vector2(right.magnitude, up.magnitude);
      for (var i = 0; i < 4; i++) {
        var (x, y) = (i < 2 ? -1 : 1, i == 1 || i == 2 ? 1 : -1);
        at.Add(center + right * x + up * y);
        normals.Add(normal);
        faces.Add(new Vector4(half.x * x, half.y * y, half.x, half.y));
        more.Add(what);
      }
      index.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
    }

    /// <summary>`center` of its underside. Only the three sides that can be seen from in front and above.</summary>
    void Cube(Vector3 center, Vector3 along, Vector3 across, float high, Vector4 what, bool all = false) {
      var up = tilt * Vector3.up;
      var (a, c) = (along.normalized, across.normalized);
      var h = up * (high / 2);
      var middle = center + h;
      // Which way the quads turn does not matter to the eye, but to the side that is left out.
      void Side(Vector3 normal, float away, Vector3 u, Vector3 v) {
        if (Vector3.Dot(Vector3.Cross(v, u), normal) < 0) u = -u;
        Quad(middle + normal * away, u, v, normal, what);
      }
      Side(up, high / 2, along, across);
      Side(a, along.magnitude, across, h);
      Side(-a, along.magnitude, across, h);
      Side(c, across.magnitude, along, h);
      Side(-c, across.magnitude, along, h);
      if (all) Side(-up, high / 2, along, across);
    }

    void Build(Vector2 size) {
      foreach (var list in new System.Collections.IList[] { at, normals, faces, more, index }) list.Clear();
      tilt = Quaternion.Euler(-Tilt, 0, 0);
      foot = new Vector3(0, -size.y * 0.19f, 0.09f);
      var (dirA, dirB) = (tilt * new Vector3(0.7071f, 0, -0.7071f), tilt * new Vector3(0.7071f, 0, 0.7071f));

      Quad(Vector3.zero, Vector3.right * size.x / 2, Vector3.up * size.y / 2, Vector3.back, new Vector4(Hole, 0, 0, 0));
      Quad(On(middle.x, middle.y, 0), dirA * Tile * 17, dirB * Tile * 17, tilt * Vector3.up, new Vector4(Ground, Tile, 0, 0));

      // Stacks: where in tiles, and how high.
      var random = new System.Random(4);
      void Stack(float a, float b, float high, float side) {
        const float half = Tile * 0.46f;
        for (var y = 0f; y < high - 0.002f;) {
          var one = Mathf.Min(high - y, 0.019f + 0.012f * (float)random.NextDouble());
          Cube(On(a, b, y), dirA * half, dirB * half, one - 0.0012f, new Vector4(Block, side, (float)random.NextDouble(), high));
          y += one;
        }
      }
      foreach (var (a, b, high) in new[] { (-4f, 1f, 0.052f), (-3f, 1f, 0.094f), (-2f, 1f, 0.034f), (-4f, 0f, 0.024f), (-3f, 0f, 0.056f), (-2f, 0f, 0.022f), (-3f, -1f, 0.02f), (-3f, 2f, 0.066f), (-2f, 2f, 0.05f) }) Stack(a, b, high, -1);
      foreach (var (a, b, high) in new[] { (6.6f, 9f, 0.04f), (7.6f, 9f, 0.026f), (8.6f, 9f, 0.018f), (6.6f, 10f, 0.082f), (7.6f, 10f, 0.108f), (8.6f, 10f, 0.056f), (6.6f, 11f, 0.048f), (7.6f, 11f, 0.07f), (8.6f, 11f, 0.034f) }) Stack(a, b, high, 1);
      // The path runs over blocks where it is high, and some more stand beside it.
      foreach (var (a, b, high) in new[] { (2.4f, 3.2f, Deck - 0.004f), (3.8f, 3.2f, Deck - 0.004f), (5.4f, 5.4f, Deck - 0.004f), (1.4f, 4.6f, 0.042f), (0.4f, -0.9f, 0.012f), (7.2f, 4f, 0.014f), (9.2f, 6.6f, 0.02f) }) Stack(a, b, high, 0);

      // The path.
      var length = 0f;
      for (var i = 1; i < corners.Length; i++) length += Vector3.Distance(On(corners[i - 1]), On(corners[i]));
      var way = new Vector4[16];
      way[0] = On(corners[0]) + tilt * Vector3.up * 0.0125f;
      way[0].w = 0;
      var done = 0f;
      var lift = tilt * Vector3.up;
      for (var i = 1; i < corners.Length; i++) {
        var (from, to) = (On(corners[i - 1]), On(corners[i]));
        var leg = Vector3.Distance(from, to);
        var dir = (to - from) / leg;
        var steep = Mathf.Abs(Vector3.Dot(dir, lift)) > 0.9f;
        var across = steep ? dirA : Vector3.Cross(dir, lift);
        var pieces = Mathf.Max(1, Mathf.RoundToInt(leg / 0.0135f));
        for (var k = 0; k < pieces; k++) {
          var share = (done + leg * (k + 0.5f) / pieces) / length;
          var center = Vector3.Lerp(from, to, (k + 0.5f) / pieces);
          var half = leg / pieces * 0.5f - 0.0011f;
          if (steep) Cube(center - lift * half - dirB * 0.0035f, dirA * 0.0052f, dirB * 0.0022f, half * 2, new Vector4(Path, share, 0, 0));
          else Cube(center, dir * half, across * 0.0052f, 0.0048f, new Vector4(Path, share, 0, 0));
        }
        done += leg;
        way[i] = to + lift * 0.0125f;
        way[i].w = done / length;
      }
      for (var i = 0; i < Packets; i++) Cube(-lift * 0.0042f, dirA * 0.0042f, dirB * 0.0042f, 0.0084f, new Vector4(Packet, i / (float)Packets, 0, 0), true);

      // The portal stands upright on the ground of the picture.
      var gate = Vector3.Lerp(On(corners[PortalLeg]), On(corners[PortalLeg + 1]), PortalAt) + lift * 0.012f;
      const float radius = 0.078f;
      Quad(gate, dirA * radius * 0.86f, lift * radius, dirB, new Vector4(Portal, 0, 0, 0));
      // Fine lines lead from the names to what they mean.
      void Point(Vector3 top, float side) {
        var up = size.y / 2 - LabelHeight - 0.008f;
        if (up > top.y) Quad(new Vector3(top.x, (up + top.y) / 2, top.z), Vector3.right * 0.0004f, Vector3.up * (up - top.y) / 2, Vector3.back, new Vector4(Leader, side, 0, 0));
      }
      Point(On(-3f, 1f, 0.097f), -1);
      Point(On(7.6f, 10f, 0.111f), 1);

      if (mesh == null) mesh = new Mesh { name = "Fluss" };
      mesh.Clear();
      mesh.SetVertices(at);
      mesh.SetNormals(normals);
      mesh.SetUVs(0, faces);
      mesh.SetUVs(1, more);
      mesh.SetTriangles(index, 0);
      // Wider than the window, so that Unity does not leave it out while a part of it can still be seen.
      mesh.bounds = new Bounds(Vector3.zero, new Vector3(size.x * 2, size.y * 2, 0.6f));
      renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
      material.SetVectorArray(Way, way);
      material.SetInt(WayCount, corners.Length);
      material.SetVector(Window, new Vector4(size.x / 2, size.y / 2, 0, 0));
      material.SetFloat(Share, share);
      material.SetFloat(End, end);
      material.SetFloat(Flows, flow);
    }
  }
}
