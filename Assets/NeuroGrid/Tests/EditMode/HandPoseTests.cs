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

        [TestCase("Left")]
        [TestCase("Right")]
        public void PointingFollowsCorrectedGripAxesThroughControllerMotion(string side)
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/NeuroGrid/Scenes/XRTestScene.unity");
            try
            {
                var origin = System.Array.Find(scene.GetRootGameObjects(), go => go.name == "XR Origin");
                var trackingSpace = origin.transform.Find("Camera Floor Offset");
                var visual = GetVisual(trackingSpace, side);
                var anchor = trackingSpace.Find($"{side} Controller").GetComponent<ControllerAnchor>();
                var position = new Vector3(0.24f, 1.3f, 0.62f);
                var rotation = Quaternion.Euler(27f, 49f, -18f);
                var state = new ControllerState(true, new Pose(position, rotation),
                    0, 0, default, false, true, false, false);
                anchor.ApplyPose(true, state);
                visual.Apply(HandPose.FromInput(state.Trigger, state.Grip, state.PrimaryButton));

                var hand = visual.transform;
                var indexBase = hand.Find("Palm/Index");
                var tip = indexBase.Find("Middle Joint/Tip Joint");
                var direction = (tip.position - indexBase.position).normalized;
                Assert.That(Vector3.Dot(direction, rotation * Vector3.down), Is.GreaterThan(0.99f));
                Assert.That(hand.position, Is.EqualTo(anchor.transform.position));
                Assert.That(anchor.transform.localPosition, Is.EqualTo(position));
                Assert.That(Quaternion.Angle(anchor.transform.localRotation, rotation), Is.LessThan(0.05f));

                anchor.ApplyPose(true, default);
                Assert.That(hand.gameObject.activeInHierarchy, Is.False);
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

        private static void CheckGripAlignment(CybergloveVisual visual, float thumbSide)
        {
            var hand = visual.transform;
            Assert.That(hand.localScale, Is.EqualTo(Vector3.one));
            Assert.That(hand.localPosition, Is.EqualTo(Vector3.zero));
            Assert.That(Vector3.Dot(hand.localRotation * Vector3.forward, Vector3.down), Is.GreaterThan(0.999f));
            Assert.That(Vector3.Dot(hand.localRotation * Vector3.up, Vector3.left * thumbSide), Is.GreaterThan(0.999f));
            var thumb = hand.Find("Palm/Thumb");
            var pinky = hand.Find("Palm/Pinky");
            Assert.That(thumbSide * thumb.localPosition.x, Is.GreaterThan(0f));
            Assert.That(thumbSide * pinky.localPosition.x, Is.LessThan(0f));
            Assert.That(Vector3.Dot(hand.localRotation * (thumb.localPosition - pinky.localPosition), Vector3.forward),
                Is.GreaterThan(0.05f));
        }
    }
}
