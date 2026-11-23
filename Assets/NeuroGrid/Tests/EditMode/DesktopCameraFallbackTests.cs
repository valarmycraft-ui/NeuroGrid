using System.Linq;
using NeuroGrid.XR;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using InputSystem = UnityEngine.InputSystem.InputSystem;

namespace NeuroGrid.Tests.EditMode
{
    public sealed class DesktopCameraFallbackTests
    {
        private const InputTrackingState FullPose = InputTrackingState.Position | InputTrackingState.Rotation;
        private const string ScenePath = "Assets/NeuroGrid/Scenes/XRTestScene.unity";

        [TestCase(InputTrackingState.None)]
        [TestCase(InputTrackingState.Position)]
        [TestCase(InputTrackingState.Rotation)]
        public void IncompletePoseCannotActivateTracking(InputTrackingState state)
        {
            Assert.That(DesktopCameraFallback.IsUsablePose(state, Vector3.zero, Quaternion.identity), Is.False);
        }

        [Test]
        public void InvalidSamplesAreRejected()
        {
            Assert.That(DesktopCameraFallback.IsUsablePose(FullPose, Vector3.zero, Quaternion.identity), Is.True);
            Assert.That(DesktopCameraFallback.IsUsablePose(FullPose, new Vector3(float.NaN, 0, 0), Quaternion.identity), Is.False);
            Assert.That(DesktopCameraFallback.IsUsablePose(FullPose, Vector3.zero, default), Is.False);
        }

        [Test]
        public void DesktopAndXrOwnPoseAtDifferentTimesAndLossNeverReappliesDesktopPose()
        {
            var scene = EditorSceneManager.OpenPreviewScene(ScenePath);
            try
            {
                var roots = scene.GetRootGameObjects();
                var xr = roots.Single(go => go.name == "XR Origin").transform;
                var camera = xr.Find("Camera Floor Offset/Main Camera");
                var driver = camera.GetComponent<TrackedPoseDriver>();
                var fallback = camera.GetComponent<DesktopCameraFallback>();
                var cameraData = camera.GetComponent<UniversalAdditionalCameraData>();
                var view = roots.Single(go => go.name == "Desktop View").transform;
                int sceneMask = camera.GetComponent<Camera>().cullingMask;
                fallback.InitializeCamera(view);
                fallback.UpdateTracking(false, default);
                Assert.That(camera.position, Is.EqualTo(view.position));
                Assert.That(Quaternion.Angle(camera.rotation, view.rotation), Is.LessThan(0.01f));
                Assert.That(driver.enabled || cameraData.allowXRRendering || fallback.ShowTrackingWarning, Is.False);

                fallback.UpdateTracking(true, default);
                Assert.That(driver.enabled, Is.False);
                Assert.That(cameraData.allowXRRendering && fallback.ShowTrackingWarning, Is.True);
                Assert.That(camera.GetComponent<Camera>().cullingMask, Is.EqualTo(1 << 5));

                var head = new DesktopCameraFallback.HeadSample(true, FullPose,
                    new Vector3(0.25f, 1.71f, 0.16f), Quaternion.Euler(8f, 44f, 2f));
                fallback.UpdateTracking(true, head);
                Assert.That(driver.enabled && fallback.ShowTrackingWarning, Is.True);
                camera.SetLocalPositionAndRotation(head.Position, head.Rotation);
                fallback.ObserveAppliedPose(head);
                Assert.That(fallback.ShowTrackingWarning, Is.False);
                Assert.That(camera.GetComponent<Camera>().cullingMask, Is.EqualTo(sceneMask));

                fallback.ObserveAppliedPose(default);
                Assert.That(driver.enabled, Is.True, "A lost sample must not churn action subscriptions.");
                Assert.That(fallback.ShowTrackingWarning, Is.True);
                fallback.ObserveAppliedPose(head);
                Assert.That(fallback.ShowTrackingWarning, Is.False);
                fallback.ObserveAppliedPose(default);
                fallback.UpdateTracking(false, default);
                Assert.That(cameraData.allowXRRendering || driver.enabled, Is.False);
                Assert.That(fallback.ShowTrackingWarning, Is.True);
                Assert.That(camera.localPosition, Is.EqualTo(head.Position));
                Assert.That(Quaternion.Angle(camera.localRotation, head.Rotation), Is.LessThan(0.01f));
                fallback.UpdateTracking(true, head);
                Assert.That(driver.enabled && fallback.ShowTrackingWarning, Is.True);
                fallback.ObserveAppliedPose(head);
                Assert.That(fallback.ShowTrackingWarning, Is.False);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void ReadyPoseWaitsForInputTickAndPanelTogglesDoNotAffectTracking()
        {
            var scene = EditorSceneManager.OpenPreviewScene(ScenePath);
            try
            {
                var roots = scene.GetRootGameObjects();
                var origin = roots.Single(go => go.name == "XR Origin").transform;
                var camera = origin.Find("Camera Floor Offset/Main Camera");
                var fallback = camera.GetComponent<DesktopCameraFallback>();
                var diagnostics = origin.Find("Controller Diagnostics").GetComponent<ControllerDiagnostics>();
                var panel = diagnostics.transform.Find("Readout").gameObject;
                fallback.InitializeCamera(roots.Single(go => go.name == "Desktop View").transform);
                diagnostics.InitializePanel();

                // A valid pose may already coincide with the authored desktop view.
                var initial = new DesktopCameraFallback.HeadSample(true, FullPose, camera.localPosition, camera.localRotation);
                fallback.UpdateTracking(true, initial);
                Assert.That(fallback.ShowTrackingWarning, Is.True);
                fallback.ObserveAppliedPose(initial);
                Assert.That(fallback.ShowTrackingWarning, Is.False);

                // A newer pose which the driver has not yet written must not expose the room.
                var moved = new DesktopCameraFallback.HeadSample(true, FullPose,
                    initial.Position + Vector3.right, Quaternion.Euler(0f, 40f, 0f));
                fallback.ObserveAppliedPose(moved);
                Assert.That(fallback.ShowTrackingWarning, Is.True);
                camera.SetLocalPositionAndRotation(moved.Position, moved.Rotation);
                fallback.ObserveAppliedPose(moved);
                Assert.That(fallback.ShowTrackingWarning, Is.False);

                int mask = camera.GetComponent<Camera>().cullingMask;
                diagnostics.UpdatePanel(true, default);
                Assert.That(panel.activeSelf, Is.True);
                diagnostics.UpdatePanel(true, default);
                Assert.That(panel.activeSelf, Is.False);
                Assert.That(fallback.XrRenderingAllowed && !fallback.ShowTrackingWarning, Is.True);
                Assert.That(camera.GetComponent<TrackedPoseDriver>().enabled, Is.True);
                Assert.That(camera.GetComponent<Camera>().cullingMask, Is.EqualTo(mask));
                Assert.That(camera.localPosition, Is.EqualTo(moved.Position));
                Assert.That(Quaternion.Angle(camera.localRotation, moved.Rotation), Is.LessThan(0.01f));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void SceneBindsOneCameraToHmdControlsAndPreservesIndependentWorldAndHands()
        {
            var scene = EditorSceneManager.OpenPreviewScene(ScenePath);
            XRHMD hmd = null;
            try
            {
                var roots = scene.GetRootGameObjects();
                var xr = roots.Single(go => go.name == "XR Origin").transform;
                var references = roots.Single(go => go.name == "Tracking References").transform;
                var desktop = roots.Single(go => go.name == "Desktop View").transform;
                var floor = xr.Find("Camera Floor Offset");
                var camera = floor.Find("Main Camera");
                var driver = camera.GetComponent<TrackedPoseDriver>();
                Assert.That(roots.SelectMany(go => go.GetComponentsInChildren<Camera>(true)).Count(), Is.EqualTo(1));
                Assert.That(xr.GetComponentsInChildren<TrackedPoseDriver>(true), Has.Length.EqualTo(1));
                Assert.That(xr.localScale, Is.EqualTo(Vector3.one));
                Assert.That(references.parent, Is.Null);
                Assert.That(floor.Find("Left Controller/Tracked Content").GetComponentInChildren<CybergloveVisual>(true), Is.Not.Null);
                Assert.That(floor.Find("Right Controller/Tracked Content").GetComponentInChildren<CybergloveVisual>(true), Is.Not.Null);
                Assert.That(xr.Find("Controller Diagnostics/Readout").GetComponentsInChildren<Transform>(true)
                    .All(child => child.gameObject.layer == 5), Is.True);
                Assert.That(driver.positionInput.action.bindings.Single().path, Is.EqualTo("<XRHMD>/centerEyePosition"));
                Assert.That(driver.rotationInput.action.bindings.Single().path, Is.EqualTo("<XRHMD>/centerEyeRotation"));
                Assert.That(driver.trackingStateInput.action.bindings.Single().path, Is.EqualTo("<XRHMD>/trackingState"));

                hmd = InputSystem.AddDevice<XRHMD>();
                var position = new Vector3(-0.3f, 1.6f, 0.45f);
                var rotation = Quaternion.Euler(10f, 39f, 0f);
                InputState.Change(hmd.centerEyePosition, position);
                InputState.Change(hmd.centerEyeRotation, rotation);
                InputState.Change(hmd.trackingState, (int)FullPose);

                var fallback = camera.GetComponent<DesktopCameraFallback>();
                fallback.InitializeCamera(desktop);
                var head = DesktopCameraFallback.ReadBoundHead(driver);
                Assert.That(head.Valid, Is.True);
                Assert.That(head.Position, Is.EqualTo(position));
                Assert.That(driver.enabled, Is.False);

                var worldBefore = references.localToWorldMatrix;
                var originBefore = xr.localToWorldMatrix;
                var leftBefore = floor.Find("Left Controller").localToWorldMatrix;
                fallback.UpdateTracking(true, head);
                camera.SetLocalPositionAndRotation(head.Position, head.Rotation);
                fallback.ObserveAppliedPose(head);
                Assert.That(references.localToWorldMatrix, Is.EqualTo(worldBefore));
                Assert.That(xr.localToWorldMatrix, Is.EqualTo(originBefore));
                Assert.That(floor.Find("Left Controller").localToWorldMatrix, Is.EqualTo(leftBefore));

                InputState.Change(hmd.trackingState, (int)InputTrackingState.Position);
                Assert.That(DesktopCameraFallback.ReadBoundHead(driver).Valid, Is.False);
            }
            finally
            {
                if (hmd != null)
                    InputSystem.RemoveDevice(hmd);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
