using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NeuroGrid.App {
  /// <summary>
  /// Questions, texts to type, and short notes. One question at a time, the others wait. Everything stands in the room of the user and only comes
  /// after them once they have turned away from it for a while. While a question is open the world behind it does not react, and in another room
  /// it is not asked any more, as it was about what the user saw before.
  /// </summary>
  public sealed class Dialogs : IDialogs, IDisposable {
    const int Level = 20;
    const float QuestionWidth = 0.64f, TypeWidth = 0.82f, Aside = 60, AsideSeconds = 1.5f, RepeatFirst = 0.45f, RepeatNext = 0.04f, BlinkSeconds = 0.5f;

    readonly Queue<(Action Show, string Room)> waiting = new Queue<(Action, string)>();
    readonly Shield shield;
    readonly Board question = new Board((string)null, QuestionWidth, 0, false) { Level = Level }, typing = new Board((string)null, TypeWidth, 0, false) { Level = Level };
    readonly DialogNotes notes = new DialogNotes();
    readonly TextEdit edit = new TextEdit();
    readonly Label heading, said, typeHeading, problem;
    readonly Icon[] ranks = { Icon.Help, Icon.Warning };
    readonly Stack answers;
    readonly Field field;
    readonly KeyPad pad;
    readonly Button accept;

    Action enter, back;
    Func<string, string> check;
    Action<string> done;
    bool padShown;
    string questionTitle = "", questionText = "", wrong = "";
    float away, repeat, blink;
    /// <summary>Where the user was when it was asked.</summary>
    string room;
    Color tint = Look.Cyan;
    Keyboard listened;

    static readonly Hotkey all = new Hotkey("ctrl+a"), copy = new Hotkey("ctrl+c"), cut = new Hotkey("ctrl+x"), paste = new Hotkey("ctrl+v");

    public bool Open { get; private set; }
    /// <summary>Whether it waits for a text. All keys belong to that then.</summary>
    public bool Types => typing.Shown;
    /// <summary>The last frame in which it took the keys and buttons. Whatever closed it must not do something else as well.</summary>
    public int BusyFrame { get; private set; } = -1;

    public Dialogs() {
      shield = new Shield(this);
      heading = question.Body.Text(() => questionTitle, Ui.Big);
      heading.Lines = 3;
      question.Body.Line();
      said = question.Body.Text(() => questionText, Ui.Size, Look.Of(Look.White, 0.9f));
      said.Lines = 14;
      question.Body.Gap(0.004f);
      answers = question.Body.Column();

      typeHeading = typing.Body.Text(() => questionTitle, Ui.Big);
      typeHeading.Lines = 2;
      field = typing.Body.Field();
      field.Picked = index => edit.Go(index);
      problem = typing.Body.Text(() => wrong, Ui.Small, Look.Red);
      var keys = typing.Body.Column();
      keys.ShownIf = () => padShown;
      pad = new KeyPad(keys, edit);
      var row = typing.Body.Row();
      row.Button(Icon.Keyboard, () => L.T("Tasten", "Keys"), () => padShown = !padShown).OnIf = () => padShown;
      row.Button(Icon.Cross, () => L.T("Abbrechen", "Cancel"), () => Back()).Note = () => Key("Esc");
      accept = row.Button(Icon.Check, () => L.T("Übernehmen", "Accept"), Accept);
      accept.Note = () => Key(L.T("Eingabe", "Enter"));
      row.Parts[0].Share = 0.8f;
      edit.Changed += Edited;

      Simulation.On("ask", line => Ask((string)line["title"] ?? "Frage", (string)line["text"] ?? "", Array.ConvertAll(line["answers"]?.ToObject<string[]>() ?? new string[0], text =>
        new Answer(text.TrimStart('!'), () => Notice(text), text.StartsWith("!")))));
      Simulation.On("type", line => Type((string)line["title"] ?? "Name", (string)line["text"] ?? "", Names.Problem, text => Notice(text, NoticeKind.Good), (int?)line["marked"] ?? -1));
      Simulation.On("notice", line => Notice((string)line["text"], Enum.TryParse<NoticeKind>((string)line["kind"], out var kind) ? kind : NoticeKind.Info));
      Simulation.Report("notices", () => new JArray(notes.Past));
      Simulation.Report("question", () => question.Shown ? questionTitle + "\n" + questionText : typing.Shown ? questionTitle + "\n" + edit.Text + "\n" + wrong : null);
    }

    static string Key(string name) => Ng.Rig is { Desktop: true } ? name : "";

    // --- What others ask for ---

    public void Ask(string title, string text, params Answer[] answers) {
      if (answers == null || answers.Length == 0) answers = new[] { new Answer(L.T("Verstanden", "Got it")) };
      Next(() => ShowQuestion(title ?? "", text ?? "", answers));
    }

    public void Type(string title, string text, Func<string, string> check, Action<string> done, int selectLength = -1) => Next(() => {
      (questionTitle, this.check, this.done) = (title ?? "", check, done);
      typing.Show(false);
      wrong = "";
      padShown = Ng.Rig is not { Desktop: true };
      pad.Begin();
      edit.Set(text ?? "", selectLength < 0 ? int.MaxValue : selectLength);
      (enter, back) = (Accept, () => Finish(null));
      Listen(true);
      Stand(typing);
    });

    public void Notice(string text, NoticeKind kind = NoticeKind.Info) => notes.Add(text, kind);

    /// <summary>Answers with the last answer, as the button for "back" does. Returns whether there was something to answer.</summary>
    public bool Back() {
      if (!Open || back == null) return false;
      back();
      return true;
    }

    static string Here => Ng.Rooms?.Path ?? "";
    Board Current => question.Shown ? question : typing;

    void Next(Action show) {
      if (Open) waiting.Enqueue((show, Here));
      else Begin(show, Here);
    }

    void Begin(Action show, string where) {
      (Open, room) = (true, where);
      Ng.Pointing?.Add(shield);
      show();
    }

    void Finish(Action then) {
      Current.Tint = tint;
      question.Show(false);
      typing.Show(false);
      Listen(false);
      Ng.Pointing?.Remove(shield);
      (enter, back, check, done) = (null, null, null, null);
      Open = false;
      try {
        then?.Invoke();
      } catch (FileTrouble trouble) {
        Notice(trouble.Message, NoticeKind.Bad);
      } catch (Exception error) {
        Debug.LogException(error);
        Notice(L.T("Das hat nicht geklappt: ", "That did not work: ") + error.Message, NoticeKind.Bad);
      }
      // What the answer led to comes before those that waited.
      if (Open || waiting.Count == 0) return;
      var next = waiting.Dequeue();
      Begin(next.Show, next.Room);
    }

    void Stand(Board board) {
      board.Show(true);
      Ui.Place(board);
      (away, blink, tint) = (0, 0, board.Tint);
      Ng.Sound?.Play(Cue.Ask, board.At.position);
    }

    /// <summary>Somebody pressed something behind it, and may not have noticed that there is a question.</summary>
    void Blink() {
      blink = BlinkSeconds;
      var (board, eye) = (Current, Look.Eye);
      if (eye != null && Vector3.Angle(eye.forward, board.At.position - eye.position) > Aside / 2) Ui.Place(board);
      Ng.Sound?.Play(Cue.Error, board.At.position);
    }

    // --- A question ---

    void ShowQuestion(string title, string text, Answer[] list) {
      (questionTitle, questionText) = (title, text);
      question.Show(false);
      var grave = Array.Exists(list, answer => answer.Grave);
      question.Tint = grave ? Color.Lerp(Look.Red, Look.Cyan, 0.15f) : Look.Cyan;
      (heading.Icon, heading.IconColor) = (ranks[grave ? 1 : 0], question.Tint);
      answers.Clear();
      // Beside each other if they all fit, or else below each other.
      var room = (QuestionWidth - 2 * Ui.Pad - Ui.Gap * (list.Length - 1)) / list.Length - 0.075f - (Ng.Rig is { Desktop: true } ? grave ? 0.09f : 0.05f : 0);
      var fits = list.Length < 4 && Array.TrueForAll(list, answer => Look.Width(answer.Text) * Ui.Size <= room);
      var into = fits ? answers.Row() : answers;
      var first = Array.FindIndex(list, answer => !answer.Grave);
      var last = list.Length - 1;
      for (var i = 0; i < list.Length; i++) {
        var answer = list[i];
        var button = into.Button(answer.Grave ? Icon.Warning : i == last && list.Length > 1 ? Icon.Cross : Icon.Check, () => answer.Text, () => Finish(answer.Run));
        button.Grave = answer.Grave;
        if (!answer.Grave) button.Tint = Look.Cyan;
        // Whoever knows Windows presses Delete and Enter, and should see that this does not delete.
        var key = i == last && last > 0 ? i == first ? L.T("Eingabe / Esc", "Enter / Esc") : "Esc" : i == first ? L.T("Eingabe", "Enter") : "";
        button.Note = () => Key(key);
      }
      // Whoever just presses Enter or goes back must not change anything by that.
      enter = first >= 0 ? () => Finish(list[first].Run) : (Action)null;
      back = () => Finish(list[last].Run);
      Stand(question);
    }

    // --- A text ---

    void Edited() {
      field.Show(edit.Text, edit.Caret, edit.Anchor);
      wrong = check?.Invoke(edit.Text) ?? "";
      // Nothing typed yet is no mistake.
      field.Wrong = wrong.Length > 0 && edit.Text.Trim().Length > 0;
      problem.Color = field.Wrong ? Look.Red : Look.Quiet;
      accept.Enabled = wrong.Length == 0;
      problem.Reread();
    }

    void Accept() {
      // Asked again, because what is wrong with it may have changed since.
      Edited();
      if (wrong.Length > 0) {
        Ng.Sound?.Play(Cue.Error, typing.At.position);
        return;
      }
      var (text, then) = (edit.Text, done);
      Finish(() => then?.Invoke(text));
    }

    void Listen(bool on) {
      if (listened != null) listened.onTextInput -= Typed;
      listened = on ? Keyboard.current : null;
      if (listened != null) listened.onTextInput += Typed;
      if (Ng.Rig != null) Ng.Rig.Typing = on;
    }

    void Typed(char letter) {
      var keys = listened;
      if (char.IsControl(letter) || keys.ctrlKey.isPressed && !keys.altKey.isPressed) return;
      if (char.IsHighSurrogate(letter)) {
        half = letter;
        return;
      }
      edit.Insert(char.IsLowSurrogate(letter) ? new string(new[] { half, letter }) : letter.ToString());
    }
    char half;

    void ReadKeys(Keyboard keys, float dt) {
      if (keys == null) return;
      if (keys != listened && typing.Shown) Listen(true);
      if (keys.escapeKey.wasPressedThisFrame) {
        back?.Invoke();
        return;
      }
      if (keys.enterKey.wasPressedThisFrame || keys.numpadEnterKey.wasPressedThisFrame) {
        enter?.Invoke();
        return;
      }
      if (!typing.Shown) return;
      var (word, mark) = (keys.ctrlKey.isPressed, keys.shiftKey.isPressed);
      if (Again(keys.backspaceKey, dt)) edit.Backspace(word);
      else if (Again(keys.deleteKey, dt)) edit.Delete(word);
      else if (Again(keys.leftArrowKey, dt)) edit.Move(-1, word, mark);
      else if (Again(keys.rightArrowKey, dt)) edit.Move(1, word, mark);
      else if (keys.homeKey.wasPressedThisFrame || keys.upArrowKey.wasPressedThisFrame) edit.Go(0, mark);
      else if (keys.endKey.wasPressedThisFrame || keys.downArrowKey.wasPressedThisFrame) edit.Go(edit.Text.Length, mark);
      else if (all.Pressed(keys)) edit.MarkAll();
      else if (paste.Pressed(keys)) edit.Insert(GUIUtility.systemCopyBuffer);
      else if ((copy.Pressed(keys) || cut.Pressed(keys)) && edit.Marked.Length > 0) {
        GUIUtility.systemCopyBuffer = edit.Marked;
        if (cut.Pressed(keys)) edit.Backspace();
      }
    }

    bool Again(UnityEngine.InputSystem.Controls.KeyControl key, float dt) {
      if (key.wasPressedThisFrame) {
        repeat = RepeatFirst;
        return true;
      }
      if (!key.isPressed || (repeat -= dt) > 0) return false;
      repeat = RepeatNext;
      return true;
    }

    // --- One frame ---

    public void Update(float dt) {
      notes.Update(dt);
      if (!Open || Main.Leaving) return;
      BusyFrame = Time.frameCount;
      ReadKeys(Keyboard.current, dt);
      if (!Open) return;
      if (!Paths.Same(room, Here)) {
        // The last answer changes nothing, and whoever asked gets to know.
        var asked = questionTitle;
        Back();
        Notice(L.T("Nicht mehr gefragt, weil du den Raum gewechselt hast: ", "No longer asked, as you changed the room: ") + asked);
        return;
      }
      var board = Current;
      if (blink > 0) {
        blink = Mathf.Max(0, blink - dt);
        board.Tint = Color.Lerp(tint, Color.white, Mathf.PingPong(blink * 4 / BlinkSeconds, 1) * 0.8f);
        board.Repaint();
      }
      var eye = Look.Eye;
      if (eye == null) return;
      away = Vector3.Angle(eye.forward, board.At.position - eye.position) > Aside ? away + dt : 0;
      if (away < AsideSeconds) return;
      away = 0;
      Ui.Place(board);
    }

    public void Dispose() {
      Listen(false);
      question.Dispose();
      typing.Dispose();
      notes.Dispose();
      Ng.Pointing?.Remove(shield);
    }

    /// <summary>Lies behind the question and before everything else.</summary>
    sealed class Shield : Pointable {
      readonly Dialogs dialogs;
      public Shield(Dialogs dialogs) => this.dialogs = dialogs;
      public override int Layer => Level - 1;

      public override bool Meets(Ray ray, out float distance) {
        distance = 3;
        return true;
      }
      public override void Press(Hand hand, Vector3 at) => dialogs.Blink();
      public override bool Scroll(Hand hand, float amount) => true;
      // Nor can anything but the question be taken with the hand itself. Closer than everything, also than what the hand is in.
      public override float Distance(Vector3 hand) => float.IsPositiveInfinity(dialogs.Current.Distance(hand)) ? -1 : float.PositiveInfinity;
      public override bool Grab(Hand hand, bool near) {
        dialogs.Blink();
        return true;
      }
    }
  }
}
