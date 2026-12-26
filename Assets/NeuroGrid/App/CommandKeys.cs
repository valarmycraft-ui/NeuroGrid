using System;
using System.Collections.Generic;
using System.Linq;
using NeuroGrid.Core;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace NeuroGrid.App {
  /// <summary>
  /// A key of the real keyboard with what is held along with it, such as "ctrl+z". Letters are meant as they are printed on the key: the Z of a German
  /// keyboard is where the American one has its Y, and the input system only knows the places.
  /// </summary>
  public sealed class Hotkey {
    static readonly Dictionary<string, (Key Key, Func<string> Name)> named = new Dictionary<string, (Key, Func<string>)> {
      ["enter"] = (Key.Enter, () => L.T("Eingabe", "Enter")), ["esc"] = (Key.Escape, () => "Esc"), ["del"] = (Key.Delete, () => L.T("Entf", "Del")),
      ["back"] = (Key.Backspace, () => L.T("Rücktaste", "Backspace")), ["space"] = (Key.Space, () => L.T("Leertaste", "Space")), ["tab"] = (Key.Tab, () => "Tab"),
      ["left"] = (Key.LeftArrow, () => "←"), ["right"] = (Key.RightArrow, () => "→"), ["up"] = (Key.UpArrow, () => "↑"), ["down"] = (Key.DownArrow, () => "↓"),
      ["home"] = (Key.Home, () => L.T("Pos1", "Home")), ["end"] = (Key.End, () => L.T("Ende", "End")),
    };
    static readonly KeyControl[] letters = new KeyControl['z' - 'a' + 1];
    static Keyboard known;
    static string knownLayout;

    readonly bool ctrl, alt, shift;
    readonly Key key;
    readonly char letter;
    readonly Func<string> name;

    public Hotkey(string words) {
      var parts = words.Split('+');
      (ctrl, alt, shift) = (parts.Contains("ctrl"), parts.Contains("alt"), parts.Contains("shift"));
      var last = parts[parts.Length - 1];
      if (named.TryGetValue(last, out var special)) (key, name) = special;
      else if (last.Length == 1) (letter, name) = (last[0], () => last.ToUpperInvariant());
      else (key, name) = ((Key)Enum.Parse(typeof(Key), last, true), () => last.ToUpperInvariant());
    }

    /// <summary>As people say it, such as "Strg+C".</summary>
    public override string ToString() => (ctrl ? L.T("Strg+", "Ctrl+") : "") + (alt ? "Alt+" : "") + (shift ? L.T("Umschalt+", "Shift+") : "") + name();

    /// <summary>Whether it went down in this frame, with exactly these keys held.</summary>
    public bool Pressed(Keyboard keys) => Control(keys) is { wasPressedThisFrame: true } && Fits(keys);
    public bool Held(Keyboard keys) => keys != null && Control(keys) is { isPressed: true };

    /// <summary>AltGr is Ctrl and Alt together, and makes signs, not commands.</summary>
    bool Fits(Keyboard keys) => keys.ctrlKey.isPressed == ctrl && keys.altKey.isPressed == alt && keys.shiftKey.isPressed == shift;

    KeyControl Control(Keyboard keys) {
      if (letter == 0) return keys[key];
      if (keys != known || keys.keyboardLayout != knownLayout) Learn(keys);
      return letters[letter - 'a'];
    }

    static void Learn(Keyboard keys) {
      (known, knownLayout) = (keys, keys.keyboardLayout);
      for (var i = 0; i < letters.Length; i++) letters[i] = keys[Key.A + i];
      // Where no key has that letter, as on a Greek keyboard, the place has to do.
      foreach (var control in keys.allKeys) {
        if (control?.displayName is { Length: 1 } printed && char.ToLowerInvariant(printed[0]) is >= 'a' and <= 'z' and var found) letters[found - 'a'] = control;
      }
    }
  }
}
