using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace NeuroGrid.XR
{
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class ControllerDiagnostics : MonoBehaviour
    {
        [SerializeField] private ControllerAnchor left;
        [SerializeField] private ControllerAnchor right;
        [SerializeField] private Transform viewpoint;
        [SerializeField] private Canvas panel;
        [SerializeField] private Text readout;

        private DesktopCameraFallback headTracking;
        private bool requested;
        private bool warningVisible;
        private bool menuHeld;
        private float nextRefresh;

        private void Awake() => InitializePanel();

        internal void InitializePanel() => headTracking = viewpoint.GetComponent<DesktopCameraFallback>();

        private void LateUpdate()
        {
            var leftState = left.State;
            bool f8 = Keyboard.current?.f8Key.wasPressedThisFrame ?? false;
            if (f8)
                headTracking.TraceOverlay("F8");

            UpdatePanel(f8 || (leftState.Menu && !menuHeld), leftState);
            menuHeld = leftState.Menu;
        }

        internal void UpdatePanel(bool toggle, ControllerState leftState)
        {
            if (toggle)
                requested = !requested;

            bool warning = headTracking.ShowTrackingWarning;
            bool visible = requested || warning;
            bool placementChanged = warning != warningVisible || visible != panel.gameObject.activeSelf;
            warningVisible = warning;
            if (visible && placementChanged)
                PositionPanel(warning);
            if (panel.gameObject.activeSelf != visible)
            {
                panel.gameObject.SetActive(visible);
                headTracking.TraceOverlay(visible ? "canvas enabled" : "canvas disabled", toggle);
            }
            if (visible && (placementChanged || Time.unscaledTime >= nextRefresh))
                Refresh(leftState);
        }

        private void PositionPanel(bool warning)
        {
            // The warning is visible from the last camera pose even if the user was looking up.
            // Both placements are sampled once; neither panel follows the head.
            if (warning)
            {
                panel.transform.SetPositionAndRotation(viewpoint.position + viewpoint.forward * 1.45f, viewpoint.rotation);
                return;
            }

            var forward = Vector3.ProjectOnPlane(viewpoint.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.01f)
                forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);

            var yaw = Quaternion.LookRotation(forward, Vector3.up);
            var position = viewpoint.position + yaw * new Vector3(0.70f, -0.19f, 1.45f);
            var towardPanel = Vector3.ProjectOnPlane(position - viewpoint.position, Vector3.up);
            panel.transform.SetPositionAndRotation(position, Quaternion.LookRotation(towardPanel, Vector3.up));
        }

        private void Refresh(ControllerState leftState)
        {
            var head = headTracking.Head;
            bool openXrLoaded = DesktopCameraFallback.OpenXrLoaded;
            string heading = warningVisible ? "XR-TRACKING WARTET   /   Bei instabiler Ansicht Headset absetzen\n" : "";
            string pose = head.Valid ? $"{head.Position:F2} / {head.Rotation.eulerAngles:F1}" : "keine gültige Pose";
            readout.text = heading +
                $"OpenXR {YesNo(openXrLoaded)}   XR-Display {YesNo(headTracking.DisplayRunning)}   Kameras {Camera.allCamerasCount}\n" +
                $"HMD erkannt {YesNo(head.Detected)}   Tracking {YesNo(head.Valid)} ({head.Flags})\n" +
                $"Pose Driver {YesNo(headTracking.PoseDriverActive)}   XR-Freigabe {YesNo(headTracking.XrRenderingAllowed)}   Stereo {YesNo(headTracking.StereoEnabled)}\n" +
                $"HMD lokal {pose}\n" +
                $"Origin Welt {transform.parent.position:F2} / {transform.parent.eulerAngles:F1}\n" +
                $"Kamera Welt {viewpoint.position:F2} / {viewpoint.eulerAngles:F1}\n\n" +
                Format("LINKS (X / Y)", leftState) + "\n\n" + Format("RECHTS (A / B)", right.State);
            nextRefresh = Time.unscaledTime + 0.1f;
        }

        private static string Format(string label, ControllerState state) =>
            $"{label}   Verbunden {YesNo(state.Connected)}   Tracking {(state.TrackingValid ? "gültig" : "ungültig")}\n" +
            $"Trigger {state.Trigger:F2}   Grip {state.Grip:F2}   Stick {state.Thumbstick.x:F2} / {state.Thumbstick.y:F2}\n" +
            $"Primär {YesNo(state.PrimaryButton)}   Sekundär {YesNo(state.SecondaryButton)}   Stick-Klick {YesNo(state.ThumbstickClick)}";

        private static string YesNo(bool value) => value ? "Ja" : "Nein";
    }
}
