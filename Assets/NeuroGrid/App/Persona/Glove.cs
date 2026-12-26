using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>The cyberglove that shows a hand.</summary>
  sealed class Glove {
    /// <summary>So close to the eyes it would only be in the way. Two distances, so that it does not flicker.</summary>
    const float HideDistance = 0.23f, ShowDistance = 0.27f;

    readonly Hand hand;
    readonly GameObject model;
    readonly CybergloveVisual visual;
    HandPose pose;

    public Glove(Hand hand) {
      this.hand = hand;
      visual = Object.Instantiate(Resources.Load<CybergloveVisual>(hand.Left ? "Left Cyberglove" : "Right Cyberglove"), hand.Grip, false);
      model = visual.gameObject;
      // The model points along its z axis with the back of the hand up. In OpenXR the fingers point to -y of the grip and its z axis goes to the thumb.
      model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(90, hand.Left ? 270 : 90, 0));
      foreach (var part in model.GetComponentsInChildren<MeshRenderer>()) DrawOverBoards(part);
      model.SetActive(false);
    }

    /// <summary>Boards cover what was drawn before them. This draws the glove a second time, only where a board is and the glove is before it.</summary>
    static void DrawOverBoards(MeshRenderer part) {
      var again = Rig.Shape(part.name, part.GetComponent<MeshFilter>().sharedMesh, part.transform, Over(part.sharedMaterial), Look.Order.HandsOver);
      again.lightProbeUsage = part.lightProbeUsage;
      again.reflectionProbeUsage = part.reflectionProbeUsage;
    }

    static readonly System.Collections.Generic.Dictionary<Material, Material> over = new System.Collections.Generic.Dictionary<Material, Material>();

    static Material Over(Material material) {
      if (over.TryGetValue(material, out var made)) return made;
      made = new Material(material);
      Look.Over(made);
      return over[material] = made;
    }

    public void Update(float dt, bool wanted, Vector3 eyes) {
      var shown = wanted && hand.Present && Vector3.Distance(hand.Grip.position, eyes) >= (model.activeSelf ? HideDistance : ShowDistance);
      var target = HandPose.FromInput(hand.TriggerValue, hand.GripValue, hand.Points || hand.Primary);
      // Not from where the fingers were when it disappeared.
      pose = model.activeSelf ? pose.Follow(target, dt) : target;
      if (model.activeSelf != shown) model.SetActive(shown);
      if (shown) visual.Apply(pose);
    }
  }
}
