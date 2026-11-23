using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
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
        private const int DiagnosticsMask = 1 << 5; // Unity's built-in UI layer.

        [SerializeField] private Transform desktopView;

        private readonly List<XRDisplaySubsystem> displays = new();
        private TrackedPoseDriver poseDriver;
        private UniversalAdditionalCameraData cameraData;
        private Camera mainCamera;
        private int sceneMask;
        private bool startedXr;
        private bool drivingPose;

        internal bool DisplayRunning { get; private set; }
        internal HeadSample Head { get; private set; }
        internal bool ShowTrackingWarning { get; private set; }
        internal bool PoseDriverActive => poseDriver.isActiveAndEnabled;
        internal bool XrRenderingAllowed => cameraData.allowXRRendering;
        internal bool StereoEnabled => mainCamera.stereoEnabled;

        private void Awake() => InitializeCamera(desktopView);

        internal void InitializeCamera(Transform view)
        {
            poseDriver = GetComponent<TrackedPoseDriver>();
            cameraData = GetComponent<UniversalAdditionalCameraData>();
            mainCamera = GetComponent<Camera>();
            sceneMask = mainCamera.cullingMask;
            poseDriver.enabled = false;
            cameraData.allowXRRendering = false;
            // The authored desktop pose is applied once, before the pose driver can write.
            transform.SetPositionAndRotation(view.position, view.rotation);
        }

        private void LateUpdate()
        {
            SubsystemManager.GetSubsystems(displays);
            bool running = false;
            foreach (var display in displays)
            {
                if (!display.running)
                    continue;
                running = true;
                break;
            }

            UpdateTracking(running, ReadBoundHead(poseDriver));
        }

        internal void UpdateTracking(bool displayRunning, HeadSample head)
        {
            DisplayRunning = displayRunning;
            Head = head;
            startedXr |= displayRunning;

            bool canTrack = displayRunning && head.Valid;
            if (poseDriver.enabled != canTrack)
            {
                poseDriver.enabled = canTrack;
                drivingPose = false;
            }

            if (canTrack && !drivingPose)
            {
                // Unity's driver first applies a pose on the next input update. Keep the
                // room hidden until its Transform has caught up with the resolved pose.
                drivingPose = (transform.localPosition - head.Position).sqrMagnitude < 0.0001f &&
                    Quaternion.Angle(transform.localRotation, head.Rotation) < 0.5f;
            }

            ShowTrackingWarning = startedXr && !drivingPose;
            cameraData.allowXRRendering = displayRunning;
            mainCamera.cullingMask = ShowTrackingWarning ? sceneMask & DiagnosticsMask : sceneMask;
        }

        internal static HeadSample ReadBoundHead(TrackedPoseDriver driver)
        {
            // Resolve the exact same Input System controls the pose driver consumes,
            // including before its inline actions are enabled.
            var flags = driver.trackingStateInput.action;
            var position = driver.positionInput.action;
            var rotation = driver.rotationInput.action;
            var sample = default(HeadSample);
            if (flags == null || position == null || rotation == null)
                return sample;

            foreach (var control in flags.controls)
            {
                if (control.device is not XRHMD { added: true, enabled: true } head ||
                    control is not IntegerControl state)
                    continue;

                var pos = BoundControl<Vector3Control>(position, head);
                var rot = BoundControl<QuaternionControl>(rotation, head);
                var read = new HeadSample(true, (InputTrackingState)state.ReadValue(),
                    pos?.ReadValue() ?? default, rot?.ReadValue() ?? default, pos != null && rot != null);
                if (read.Valid)
                    return read;
                sample = read;
            }

            // Distinguish an enumerated HMD with missing bindings from no HMD.
            if (!sample.Detected)
                foreach (var device in InputSystem.devices)
                    if (device is XRHMD { enabled: true })
                        return new HeadSample(true, InputTrackingState.None, default, default, false);
            return sample;
        }

        private static T BoundControl<T>(InputAction action, XRHMD head) where T : InputControl
        {
            foreach (var control in action.controls)
                if (control.device == head && control is T typed)
                    return typed;
            return null;
        }

        internal static bool IsUsablePose(InputTrackingState state, Vector3 position, Quaternion rotation)
        {
            float rotationLength = Quaternion.Dot(rotation, rotation);
            return (state & FullPose) == FullPose &&
                position.sqrMagnitude < float.PositiveInfinity &&
                rotationLength > 0.000001f && float.IsFinite(rotationLength);
        }

        internal readonly struct HeadSample
        {
            internal bool Detected { get; }
            internal InputTrackingState Flags { get; }
            internal Vector3 Position { get; }
            internal Quaternion Rotation { get; }
            internal bool Valid { get; }

            internal HeadSample(bool detected, InputTrackingState flags, Vector3 position, Quaternion rotation,
                bool poseBound = true)
            {
                Detected = detected;
                Flags = flags;
                Position = position;
                Rotation = rotation;
                Valid = detected && poseBound && IsUsablePose(flags, position, rotation);
            }
        }
    }
}
