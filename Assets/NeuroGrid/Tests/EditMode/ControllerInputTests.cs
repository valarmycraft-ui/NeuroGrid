using NeuroGrid.XR;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.OpenXR.Features.Interactions;
using InputTrackingState = UnityEngine.XR.InputTrackingState;

namespace NeuroGrid.Tests.EditMode
{
    public sealed class ControllerInputTests
    {
        private const string AssetPath = "Assets/NeuroGrid/XR/QuestControllers.inputactions";
        private const string OculusLayout = "NeuroGridTestOculusTouch";
        private const string PlusLayout = "NeuroGridTestTouchPlus";
        private const string StickOverride = "NeuroGridTestXrStick";
        private const int FullPose = (int)(InputTrackingState.Position | InputTrackingState.Rotation);
        private static readonly Vector3 TestPosition = new(0.3f, 1.2f, 0.7f);
        private static readonly Quaternion TestRotation = Quaternion.Euler(15f, 35f, 5f);

        private InputActionAsset actions;

        [SetUp]
        public void SetUp()
        {
            InputSystem.RegisterLayout<OculusTouchControllerProfile.OculusTouchController>(OculusLayout);
            InputSystem.RegisterLayout<MetaQuestTouchPlusControllerProfile.QuestTouchPlusController>(PlusLayout);
            // Unity's XRLayoutBuilder maps an XR Axis2D feature to a Stick on runtime devices.
            // Standalone synthetic layouts have no native XR descriptor to add that control.
            InputSystem.RegisterLayoutOverride(@"{
                ""extendMultiple"": [""NeuroGridTestOculusTouch"", ""NeuroGridTestTouchPlus""],
                ""controls"": [{""name"": ""thumbstick"", ""layout"": ""Stick""}]
            }", StickOverride);
            actions = Object.Instantiate(AssetDatabase.LoadAssetAtPath<InputActionAsset>(AssetPath));
        }

        [TearDown]
        public void TearDown()
        {
            if (actions != null)
            {
                actions.Disable();
                Object.DestroyImmediate(actions);
            }
            InputSystem.RemoveLayout(StickOverride);
            InputSystem.RemoveLayout(OculusLayout);
            InputSystem.RemoveLayout(PlusLayout);
        }

        [TestCase(OculusLayout)]
        [TestCase(PlusLayout)]
        public void BindingsReadBothHandsIndependently(string layout)
        {
            var leftDevice = AddController(layout, CommonUsages.LeftHand);
            var rightDevice = AddController(layout, CommonUsages.RightHand);
            var left = Reader("LeftHand");
            var right = Reader("RightHand");
            SetPose(leftDevice);
            SetPose(rightDevice);
            InputState.Change(leftDevice.GetChildControl<AxisControl>("trigger"), 0.32f);
            InputState.Change(rightDevice.GetChildControl<AxisControl>("grip"), 0.66f);
            var stick = new Vector2(0.3f, -0.6f);
            InputState.Change(rightDevice.GetChildControl<Vector2Control>("thumbstick"), stick);
            Press(leftDevice, "primaryButton");
            Press(rightDevice, "secondaryButton");
            Press(rightDevice, "thumbstickClicked");
            Press(leftDevice, "menu");
            Press(rightDevice, "menu");

            var leftState = left.Read();
            var rightState = right.Read();
            Assert.That(leftState.Trigger, Is.EqualTo(0.32f).Within(0.001f));
            Assert.That(rightState.Trigger, Is.Zero);
            Assert.That(leftState.Grip, Is.Zero);
            Assert.That(rightState.Grip, Is.EqualTo(0.66f).Within(0.001f));
            Assert.That(leftState.Thumbstick, Is.EqualTo(Vector2.zero));
            Assert.That(rightState.Thumbstick, Is.EqualTo(rightDevice.GetChildControl<Vector2Control>("thumbstick").ReadValue()));
            Assert.That(rightState.Thumbstick.y, Is.LessThan(-0.4f));
            Assert.That(leftState.PrimaryButton && !rightState.PrimaryButton, Is.True);
            Assert.That(rightState.SecondaryButton && !leftState.SecondaryButton, Is.True);
            Assert.That(rightState.ThumbstickClick && !leftState.ThumbstickClick, Is.True);
            Assert.That(leftState.Menu && !rightState.Menu, Is.True);
            Assert.That(leftState.Connected && leftState.TrackingValid && rightState.TrackingValid, Is.True);
            Assert.That(leftState.GripPose.position, Is.EqualTo(TestPosition));
            Assert.That(Quaternion.Angle(leftState.GripPose.rotation, TestRotation), Is.LessThan(0.05f));
        }

        [Test]
        public void MissingPartialAndLostTrackingRecoverWithAReplacementController()
        {
            var reader = Reader("LeftHand");
            Assert.That(reader.Read().Connected, Is.False);
            var device = AddController(PlusLayout, CommonUsages.LeftHand);
            SetPose(device, (int)InputTrackingState.Position);
            Assert.That(reader.Read().Connected, Is.True);
            Assert.That(reader.Read().TrackingValid, Is.False);

            SetPose(device);
            Assert.That(reader.Read().TrackingValid, Is.True);
            SetButton(device, "isTracked", 0f);
            Assert.That(reader.Read().TrackingValid, Is.False);

            InputSystem.RemoveDevice(device);
            Assert.That(reader.Read().Connected, Is.False);
            var replacement = AddController(OculusLayout, CommonUsages.LeftHand);
            SetPose(replacement);
            Assert.That(reader.Read().TrackingValid, Is.True);

            actions.Disable();
            Assert.That(reader.Read().Connected, Is.False);
        }

        [Test]
        public void NonFinitePositionAndDegenerateRotationAreRejected()
        {
            var flags = (InputTrackingState)FullPose;
            Assert.That(ControllerInput.IsUsablePose(flags, new Vector3(float.NaN, 0, 0), TestRotation), Is.False);
            Assert.That(ControllerInput.IsUsablePose(flags, TestPosition, default), Is.False);
            Assert.That(ControllerInput.IsUsablePose(flags, TestPosition, new Quaternion(0, 0, 0, float.PositiveInfinity)), Is.False);
        }

        [Test]
        public void SceneUsesTrackingSpaceAndHidesContentUntilAUsablePoseReturns()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/NeuroGrid/Scenes/XRTestScene.unity");
            try
            {
                var root = System.Array.Find(scene.GetRootGameObjects(), go => go.name == "XR Origin");
                var offset = root.transform.Find("Camera Floor Offset");
                var left = offset.Find("Left Controller").GetComponent<ControllerAnchor>();
                var right = offset.Find("Right Controller").GetComponent<ControllerAnchor>();
                var content = left.transform.Find("Tracked Content").gameObject;
                Assert.That(root.transform.localScale, Is.EqualTo(Vector3.one));
                Assert.That(root.GetComponentsInChildren<Camera>(true), Has.Length.EqualTo(1));
                Assert.That(left.GetComponent<TrackedPoseDriver>(), Is.Null);
                Assert.That(right.GetComponent<TrackedPoseDriver>(), Is.Null);
                Assert.That(content.activeSelf, Is.False);
                using var binding = new SerializedObject(left);
                Assert.That(binding.FindProperty("actions").objectReferenceValue, Is.Not.Null);
                Assert.That(binding.FindProperty("leftHand").boolValue, Is.True);
                using var rightBinding = new SerializedObject(right);
                Assert.That(rightBinding.FindProperty("leftHand").boolValue, Is.False);

                var valid = new ControllerState(true, new Pose(TestPosition, TestRotation),
                    0, 0, default, false, false, false, false);
                left.ApplyPose(false, valid);
                Assert.That(content.activeSelf, Is.False);
                offset.SetPositionAndRotation(new Vector3(1, 2, 3), Quaternion.Euler(0, 60, 0));
                left.ApplyPose(true, valid);
                Assert.That(content.activeSelf, Is.True);
                Assert.That(Vector3.Distance(left.transform.position, offset.TransformPoint(TestPosition)), Is.LessThan(0.0001f));
                Assert.That(Quaternion.Angle(left.transform.rotation, offset.rotation * TestRotation), Is.LessThan(0.05f));
                Assert.That(right.transform.localPosition, Is.EqualTo(Vector3.zero));

                left.ApplyPose(true, default);
                Assert.That(content.activeSelf, Is.False);
                Assert.That(left.transform.localPosition, Is.EqualTo(TestPosition));

                left.ApplyPose(true, valid);
                Assert.That(content.activeSelf, Is.True);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private ControllerInput Reader(string mapName)
        {
            var map = actions.FindActionMap(mapName, true);
            map.Enable();
            return new ControllerInput(map);
        }

        private static XRController AddController(string layout, UnityEngine.InputSystem.Utilities.InternedString hand)
        {
            var controller = (XRController)InputSystem.AddDevice(layout);
            InputSystem.SetDeviceUsage(controller, hand);
            return controller;
        }

        private static void SetPose(XRController device, int flags = FullPose)
        {
            Press(device, "isTracked");
            InputState.Change(device.trackingState, flags);
            InputState.Change(device.devicePosition, TestPosition);
            InputState.Change(device.deviceRotation, TestRotation);
        }

        private static void Press(InputDevice device, string name) => SetButton(device, name, 1f);

        private static void SetButton(InputDevice device, string name, float value)
        {
            using var state = StateEvent.From(device, out var pointer);
            device.GetChildControl<ButtonControl>(name).WriteValueIntoEvent(value, pointer);
            InputState.Change(device, pointer);
        }
    }
}
