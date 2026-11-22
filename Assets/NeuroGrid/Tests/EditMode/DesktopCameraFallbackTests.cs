using NeuroGrid.XR;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace NeuroGrid.Tests.EditMode
{
    public sealed class DesktopCameraFallbackTests
    {
        private const InputTrackingState FullPose = InputTrackingState.Position | InputTrackingState.Rotation;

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
        public void DesktopPoseIsRestoredWhileWaitingAndNotWrittenAfterHandoff()
        {
            var view = new GameObject("Desktop view");
            var camera = new GameObject("Camera");
            camera.SetActive(false);
            try
            {
                view.transform.position = new Vector3(0, 1.65f, 0);
                var fallback = camera.AddComponent<DesktopCameraFallback>();
                var driver = camera.GetComponent<TrackedPoseDriver>();
                var data = camera.GetComponent<UniversalAdditionalCameraData>();
                fallback.InitializeCamera(view.transform);

                camera.transform.SetPositionAndRotation(Vector3.one, Quaternion.Euler(70, 10, 30));
                fallback.ApplyTrackingAvailability(false);
                Assert.That(camera.transform.position, Is.EqualTo(view.transform.position));
                Assert.That(camera.transform.rotation, Is.EqualTo(Quaternion.identity));
                Assert.That(driver.enabled, Is.False);
                Assert.That(data.allowXRRendering, Is.False);

                fallback.ApplyTrackingAvailability(true);
                Assert.That(driver.enabled, Is.True);
                Assert.That(data.allowXRRendering, Is.True);
                var trackedRotation = Quaternion.Euler(15, 25, 0);
                camera.transform.SetPositionAndRotation(Vector3.one, trackedRotation);
                fallback.ApplyTrackingAvailability(false);
                Assert.That(camera.transform.position, Is.EqualTo(Vector3.one));
                Assert.That(Quaternion.Angle(camera.transform.rotation, trackedRotation), Is.LessThan(0.01f));
                Assert.That(driver.enabled, Is.True);
                Assert.That(data.allowXRRendering, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(camera);
                Object.DestroyImmediate(view);
            }
        }
    }
}
