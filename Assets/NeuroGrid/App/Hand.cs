using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using UnityEngine.XR.OpenXR.Input;
#endif

namespace NeuroGrid.App {
  public enum HandButton { Trigger, Squeeze, StickClick, Primary, Secondary, Menu }

  /// <summary>What a hand does right now, wherever that is known from: a controller, the mouse or a script.</summary>
  public struct HandInput {
    public bool Present;
    public float Trigger, Grip;
    public Vector2 Stick;
    public bool StickClick, Primary, Secondary, Menu;
    /// <summary>Notches of the mouse wheel.</summary>
    public float Wheel;
  }

  /// <summary>One hand. In the desktop mode the mouse is the pointing hand, and the other one is never present.</summary>
  public sealed class Hand {
    const float Neutral = 0.2f, StickRest = 0.4f;

    public readonly bool Left;
    /// <summary>Where the controller is held, as OpenXR defines it. The glove hangs here.</summary>
    public readonly Transform Grip;
    /// <summary>Where the hand points from. Its forward is the direction.</summary>
    public readonly Transform Aim;
    /// <summary>
    /// Where the thing it holds belongs: in the hand if it was taken there, or else that far along the ray, where the stick or the
    /// mouse wheel brings it closer. Whoever is held notes in Grab where it is relative to this, and follows it in Hold.
    /// </summary>
    public readonly Transform Anchor;

    /// <summary>Whether it is known where the hand is. The buttons also work while the headset does not see it.</summary>
    public bool Present { get; private set; }
    /// <summary>From 0 to 1.</summary>
    public float TriggerValue { get; private set; }
    public float GripValue { get; private set; }
    public Vector2 Stick { get; private set; }
    public float Wheel { get; private set; }

    public bool Trigger => Is(HandButton.Trigger);
    public bool Squeeze => Is(HandButton.Squeeze);
    public bool StickClick => Is(HandButton.StickClick);
    public bool Primary => Is(HandButton.Primary);
    public bool Secondary => Is(HandButton.Secondary);
    public bool Menu => Is(HandButton.Menu);

    /// <summary>
    /// Somebody else uses the stick, so it does not move the user. Ends by itself once the stick is back in the middle, so whoever wants
    /// it for longer, such as an open wheel, sets it in every frame.
    /// </summary>
    public bool StickTaken;

    public Ray Ray => new Ray(Aim.position, Aim.forward);
    /// <summary>Whether its ray can be seen. Without that, nothing is touched or pressed.</summary>
    public bool Points { get; internal set; }
    /// <summary>What it points at, null for nothing. Never what it holds itself, so this is where that would be dropped.</summary>
    public Pointable Touching { get; internal set; }
    /// <summary>Where the ray ends on that.</summary>
    public Vector3 TouchPoint { get; internal set; }
    /// <summary>What the trigger went down on and is still held on.</summary>
    public Pointable Pressed { get; internal set; }
    public Pointable Held { get; internal set; }
    /// <summary>What it would take if the grip went down now without pointing: something within reach.</summary>
    public Pointable Near { get; internal set; }
    /// <summary>Aims a teleport at the moment.</summary>
    public bool Teleporting { get; internal set; }
    /// <summary>The stick was pressed on purpose in this frame. Whoever pushes it far to one side often clicks it as well, without meaning to.</summary>
    public bool StickPressed => Down(HandButton.StickClick) && !Teleporting && Stick.magnitude < StickRest;

    int down, before;
    string device;
    InputAction tracked, trigger, grip, stick, click, primary, secondary, menu, haptic;
    TrackedPoseDriver aimDriver, gripDriver;

    internal Hand(bool left, Transform space) {
      Left = left;
      var side = left ? " links" : " rechts";
      Transform Make(string name) {
        var thing = new GameObject(name + side).transform;
        thing.SetParent(space, false);
        return thing;
      }
      Grip = Make("Hand");
      Aim = Make("Strahl");
      Anchor = Make("Halt");
    }

    public bool Is(HandButton button) => (down >> (int)button & 1) != 0;
    /// <summary>True in the frame in which it was pressed.</summary>
    public bool Down(HandButton button) => ((down & ~before) >> (int)button & 1) != 0;
    /// <summary>True in the frame in which it was let go.</summary>
    public bool Up(HandButton button) => ((before & ~down) >> (int)button & 1) != 0;

    /// <summary>Lets the controller shake. Both from 0 to 1 and in seconds: 0.2 for 0.02 s is a gentle click, 0.7 for 0.1 s a strong one.</summary>
    public void Buzz(float strength, float seconds) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      if (haptic != null) OpenXRInput.SendHapticImpulse(haptic, strength, seconds, Left ? XRController.leftHand : XRController.rightHand);
#endif
    }

    internal void Take(in HandInput input) {
      before = down;
      Present = input.Present;
      TriggerValue = Mathf.Clamp01(input.Trigger);
      GripValue = Mathf.Clamp01(input.Grip);
      Stick = input.Stick;
      Wheel = input.Wheel;
      // Two thresholds, so that a finger resting halfway does not pull again and again.
      down = (TriggerValue > (Trigger ? 0.35f : 0.6f) ? 1 : 0) | (GripValue > (Squeeze ? 0.35f : 0.6f) ? 2 : 0)
        | (input.StickClick ? 4 : 0) | (input.Primary ? 8 : 0) | (input.Secondary ? 16 : 0) | (input.Menu ? 32 : 0);
      if (Stick.magnitude < Neutral) StickTaken = false;
    }

    /// <summary>Whether anything but the pose changed on purpose.</summary>
    internal bool Used => down != 0 || Stick.magnitude > 0.5f;

    // --- Controllers ---

    internal void Connect() {
      device = Left ? "<XRController>{LeftHand}/" : "<XRController>{RightHand}/";
      InputAction Listen(string type, params string[] controls) {
        var action = new InputAction(type: InputActionType.Value, expectedControlType: type);
        foreach (var control in controls) action.AddBinding(device + control);
        action.Enable();
        return action;
      }
      tracked = Listen("Button", "isTracked");
      trigger = Listen("Axis", "{Trigger}");
      // Some controllers only have a button there.
      grip = Listen("Axis", "{Grip}", "{GripButton}");
      stick = Listen("Vector2", "{Primary2DAxis}");
      click = Listen("Button", "{Primary2DAxisClick}");
      primary = Listen("Button", "{PrimaryButton}");
      secondary = Listen("Button", "{SecondaryButton}");
      menu = Listen("Button", "{MenuButton}");
      haptic = new InputAction(type: InputActionType.PassThrough, binding: device + "{Haptic}");
      haptic.Enable();
      aimDriver = Follow(Aim, device + "pointerPosition", device + "pointerRotation");
      gripDriver = Follow(Grip, device + "devicePosition", device + "deviceRotation");
    }

    internal void Disconnect() {
      if (tracked == null) return;
      foreach (var action in new[] { tracked, trigger, grip, stick, click, primary, secondary, menu, haptic }) action.Dispose();
      Object.Destroy(aimDriver);
      Object.Destroy(gripDriver);
      tracked = haptic = null;
      Take(default);
    }

    internal HandInput Read() => new HandInput {
      Present = tracked.ReadValue<float>() > 0.5f,
      Trigger = trigger.ReadValue<float>(), Grip = grip.ReadValue<float>(), Stick = stick.ReadValue<Vector2>(),
      StickClick = click.ReadValue<float>() > 0.5f, Primary = primary.ReadValue<float>() > 0.5f, Secondary = secondary.ReadValue<float>() > 0.5f, Menu = menu.ReadValue<float>() > 0.5f,
    };

    /// <summary>Lets a thing follow a device, also right before the picture is drawn.</summary>
    internal static TrackedPoseDriver Follow(Transform thing, string position, string rotation) {
      var driver = thing.gameObject.AddComponent<TrackedPoseDriver>();
      driver.positionInput = new InputActionProperty(new InputAction(binding: position, expectedControlType: "Vector3"));
      driver.rotationInput = new InputActionProperty(new InputAction(binding: rotation, expectedControlType: "Quaternion"));
      driver.ignoreTrackingState = true;
      driver.positionInput.action.Enable();
      driver.rotationInput.action.Enable();
      return driver;
    }

    // --- Without controllers ---

    /// <summary>How a controller lies in the hand while it points forward: its handle leans, and the ray starts a little above and before it.</summary>
    static readonly Quaternion Held45 = Quaternion.Euler(-45, 0, 0);

    /// <summary>Puts the hand somewhere, relative to its room.</summary>
    internal void Place(Vector3 at, Quaternion aim) {
      Aim.SetLocalPositionAndRotation(at, aim);
      Grip.SetLocalPositionAndRotation(at + aim * new Vector3(0, -0.03f, -0.05f), aim * Held45);
    }
  }
}
