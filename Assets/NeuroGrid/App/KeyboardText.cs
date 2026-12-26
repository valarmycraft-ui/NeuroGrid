using System;

namespace NeuroGrid.App {
  /// <summary>A line of text while it is edited: caret, what is marked, and what the keys do with it. Knows nothing about how it looks.</summary>
  public sealed class TextEdit {
    /// <summary>Longer than any path of Windows that somebody would type.</summary>
    const int MaxLength = 2000;

    public string Text { get; private set; } = "";
    /// <summary>Where the next letter goes, and the other end of what is marked. Both the same if nothing is.</summary>
    public int Caret { get; private set; }
    public int Anchor { get; private set; }
    public event Action Changed;

    int From => Math.Min(Caret, Anchor);
    int To => Math.Max(Caret, Anchor);
    public string Marked => Text.Substring(From, To - From);

    /// <summary>Another text, with its first `marked` letters marked.</summary>
    public void Set(string text, int marked) {
      Text = Clean(text);
      Anchor = 0;
      Caret = Math.Max(0, Math.Min(Text.Length, marked));
      Changed?.Invoke();
    }

    public void Insert(string text) {
      text = Clean(text);
      if (text.Length == 0 || Text.Length - (To - From) + text.Length > MaxLength) return;
      Replace(From, To, text);
    }

    public void Backspace(bool word = false) => Remove(-1, word);
    public void Delete(bool word = false) => Remove(1, word);
    void Remove(int way, bool word) {
      if (Caret == Anchor) Anchor = Next(way, word);
      if (Caret != Anchor) Replace(From, To, "");
    }

    void Replace(int from, int to, string text) {
      Text = Text.Substring(0, from) + text + Text.Substring(to);
      Caret = Anchor = from + text.Length;
      Changed?.Invoke();
    }

    /// <summary>One letter or word to the left (-1) or right. `mark` keeps the other end where it is.</summary>
    public void Move(int way, bool word = false, bool mark = false) {
      // As everywhere: the first step out of something marked goes to its end.
      Go(Caret != Anchor && !mark && !word ? way < 0 ? From : To : Next(way, word), mark);
    }

    public void Go(int index, bool mark = false) {
      Caret = Math.Max(0, Math.Min(Text.Length, index));
      if (Caret > 0 && Caret < Text.Length && char.IsLowSurrogate(Text[Caret])) Caret--;
      if (!mark) Anchor = Caret;
      Changed?.Invoke();
    }

    public void MarkAll() {
      (Anchor, Caret) = (0, Text.Length);
      Changed?.Invoke();
    }

    int Next(int way, bool word) {
      var at = Step(Caret, way);
      if (!word) return at;
      bool Solid(int index) => char.IsLetterOrDigit(Text[index]);
      // Over what stands between the words first, then to the end of the word.
      if (way < 0) {
        while (at > 0 && !Solid(at)) at--;
        while (at > 0 && Solid(at - 1)) at--;
      } else {
        while (at < Text.Length && Solid(at)) at++;
        while (at < Text.Length && !Solid(at)) at++;
      }
      return at;
    }

    /// <summary>Letters outside of the first plane, such as emoji, have two halves that stay together.</summary>
    int Step(int from, int way) {
      var at = Math.Max(0, Math.Min(Text.Length, from + way));
      return at > 0 && at < Text.Length && char.IsLowSurrogate(Text[at]) ? at + way : at;
    }

    static string Clean(string text) {
      if (string.IsNullOrEmpty(text)) return "";
      var letters = text.ToCharArray();
      var count = 0;
      foreach (var letter in letters) if (!char.IsControl(letter)) letters[count++] = letter;
      return new string(letters, 0, count);
    }
  }
}
