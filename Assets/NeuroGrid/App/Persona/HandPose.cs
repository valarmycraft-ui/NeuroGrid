using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>How far the fingers are bent and how bright the strips of the glove are, from 0 to 1.</summary>
  readonly struct HandPose {
    internal readonly float Thumb, Index, Fingers, TriggerLight, GripLight;

    HandPose(float thumb, float index, float fingers, float triggerLight, float gripLight) =>
      (Thumb, Index, Fingers, TriggerLight, GripLight) = (thumb, index, fingers, triggerLight, gripLight);

    /// <summary>`point` stretches the index finger as long as the trigger is not pulled.</summary>
    internal static HandPose FromInput(float trigger, float grip, bool point) {
      var contact = Mathf.Max(grip * 0.55f, trigger * 0.3f) + trigger * grip * 0.45f;
      return new HandPose(
        Mathf.Lerp(0.24f, 1, contact),
        Mathf.Lerp(point ? 0 : 0.16f, 1, trigger),
        Mathf.Lerp(point ? 0.29f : 0.21f, 1, grip),
        Light(trigger),
        Light(grip));
    }

    internal HandPose Follow(in HandPose target, float dt) {
      var blend = 1 - Mathf.Exp(-19 * Mathf.Max(dt, 0));
      return new HandPose(
        Mathf.Lerp(Thumb, target.Thumb, blend),
        Mathf.Lerp(Index, target.Index, blend),
        Mathf.Lerp(Fingers, target.Fingers, blend),
        Mathf.Lerp(TriggerLight, target.TriggerLight, blend),
        Mathf.Lerp(GripLight, target.GripLight, blend));
    }

    static float Light(float value) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.04f, 0.75f, value));
  }
}
