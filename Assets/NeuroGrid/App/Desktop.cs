using UnityEngine;
using UnityEngine.InputSystem;

namespace NeuroGrid.App {
  /// <summary>
  /// Mouse and keyboard instead of a headset. The mouse is the pointing hand: left button = trigger, middle button or G = grip, wheel = stick,
  /// a click with the right button = primary button. Dragging with the right button looks around, W A S D walks, Q and E turn. All other
  /// keys belong to the commands of the HUD.
  /// </summary>
  sealed class DesktopInput {
    const float Speed = 2.4f, Fast = 6, DegreesPerPixel = 0.14f, Steep = 85, ClickSlop = 5;
    /// <summary>Nobody at a desk looks straight ahead. It also keeps the bar at the lower edge of the window off what stands close before the user.</summary>
    const float Lowered = 6;

    readonly Rig rig;
    float yaw, pitch = Lowered, dragged;
    bool looking, inside;
    Vector2 lookedFrom;

    public DesktopInput(Rig rig) => this.rig = rig;

    /// <summary>Forgets where the user looked, for the way back from a headset.</summary>
    public void Straighten() => (yaw, pitch, looking) = (0, Lowered, false);

    public void Update(float dt) {
      var (mouse, keys) = (Mouse.current, Keyboard.current);
      var input = new HandInput();
      if (mouse != null) {
        var at = mouse.position.ReadValue();
        Look(mouse, ref input);
        var screen = rig.Camera.pixelRect;
        // The pointer may leave the window while something is dragged.
        inside = inside && (mouse.leftButton.isPressed || mouse.middleButton.isPressed) || screen.Contains(at) && (Application.isFocused || Simulation.Active);
        input.Present = inside;
        // On a slow computer a short click begins and ends between two pictures. The input system only notices that if it is asked every time.
        var (left, middle) = (mouse.leftButton.wasPressedThisFrame, mouse.middleButton.wasPressedThisFrame);
        input.Trigger = (left || mouse.leftButton.isPressed) && !looking ? 1 : 0;
        input.Grip = middle || mouse.middleButton.isPressed ? 1 : 0;
        var wheel = mouse.scroll.ReadValue().y;
        // Windows counts 120 for each notch, unless the input system already took care of that.
        input.Wheel = Mathf.Abs(wheel) >= 20 ? wheel / 120 : wheel;
        rig.Head.localRotation = Quaternion.Euler(pitch, yaw, 0);
        if (!looking) lookedFrom = at;
        var ray = rig.Camera.ScreenPointToRay(looking ? lookedFrom : at);
        var space = rig.Head.parent;
        rig.Main.Place(space.InverseTransformPoint(ray.origin), Quaternion.Inverse(space.rotation) * Quaternion.LookRotation(ray.direction));
      }
      if (keys != null && !rig.Typing && !Modified(keys)) {
        if (keys.gKey.isPressed) input.Grip = 1;
        var way = new Vector2(Axis(keys.dKey.isPressed, keys.aKey.isPressed), Axis(keys.wKey.isPressed, keys.sKey.isPressed));
        if (way != Vector2.zero && !rig.Fading) rig.Locomotion.Walk(way.normalized * ((keys.shiftKey.isPressed ? Fast : Speed) * dt));
        if (keys.qKey.wasPressedThisFrame) rig.Locomotion.Turn(-1);
        if (keys.eKey.wasPressedThisFrame) rig.Locomotion.Turn(1);
      }
      rig.Main.Take(input);
      rig.Off.Take(default);
    }

    /// <summary>These belong to commands such as Ctrl+A and Alt+arrow.</summary>
    static bool Modified(Keyboard keys) => keys.ctrlKey.isPressed || keys.altKey.isPressed;
    static float Axis(bool more, bool less) => (more ? 1 : 0) - (less ? 1 : 0);

    void Look(Mouse mouse, ref HandInput input) {
      var button = mouse.rightButton;
      if (button.wasPressedThisFrame) dragged = 0;
      if (button.isPressed) {
        var move = mouse.delta.ReadValue();
        dragged += move.magnitude;
        if (!looking && dragged > ClickSlop) {
          looking = true;
          Catch(true);
        }
        if (looking) {
          yaw = Mathf.Repeat(yaw + move.x * DegreesPerPixel, 360);
          pitch = Mathf.Clamp(pitch - move.y * DegreesPerPixel, -Steep, Steep);
        }
      } else if (looking) {
        looking = false;
        Catch(false);
        // It was kept in the middle of the window meanwhile.
        if (!Simulation.Active) mouse.WarpCursorPosition(lookedFrom);
      } else if (button.wasReleasedThisFrame) input.Primary = true;
    }

    /// <summary>Holds on to the pointer, so that looking around does not end at the edge of the screen. A test has no right to that.</summary>
    static void Catch(bool caught) {
      if (!Simulation.Active) Cursor.lockState = caught ? CursorLockMode.Locked : CursorLockMode.None;
    }
  }
}
