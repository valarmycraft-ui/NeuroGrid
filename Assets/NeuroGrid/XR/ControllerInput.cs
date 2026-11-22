using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using InputTrackingState = UnityEngine.XR.InputTrackingState;

namespace NeuroGrid.XR
{
    internal sealed class ControllerInput
    {
        private const InputTrackingState FullPose = InputTrackingState.Position | InputTrackingState.Rotation;

        private readonly InputAction position;
        private readonly InputAction rotation;
        private readonly InputAction trackingState;
        private readonly InputAction isTracked;
        private readonly InputAction trigger;
        private readonly InputAction grip;
        private readonly InputAction thumbstick;
        private readonly InputAction thumbstickClick;
        private readonly InputAction primary;
        private readonly InputAction secondary;
        private readonly InputAction menu;

        internal ControllerInput(InputActionMap map)
        {
            position = map.FindAction("Position", true);
            rotation = map.FindAction("Rotation", true);
            trackingState = map.FindAction("TrackingState", true);
            isTracked = map.FindAction("IsTracked", true);
            trigger = map.FindAction("Trigger", true);
            grip = map.FindAction("Grip", true);
            thumbstick = map.FindAction("Thumbstick", true);
            thumbstickClick = map.FindAction("ThumbstickClick", true);
            primary = map.FindAction("PrimaryButton", true);
            secondary = map.FindAction("SecondaryButton", true);
            menu = map.FindAction("Menu");
        }

        internal ControllerState Read()
        {
            if (!isTracked.enabled)
                return default;

            ControllerState available = default;
            foreach (var control in isTracked.controls)
            {
                var device = control.device;
                if (!device.added || !device.enabled || control is not ButtonControl tracked)
                    continue;

                // Read resolved controls from one device. Independent action conflict resolution
                // could otherwise combine samples when two layouts briefly coexist.
                var localPosition = Read<Vector3>(position, device);
                var localRotation = Read<Quaternion>(rotation, device);
                var flags = (InputTrackingState)Read<int>(trackingState, device);
                bool valid = tracked.isPressed && IsUsablePose(flags, localPosition, localRotation);

                var sample = new ControllerState(valid,
                    valid ? new Pose(localPosition, localRotation.normalized) : Pose.identity,
                    Read<float>(trigger, device), Read<float>(grip, device), Read<Vector2>(thumbstick, device),
                    Pressed(thumbstickClick, device), Pressed(primary, device),
                    Pressed(secondary, device), Pressed(menu, device));

                if (valid)
                    return sample;
                if (!available.Connected)
                    available = sample;
            }
            return available;
        }

        internal static bool IsUsablePose(InputTrackingState flags, Vector3 position, Quaternion rotation)
        {
            float lengthSquared = Quaternion.Dot(rotation, rotation);
            return (flags & FullPose) == FullPose && position.sqrMagnitude < float.PositiveInfinity &&
                lengthSquared > 0.000001f && float.IsFinite(lengthSquared);
        }

        private static TValue Read<TValue>(InputAction action, InputDevice device) where TValue : struct =>
            GetControl<InputControl<TValue>>(action, device)?.ReadValue() ?? default;

        private static bool Pressed(InputAction action, InputDevice device) =>
            GetControl<ButtonControl>(action, device)?.isPressed ?? false;

        private static TControl GetControl<TControl>(InputAction action, InputDevice device)
            where TControl : InputControl
        {
            if (action == null)
                return null;
            foreach (var control in action.controls)
                if (control.device == device && control is TControl typed)
                    return typed;
            return null;
        }
    }
}
