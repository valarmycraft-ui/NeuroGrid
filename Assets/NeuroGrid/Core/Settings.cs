using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace NeuroGrid.Core {
  /// <summary>How much of the way between two hosts is shown.</summary>
  public enum WarpLevel { Off, Comfort, Cinematic, Intense }

  /// <summary>What the user chose. Change the fields on the main thread, then call Store.Save().</summary>
  public sealed class Settings {
    public bool English, LeftHanded, Seated;
    /// <summary>Metres added to the height of the user, from -1 to 1.</summary>
    public float HeightOffset;
    public bool SmoothMove, SmoothTurn;
    /// <summary>Degrees, from 10 to 90.</summary>
    public float TurnStep = 30;
    public bool Vignette = true;
    public WarpLevel Warp = WarpLevel.Comfort;
    public bool ReducedEffects;
    public bool Sounds = true, Ambience;
    /// <summary>From 0 to 1.</summary>
    public float Volume = 0.5f;
    /// <summary>Also show what Windows hides.</summary>
    public bool ShowHidden;
    /// <summary>Measure the total sizes of folders in the background.</summary>
    public bool FoldersMeasured;
    public bool TutorialDone;
    /// <summary>Paths of folders and files.</summary>
    public List<string> Favorites = new List<string>();
    /// <summary>Network shares added by hand, such as "\\server\share".</summary>
    public List<string> Shares = new List<string>();
    /// <summary>For folders without a view of their own.</summary>
    public View DefaultView = new View();

    private const int MaxPaths = 500;

    public bool IsFavorite(string path) => Favorites.Exists(other => Same(other, path));

    /// <summary>Adds or removes a favourite. Returns whether it is one now.</summary>
    public bool ToggleFavorite(string path) {
      if (Favorites.RemoveAll(other => Same(other, path)) > 0) return false;
      Favorites.Add(path);
      return true;
    }

    private static bool Same(string a, string b) => Paths.Same(a, b);

    internal JObject ToJson() => new JObject {
      ["english"] = English, ["leftHanded"] = LeftHanded, ["seated"] = Seated, ["heightOffset"] = HeightOffset,
      ["smoothMove"] = SmoothMove, ["smoothTurn"] = SmoothTurn, ["turnStep"] = TurnStep, ["vignette"] = Vignette,
      ["warp"] = Warp.ToString(), ["reducedEffects"] = ReducedEffects, ["sounds"] = Sounds, ["ambience"] = Ambience, ["volume"] = Volume,
      ["showHidden"] = ShowHidden, ["foldersMeasured"] = FoldersMeasured, ["tutorialDone"] = TutorialDone,
      ["favorites"] = new JArray(Favorites), ["shares"] = new JArray(Shares), ["defaultView"] = Json.Of(DefaultView),
    };

    /// <summary>Takes over what is valid and leaves out the rest, as the file may be damaged or come from another version.</summary>
    internal static Settings FromJson(JObject json) {
      var settings = new Settings();
      if (json == null) return settings;
      Json.Read(json["english"], ref settings.English);
      Json.Read(json["leftHanded"], ref settings.LeftHanded);
      Json.Read(json["seated"], ref settings.Seated);
      Json.Read(json["heightOffset"], ref settings.HeightOffset, -1, 1);
      Json.Read(json["smoothMove"], ref settings.SmoothMove);
      Json.Read(json["smoothTurn"], ref settings.SmoothTurn);
      Json.Read(json["turnStep"], ref settings.TurnStep, 10, 90);
      Json.Read(json["vignette"], ref settings.Vignette);
      Json.Read(json["warp"], ref settings.Warp);
      Json.Read(json["reducedEffects"], ref settings.ReducedEffects);
      Json.Read(json["sounds"], ref settings.Sounds);
      Json.Read(json["ambience"], ref settings.Ambience);
      Json.Read(json["volume"], ref settings.Volume, 0, 1);
      Json.Read(json["showHidden"], ref settings.ShowHidden);
      Json.Read(json["foldersMeasured"], ref settings.FoldersMeasured);
      Json.Read(json["tutorialDone"], ref settings.TutorialDone);
      settings.Favorites = Json.Texts(json["favorites"], MaxPaths);
      settings.Shares = Json.Texts(json["shares"], MaxPaths);
      settings.DefaultView = Json.View(json["defaultView"]) ?? settings.DefaultView;
      return settings;
    }
  }

  /// <summary>Reads single values from files that may be damaged. What is not valid leaves everything as it is.</summary>
  internal static class Json {
    public static void Read(JToken token, ref bool value) {
      if (token?.Type == JTokenType.Boolean) value = (bool)token;
    }

    public static void Read(JToken token, ref float value, float min, float max) {
      if (token?.Type != JTokenType.Integer && token?.Type != JTokenType.Float) return;
      // An integer may be larger than any number type. This way it still becomes a double.
      if (double.TryParse(token.ToString(Newtonsoft.Json.Formatting.None), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) && number >= min && number <= max) value = (float)number;
    }

    public static void Read<T>(JToken token, ref T value) where T : struct, Enum {
      if (token?.Type != JTokenType.String) return;
      var name = (string)token;
      // TryParse alone would also take numbers and lists.
      if (Array.IndexOf(Enum.GetNames(typeof(T)), name) >= 0 && Enum.TryParse<T>(name, out var found)) value = found;
    }

    public static string Text(JToken token) => token?.Type == JTokenType.String ? (string)token : null;

    public static List<string> Texts(JToken token, int max) {
      var texts = new List<string>();
      var seen = new HashSet<string>(Paths.Comparer);
      if (token is JArray array) foreach (var item in array) if (texts.Count < max && Text(item) is string text && text != "" && seen.Add(text)) texts.Add(text);
      return texts;
    }

    public static JObject Of(View view) => new JObject { ["group"] = view.Group.ToString(), ["sort"] = view.Sort.ToString(), ["descending"] = view.Descending, ["compact"] = view.Compact };

    public static View View(JToken token) {
      if (!(token is JObject json)) return null;
      GroupBy group = GroupBy.Letter;
      SortBy sort = SortBy.Name;
      bool descending = false, compact = false;
      Read(json["group"], ref group);
      Read(json["sort"], ref sort);
      Read(json["descending"], ref descending);
      Read(json["compact"], ref compact);
      return new View(group, sort, descending, compact);
    }
  }
}
