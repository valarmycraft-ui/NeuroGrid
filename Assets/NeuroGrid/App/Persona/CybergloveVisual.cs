using System;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>Bends the fingers of a glove and lights its two strips. Belongs to the prefabs, which know the joints.</summary>
  [DisallowMultipleComponent]
  public sealed class CybergloveVisual : MonoBehaviour {
    [Serializable]
    sealed class FingerJoint {
      [SerializeField] Transform pivot;
      [SerializeField] float curlDegrees;
      Quaternion rest;

      internal void CaptureRest() => rest = pivot.localRotation;
      internal void Apply(float curl) => pivot.localRotation = rest * Quaternion.AngleAxis(curlDegrees * curl, Vector3.right);
    }

    static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

    [SerializeField] FingerJoint[] thumb, index, middle, ring, pinky;
    [SerializeField] Renderer triggerAccent, gripAccent;
    [SerializeField] Color idleCyan = new Color32(25, 142, 176, 255), triggerGold = new Color32(255, 194, 102, 255), gripCyan = new Color32(73, 223, 255, 255);

    MaterialPropertyBlock accent;
    Renderer[] triggerStrips, gripStrips;

    void Awake() {
      accent = new MaterialPropertyBlock();
      foreach (var finger in new[] { thumb, index, middle, ring, pinky }) foreach (var joint in finger) joint.CaptureRest();
    }

    internal void Apply(in HandPose pose) {
      // Glove has hung a second one below each part by now.
      triggerStrips ??= triggerAccent.GetComponentsInChildren<Renderer>();
      gripStrips ??= gripAccent.GetComponentsInChildren<Renderer>();
      Curl(thumb, pose.Thumb);
      Curl(index, pose.Index);
      Curl(middle, pose.Fingers);
      Curl(ring, pose.Fingers);
      Curl(pinky, pose.Fingers);
      Light(triggerStrips, Color.Lerp(idleCyan, triggerGold, pose.TriggerLight));
      Light(gripStrips, Color.Lerp(idleCyan, gripCyan, pose.GripLight));
    }

    // Only these two strips need colours of their own.
    void Light(Renderer[] strips, Color color) {
      accent.SetColor(BaseColor, color);
      foreach (var strip in strips) strip.SetPropertyBlock(accent);
    }

    static void Curl(FingerJoint[] joints, float amount) {
      foreach (var joint in joints) joint.Apply(amount);
    }
  }
}
