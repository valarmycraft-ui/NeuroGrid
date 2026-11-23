using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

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
        private bool claimedStereoCamera;
        private bool changedBackgroundMode;
        private readonly HeadStartupTrace trace = new();

        internal bool DisplayRunning { get; private set; }
        internal HeadSample Head { get; private set; }
        internal bool ShowTrackingWarning { get; private set; }
        internal bool PoseDriverActive => poseDriver.isActiveAndEnabled;
        internal bool XrRenderingAllowed => cameraData.allowXRRendering;
        internal bool StereoEnabled => mainCamera.stereoEnabled;
        internal static bool OpenXrLoaded => XRGeneralSettings.Instance?.Manager?.activeLoader is OpenXRLoader;

        private void Awake()
        {
            InitializeCamera(desktopView);
            KeepXrUpdatingWithoutWindowFocus();
            Trace("awake", true);
        }

        private void OnEnable() => Application.onBeforeRender += ConfirmStereoOwnership;

        private void OnDisable()
        {
            Application.onBeforeRender -= ConfirmStereoOwnership;
            StopPoseDriver();
            if (changedBackgroundMode)
            {
                Application.runInBackground = false;
                changedBackgroundMode = false;
            }
        }

        private void OnApplicationFocus(bool focused) => Trace(focused ? "focus gained" : "focus lost", true);

        private void KeepXrUpdatingWithoutWindowFocus()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (OpenXrLoaded && !Application.runInBackground)
            {
                Application.runInBackground = true;
                changedBackgroundMode = true;
            }
#endif
        }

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
            KeepXrUpdatingWithoutWindowFocus();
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
            Trace("frame");
        }

        internal void UpdateTracking(bool displayRunning, HeadSample head)
        {
            if (displayRunning != DisplayRunning)
            {
                drivingPose = false;
                claimedStereoCamera = false;
                if (displayRunning)
                    XRDevice.DisableAutoXRCameraTracking(mainCamera, true);
                else
                    StopPoseDriver();
            }

            DisplayRunning = displayRunning;
            Head = head;
            startedXr |= displayRunning;
            cameraData.allowXRRendering = displayRunning;
            if (!head.Valid)
                drivingPose = false;

            if (displayRunning && head.Valid && !poseDriver.enabled)
            {
                drivingPose = false;
                poseDriver.enabled = true;
                // The stock driver subscribes in OnEnable. Observe the same input tick
                // after it has attempted the Transform write, including BeforeRender.
                if (Application.isPlaying)
                    InputSystem.onAfterUpdate += ObservePoseDriverUpdate;
            }

            UpdateVisibility();
        }

        private void ConfirmStereoOwnership()
        {
            // TrackedPoseDriver.Awake only claims a camera which is already stereo.
            // Reassert once when the XR backend exposes the actual stereo camera.
            if (!DisplayRunning || claimedStereoCamera || !mainCamera.stereoEnabled)
                return;

            XRDevice.DisableAutoXRCameraTracking(mainCamera, true);
            claimedStereoCamera = true;
            Trace("stereo camera claimed", true);
        }

        private void StopPoseDriver()
        {
            InputSystem.onAfterUpdate -= ObservePoseDriverUpdate;
            if (poseDriver != null)
                poseDriver.enabled = false;
        }

        private void ObservePoseDriverUpdate()
        {
            var phase = InputState.currentUpdateType;
            if (phase != InputUpdateType.Dynamic && phase != InputUpdateType.BeforeRender)
                return;

            ObserveAppliedPose(ReadBoundHead(poseDriver));
            Trace(phase == InputUpdateType.BeforeRender ? "before render input" : "dynamic input");
        }

        internal void ObserveAppliedPose(HeadSample head)
        {
            Head = head;
            drivingPose = DisplayRunning && poseDriver.enabled && head.Valid &&
                (transform.localPosition - head.Position).sqrMagnitude < 0.0001f &&
                Quaternion.Angle(transform.localRotation, head.Rotation) < 0.5f;
            UpdateVisibility();
        }

        private void UpdateVisibility()
        {
            ShowTrackingWarning = startedXr && !drivingPose;
            int mask = ShowTrackingWarning ? sceneMask & DiagnosticsMask : sceneMask;
            if (mainCamera.cullingMask != mask)
                mainCamera.cullingMask = mask;
        }

        internal void TraceOverlay(string reason, bool manual = true)
        {
            if (!manual || trace.TryRecordOverlayEvent())
                Trace(reason, true, manual);
        }

        private void Trace(string reason, bool force = false, bool overlay = false)
        {
            if (poseDriver == null || !trace.ShouldLog(OpenXrLoaded, DisplayRunning, Head, PoseDriverActive,
                    cameraData.allowXRRendering, StereoEnabled, mainCamera.cullingMask, drivingPose, force, overlay))
                return;

            Debug.Log($"[NeuroGrid XR Startup] t={Time.realtimeSinceStartup:F3}s frame={Time.frameCount} {reason} " +
                $"focus={Application.isFocused} background={Application.runInBackground} loader={OpenXrLoaded} " +
                $"display={DisplayRunning} hmd={Head.Detected} valid={Head.Valid} flags={Head.Flags} " +
                $"driver={PoseDriverActive} applied={drivingPose} xr={XrRenderingAllowed} stereo={StereoEnabled} " +
                $"mask=0x{mainCamera.cullingMask:X8} hmdLocal={Head.Position:F3}/{Head.Rotation:F3} " +
                $"cameraLocal={transform.localPosition:F3}/{transform.localRotation:F3}");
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
