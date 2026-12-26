using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// The virtual keyboard: a German and an English one, and a page of signs. Keys work when the trigger goes down, so that both hands can type quickly.
  /// Shift counts for one letter, and stays after a second press.
  /// </summary>
  public sealed class KeyPad {
    sealed class Layout {
      public readonly string[] Low, High;
      public Layout(string[] low, string[] high) => (Low, High) = (low, high);
    }

    // The rows of all of them have the same lengths, so that the same keys can show each.
    static readonly Layout german = new Layout(
      new[] { "1234567890ß", "qwertzuiopü+", "asdfghjklöä#", "yxcvbnm,.-" },
      new[] { "!\"§$%&/()=?", "QWERTZUIOPÜ*", "ASDFGHJKLÖÄ'", "YXCVBNM;:_" });
    static readonly Layout english = new Layout(
      new[] { "1234567890-", "qwertyuiop[]", "asdfghjkl;'\\", "zxcvbnm,./" },
      new[] { "!@#$%^&*()_", "QWERTYUIOP{}", "ASDFGHJKL:\"|", "ZXCVBNM<>?" });
    static readonly Layout signs = new Layout(
      new[] { "1234567890=", "\\|[]{}<>~^`€", "@#$£§%&+-_'~", "éèàáçñåøæœ" },
      new[] { "!\"§$%&/()=?", "\\|[]{}<>~^´€", "@#$£§%&+-_'°", "ÉÈÀÁÇÑÅØÆŒ" });

    enum Shift { Off, Once, Locked }

    readonly TextEdit edit;
    readonly Stack stack;
    Shift shift;
    bool page, inEnglish = L.English;

    Layout Now => page ? signs : inEnglish ? english : german;

    /// <summary>Adds its rows to a board.</summary>
    public KeyPad(Stack stack, TextEdit edit) {
      (this.stack, this.edit) = (stack, edit);
      for (var row = 0; row < 4; row++) {
        var keys = stack.Row(0.054f);
        keys.Space = 0.007f;
        if (row == 3) keys.Add(new PadKey(Icon.Shift, null, Shifted) { Share = 1.7f, OnIf = () => shift != Shift.Off, Name = () => L.T("Umschalten", "Shift") });
        for (var i = 0; i < german.Low[row].Length; i++) {
          var (y, x) = (row, i);
          keys.Add(new PadKey(Icon.None, () => Letter(y, x), () => Type(Letter(y, x))));
        }
        if (row == 0) keys.Add(new PadKey(Icon.Backspace, null, () => edit.Backspace()) { Share = 1.6f, Repeats = true, Name = () => L.T("Rücktaste", "Backspace") });
        if (row == 3) keys.Add(new PadKey(Icon.None, () => page ? "abc" : "@€é", () => { page = !page; Show(); }) { Share = 1.5f, Name = () => L.T("Zeichen", "Signs") });
      }
      var last = stack.Row(0.054f);
      last.Space = 0.007f;
      last.Add(new PadKey(Icon.Keyboard, () => inEnglish ? "EN" : "DE", () => { inEnglish = !inEnglish; Show(); }) { Width = 0.105f, Name = () => L.T("Tastaturbelegung", "Keyboard layout") });
      last.Add(new PadKey(Icon.None, () => "\\", () => Type("\\")) { Width = 0.055f });
      last.Add(new PadKey(Icon.None, () => L.T("Leerzeichen", "Space"), () => Type(" ")));
      last.Add(new PadKey(Icon.Left, null, () => edit.Move(-1)) { Width = 0.062f, Repeats = true, Name = () => L.T("Nach links", "To the left") });
      last.Add(new PadKey(Icon.Right, null, () => edit.Move(1)) { Width = 0.062f, Repeats = true, Name = () => L.T("Nach rechts", "To the right") });
      last.Add(new PadKey(Icon.SelectAll, null, edit.MarkAll) { Width = 0.062f, Name = () => L.T("Text markieren", "Select text") });
      last.Add(new PadKey(Icon.Paste, null, () => edit.Insert(GUIUtility.systemCopyBuffer)) { Width = 0.062f, Name = () => L.T("Aus der Zwischenablage", "From the clipboard") });
    }

    /// <summary>For the next text.</summary>
    public void Begin() {
      (shift, page) = (Shift.Off, false);
      Show();
    }

    void Show() => stack.Board?.Reread();

    static readonly Dictionary<char, string> texts = new Dictionary<char, string>();
    string Letter(int row, int index) {
      var letter = (shift == Shift.Off ? Now.Low : Now.High)[row][index];
      return texts.TryGetValue(letter, out var text) ? text : texts[letter] = letter.ToString();
    }

    void Shifted() {
      shift = shift == Shift.Off ? Shift.Once : shift == Shift.Once ? Shift.Locked : Shift.Off;
      Show();
    }

    void Type(string letter) {
      edit.Insert(letter);
      if (shift != Shift.Once) return;
      shift = Shift.Off;
      Show();
    }
  }

  /// <summary>A key: works when it goes down instead of when it is let go, and again and again while it is held if it `Repeats`.</summary>
  sealed class PadKey : Button {
    const float First = 0.45f, Next = 0.06f;
    public bool Repeats;
    bool held;
    float wait;

    public PadKey(Icon icon, Func<string> words, Action run) : base(icon, words, run) { }

    protected internal override void Press(Vector2 at) {
      base.Press(at);
      (held, wait) = (true, First);
      Work();
    }
    protected internal override void Click(Vector2 at) => Cancel();
    protected internal override void Cancel() {
      base.Cancel();
      held = false;
    }

    protected internal override void Tick(float dt) {
      base.Tick(dt);
      if (!held || !Repeats || (wait -= dt) > 0) return;
      wait = Next;
      Work();
    }

    void Work() {
      Ng.Sound?.Play(Cue.Key, Board.At.TransformPoint(Area.center));
      Run();
    }
  }
}
