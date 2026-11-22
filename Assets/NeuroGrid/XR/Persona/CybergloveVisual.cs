using System;
using UnityEngine;

namespace NeuroGrid.XR
{
    [DisallowMultipleComponent]
    public sealed class CybergloveVisual : MonoBehaviour
    {
        [Serializable]
        private sealed class FingerJoint
        {
            [SerializeField] private Transform pivot;
            [SerializeField] private float curlDegrees;
            private Quaternion rest;

            internal void CaptureRest() => rest = pivot.localRotation;

            internal void Apply(float curl) =>
                pivot.localRotation = rest * Quaternion.AngleAxis(curlDegrees * curl, Vector3.right);
        }

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        [SerializeField] private FingerJoint[] thumb;
        [SerializeField] private FingerJoint[] index;
        [SerializeField] private FingerJoint[] middle;
        [SerializeField] private FingerJoint[] ring;
        [SerializeField] private FingerJoint[] pinky;
        [SerializeField] private Renderer triggerAccent;
        [SerializeField] private Renderer gripAccent;
        [SerializeField] private Color idleCyan = new Color32(25, 142, 176, 255);
        [SerializeField] private Color triggerGold = new Color32(255, 194, 102, 255);
        [SerializeField] private Color gripCyan = new Color32(73, 223, 255, 255);

        private MaterialPropertyBlock accentProperties;

        private void Initialize()
        {
            CaptureRest(thumb);
            CaptureRest(index);
            CaptureRest(middle);
            CaptureRest(ring);
            CaptureRest(pinky);
            accentProperties = new MaterialPropertyBlock();
        }

        internal void Apply(HandPose pose)
        {
            if (accentProperties == null)
                Initialize();

            ApplyCurl(thumb, pose.Thumb);
            ApplyCurl(index, pose.Index);
            ApplyCurl(middle, pose.Fingers);
            ApplyCurl(ring, pose.Fingers);
            ApplyCurl(pinky, pose.Fingers);
            SetAccent(triggerAccent, Color.Lerp(idleCyan, triggerGold, pose.TriggerFeedback));
            SetAccent(gripAccent, Color.Lerp(idleCyan, gripCyan, pose.GripFeedback));
        }

        private void SetAccent(Renderer accent, Color color)
        {
            // Only the two feedback strips need per-renderer material state.
            accentProperties.SetColor(BaseColor, color);
            accent.SetPropertyBlock(accentProperties);
        }

        private static void CaptureRest(FingerJoint[] joints)
        {
            foreach (var joint in joints)
                joint.CaptureRest();
        }

        private static void ApplyCurl(FingerJoint[] joints, float amount)
        {
            foreach (var joint in joints)
                joint.Apply(amount);
        }
    }
}
