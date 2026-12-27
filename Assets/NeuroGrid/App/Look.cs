using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace NeuroGrid.App {
  /// <summary>Colours, fonts and materials of the whole program.</summary>
  public static class Look {
    public static readonly Color Cyan = Hex(0x49DFFF), Gold = Hex(0xFFC266), Violet = Hex(0xA36AFF), Black = Hex(0x040A12),
      Orange = Hex(0xFF8A3C), Red = Hex(0xFF5566), Green = Hex(0x43F5A0), White = Hex(0xEDF9FF), Quiet = Hex(0x93B7CB);
    /// <summary>What a hand means to do with a thing. Always together with Icon.Copy or Icon.Move, never as the only sign.</summary>
    public static Color CopyColor => Cyan;
    public static Color MoveColor => Orange;

    /// <summary>
    /// Unity looks at sortingOrder before anything else when it sorts what is see-through. Names use what is below Names, boards the numbers from
    /// Boards on, everything else in the world 0. Boards cover whatever is in front of them, but they write their depth and mark
    /// their pixels in the stencil: what is drawn after them with Look.Over appears in front of a board only where it really is.
    /// </summary>
    public static class Order {
      public const int Names = 300, Hands = 301, Boards = 310, HandsOver = 600, Ray = 601, Cursor = 602, Shade = 605;
    }

    static readonly int Time = Shader.PropertyToID("_NgTime"), Life = Shader.PropertyToID("_NgLife"), Icons_ = Shader.PropertyToID("_NgIcons"), Test = Shader.PropertyToID("_Test");
    static bool reduced;
    static float time;

    /// <summary>Settings.ReducedEffects. Stops everything that moves for its own sake.</summary>
    public static bool Reduced {
      get => reduced;
      set {
        reduced = value;
        Shader.SetGlobalFloat(Life, value ? 0 : 1);
      }
    }

    static Color Hex(int rgb) => new Color((rgb >> 16) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f);
    static readonly Color[] tones = { Violet, Hex(0x4C8DFF), Hex(0xE86BD6), Hex(0x2FD9B0), Hex(0xB9CF6A) };
    /// <summary>
    /// The light of a room, so that people recognise where they are: every folder has its own at every visit, and never that of the folder it is in.
    /// Only for architecture and signs of places. What a thing means never depends on it.
    /// </summary>
    public static Color ToneOf(string folder) {
      if (string.IsNullOrEmpty(folder)) return tones[0];
      var root = Paths.RootOf(folder);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var rest = folder.Substring(Mathf.Min(root.Length, folder.Length)).TrimStart('\\');
      // Neighbouring drives differ.
      var tone = root.Length > 1 && root[1] == ':' ? (char.ToUpperInvariant(root[0]) - 'A') % tones.Length : Pick(root.TrimEnd('\\'), tones.Length);
      if (rest != "") foreach (var name in rest.Split('\\')) tone = (tone + 1 + Pick(name, tones.Length - 1)) % tones.Length;
#else
      var rest = folder.Substring(Mathf.Min(root.Length, folder.Length)).TrimStart('/');
      var tone = Pick(root == "/" ? "/" : root.TrimEnd('/'), tones.Length);
      if (rest != "") foreach (var name in rest.Split('/')) tone = (tone + 1 + Pick(name, tones.Length - 1)) % tones.Length;
#endif
      return tones[tone];

      static int Pick(string name, int of) {
        var sum = 2166136261u;
        foreach (var letter in name.ToUpperInvariant()) sum = unchecked((sum ^ letter) * 16777619);
        return (int)((sum ^ sum >> 15) % of);
      }
    }

    /// <summary>The colour with another opacity.</summary>
    public static Color Of(Color color, float alpha) => new Color(color.r, color.g, color.b, alpha);
    /// <summary>As the shaders calculate with it. Only needed for SetVector and buffers, SetColor converts by itself where the shader says "Color".</summary>
    public static Vector4 Linear(Color color) {
      var c = color.linear;
      return new Vector4(c.r, c.g, c.b, c.a);
    }

    /// <summary>A new material with one of the shaders in App/Resources, such as Flat, Metal or Portal.</summary>
    public static Material Material(string shader) {
      Wake();
      var found = Resources.Load<Shader>(shader);
      if (found == null) throw new ArgumentException("Shader fehlt: " + shader);
      return new Material(found);
    }

    /// <summary>
    /// For things that shall appear in front of boards where they are nearer, such as hands: put this as an additional renderer (same mesh)
    /// with sortingOrder Order.HandsOver. `material` is a copy of the thing's own one. Its shader needs
    /// Stencil { Ref 1 ReadMask 1 Comp [_StencilComp] } with _StencilComp being 8 by default, see Metal.shader.
    /// </summary>
    public static void Over(Material material) {
      material.SetFloat("_StencilComp", (float)CompareFunction.Equal);
      material.renderQueue = (int)RenderQueue.Transparent + 50;
    }

    static Transform eye;
    /// <summary>The head of the user, for everything that turns towards them. The main camera unless Rig says something else.</summary>
    public static Transform Eye {
      get {
        if (eye == null && Camera.main is { } camera) eye = camera.transform;
        return eye;
      }
      set => eye = value;
    }

    static bool awake;
    /// <summary>What all shaders share. Happens by itself with the first material.</summary>
    static void Wake() {
      if (awake) return;
      awake = true;
      Reduced = reduced;
      Shader.SetGlobalTexture(Icons_, Icons.Atlas);
      Heart.Beat += dt => {
        // Starts again before it gets so large that the movement would stutter.
        time = Mathf.Repeat(time + dt, 3600);
        Shader.SetGlobalFloat(Time, time);
      };
    }

    // --- Letters ---

    static TMP_FontAsset font;
    static Material inside, onTop;

    /// <summary>Bahnschrift, with other fonts of Windows for what it does not have.</summary>
    public static TMP_FontAsset Font {
      get {
        if (font != null) return font;
        Wake();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        font = Load("Bahnschrift", "Regular") ?? Load("Segoe UI", "Semibold") ?? Load("Segoe UI", "Regular") ?? TMP_Settings.defaultFontAsset;
        font.fallbackFontAssetTable = new List<TMP_FontAsset>();
        foreach (var other in new[] { "Segoe UI", "Segoe UI Symbol", "Yu Gothic", "Microsoft YaHei", "Malgun Gothic", "Segoe UI Emoji", "Segoe UI Historic" }) {
          if (Load(other, "Regular") is { } more) font.fallbackFontAssetTable.Add(more);
        }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        font = Load("Noto Sans", "Medium") ?? Load("Noto Sans", "Regular") ?? Load("Liberation Sans", "Regular") ?? Load("DejaVu Sans", "Regular") ?? TMP_Settings.defaultFontAsset;
        font.fallbackFontAssetTable = new List<TMP_FontAsset>();
        foreach (var other in new[] { "DejaVu Sans", "Noto Sans Symbols", "Noto Sans Symbols 2", "Noto Sans CJK JP", "Noto Sans CJK SC", "Noto Sans CJK KR", "Noto Color Emoji", "Liberation Sans" }) {
          if (Load(other, "Regular") is { } more && more != font) font.fallbackFontAssetTable.Add(more);
        }
        if (TMP_Settings.defaultFontAsset != null && TMP_Settings.defaultFontAsset != font) font.fallbackFontAssetTable.Add(TMP_Settings.defaultFontAsset);
#endif
        // The letters of European languages now, because each new one costs time in the frame it is first shown in.
        var usual = new System.Text.StringBuilder("€‚„…†‰‹›‘’“”•–—™·▸◂→←↑↓");
        for (var letter = ' '; letter < 'ƀ'; letter++) if (!char.IsControl(letter)) usual.Append(letter);
        font.TryAddCharacters(usual.ToString());
        inside = TextMaterial(CompareFunction.LessEqual);
        onTop = TextMaterial(CompareFunction.Always);
        return font;
      }
    }

    static int warm;
    /// <summary>
    /// Shows every font one letter only it is needed for, one font with each call. The first letter of a font takes as long as several frames, which
    /// nobody notices at the start. False when all are done.
    /// </summary>
    internal static bool Warm() {
      const string letters = "ẋ☆日说한😀𐎀";
      var others = Font.fallbackFontAssetTable;
      if (warm >= others.Count) return false;
      others[warm++].TryAddCharacters(letters);
      return true;
    }

    static TMP_FontAsset Load(string family, string style) {
      var asset = TMP_FontAsset.CreateFontAsset(family, style, 64);
      if (asset == null) return null;
      asset.isMultiAtlasTexturesEnabled = true;
      // Kerning is not worth the many milliseconds it takes to look it up whenever a new letter appears.
      asset.getFontFeatures = false;
      return asset;
    }

    static Material TextMaterial(CompareFunction test) {
      // The atlas and its measures stay those of the font.
      var material = new Material(font.material) { shader = Resources.Load<Shader>("Letters") };
      material.SetFloat(Test, (float)test);
      return material;
    }

    /// <summary>Letters that dip behind things, or those that are always seen, as on boards.</summary>
    public static Material TextInside { get { _ = Font; return inside; } }
    public static Material TextOnTop { get { _ = Font; return onTop; } }

    /// <summary>One line of text, one metre being ten units of its fontSize. File names are shown as they are, without tags.</summary>
    public static TextMeshPro Text(Transform parent, float size, bool over = false) {
      var thing = new GameObject("Schrift");
      thing.transform.SetParent(parent, false);
      var text = thing.AddComponent<TextMeshPro>();
      text.font = Font;
      text.fontSharedMaterial = over ? onTop : inside;
      text.fontSize = size * 10;
      text.textWrappingMode = TextWrappingModes.NoWrap;
      text.richText = false;
      text.parseCtrlCharacters = false;
      text.color = White;
      text.alignment = TextAlignmentOptions.Center;
      return text;
    }

    static readonly Dictionary<char, float> widths = new Dictionary<char, float>();

    /// <summary>How wide a line of text is at size 1. Much faster than asking TextMeshPro, exact up to kerning.</summary>
    public static float Width(string text) {
      var sum = 0f;
      foreach (var letter in text) sum += Width(letter);
      return sum;
    }

    public static float Width(char letter) {
      if (widths.TryGetValue(letter, out var width)) return width;
      width = Measure(Font, letter);
      for (var i = 0; width < 0 && i < font.fallbackFontAssetTable.Count; i++) width = Measure(font.fallbackFontAssetTable[i], letter);
      // Half of a pair, or something no font has.
      if (width < 0) width = char.IsLowSurrogate(letter) ? 0 : 1;
      return widths[letter] = width;
    }

    static float Measure(TMP_FontAsset font, char letter) => font.HasCharacter(letter, false, true) && font.characterLookupTable.TryGetValue(letter, out var found) && found != null
      ? found.glyph.metrics.horizontalAdvance * found.scale * font.faceInfo.scale / font.faceInfo.pointSize : -1;

    /// <summary>Leaves out the middle of a text that is too long, so that the end of a file name stays readable. `width` in metres for letters of `size`.</summary>
    public static string Fit(string text, float width, float size) {
      if (string.IsNullOrEmpty(text)) return "";
      var room = width / size;
      if (text.Length * 0.2f < room && Width(text) <= room) return text;
      room -= Width('…');
      if (room <= 0) return "…";
      int head = 0, tail = text.Length;
      // Two letters in front for each one at the end.
      for (float front = 0, back = 0; head < tail;) {
        var first = front <= back * 2;
        var next = Width(first ? text[head] : text[tail - 1]);
        if (front + back + next > room) break;
        if (first) { front += next; head++; }
        else { back += next; tail--; }
      }
      if (head > 0 && char.IsHighSurrogate(text[head - 1])) head--;
      if (tail < text.Length && char.IsLowSurrogate(text[tail])) tail++;
      return text.Substring(0, head).TrimEnd() + "…" + text.Substring(tail);
    }
  }

  /// <summary>Tells boards, signs and boxes once per frame, after everybody has moved, that it is time to draw. Starts by itself.</summary>
  [DefaultExecutionOrder(900)]
  sealed class Heart : MonoBehaviour {
    static Heart heart;
    static Action<float> beat;

    public static event Action<float> Beat {
      add {
        beat += value;
        if (heart != null || !Application.isPlaying) return;
        heart = new GameObject("Takt") { hideFlags = HideFlags.HideInHierarchy }.AddComponent<Heart>();
        DontDestroyOnLoad(heart.gameObject);
      }
      remove => beat -= value;
    }

    /// <summary>One that fails must not take the others with it.</summary>
    public static void Tick(float dt) {
      if (beat == null) return;
      if (heard != beat) each = Array.ConvertAll((heard = beat).GetInvocationList(), one => (Action<float>)one);
      foreach (var one in each) {
        try {
          one(dt);
        } catch (Exception error) {
          Debug.LogException(error);
        }
      }
    }
    // The list is made anew only when it changes, as asking for it costs memory in every frame.
    static Action<float> heard;
    static Action<float>[] each;
    void LateUpdate() => Tick(Time.unscaledDeltaTime);
  }
}
