#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using UnityEngine.XR.OpenXR.Features;

namespace NeuroGrid.App {

/// <summary>
/// Knows whether the headset shows our picture. A headset that lies on the desk or is not even connected any more
/// can still count as found, above all while SteamVR keeps running.
/// </summary>
#if UNITY_EDITOR
[UnityEditor.XR.OpenXR.Features.OpenXRFeature(UiName = "NeuroGrid: Bild sichtbar", Company = "NeuroGrid", Version = "1.0.0", FeatureId = Id,
  Desc = "Merkt sich, ob die Brille unser Bild zeigt.", BuildTargetGroups = new[] { UnityEditor.BuildTargetGroup.Standalone })]
#endif
public sealed class Sight : OpenXRFeature {
  public const string Id = "neurogrid.sight";
  /// <summary>The numbers of XrSessionState.</summary>
  const int Visible = 4, Focused = 5, Exiting = 8;

  public static bool Seen { get; private set; }
  /// <summary>The user ended the program from the menu of the headset, as opposed to a headset that went away.</summary>
  public static bool Dismissed { get; private set; }

  protected override void OnSessionStateChange(int oldState, int newState) {
    Seen = newState == Visible || newState == Focused;
    Dismissed = newState == Exiting;
  }
  protected override void OnSessionDestroy(ulong xrSession) => Seen = false;
}
}
#else
namespace NeuroGrid.App {
  public sealed class Sight {
    public const string Id = "neurogrid.sight";
    public static bool Seen => false;
    public static bool Dismissed => false;
  }
}
#endif
