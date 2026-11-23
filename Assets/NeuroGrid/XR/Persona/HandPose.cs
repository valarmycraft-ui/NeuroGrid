using UnityEngine;

namespace NeuroGrid.XR
{
    internal readonly struct HandPose
    {
        internal float Thumb { get; }
        internal float Index { get; }
        internal float Fingers { get; }
        internal float TriggerFeedback { get; }
        internal float GripFeedback { get; }

        private HandPose(float thumb, float index, float fingers, float triggerFeedback, float gripFeedback)
        {
            Thumb = thumb;
            Index = index;
            Fingers = fingers;
            TriggerFeedback = triggerFeedback;
            GripFeedback = gripFeedback;
        }

        internal static HandPose FromInput(float trigger, float grip, bool point)
        {
            trigger = ControllerState.InputAmount(trigger);
            grip = ControllerState.InputAmount(grip);
            float thumbContact = Mathf.Max(grip * 0.55f, trigger * 0.30f) + trigger * grip * 0.45f;
            return new HandPose(
                Mathf.Lerp(0.24f, 1f, thumbContact),
                Mathf.Lerp(point ? 0f : 0.16f, 1f, trigger),
                Mathf.Lerp(point ? 0.29f : 0.21f, 1f, grip),
                Feedback(trigger),
                Feedback(grip));
        }

        internal HandPose Follow(HandPose target, float deltaTime)
        {
            float blend = 1f - Mathf.Exp(-19f * Mathf.Max(deltaTime, 0f));
            return new HandPose(
                Mathf.Lerp(Thumb, target.Thumb, blend),
                Mathf.Lerp(Index, target.Index, blend),
                Mathf.Lerp(Fingers, target.Fingers, blend),
                Mathf.Lerp(TriggerFeedback, target.TriggerFeedback, blend),
                Mathf.Lerp(GripFeedback, target.GripFeedback, blend));
        }

        private static float Feedback(float value) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.04f, 0.75f, value));
    }
}
