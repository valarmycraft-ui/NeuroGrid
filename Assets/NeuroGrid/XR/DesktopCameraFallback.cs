using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

[assembly: InternalsVisibleTo("NeuroGrid.Tests.EditMode")]

namespace NeuroGrid.XR
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera), typeof(TrackedPoseDriver), typeof(UniversalAdditionalCameraData))]
    public sealed class DesktopCameraFallback : MonoBehaviour
    {
        private const InputTrackingState FullPose = InputTrackingState.Position | InputTrackingState.Rotation;

        [SerializeField] private Transform desktopView;

        private readonly List<XRDisplaySubsystem> displays = new();
        private TrackedPoseDriver poseDriver;
        private UniversalAdditionalCameraData cameraData;

        private void Awake() => InitializeCamera(desktopView);

        internal void InitializeCamera(Transform view)
        {
            desktopView = view;
            poseDriver = GetComponent<TrackedPoseDriver>();
            cameraData = GetComponent<UniversalAdditionalCameraData>();
            poseDriver.enabled = false;
            cameraData.allowXRRendering = false;
            ApplyTrackingAvailability(false);
        }

        private void LateUpdate()
        {
            if (!poseDriver.enabled)
                ApplyTrackingAvailability(HasValidHeadPose());
        }

        internal void ApplyTrackingAvailability(bool hasValidHeadPose)
        {
            // Once handed over, Unity owns the pose for the rest of this scene.
            if (poseDriver.enabled)
                return;

            if (hasValidHeadPose)
            {
                poseDriver.enabled = true;
                cameraData.allowXRRendering = true;
                return;
            }

            transform.SetPositionAndRotation(desktopView.position, desktopView.rotation);
        }

        private bool HasValidHeadPose()
        {
            SubsystemManager.GetSubsystems(displays);
            foreach (var display in displays)
            {
                if (display.running)
                    return TryReadHeadPose();
            }

            return false;
        }

        private static bool TryReadHeadPose()
        {
            var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            return head.isValid &&
                head.TryGetFeatureValue(CommonUsages.isTracked, out bool isTracked) && isTracked &&
                head.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state) &&
                head.TryGetFeatureValue(CommonUsages.centerEyePosition, out Vector3 position) &&
                head.TryGetFeatureValue(CommonUsages.centerEyeRotation, out Quaternion rotation) &&
                IsUsablePose(state, position, rotation);
        }

        internal static bool IsUsablePose(InputTrackingState state, Vector3 position, Quaternion rotation)
        {
            // Use magnitudes to reject non-finite coordinates and zero/default quaternions.
            float rotationLength = Quaternion.Dot(rotation, rotation);
            return (state & FullPose) == FullPose &&
                position.sqrMagnitude < float.PositiveInfinity &&
                rotationLength > 0f && rotationLength < float.PositiveInfinity;
        }
    }
}
