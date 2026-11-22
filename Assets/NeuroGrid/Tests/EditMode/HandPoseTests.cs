using NeuroGrid.XR;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace NeuroGrid.Tests.EditMode
{
    public sealed class HandPoseTests
    {
        [Test]
        public void RelaxedAndPointPosesHaveDistinctIndexAndFingerCurl()
        {
            var relaxed = HandPose.FromInput(0, 0, false);
            var point = HandPose.FromInput(0, 0, true);
            Assert.That(relaxed.Thumb, Is.InRange(0.1f, 0.4f));
            Assert.That(relaxed.Index, Is.InRange(0.1f, 0.4f));
            Assert.That(relaxed.Fingers, Is.InRange(0.1f, 0.4f));
            Assert.That(point.Index, Is.Zero);
            Assert.That(point.Fingers, Is.InRange(0.1f, 0.4f));
            Assert.That(relaxed.TriggerFeedback, Is.Zero);
            Assert.That(relaxed.GripFeedback, Is.Zero);
        }

        [Test]
        public void TriggerAndGripRespondContinuouslyAndCloseIntoAFist()
        {
            var relaxed = HandPose.FromInput(0, 0, false);
            var trigger = HandPose.FromInput(0.5f, 0, false);
            var grip = HandPose.FromInput(0, 0.5f, false);
            var fist = HandPose.FromInput(1, 1, true);
            Assert.That(trigger.Index, Is.GreaterThan(relaxed.Index).And.LessThan(1f));
            Assert.That(trigger.Fingers, Is.EqualTo(relaxed.Fingers));
            Assert.That(grip.Fingers, Is.GreaterThan(relaxed.Fingers).And.LessThan(1f));
            Assert.That(grip.Index, Is.EqualTo(relaxed.Index));
            Assert.That(grip.Thumb, Is.GreaterThan(relaxed.Thumb).And.LessThan(1f));
            Assert.That(trigger.TriggerFeedback, Is.GreaterThan(0f).And.LessThan(1f));
            Assert.That(trigger.GripFeedback, Is.Zero);
            Assert.That(grip.TriggerFeedback, Is.Zero);
            Assert.That(grip.GripFeedback, Is.GreaterThan(0f).And.LessThan(1f));
            Assert.That(fist.Thumb, Is.EqualTo(1f));
            Assert.That(fist.Index, Is.EqualTo(1f));
            Assert.That(fist.Fingers, Is.EqualTo(1f));
        }

        [Test]
        public void PoseFollowsSmoothlyAndClampsInvalidSamples()
        {
            var rest = HandPose.FromInput(float.NaN, -0.5f, false);
            var close = HandPose.FromInput(2f, 1.4f, false);
            var first = rest.Follow(close, 0.02f);
            var second = first.Follow(close, 0.02f);
            Assert.That(rest.Index, Is.EqualTo(HandPose.FromInput(0, 0, false).Index));
            Assert.That(close.Index, Is.EqualTo(1f));
            Assert.That(first.Index, Is.InRange(rest.Index, close.Index));
            Assert.That(second.Index, Is.GreaterThan(first.Index).And.LessThan(close.Index));
            Assert.That(second.Index, Is.EqualTo(rest.Follow(close, 0.04f).Index).Within(0.0001f));
        }

        [Test]
        public void ScenePrefabsAreMirroredAndAnimateIndependently()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/NeuroGrid/Scenes/XRTestScene.unity");
            try
            {
                var xrOrigin = System.Array.Find(scene.GetRootGameObjects(), go => go.name == "XR Origin");
                var trackingSpace = xrOrigin.transform.Find("Camera Floor Offset");
                var left = GetVisual(trackingSpace, "Left");
                var right = GetVisual(trackingSpace, "Right");
                CheckGripAlignment(left, 1f);
                CheckGripAlignment(right, -1f);

                var leftIndex = left.transform.Find("Palm/Index");
                var rightIndex = right.transform.Find("Palm/Index");
                var leftMiddle = left.transform.Find("Palm/Middle");
                var rightMiddle = right.transform.Find("Palm/Middle");
                left.Apply(HandPose.FromInput(0, 0, false));
                right.Apply(HandPose.FromInput(0, 0, false));
                var indexRest = leftIndex.localRotation;
                var middleRest = rightMiddle.localRotation;

                left.Apply(HandPose.FromInput(0.8f, 0, false));
                right.Apply(HandPose.FromInput(0, 0.8f, false));
                Assert.That(Quaternion.Angle(indexRest, leftIndex.localRotation), Is.GreaterThan(30f));
                Assert.That(Quaternion.Angle(middleRest, leftMiddle.localRotation), Is.LessThan(0.05f));
                Assert.That(Quaternion.Angle(middleRest, rightMiddle.localRotation), Is.GreaterThan(30f));
                Assert.That(Quaternion.Angle(indexRest, rightIndex.localRotation), Is.LessThan(9f));
                Assert.That(leftIndex.InverseTransformDirection(left.transform.forward).y, Is.GreaterThan(0.4f));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static CybergloveVisual GetVisual(Transform trackingSpace, string side)
        {
            var content = trackingSpace.Find($"{side} Controller/Tracked Content");
            Assert.That(content.gameObject.activeSelf, Is.False);
            Assert.That(content.GetComponent<CybergloveDriver>(), Is.Not.Null);
            var visual = content.GetComponentInChildren<CybergloveVisual>(true);
            Assert.That(visual, Is.Not.Null);
            Assert.That(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(visual.gameObject),
                Does.EndWith($"/{side} Cyberglove.prefab"));
            Assert.That(visual.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(visual.GetComponentsInChildren<MeshRenderer>(true).Length, Is.GreaterThan(14));
            return visual;
        }

        private static void CheckGripAlignment(CybergloveVisual visual, float dorsalSign)
        {
            var hand = visual.transform;
            Assert.That(hand.localScale, Is.EqualTo(Vector3.one));
            Assert.That(hand.localPosition, Is.EqualTo(Vector3.zero));
            Assert.That(Vector3.Dot(hand.localRotation * Vector3.forward, Vector3.up), Is.GreaterThan(0.999f));
            Assert.That(Vector3.Dot(hand.localRotation * Vector3.up, Vector3.right * dorsalSign), Is.GreaterThan(0.999f));
            var thumb = hand.Find("Palm/Thumb");
            var pinky = hand.Find("Palm/Pinky");
            Assert.That(dorsalSign * thumb.localPosition.x, Is.GreaterThan(0f));
            Assert.That(dorsalSign * pinky.localPosition.x, Is.LessThan(0f));
            Assert.That(Vector3.Dot(hand.localRotation * (thumb.localPosition - pinky.localPosition), Vector3.forward),
                Is.GreaterThan(0.05f));
        }
    }
}
