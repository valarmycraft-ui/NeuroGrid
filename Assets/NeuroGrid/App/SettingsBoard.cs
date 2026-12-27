using System;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>Everything the user can choose, in five groups. Each choice counts at once.</summary>
  sealed class SettingsBoard : IDisposable {
    const float Width = 0.72f, Content = 0.392f;
    readonly Board board;
    readonly Tabs tabs;
    bool told;

    static Settings Now => Ng.Settings;
    public bool Shown => board.Shown;

    public SettingsBoard() {
      board = new Board(() => L.T("Einstellungen", "Settings"), Width) { Icon = Icon.Gear };
      tabs = board.Body.Tabs(_ => { }, () => L.T("Bewegung", "Movement"), () => L.T("Körper", "Body"), () => L.T("Anzeige", "Display"), () => L.T("Ton", "Sound"), () => L.T("Programm", "Program"));

      var move = Page(0);
      var smooth = move.Grid(2, Ui.Row);
      Switch(smooth, () => L.T("Gleiten statt springen", "Glide, do not jump"), () => Now.SmoothMove, value => Now.SmoothMove = value);
      Switch(smooth, () => L.T("Gleichmäßig drehen", "Turn evenly"), () => Now.SmoothTurn, value => Now.SmoothTurn = value);
      Switch(smooth, () => L.T("Rand abdunkeln", "Darken the edges"), () => Now.Vignette, value => Now.Vignette = value).EnabledIf = () => Now.SmoothMove || Now.SmoothTurn;
      move.Slider(() => L.T("Schritt beim Drehen", "Size of a turn"), 15, 90, 15, () => Now.TurnStep, value => Change(() => Now.TurnStep = value), value => value.ToString("0") + "°").EnabledIf = () => !Now.SmoothTurn;
      Say(move, () => L.T("Übergang zwischen Hosts (Matrix Warp)", "Passage between hosts (Matrix Warp)"));
      move.Tabs(value => Change(() => Now.Warp = (WarpLevel)value), () => L.T("Aus", "Off"), () => L.T("Sanft", "Comfort"), () => L.T("Film", "Cinematic"), () => L.T("Stark", "Intense")).ChosenIf = () => (int)Now.Warp;
      Say(move, () => L.T("Springen und in Schritten drehen ist am angenehmsten. Wird dir unwohl, stell den Übergang auf „Aus“.", "Jumping and turning in steps is the most comfortable. If you feel unwell, turn the passage off."));

      var body = Page(1);
      Choice(body, () => L.T("Zeigende Hand", "Pointing hand"), () => Now.LeftHanded ? 0 : 1, value => Change(() => Now.LeftHanded = value == 0), () => L.T("Links", "Left"), () => L.T("Rechts", "Right"));
      Choice(body, () => L.T("Haltung", "Posture"), () => Now.Seated ? 0 : 1, value => Change(() => Now.Seated = value == 0), () => L.T("Im Sitzen", "Seated"), () => L.T("Im Stehen", "Standing"));
      Choice(body, () => L.T("Aktionsrad auf", "Action wheel on"), () => HudKeys.WheelAt, value => {
        HudKeys.Choose(value);
        board.Reread();
      }, () => HudKeys.Letter(0), () => HudKeys.Letter(1), () => HudKeys.Letter(2), () => HudKeys.Letter(3));
      Say(body, () => L.T($"{HudKeys.Letter(HudKey.Back)}: Tafel schließen oder eine Ebene hoch  ·  {HudKeys.Letter(HudKey.Menu)}: Menü  ·  {HudKeys.Letter(HudKey.Bag)}: DataBag",
        $"{HudKeys.Letter(HudKey.Back)}: close a board or one level up  ·  {HudKeys.Letter(HudKey.Menu)}: menu  ·  {HudKeys.Letter(HudKey.Bag)}: DataBag"));
      body.Slider(() => L.T("Augenhöhe anpassen", "Adjust eye height"), -0.5f, 0.5f, 0.05f, () => Now.HeightOffset, value => Change(() => Now.HeightOffset = value), value => (value > 0.001f ? "+" : "") + Mathf.RoundToInt(value * 100) + " cm");
      body.Button(Icon.Person, () => L.T("Neu ausrichten", "Recentre"), () => Ng.Rig.Recenter());

      var show = Page(2);
      Say(show, () => "Sprache / Language");
      show.Tabs(value => Change(() => Now.English = value == 1), () => "Deutsch", () => "English").ChosenIf = () => Now.English ? 1 : 0;
      var looks = show.Grid(2, Ui.Row);
      Switch(looks, () => L.T("Weniger Effekte", "Fewer effects"), () => Now.ReducedEffects, value => Now.ReducedEffects = value);
      Switch(looks, () => L.T("Verstecktes zeigen", "Show hidden"), () => Now.ShowHidden, value => Now.ShowHidden = value);
      Switch(looks, () => L.T("Größe von Ordnern messen", "Measure folder sizes"), () => Now.FoldersMeasured, value => Now.FoldersMeasured = value);
      Switch(looks, () => L.T("Kompakte Regale", "Compact shelves"), () => Now.DefaultView.Compact, value => Now.DefaultView = Now.DefaultView.With(compact: value));
      Say(show, () => L.T("Neue Räume gruppieren nach", "Group new rooms by"));
      show.Tabs(value => Change(() => Now.DefaultView = Now.DefaultView.With(group: (GroupBy)value)), () => Commands.Named(GroupBy.Letter), () => Commands.Named(GroupBy.Type), () => Commands.Named(GroupBy.Age), () => Commands.Named(GroupBy.None)).ChosenIf = () => (int)Now.DefaultView.Group;

      var sound = Page(3);
      var tones = sound.Grid(2, Ui.Row);
      Switch(tones, () => L.T("Klänge", "Sounds"), () => Now.Sounds, value => Now.Sounds = value);
      Switch(tones, () => L.T("Hintergrundklang", "Ambience"), () => Now.Ambience, value => Now.Ambience = value);
      sound.Slider(() => L.T("Lautstärke", "Volume"), 0, 1, 0.05f, () => Now.Volume, value => Change(() => {
        Now.Volume = value;
        Ng.Sound?.Play(Cue.Key);
      }), value => Mathf.RoundToInt(value * 100) + " %").EnabledIf = () => Now.Sounds || Now.Ambience;

      var program = Page(4);
      program.Button(Icon.Help, () => L.T("Einführung noch einmal zeigen", "Show the introduction again"), () => {
        Show(false);
        (Ng.Hud as Hud)?.ShowTutorial();
      });
      program.Button(Icon.Sort, () => L.T("Eigene Ansichten der Räume vergessen", "Forget the views of single rooms"), AskViews);
      program.Button(Icon.Reset, () => L.T("Einstellungen auf Vorgabe setzen", "Set everything back to default"), AskReset).Grave = true;
      program.Line();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var state = program.Text(() => Xr.Reason, Ui.Small, Look.Quiet);
      state.Lines = 3;
      state.ShownIf = () => Xr.Reason.Length > 0;
      var glasses = program.Button(Icon.Eye, () => L.T("Brille suchen", "Look for a headset"), () => Main.Run(Xr.Retry()));
      (glasses.ShownIf, glasses.EnabledIf) = (() => Ng.Rig.Desktop, () => Xr.State != XrState.Starting && !Simulation.Active);
#endif
      Say(program, () => $"NeuroGrid {Application.version}  ·  " + L.T("Gespeichert in ", "Kept in ") + Ng.Store.Folder);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Xr.Changed += board.Reread;
#endif
    }

    public void Dispose() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Xr.Changed -= board.Reread;
#endif
      board.Dispose();
    }

    public void Show(bool shown, int group = -1) {
      if (group >= 0) tabs.Chosen = group;
      if (shown) board.Show(Spot.Front);
      else board.Show(false);
    }

    /// <summary>Nothing to do in most frames: tells when the settings could not be written.</summary>
    public void Update() {
      if (told || !Shown || Ng.Store.Failure is not { } failure) return;
      told = true;
      Ng.Dialogs?.Notice(L.T("Die Einstellungen lassen sich nicht speichern: ", "The settings cannot be saved: ") + failure.Message, NoticeKind.Bad);
    }

    static void Change(Action change) {
      change();
      Ng.Store.Save();
    }

    Stack Page(int index) {
      var page = board.Body.Column();
      page.Height = Content;
      page.ShownIf = () => tabs.Chosen == index;
      page.Shown = index == 0;
      return page;
    }

    static Toggle Switch(Stack into, Func<string> words, Func<bool> get, Action<bool> set) {
      var toggle = into.Toggle(words, get, value => Change(() => set(value)));
      toggle.Size = 0.02f;
      return toggle;
    }

    static void Choice(Stack into, Func<string> words, Func<int> chosen, Action<int> choose, params Func<string>[] each) {
      var row = into.Row();
      row.Text(words, Ui.Small, Look.Quiet).Width = 0.17f;
      row.Tabs(choose, each).ChosenIf = chosen;
    }

    static void Say(Stack into, Func<string> words) => into.Text(words, Ui.Small, Look.Quiet).Lines = 3;

    static void AskViews() => Ng.Dialogs?.Ask(L.T("Ansichten vergessen?", "Forget views?"),
      L.T("Alle Räume werden wieder so gruppiert und sortiert, wie du es unter „Anzeige“ gewählt hast. Kisten bleiben, wo sie stehen.", "All rooms are grouped and sorted again as you chose under “Display”. Crates stay where they are."),
      new Answer(L.T("Vergessen", "Forget"), () => {
        Ng.Store.Memory.ForgetViews();
        if (!string.IsNullOrEmpty(Ng.Rooms?.Path)) Ng.Rooms.SetView(Now.DefaultView);
      }), new Answer(L.T("Abbrechen", "Cancel")));

    static void AskReset() => Ng.Dialogs?.Ask(L.T("Alle Einstellungen zurücksetzen?", "Reset all settings?"),
      L.T("Alles hier bekommt den Wert vom ersten Start. Sprache, Favoriten und Netzwerkordner bleiben.", "Everything here gets the value of the first start. Language, favourites and network folders stay."),
      new Answer(L.T("Zurücksetzen", "Reset"), () => {
        HudKeys.Choose(0);
        Ng.Store.ResetSettings();
      }, true), new Answer(L.T("Abbrechen", "Cancel")));
  }
}
