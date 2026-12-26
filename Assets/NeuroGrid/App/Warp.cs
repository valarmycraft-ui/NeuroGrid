using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  /// <summary>
  /// When what happens in a warp, in seconds from its beginning: the portal has risen at Door, the old world dissolves from Starts to Closed,
  /// the new one appears from Opens to Ends.
  /// </summary>
  readonly struct WarpTimes {
    public readonly float Door, Starts, Closed, Opens, Ends;
    /// <summary>From 0 to 1: how much moves in the chamber.</summary>
    public readonly float Stream;
    WarpTimes(float door, float starts, float closed, float opens, float ends, float stream) => (Door, Starts, Closed, Opens, Ends, Stream) = (door, starts, closed, opens, ends, stream);

    public static WarpTimes Of(WarpLevel level, bool calm) {
      if (calm) return new WarpTimes(0.01f, 0, 0.3f, 0.45f, 0.8f, 0);
      switch (level) {
        case WarpLevel.Intense: return new WarpTimes(0.7f, 0.5f, 1.75f, 2.65f, 4, 1);
        case WarpLevel.Cinematic: return new WarpTimes(0.45f, 0.3f, 1.15f, 1.55f, 2.5f, 0.6f);
        default: return new WarpTimes(0.18f, 0.04f, 0.48f, 0.62f, 1.2f, 0.2f);
      }
    }
  }

  /// <summary>
  /// The Matrix Warp. The world around the user breaks up into cells and gives way to a chamber of data with a portal; once nothing of the
  /// world is left the target takes its place, and then appears the same way. Nothing ever moves the user, and the chamber stands still in
  /// their real room: floor, horizon, pillars, hands and tools stay where they are. See Warp.shader.
  /// </summary>
  sealed class Warp : IDisposable {
    const int Bits = 900;
    /// <summary>Building a room takes a long frame. The picture goes on from where it was instead of jumping.</summary>
    const float LongestStep = 0.034f;
    static readonly int Tint = Shader.PropertyToID("_Tint"), Gate = Shader.PropertyToID("_Gate"), Door = Shader.PropertyToID("_Door"), Close = Shader.PropertyToID("_Close"),
      Reveal = Shader.PropertyToID("_Reveal"), Calm = Shader.PropertyToID("_Calm"), Stream = Shader.PropertyToID("_Stream"), Clock = Shader.PropertyToID("_Clock");

    /// <summary>Where the portal stands, seen from the user: the direction in the world in degrees, the distance, its size and its light.</summary>
    public struct Way {
      public float Yaw, Away, Width, Height;
      public Color Tint;
      /// <summary>It is there already and need not rise.</summary>
      public bool Stands;
    }

    Transform chamber;
    Material look, dust;
    Tag sign;
    readonly List<Action> arrivals = new List<Action>();
    WarpTimes times;
    float at = -1, height, away;
    bool full, calm, stands;
    int shown;

    public bool Running { get; private set; }
    /// <summary>Whether the old world is still there. Another wish can join until then.</summary>
    public bool Leaving => Running && !full;

    /// <summary>`arrive` is called exactly once, whatever happens.</summary>
    public void Begin(in Way way, Func<string> title, Func<string> note, Action arrive) {
      arrivals.Add(arrive);
      if (Leaving) return;
      calm = Ng.Settings.ReducedEffects;
      if (Ng.Settings.Warp == WarpLevel.Off) {
        Running = true;
        full = false;
        at = -1;
        Hold(true);
        Ng.Rig.Fade(() => {
          Arrive();
          End();
        });
        return;
      }
      times = WarpTimes.Of(Ng.Settings.Warp, calm);
      if (chamber == null) Build();
      var rig = Ng.Rig;
      chamber.SetParent(rig.Room, false);
      chamber.SetPositionAndRotation(rig.Feet, Quaternion.Euler(0, way.Yaw, 0));
      chamber.gameObject.SetActive(true);
      (height, away, stands) = (way.Height, way.Away, way.Stands);
      foreach (var material in new[] { look, dust }) {
        material.SetColor(Tint, way.Tint);
        material.SetVector(Gate, new Vector4(way.Width, way.Height, way.Away, 0));
        material.SetFloat(Stream, times.Stream);
      }
      look.SetFloat(Calm, calm ? 1 : 0);
      dustLook.enabled = !calm;
      // A cross-fade takes everything see-through along, names too. Cells break up what is solid, and names go with the cell before them.
      look.renderQueue = calm ? 3060 : -1;
      shell.sortingOrder = calm ? Look.Order.Names : 0;
      sign ??= new Tag(title, default) { Over = true, Size = 0.15f, MaxWidth = 3.4f, Weight = 50 };
      sign.Words = title;
      sign.NoteWords = note;
      sign.Shown = !calm;
      Running = true;
      full = false;
      shown = 0;
      at = 0;
      Hold(true);
      Ng.Sound?.Play(Cue.Warp);
      Show();
    }

    MeshRenderer shell, dustLook;

    void Build() {
      chamber = new GameObject("Warp").transform;
      (look, dust) = (Look.Material("Warp"), Look.Material("WarpDust"));
      var everywhere = new Bounds(Vector3.zero, Vector3.one * 100000);
      var ball = Shapes.Ball(1, 32, 20);
      ball.bounds = everywhere;
      shell = Shapes.Show("Kammer", ball, look, chamber);
      var bits = Dust();
      bits.bounds = everywhere;
      dustLook = Shapes.Show("Staub", bits, dust, chamber);
    }

    static Mesh Dust() {
      var random = new System.Random(4);
      var ways = new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
      var (corners, normals, seeds, index) = (new Vector3[Bits * 24], new Vector3[Bits * 24], new Vector4[Bits * 24], new int[Bits * 36]);
      for (int i = 0, v = 0, t = 0; i < Bits; i++) {
        var seed = new Vector4((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
        foreach (var normal in ways) {
          var u = new Vector3(normal.y, normal.z, normal.x);
          var w = Vector3.Cross(normal, u);
          foreach (var corner in new[] { v, v + 1, v + 2, v, v + 2, v + 3 }) index[t++] = corner;
          for (var k = 0; k < 4; k++, v++) (corners[v], normals[v], seeds[v]) = ((normal + u * (k == 1 || k == 2 ? 1 : -1) + w * (k < 2 ? -1 : 1)) / 2, normal, seed);
        }
      }
      var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, vertices = corners, normals = normals };
      mesh.SetUVs(0, seeds);
      mesh.triangles = index;
      return mesh;
    }

    /// <summary>Nobody points at something that is about to vanish.</summary>
    static void Hold(bool held) => Ng.Rig.Pointing.Enabled = Ng.Rig.Locomotion.Enabled = !held;

    public void Update(float dt) {
      if (!Running || at < 0) return;
      // The picture has to show the chamber alone once before the world behind it is exchanged.
      if (at >= times.Closed && !full) {
        if (shown++ < 2) {
          at = times.Closed;
          Show();
          return;
        }
        Arrive();
      }
      at += Mathf.Min(dt, LongestStep);
      if (at >= times.Ends) {
        End();
        return;
      }
      Show();
    }

    static float Part(float at, float from, float to) => Mathf.Clamp01((at - from) / (to - from));
    static float Soft(float share) => share * share * (3 - 2 * share);

    void Show() {
      var reveal = full ? Part(at, times.Opens, times.Ends) : 0;
      var door = stands ? 1 : Soft(Part(at, 0, times.Door));
      look.SetFloat(Door, door);
      foreach (var material in new[] { look, dust }) {
        material.SetFloat(Close, full ? 1 : Part(at, times.Starts, times.Closed));
        material.SetFloat(Reveal, reveal);
        material.SetFloat(Clock, calm ? 0 : at);
      }
      sign.At = chamber.TransformPoint(new Vector3(0, height + 0.55f, away - 0.1f));
      sign.Shown = !calm && door > 0.8f && reveal < 0.45f;
    }

    void Arrive() {
      full = true;
      foreach (var arrive in arrivals.ToArray()) {
        arrivals.Remove(arrive);
        try {
          arrive?.Invoke();
        } catch (Exception error) {
          Debug.LogException(error);
        }
      }
    }

    void End() {
      Running = false;
      at = -1;
      if (chamber != null) chamber.gameObject.SetActive(false);
      if (sign != null) sign.Shown = false;
      Hold(false);
    }

    public void Dispose() {
      sign?.Dispose();
      if (chamber != null) Object.Destroy(chamber.gameObject);
      Object.Destroy(look);
      Object.Destroy(dust);
    }
  }
}
