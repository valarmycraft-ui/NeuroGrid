using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace NeuroGrid.XR
{
    [DisallowMultipleComponent]
    public sealed class ControllerAnchor : MonoBehaviour
    {
        [SerializeField] private InputActionAsset actions;
        [SerializeField] private bool leftHand;
        [SerializeField] private GameObject trackedContent;

        private readonly List<XRDisplaySubsystem> displays = new();
        private InputActionAsset runtimeActions;
        private InputActionMap map;
        private ControllerInput input;
        private bool displayRunning;

        public ControllerState State { get; private set; }

        private void OnEnable()
        {
            if (actions == null || trackedContent == null)
                return;

            if (runtimeActions == null)
            {
                runtimeActions = Instantiate(actions);
                map = runtimeActions.FindActionMap(leftHand ? "LeftHand" : "RightHand", true);
                input = new ControllerInput(map);
            }

            map.Enable();
            Application.onBeforeRender += UpdatePose;
        }

        private void LateUpdate()
        {
            SubsystemManager.GetSubsystems(displays);
            displayRunning = false;
            foreach (var display in displays)
            {
                if (!display.running)
                    continue;
                displayRunning = true;
                break;
            }
            UpdatePose();
        }

        private void UpdatePose()
        {
            State = input?.Read() ?? default;
            ApplyPose(displayRunning, State);
        }

        internal void ApplyPose(bool xrRunning, ControllerState state)
        {
            if (trackedContent == null)
                return;

            bool visible = xrRunning && state.TrackingValid;
            if (visible)
                transform.SetLocalPositionAndRotation(state.GripPose.position, state.GripPose.rotation);
            if (trackedContent.activeSelf != visible)
                trackedContent.SetActive(visible);
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= UpdatePose;
            map?.Disable();
            State = default;
            displayRunning = false;
            ApplyPose(false, State);
        }

        private void OnDestroy()
        {
            if (runtimeActions != null)
                Destroy(runtimeActions);
        }
    }
}
