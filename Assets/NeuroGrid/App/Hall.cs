using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  /// <summary>
  /// The hall around a room: a nave of pointed arches in violet and gold over polished ground, with a gate at each end. It is as long as the
  /// room needs, built from a few meshes that are made once.
  /// </summary>
  public sealed class Hall : IDisposable {
    const float Bay = 3.4f, Half = 3.75f, Height = 6.6f;
    public const float GateWidth = 1.9f, GateHeight = 3.3f, ReturnWidth = 1.5f, ReturnHeight = 2.55f;

    static readonly int Tint = Shader.PropertyToID("_Tint"), Glow = Shader.PropertyToID("_Glow"), Center = Shader.PropertyToID("_Center"), Size = Shader.PropertyToID("_Size"), OpenId = Shader.PropertyToID("_Open");

    readonly Transform root = new GameObject("Halle").transform;
    readonly List<MeshRenderer> ribs = new List<MeshRenderer>(), sides = new List<MeshRenderer>();
    readonly List<Object> made = new List<Object>();
    readonly Material violet, gold, dim, floor, far, back;
    readonly Mesh rib, side;
    readonly Transform gate, way;
    readonly Boxes lines = new Boxes(Make.Block, 64), feet = new Boxes(Make.Block, 24);
    /// <summary>Middle (x, z), radius and light, as the floor wants it.</summary>
    Vector4 circle;
    float hint, hintGoal;
    int bays;

    /// <summary>Where the last arch stands.</summary>
    public float End { get; private set; }

    public Hall() {
      violet = Metal(Look.Violet, 0.85f);
      gold = Metal(Look.Gold, 0.8f);
      dim = Metal(Look.Violet, 0.42f);
      rib = Keep(Shapes.Arch(Half * 2 - 0.36f, Height, 0.34f, 0.5f));
      side = Keep(Shapes.Arch(Bay - 0.95f, 4.6f, 0.2f, 0.34f));
      floor = Keep(Look.Material("Floor"));
      Shapes.Sky(root);
      Shapes.Show("Boden", Keep(Quad(120)), floor, root);
      far = Keep(Look.Material("Portal"));
      back = Keep(Look.Material("Portal"));
      gate = Gate("Tor am Ende", GateWidth, GateHeight, gold, far, Look.Gold);
      way = Gate("Tor zurück", ReturnWidth, ReturnHeight, violet, back, Look.Cyan);
      way.SetPositionAndRotation(new Vector3(0, 0, RoomPlan.Entrance), Quaternion.Euler(0, 180, 0));
      Show(false);
    }

    T Keep<T>(T thing) where T : Object {
      made.Add(thing);
      return thing;
    }

    Material Metal(Color light, float glow) {
      var metal = Keep(Look.Material("Metal"));
      metal.SetColor(Tint, light);
      metal.SetFloat(Glow, glow);
      return metal;
    }

    static Mesh Quad(float reach) {
      var mesh = new Mesh {
        vertices = new[] { new Vector3(-reach, 0, -reach), new Vector3(-reach, 0, reach), new Vector3(reach, 0, reach), new Vector3(reach, 0, -reach) }, triangles = new[] { 0, 1, 2, 0, 2, 3 },
      };
      mesh.RecalculateNormals();
      return mesh;
    }

    Transform Gate(string name, float width, float height, Material frame, Material inside, Color light) {
      var place = new GameObject(name).transform;
      place.SetParent(root, false);
      Shapes.Show("Bogen", Keep(Shapes.Arch(width, height, 0.2f, 0.4f)), frame, place);
      inside.SetVector(Size, new Vector4(width, height));
      inside.SetColor(Tint, light);
      Shapes.Show("Durchblick", Keep(Shapes.Opening(width, height)), inside, place);
      return place;
    }

    public void Show(bool shown) {
      root.gameObject.SetActive(shown);
      lines.Shown = feet.Shown = shown;
    }

    /// <summary>`next`: there is another section behind the gate at the end. Otherwise nothing leads out there. `tone` is the light of this room.</summary>
    public void Build(RoomPlan plan, bool next, Color tone) {
      violet.SetColor(Tint, tone);
      dim.SetColor(Tint, tone);
      bays = Mathf.CeilToInt((plan.End + 1.2f - RoomPlan.Entrance) / Bay);
      End = RoomPlan.Entrance + bays * Bay;
      Fill(ribs, bays + 1, rib);
      Fill(sides, bays * 2, side);
      for (var i = 0; i <= bays; i++) {
        ribs[i].sharedMaterial = i == bays ? gold : i % 2 == 0 ? violet : gold;
        ribs[i].transform.localPosition = new Vector3(0, 0, RoomPlan.Entrance + i * Bay - (i == 0 ? 0.3f : 0));
      }
      for (var i = 0; i < bays * 2; i++) {
        var left = i % 2 == 0;
        sides[i].sharedMaterial = dim;
        sides[i].transform.SetPositionAndRotation(new Vector3(left ? -Half : Half, 0, RoomPlan.Entrance + (i / 2 + 0.5f) * Bay), Quaternion.Euler(0, left ? -90 : 90, 0));
      }
      gate.position = new Vector3(0, 0, End + 0.15f);
      gate.gameObject.SetActive(next);

      feet.Clear();
      foreach (var (foot, size) in plan.Pedestals) feet.Add(new Box(foot.position, size, tone, -0.45f) { Turn = foot.rotation });
      // Light on the ground shows where one can walk. The first circle is part of the floor itself.
      lines.Clear();
      circle = default;
      foreach (var (middle, radius) in plan.Circles) {
        if (circle == default) circle = new Vector4(middle.x, middle.z, radius, 1);
        else {
          const int parts = 48;
          for (var i = 0; i < parts; i++) {
            var turn = Quaternion.Euler(0, 360f / parts * i, 0);
            lines.Add(new Box(middle + turn * Vector3.forward * radius, new Vector3(radius * Mathf.PI * 2 / parts, 0.012f, 0.02f), Look.Cyan, -0.35f) { Turn = turn });
          }
        }
      }
      foreach (var (from, to) in plan.Lines)
        foreach (var x in new[] { -1, 1 }) lines.Add(new Box(new Vector3(x * (RoomPlan.Aisle + 0.08f), 0, (from + to) / 2), new Vector3(0.02f, 0.012f, to - from), Look.Cyan, -0.35f));
      floor.SetVector(Center, circle);
    }

    void Fill(List<MeshRenderer> list, int count, Mesh mesh) {
      while (list.Count < count) list.Add(Shapes.Show("Bogen", mesh, dim, root));
      for (var i = 0; i < list.Count; i++) list[i].gameObject.SetActive(i < count);
    }

    /// <summary>The lines on the ground tell that something would be dropped into this room.</summary>
    public void DropHint(bool over) => hintGoal = over ? 1 : 0;

    public void Update(float dt) {
      if (hint == hintGoal) return;
      hint = Mathf.MoveTowards(hint, hintGoal, dt * 6);
      for (var i = 0; i < lines.Count; i++) {
        var box = lines[i];

        (box.Tint, box.Glow) = (Color.Lerp(Look.Cyan, Look.Gold, hint), Mathf.Lerp(-0.35f, 1.6f, hint));
        lines[i] = box;
      }
      floor.SetVector(Center, new Vector4(circle.x, circle.y, circle.z, circle.w * (1 + 4 * hint)));
    }

    public void Dispose() {
      lines.Dispose();
      feet.Dispose();
      Object.Destroy(root.gameObject);
      foreach (var thing in made) Object.Destroy(thing);
    }
  }
}
