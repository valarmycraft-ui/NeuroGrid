using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace NeuroGrid.XR
{
    [DisallowMultipleComponent]
    public sealed class ControllerDiagnostics : MonoBehaviour
    {
        [SerializeField] private ControllerAnchor left;
        [SerializeField] private ControllerAnchor right;
        [SerializeField] private Transform viewpoint;
        [SerializeField] private Canvas panel;
        [SerializeField] private Text readout;

        private bool menuHeld;
        private float nextRefresh;

        private void Update()
        {
            var leftState = left.State;
            bool toggle = (leftState.Menu && !menuHeld) || (Keyboard.current?.f8Key.wasPressedThisFrame ?? false);
            menuHeld = leftState.Menu;

            if (toggle)
            {
                bool show = !panel.gameObject.activeSelf;
                if (show)
                {
                    PositionPanel();
                    Refresh(leftState);
                }
                panel.gameObject.SetActive(show);
            }
            else if (panel.gameObject.activeSelf && Time.unscaledTime >= nextRefresh)
                Refresh(leftState);
        }

        private void PositionPanel()
        {
            // Place once relative to horizontal head direction; the panel stays in the scene.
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
            readout.text = Format("LINKS (X / Y)", leftState) + "\n\n" + Format("RECHTS (A / B)", right.State);
            nextRefresh = Time.unscaledTime + 0.1f;
        }

        private static string Format(string label, ControllerState state) =>
            $"{label}   Verbunden {YesNo(state.Connected)}   Tracking {(state.TrackingValid ? "g?ltig" : "ung?ltig")}\n" +
            $"Trigger {state.Trigger:F2}   Grip {state.Grip:F2}   Stick {state.Thumbstick.x:F2} / {state.Thumbstick.y:F2}\n" +
            $"Prim?r {YesNo(state.PrimaryButton)}   Sekund?r {YesNo(state.SecondaryButton)}   Stick-Klick {YesNo(state.ThumbstickClick)}";

        private static string YesNo(bool value) => value ? "Ja" : "Nein";
    }
}
