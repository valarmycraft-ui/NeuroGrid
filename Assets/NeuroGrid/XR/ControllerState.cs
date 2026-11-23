using UnityEngine;

namespace NeuroGrid.XR
{
    public readonly struct ControllerState
    {
        public bool Connected { get; }
        public bool TrackingValid { get; }
        public Pose GripPose { get; }
        public float Trigger { get; }
        public float Grip { get; }
        public Vector2 Thumbstick { get; }
        public bool ThumbstickClick { get; }
        public bool PrimaryButton { get; }
        public bool SecondaryButton { get; }
        public bool Menu { get; }

        internal ControllerState(bool trackingValid, Pose gripPose, float trigger, float grip,
            Vector2 thumbstick, bool thumbstickClick, bool primaryButton, bool secondaryButton, bool menu)
        {
            Connected = true;
            TrackingValid = trackingValid;
            GripPose = gripPose;
            Trigger = InputAmount(trigger);
            Grip = InputAmount(grip);
            Thumbstick = thumbstick.sqrMagnitude < float.PositiveInfinity ? thumbstick : Vector2.zero;
            ThumbstickClick = thumbstickClick;
            PrimaryButton = primaryButton;
            SecondaryButton = secondaryButton;
            Menu = menu;
        }

        internal static float InputAmount(float value) => float.IsFinite(value) ? Mathf.Clamp01(value) : 0f;
    }
}
