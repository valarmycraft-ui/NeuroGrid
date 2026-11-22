using UnityEngine;

namespace NeuroGrid.XR
{
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class CybergloveDriver : MonoBehaviour
    {
        private const float HideDistance = 0.23f;
        private const float ShowDistance = 0.27f;

        [SerializeField] private ControllerAnchor controller;
        [SerializeField] private CybergloveVisual visual;
        [SerializeField] private Transform viewpoint;

        private HandPose pose;

        private void OnEnable()
        {
            pose = ReadTarget();
            // The anchor can enable us during onBeforeRender, after LateUpdate.
            ApplyVisual();
        }

        private void LateUpdate()
        {
            pose = pose.Follow(ReadTarget(), Time.unscaledDeltaTime);
            ApplyVisual();
        }

        private HandPose ReadTarget()
        {
            var state = controller.State;
            return HandPose.FromInput(state.Trigger, state.Grip, state.PrimaryButton);
        }

        private void ApplyVisual()
        {
            var model = visual.gameObject;
            float distance = model.activeSelf ? HideDistance : ShowDistance;
            bool show = (visual.transform.position - viewpoint.position).sqrMagnitude >= distance * distance;
            if (model.activeSelf != show)
                model.SetActive(show);
            if (show)
                visual.Apply(pose);
        }
    }
}
