using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;
using NeuroGrid.App;

namespace NeuroGrid.Editor {

/// <summary>Sets up the project and builds the program. Started by tools/build.ps1, nothing has to be clicked in the editor.</summary>
public static class AppBuild {
  const string Scene = "Assets/Start.unity", XrFolder = "Assets/XR", XrSettings = XrFolder + "/XRGeneralSettings.asset";
  const string Icon = "Assets/NeuroGrid/App/AppIcon.png";
  const string Loader = "UnityEngine.XR.OpenXR.OpenXRLoader";
  const BuildTargetGroup Group = BuildTargetGroup.Standalone;

  /// <summary>First of the two runs. Settings for the input system only count after a restart.</summary>
  public static void Prepare() {
    PlayerSettings.companyName = "NeuroGrid";
    PlayerSettings.productName = "NeuroGrid";
    PlayerSettings.colorSpace = ColorSpace.Linear;
    PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
    PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
    PlayerSettings.runInBackground = true;
    PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
    PlayerSettings.resizableWindow = true;
    PlayerSettings.defaultScreenWidth = 1280;
    PlayerSettings.defaultScreenHeight = 720;
    PlayerSettings.SplashScreen.show = false;
    PlayerSettings.stripEngineCode = false;
    PlayerSettings.SetManagedStrippingLevel(UnityEditor.Build.NamedBuildTarget.Standalone, ManagedStrippingLevel.Disabled);
    var player = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
    player.FindProperty("activeInputHandler").intValue = 1;
    // Unity would send statistics about the computer. NeuroGrid sends nothing.
    player.FindProperty("submitAnalytics").boolValue = false;
    player.ApplyModifiedPropertiesWithoutUndo();

    PrepareIcon();

    // Names use them, but nothing in the scene refers to them.
    var graphics = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
    var included = graphics.FindProperty("m_AlwaysIncludedShaders");
    foreach (var name in new[] { "TextMeshPro/Mobile/Distance Field", "TextMeshPro/Mobile/Distance Field Overlay" }) {
      var shader = Shader.Find(name);
      if (shader == null) throw new Exception(name + " fehlt");
      if (Enumerable.Range(0, included.arraySize).Any(i => included.GetArrayElementAtIndex(i).objectReferenceValue == shader)) continue;
      included.InsertArrayElementAtIndex(included.arraySize);
      included.GetArrayElementAtIndex(included.arraySize - 1).objectReferenceValue = shader;
    }
    graphics.ApplyModifiedPropertiesWithoutUndo();

    if (!File.Exists(Scene)) EditorSceneManager.SaveScene(EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single), Scene);
    PrepareXr();
    AssetDatabase.SaveAssets();
  }

  static void PrepareIcon() {
    var import = (TextureImporter)AssetImporter.GetAtPath(Icon);
    if (import.textureCompression != TextureImporterCompression.Uncompressed || import.mipmapEnabled) {
      import.textureCompression = TextureImporterCompression.Uncompressed;
      import.mipmapEnabled = false;
      import.alphaIsTransparency = true;
      import.npotScale = TextureImporterNPOTScale.None;
      import.SaveAndReimport();
    }
    var picture = AssetDatabase.LoadAssetAtPath<Texture2D>(Icon);
    var target = UnityEditor.Build.NamedBuildTarget.Standalone;
    PlayerSettings.SetIcons(target, Enumerable.Repeat(picture, PlayerSettings.GetIconSizes(target, IconKind.Application).Length).ToArray(), IconKind.Application);
  }

  static void PrepareXr() {
    Directory.CreateDirectory(XrFolder);
    EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out XRGeneralSettingsPerBuildTarget all);
    if (all == null) {
      all = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(XrSettings);
      if (all == null) AssetDatabase.CreateAsset(all = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>(), XrSettings);
      EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, all, true);
    }
    if (!all.HasManagerSettingsForBuildTarget(Group)) all.CreateDefaultManagerSettingsForBuildTarget(Group);
    var settings = all.SettingsForBuildTarget(Group);
    // The viewer starts VR itself, so that it can tell when there is no headset.
    settings.InitManagerOnStart = false;
    if (!XRPackageMetadataStore.IsLoaderAssigned(Loader, Group) && !XRPackageMetadataStore.AssignLoader(settings.Manager, Loader, Group)) throw new Exception("OpenXR ließ sich nicht einschalten");

    UnityEditor.XR.OpenXR.Features.FeatureHelpers.RefreshFeatures(Group);
    var openXr = OpenXRSettings.GetSettingsForBuildTargetGroup(Group);
    // Both eyes one after the other. The picture has few parts, and the shaders stay simple.
    openXr.renderMode = OpenXRSettings.RenderMode.MultiPass;
    openXr.depthSubmissionMode = OpenXRSettings.DepthSubmissionMode.None;
    var mock = Environment.GetEnvironmentVariable("NEUROGRID_MOCK") == "1";
    foreach (var feature in openXr.GetFeatures()) {
      feature.enabled = feature is Sight || feature is OculusTouchControllerProfile || feature is ValveIndexControllerProfile || feature is HTCViveControllerProfile || feature is MicrosoftMotionControllerProfile || feature is HPReverbG2ControllerProfile
        || feature is KHRSimpleControllerProfile || feature is MetaQuestTouchPlusControllerProfile || feature is MetaQuestTouchProControllerProfile || mock && feature.GetType().Name == "MockRuntime";
      EditorUtility.SetDirty(feature);
      if (feature.enabled) Debug.Log("OpenXR: " + feature.GetType().Name);
    }
    EditorUtility.SetDirty(openXr);
    EditorUtility.SetDirty(settings);
    EditorUtility.SetDirty(all);
  }

  public static void Build() {
    var program = Environment.GetEnvironmentVariable("NEUROGRID_OUT") ?? throw new Exception("NEUROGRID_OUT fehlt");
    var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
      scenes = new[] { Scene }, target = BuildTarget.StandaloneWindows64, targetGroup = Group, options = BuildOptions.None,
      locationPathName = program,
    });
    Debug.Log($"Ergebnis: {report.summary.result}, {report.summary.totalErrors} Fehler");
    if (report.summary.totalErrors > 0 || report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) {
      EditorApplication.Exit(1);
      return;
    }
    // Unity would load OpenXR before any code of ours runs, and wake SteamVR even for those who only want the desktop. Xr.cs does it when it is wanted.
    var settings = Path.Combine(Path.GetDirectoryName(program), Path.GetFileNameWithoutExtension(program) + "_Data", "boot.config");
    File.WriteAllLines(settings, File.ReadAllLines(settings).Where(line => !line.StartsWith("xrsdk-pre-init-library")));
  }

  /// <summary>Prepares project settings for StandaloneLinux64 (Vulkan first, OpenGL Core fallback) without modifying Windows XR assets.</summary>
  public static void PrepareLinux() {
    PlayerSettings.companyName = "NeuroGrid";
    PlayerSettings.productName = "NeuroGrid";
    PlayerSettings.colorSpace = ColorSpace.Linear;
    PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneLinux64, false);
    PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneLinux64, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLCore });
    PlayerSettings.runInBackground = true;
    PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
    PlayerSettings.resizableWindow = true;
    PlayerSettings.defaultScreenWidth = 1280;
    PlayerSettings.defaultScreenHeight = 720;
    PlayerSettings.SplashScreen.show = false;
    PlayerSettings.stripEngineCode = false;
    PlayerSettings.SetManagedStrippingLevel(UnityEditor.Build.NamedBuildTarget.Standalone, ManagedStrippingLevel.Disabled);
    var player = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
    player.FindProperty("activeInputHandler").intValue = 1;
    player.FindProperty("submitAnalytics").boolValue = false;
    player.ApplyModifiedPropertiesWithoutUndo();

    PrepareIcon();

    var graphics = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
    var included = graphics.FindProperty("m_AlwaysIncludedShaders");
    foreach (var name in new[] { "TextMeshPro/Mobile/Distance Field", "TextMeshPro/Mobile/Distance Field Overlay" }) {
      var shader = Shader.Find(name);
      if (shader == null) throw new Exception(name + " fehlt");
      if (Enumerable.Range(0, included.arraySize).Any(i => included.GetArrayElementAtIndex(i).objectReferenceValue == shader)) continue;
      included.InsertArrayElementAtIndex(included.arraySize);
      included.GetArrayElementAtIndex(included.arraySize - 1).objectReferenceValue = shader;
    }
    graphics.ApplyModifiedPropertiesWithoutUndo();

    if (!File.Exists(Scene)) EditorSceneManager.SaveScene(EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single), Scene);
    AssetDatabase.SaveAssets();
  }

  /// <summary>
  /// Builds StandaloneLinux64 with Mono. Temporarily unassigns the OpenXR loader (shared by Standalone Windows+Linux)
  /// and ALWAYS restores it afterwards so Windows settings and Assets/XR remain unchanged in git.
  /// </summary>
  public static void BuildLinux() {
    var program = Environment.GetEnvironmentVariable("NEUROGRID_OUT") ?? throw new Exception("NEUROGRID_OUT fehlt");
    bool wasAssigned = false, failed = false;
    XRManagerSettings manager = null;
    try {
      if (EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out XRGeneralSettingsPerBuildTarget all) && all != null && all.HasManagerSettingsForBuildTarget(Group)) {
        manager = all.SettingsForBuildTarget(Group)?.Manager;
        if (manager != null && XRPackageMetadataStore.IsLoaderAssigned(Loader, Group)) {
          wasAssigned = XRPackageMetadataStore.RemoveLoader(manager, Loader, Group);
          AssetDatabase.SaveAssets();
        }
      }
      var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
        scenes = new[] { Scene },
        target = BuildTarget.StandaloneLinux64,
        targetGroup = Group,
        options = BuildOptions.None,
        locationPathName = program,
      });
      Debug.Log($"Ergebnis (Linux): {report.summary.result}, {report.summary.totalErrors} Fehler");
      failed = report.summary.totalErrors > 0 || report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded;
      var bootConfig = Path.Combine(Path.GetDirectoryName(program), Path.GetFileNameWithoutExtension(program) + "_Data", "boot.config");
      if (!failed && File.Exists(bootConfig)) {
        File.WriteAllLines(bootConfig, File.ReadAllLines(bootConfig).Where(line => !line.StartsWith("xrsdk-pre-init-library")));
      }
    } finally {
      if (wasAssigned && manager != null) {
        XRPackageMetadataStore.AssignLoader(manager, Loader, Group);
        AssetDatabase.SaveAssets();
      }
    }
    // Ends the editor at once, so everything has to be back in place before.
    if (failed) EditorApplication.Exit(1);
  }
}
}
