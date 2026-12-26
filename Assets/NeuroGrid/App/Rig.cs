using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  public enum RigMode { Desktop, Vr, Simulated }

  /// <summary>
  /// Head and hands of the user, and the piece of floor they stand on, which is put somewhere else for teleports and new rooms. It is never
  /// scaled, tilted or moved by itself. Boot creates it first of all parts and calls Update before theirs.
  /// </summary>
  public sealed class Rig : IDisposable {
    const float FadeOut = 9, FadeIn = 5, DesktopStanding = 1.62f, DesktopSeated = 1.2f;
    /// <summary>Many put the headset on only after the start. For this long they are placed again once they hold still.</summary>
    const float ArrivalSeconds = 30;
    /// <summary>Lifting the headset from the desk to the head goes this far. A step to the side or turning round does not.</summary>
    const float ArrivalHeight = 0.2f, ArrivalWay = 0.8f, StillSpeed = 0.12f, StillSeconds = 0.6f;

    static readonly int Dark = Shader.PropertyToID("_Dark"), Tunnel = Shader.PropertyToID("_Tunnel");

    /// <summary>
    /// The floor under the user, one to one with their real room. What shall stay beside the user when they teleport, such as boards,
    /// belongs under this.
    /// </summary>
    public readonly Transform Room;
    public readonly Camera Camera;
    public Transform Head => Camera.transform;
    public readonly Hand Left, Right;
    /// <summary>The hand that points.</summary>
    public Hand Main => Ng.Settings.LeftHanded ? Left : Right;
    /// <summary>The other one, which holds the HUD. Never present in the desktop mode, and maybe not in VR, as one hand is enough for everything.</summary>
    public Hand Off => Ng.Settings.LeftHanded ? Right : Left;
    public Hand Other(Hand hand) => hand == Left ? Right : Left;

    public readonly Pointing Pointing;
    public readonly Locomotion Locomotion;

    public RigMode Mode { get; private set; }
    /// <summary>Mouse, keyboard and screen instead of a headset.</summary>
    public bool Desktop => Mode == RigMode.Desktop;
    /// <summary>Raised when the user puts the headset away or takes it up.</summary>
    public event Action ModeChanged;

    /// <summary>Whether it is known where the head is.</summary>
    public bool Tracked => tracked == null || tracked.ReadValue<float>() > 0.5f;
    /// <summary>The direction the user looks at in the world, in degrees around the upright axis. 0 is +z, 90 is +x.</summary>
    public float Yaw => Heading(Head.rotation);
    /// <summary>The point on the floor below the head, in the world.</summary>
    public Vector3 Feet => new Vector3(Head.position.x, Room.position.y, Head.position.z);
    /// <summary>How high the eyes are above the floor.</summary>
    public float EyeHeight => Head.position.y - Room.position.y;

    /// <summary>
    /// Where on the floor the user may go, in the world. The present room sets it. Null allows everything.
    /// Real steps cannot be prevented, and whoever got out this way can always get back in.
    /// </summary>
    public Func<Vector3, bool> Walkable;
    /// <summary>After the user was put somewhere else or was turned, while the picture is dark or in one step. Not for walking.</summary>
    public event Action Moved;

    /// <summary>Set while a text field takes the keys, so that they do not move the user.</summary>
    public bool Typing;
    /// <summary>Keeps the picture dark, for instance until there is something to see.</summary>
    public bool Veiled;
    /// <summary>Whether the picture is dark or getting dark. Nothing can be pointed at meanwhile.</summary>
    public bool Fading => whenDark.Count > 0 || Veiled || dark > 0.6f;

    readonly Transform space;
    readonly Material shade;
    readonly MeshRenderer veil;
    readonly Glove[] gloves;
    readonly DesktopInput desktop;
    readonly List<Action> whenDark = new List<Action>(), nowDark = new List<Action>();
    InputAction tracked;
    TrackedPoseDriver headDriver;
    float dark = 1, tunnel;
    /// <summary>Where the user came into this room, and where they are to be while they still put the headset on.</summary>
    Vector3 home, start;
    float homeYaw, startYaw;
    Vector3 placedAt, lastHead;
    float arriving, still;

    public Rig() {
      Application.runInBackground = true;
      QualitySettings.vSyncCount = 0;
      QualitySettings.antiAliasing = 4;
      QualitySettings.anisotropicFiltering = AnisotropicFiltering.Enable;
      Room = new GameObject("Rig").transform;
      space = new GameObject("Raum des Nutzers").transform;
      space.SetParent(Room, false);
      Camera = new GameObject("Kopf", typeof(Camera), typeof(AudioListener)).GetComponent<Camera>();
      Head.SetParent(space, false);
      Head.localPosition = new Vector3(0, DesktopStanding, 0);
      Camera.tag = "MainCamera";
      Camera.clearFlags = CameraClearFlags.SolidColor;
      Camera.backgroundColor = Look.Black;
      Camera.allowHDR = false;
      Camera.allowMSAA = true;
      Camera.nearClipPlane = 0.05f;
      Camera.farClipPlane = 500;
      Camera.fieldOfView = 65;
      Left = new Hand(true, space);
      Right = new Hand(false, space);
      gloves = new[] { new Glove(Left), new Glove(Right) };

      shade = Look.Material("RigVeil");
      veil = Shape("Schleier", RigShapes.Ball(2, 32, 24), Head, shade, Look.Order.Shade);
      // It has no place in the world, the shader puts it before the eyes.
      veil.localBounds = new Bounds(Vector3.zero, Vector3.one * 1000);

      Pointing = new Pointing(this);
      Locomotion = new Locomotion(this);
      desktop = new DesktopInput(this);
      Mode = Simulation.Active && !Xr.WantsDesktop ? RigMode.Simulated : RigMode.Desktop;
      Simulation.Begin(this);
    }

    internal static MeshRenderer Shape(string name, Mesh mesh, Transform parent, Material material, int order) {
      var thing = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
      thing.transform.SetParent(parent, false);
      thing.GetComponent<MeshFilter>().sharedMesh = mesh;
      var renderer = thing.GetComponent<MeshRenderer>();
      renderer.sharedMaterial = material;
      renderer.sortingOrder = order;
      renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
      return renderer;
    }

    /// <summary>Called by Xr when a headset takes over or is gone.</summary>
    internal void Switch(RigMode mode) {
      if (mode == Mode) return;
      (start, startYaw) = (Feet, Yaw);
      Mode = mode;
      if (mode == RigMode.Vr) {
        tracked = new InputAction(type: InputActionType.Value, expectedControlType: "Button", binding: "<XRHMD>/isTracked");
        tracked.Enable();
        headDriver = Hand.Follow(Head, "<XRHMD>/centerEyePosition", "<XRHMD>/centerEyeRotation");
        Left.Connect();
        Right.Connect();
        arriving = ArrivalSeconds;
        dark = 1;
      } else if (tracked != null) {
        tracked.Dispose();
        tracked = null;
        Object.Destroy(headDriver);
        Left.Disconnect();
        Right.Disconnect();
        Head.SetLocalPositionAndRotation(new Vector3(0, DesktopStanding, 0), Quaternion.identity);
        // Otherwise the picture keeps the shape of the one for an eye.
        Camera.ResetAspect();
        Camera.ResetProjectionMatrix();
        Camera.fieldOfView = 65;
        desktop.Straighten();
      }
      Put(start, startYaw);
      ModeChanged?.Invoke();
    }

    // --- Where the user is ---

    static float Heading(Quaternion rotation) {
      var forward = rotation * Vector3.forward;
      // Someone who looks straight down or up still faces somewhere.
      if (Mathf.Abs(forward.y) > 0.95f) forward = rotation * Vector3.up * -Mathf.Sign(forward.y);
      return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
    }

    /// <summary>
    /// Puts the user on a point of the floor, looking in a direction. Nobody should see that, so call it within Fade or a warp.
    /// Recenter leads back to here.
    /// </summary>
    public void PlaceUser(Vector3 floor, float yaw) {
      (home, homeYaw) = (start, startYaw) = (floor, yaw);
      Places++;
      Put(floor, yaw);
    }

    /// <summary>How often the user came to a new place, so that a teleport that was still under way can tell that its goal is gone.</summary>
    internal int Places { get; private set; }

    /// <summary>The direction of the real room in which the user sits or stands. The headset has its own idea of where the front is.</summary>
    float front;

    /// <summary>`faces`: the user looks to where their body points. Not so when they only look around while they teleport.</summary>
    internal void Put(Vector3 floor, float yaw, bool faces = true) {
      ReadHeight();
      var heading = Heading(space.localRotation * Head.localRotation);
      if (faces) front = heading;
      Room.rotation = Quaternion.Euler(0, yaw - heading, 0);
      var offset = Head.position - Room.position;
      Room.position = new Vector3(floor.x - offset.x, floor.y, floor.z - offset.z);
      placedAt = Head.localPosition;
      Moved?.Invoke();
    }

    /// <summary>Turns the user on the spot.</summary>
    internal void Turn(float angle, bool tell = true) {
      var feet = Feet;
      Room.rotation *= Quaternion.Euler(0, angle, 0);
      Slide(feet - Feet);
      if (tell) Moved?.Invoke();
    }

    /// <summary>Moves the user over the floor.</summary>
    internal void Slide(Vector3 way) => Room.position += new Vector3(way.x, 0, way.z);

    /// <summary>Back to where the user arrived in this room, looking the same way as then. Also puts things right after they moved their chair.</summary>
    public void Recenter() => Fade(() => PlaceUser(home, homeYaw));

    Vector3 stands;

    void ReadHeight() {
      var up = Mathf.Clamp(Ng.Settings.HeightOffset, -1, 1);
      if (Xr.EyeLevel) up += Ng.Settings.Seated ? DesktopSeated : DesktopStanding;
      if (space.localPosition.y != up) space.localPosition = new Vector3(0, up, 0);
      if (Desktop) Head.localPosition = new Vector3(0, Ng.Settings.Seated ? DesktopSeated : DesktopStanding, 0);
    }

    /// <summary>Darkens the picture, does something nobody should see, and shows the picture again. Takes a third of a second.</summary>
    public void Fade(Action whenDark) => this.whenDark.Add(whenDark);

    // --- One frame ---

    public void Update(float dt) {
      // A long frame, such as after building a room, would otherwise swallow the fade.
      var calm = Mathf.Min(dt, 0.05f);
      Simulation.Update(dt);
      Xr.Pace(Mode);
      if (Mode == RigMode.Vr) {
        Left.Take(Left.Read());
        Right.Take(Right.Read());
      } else if (Desktop) desktop.Update(calm);
      ReadHeight();
      if (Mode == RigMode.Vr && Tracked) Arrive(dt);
      stands = Feet;
      Pointing.Update(calm);
      var gliding = Tracked && Locomotion.Update(calm);
      Veil(calm, gliding);
      foreach (var glove in gloves) glove.Update(calm, !Desktop, Head.position);
    }

    void Veil(float dt, bool gliding) {
      if (whenDark.Count > 0 || Veiled) dark = Mathf.Min(1, dark + dt * FadeOut);
      else if (Tracked) dark = Mathf.Max(0, dark - dt * FadeIn);
      tunnel += ((gliding && Ng.Settings.Vignette ? 1 : 0) - tunnel) * (1 - Mathf.Exp(-dt * 10));
      shade.SetFloat(Dark, dark);
      shade.SetFloat(Tunnel, tunnel);
      // It covers the whole picture, which costs time even when nobody can see it.
      veil.enabled = dark > 0 || tunnel > 0.005f;
      if (dark < 1 || whenDark.Count == 0) return;
      // Whoever is called may want another fade right away.
      nowDark.AddRange(whenDark);
      whenDark.Clear();
      foreach (var action in nowDark) {
        try {
          action();
        } catch (Exception error) {
          Debug.LogException(error);
        }
      }
      nowDark.Clear();
    }

    /// <summary>Places the user again if they moved after the start without touching the controllers, as when putting the headset on.</summary>
    void Arrive(float dt) {
      var at = Head.localPosition;
      var speed = Vector3.Distance(at, lastHead) / Mathf.Max(dt, 0.001f);
      lastHead = at;
      still = speed < StillSpeed ? still + dt : 0;
      if (Left.Used || Right.Used) arriving = 0;
      if (arriving <= 0 || whenDark.Count > 0) return;
      arriving -= dt;
      if (still < StillSeconds) return;
      var way = new Vector2(at.x - placedAt.x, at.z - placedAt.z).magnitude;
      if (way > ArrivalWay || Mathf.Abs(at.y - placedAt.y) > ArrivalHeight) Fade(() => Put(start, startYaw));
    }

    /// <summary>
    /// The headset counts from another middle from now on, usually because the user asked it to. They look to where the front was for them
    /// until now, as they wanted, but stay on their place in the world instead of being thrown into a wall.
    /// </summary>
    internal void MiddleMoved() {
      if (arriving > 0) {
        Fade(() => Put(start, startYaw));
        return;
      }
      // The head may have its new pose already.
      var (feet, yaw) = (stands, Room.eulerAngles.y + front);
      // The new pose arrives with the next input.
      NeuroGrid.App.Main.Run(Later());
      System.Collections.IEnumerator Later() {
        yield return null;
        yield return null;
        if (Mode == RigMode.Vr) Fade(() => Put(feet, yaw));
      }
    }

    public void Dispose() {
      Simulation.End();
      Left.Disconnect();
      Right.Disconnect();
      Locomotion.Dispose();
      Object.Destroy(Room.gameObject);
    }
  }

  /// <summary>The few meshes the rig draws itself.</summary>
  static class RigShapes {
    /// <summary>Open tube along the z axis, from 0 to 1. uv.y runs along it.</summary>
    public static Mesh Tube(float radius, int sides) {
      var corners = new List<Vector3>();
      var normals = new List<Vector3>();
      var along = new List<Vector2>();
      var index = new List<int>();
      for (var i = 0; i <= sides; i++) {
        var angle = i * 2 * Mathf.PI / sides;
        var way = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
        for (var end = 0; end < 2; end++) {
          corners.Add(way * radius + Vector3.forward * end);
          normals.Add(way);
          along.Add(new Vector2(0, end));
        }
        if (i == sides) continue;
        var v = i * 2;
        index.AddRange(new[] { v, v + 1, v + 2, v + 2, v + 1, v + 3 });
      }
      return new Mesh { vertices = corners.ToArray(), normals = normals.ToArray(), uv = along.ToArray(), triangles = index.ToArray() };
    }

    /// <summary>One metre wide, lying on the floor or, when `upright`, facing -z.</summary>
    public static Mesh Plate(bool upright) {
      Vector3 At(float x, float y) => upright ? new Vector3(x, y, 0) : new Vector3(x, 0, y);
      return new Mesh {
        vertices = new[] { At(-0.5f, -0.5f), At(-0.5f, 0.5f), At(0.5f, 0.5f), At(0.5f, -0.5f) },
        uv = new[] { new Vector2(-1, -1), new Vector2(-1, 1), new Vector2(1, 1), new Vector2(1, -1) },
        triangles = new[] { 0, 1, 2, 0, 2, 3 },
      };
    }

    public static Mesh Ball(float radius, int around, int down) {
      var corners = new List<Vector3>();
      var index = new List<int>();
      for (var y = 0; y <= down; y++) {
        for (var x = 0; x <= around; x++) {
          var (a, b) = (x * 2 * Mathf.PI / around, y * Mathf.PI / down);
          corners.Add(new Vector3(Mathf.Cos(a) * Mathf.Sin(b), Mathf.Cos(b), Mathf.Sin(a) * Mathf.Sin(b)) * radius);
          if (x == around || y == down) continue;
          var v = y * (around + 1) + x;
          index.AddRange(new[] { v, v + 1, v + around + 1, v + around + 1, v + 1, v + around + 2 });
        }
      }
      return new Mesh { vertices = corners.ToArray(), triangles = index.ToArray() };
    }
  }
}
