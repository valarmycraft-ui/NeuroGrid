using System;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Shows how everything works, one thing at a time, beside the user. Each step waits until they have really done it, and every step can be left out.
  /// Comes by itself at the first start only.
  /// </summary>
  sealed class Tutorial : IDisposable {
    const float Width = 0.56f, Angle = 37, Far = 1, Lower = 0.38f, PraiseSeconds = 1.3f, GoalFar = 1.7f, GoalNear = 0.65f, AsideDegrees = 80, AsideSeconds = 2;

    sealed class Lesson {
      public Icon Icon;
      public Func<string> Title, Text;
      /// <summary>Null for a page that only waits for the button.</summary>
      public Func<bool> Done;
      /// <summary>Only in a room, or only in the hub.</summary>
      public bool InRoom, InHub;
      /// <summary>Whether it makes sense at the moment. Asked for those that are due only.</summary>
      public Func<bool> Fits;
    }

    readonly Hud hud;
    readonly Board board;
    readonly Lesson[] lessons;
    readonly Label title, text, praise;
    readonly Progress progress;
    float well, aside;

    /// <summary>How many were shown before this one.</summary>
    int past;
    /// <summary>A circle on the floor to jump to.</summary>
    readonly MeshRenderer spot = Rig.Shape("Übungsziel", RigShapes.Plate(false), null, Look.Material("RigSpot"), 0);
    Vector3 goal;
    float goalAngle;
    string GoalSide => goalAngle == 0 ? L.T("vor dir", "before you") : goalAngle == 180 ? L.T("hinter dir", "behind you") : goalAngle > 0 ? L.T("rechts von dir", "to your right") : L.T("links von dir", "to your left");

    // How it was when the step began.
    string place = "";
    string meant;
    bool wheelSeen;
    int marked, carried, open;

    public bool Shown => board.Shown;
    public int Step { get; private set; }

    static bool Mouse => Ng.Rig.Desktop;
    static bool LeftHanded => Ng.Settings.LeftHanded;
    static string WheelKey => HudKeys.Letter(HudKey.Wheel);
    static string BackKey => HudKeys.Letter(HudKey.Back);
    static string Here => Ng.Rooms?.Path ?? "";

    public Tutorial(Hud hud) {
      this.hud = hud;
      lessons = new[] {
        new Lesson { Icon = Icon.Home, Title = () => L.T("Willkommen in NeuroGrid", "Welcome to NeuroGrid"),
          Text = () => L.T("Deine Ordner sind hier Räume. Kisten sind Unterordner, goldene Karten in den Regalen sind Dateien. Ich zeige dir in drei Minuten die wichtigsten Handgriffe.",
            "Your folders are rooms here. Crates are subfolders, golden cards on the shelves are files. In three minutes I show you what matters most.") },
        new Lesson { Icon = Icon.Person, Title = () => L.T("Bewegen", "Moving"),
          Text = () => Mouse ? L.T($"Halt die rechte Maustaste und zieh, um dich umzusehen. Dicht {GoalSide} am Boden leuchtet ein Kreis, sieh dafür nach unten. Geh mit W A S D dorthin.", $"Hold the right mouse button and drag to look around. Close {GoalSide} a circle glows on the floor, so look down. Walk there with W A S D.")
            : L.T($"Schieb einen Stick nach vorn, ziel auf den leuchtenden Kreis {GoalSide} am Boden und lass los. Zur Seite geschoben dreht der Stick dich.", $"Push a stick forward, aim at the glowing circle on the floor {GoalSide} and let go. Pushed aside the stick turns you."),
          Done = () => (Ng.Rig.Feet - goal).magnitude < GoalNear },
        new Lesson { Icon = Icon.Drive, Title = () => L.T("Einklinken", "Jacking in"), InHub = true,
          Text = () => Mouse ? L.T("Du bist im Matrix Hub, der Halle mit allen Laufwerken. Jedes Tor ist eins. Mit einem Doppelklick betrittst du es. Oder klick es einmal an und dann vorn auf „Einklinken“.", "You are in the Matrix Hub, the hall with all drives. Each gate is one. A double click enters it. Or click it once and then “Jack in” before you.")
            : L.T("Du bist im Matrix Hub, der Halle mit allen Laufwerken. Jedes Tor ist eins. Zeig darauf und drück zweimal den Trigger. Oder drück einmal und dann vorn auf „Einklinken“.", "You are in the Matrix Hub, the hall with all drives. Each gate is one. Point at it and pull the trigger twice. Or pull once and then press “Jack in” before you."),
          Done = () => Here.Length > 0 },
        new Lesson { Icon = Icon.Hand, Title = () => L.T("Etwas meinen", "Meaning something"), InRoom = true,
          Text = () => (Mouse ? L.T("Klick einmal auf eine Kiste oder Datei.", "Click once on a crate or file.") : L.T("Zeig auf eine Kiste oder Datei und drück einmal den Trigger.", "Point at a crate or file and pull the trigger once."))
            + L.T(" Jetzt ist sie gemeint. Mehr passiert dabei nie.", " Now it is the one you mean. That never does anything else."),
          Done = () => hud.Commands.Meant.Count > 0 && hud.Commands.Meant[0].Path != meant },
        new Lesson { Icon = Icon.Menu, Title = () => L.T("Das Aktionsrad", "The action wheel"),
          Text = () => Mouse ? L.T("Klick mit der rechten Maustaste oder drück die Leertaste. Das Rad zeigt, was du mit dem Gemeinten tun kannst.", "Click with the right mouse button or press space. The wheel shows what you can do with what you mean.")
            : L.T($"Zeig auf etwas und halt {WheelKey} gedrückt. Schieb den Stick zu einem Feld und lass {WheelKey} los. In der Mitte loslassen schließt das Rad wieder.", $"Point at something and hold {WheelKey}. Push the stick towards a field and let go of {WheelKey}. Letting go in the middle closes the wheel again."),
          Done = () => wheelSeen && !hud.WheelShown },
        new Lesson { Icon = Icon.Keyboard, Title = () => L.T("Das Menü", "The menu"),
          Text = () => Mouse ? L.T("Drück Tab. Hier steht alles, was du tun kannst, nach Themen geordnet. Tab schließt es wieder.", "Press Tab. Everything you can do is here, sorted by topic. Tab closes it again.")
            : L.T($"Sieh in die Fläche deiner {(LeftHanded ? "rechten" : "linken")} Hand oder drück {HudKeys.Letter(HudKey.Menu)}. Mit nur einer Hand: Nimm „Menü“ im Aktionsrad.", $"Look into the palm of your {(LeftHanded ? "right" : "left")} hand or press {HudKeys.Letter(HudKey.Menu)}. With one hand only: take “Menu” on the action wheel."),
          Done = () => hud.Shown },
        new Lesson { Icon = Icon.Crate, Title = () => L.T("In eine Kiste sehen", "Looking into a crate"), InRoom = true, Fits = () => Ng.Rooms?.Listing is { Folders: { Count: > 0 } },
          Text = () => Mouse ? L.T("Klick eine Kiste an und drück F6: Ihr Inhalt erscheint als Miniatur. Doppelt geklickt betrittst du sie.", "Click a crate and press F6: its content appears as a miniature. A double click enters it.")
            : L.T("Greif eine Kiste mit beiden Händen und zieh sie auf: Ihr Inhalt erscheint. Zieh noch einmal weiter, um sie zu betreten. Mit einer Hand: Zeig auf die Kiste und drück auf den Stick.",
              "Take a crate with both hands and pull it open: its content appears. Pull further once more to enter it. With one hand: point at the crate and press the stick."),
          Done = () => Here != place || Open > open },
        new Lesson { Icon = Icon.Select, Title = () => L.T("Markieren", "Marking"), InRoom = true, Fits = () => Ng.Rooms?.Listing is { } listing && listing.Folders.Count + listing.Files.Count > 0,
          Text = () => Mouse ? L.T("Drück Strg+M und klick an, was du zusammen meinst. Esc beendet das Markieren wieder. An den Dateien ändert sich dabei nichts.", "Press Ctrl+M and click everything you mean together. Esc ends marking again. Nothing happens to the files.")
            : L.T($"Nimm „Auswählen“ im Aktionsrad. Jetzt markiert der Trigger, und gehalten streicht er über mehrere. {BackKey} beendet das wieder. An den Dateien ändert sich dabei nichts.", $"Take “Select” on the action wheel. Now the trigger marks, and held down it sweeps over several. {BackKey} ends that again. Nothing happens to the files."),
          Done = () => Ng.Selection.Count > 0 && Ng.Selection.Count != marked && Ng.Rooms is { SelectMode: false } },
        new Lesson { Icon = Icon.Bag, Title = () => L.T("Kopieren und verschieben", "Copying and moving"), InRoom = true, Fits = () => Ng.Rooms?.Listing is { } listing && listing.Folders.Count + listing.Files.Count > 0,
          Text = () => Mouse ? L.T("Strg+C oder Strg+X legt Gemeintes in die DataBag, deine Ablage zum Kopieren und Verschieben. Dann geh in den Zielraum und drück Strg+V. Erst dort wird gefragt und kopiert.", "Ctrl+C or Ctrl+X puts what you mean into the DataBag, where you carry what you copy or move. Then go to the other room and press Ctrl+V. Only there you are asked and it is copied.")
            : L.T($"„Kopieren“ oder „Verschieben“ im Aktionsrad legt Gemeintes in die DataBag, deine Ablage. {HudKeys.Letter(HudKey.Bag)} zeigt sie. Im Zielraum nimm „Hier ablegen“. Erst dort wird gefragt und kopiert.", $"“Copy” or “Move” on the action wheel puts what you mean into the DataBag, which you carry along. {HudKeys.Letter(HudKey.Bag)} shows it. In the other room take “Put here”. Only there you are asked and it is copied."),
          Done = () => Ng.Bag.Count > carried },
        new Lesson { Icon = Icon.Undo, Title = () => L.T("Löschen und rückgängig", "Deleting and undoing"), InRoom = true,
          Text = () => Mouse ? L.T("Entf fragt nach und legt es in den Papierkorb. Strg+Z nimmt den letzten Schritt zurück. Endgültig gelöscht wird hier nie etwas.", "Del asks and moves it to the recycle bin. Ctrl+Z takes back the last step. Nothing is ever deleted for good here.")
            : L.T("„Löschen“ im Aktionsrad fragt nach und legt es in den Papierkorb. „Rückgängig“ steht im Menü unter „Mehr“. Endgültig gelöscht wird hier nie etwas.", "“Delete” on the action wheel asks and moves it to the recycle bin. “Undo” is in the menu under “More”. Nothing is ever deleted for good here.") },
        new Lesson { Icon = Icon.Up, Title = () => L.T("Hoch und zurück", "Up and back"), InRoom = true,
          Text = () => Mouse ? L.T("Die Rücktaste führt eine Ebene hoch, Alt und ← zurück. Unten in der Leiste steht dein Weg, jeder Teil lässt sich anklicken.", "Backspace leads one level up, Alt and ← back. The bar below shows your path, and you can click every part of it.")
            : L.T($"{BackKey} schließt, was offen ist, und führt sonst eine Ebene hoch. Die Menütaste bringt dich in den Matrix Hub. Oben im Menü steht dein Weg.", $"{BackKey} closes what is open, or else leads one level up. The menu button takes you to the Matrix Hub. Your path is at the top of the menu."),
          Done = WentUp },
      };
      board = new Board(() => L.T("Einführung", "Introduction") + $"  {past + 1}/{past + 1 + Left}", Width) { Icon = Icon.Help, Tint = Look.Violet, Level = 12 };
      board.Closed += Seen;
      board.Closed += () => spot.enabled = false;
      spot.enabled = false;
      title = board.Body.Text(() => lessons[Step].Title(), Ui.Big);
      text = board.Body.Text(() => lessons[Step].Text(), Ui.Size, Look.Of(Look.White, 0.92f));
      (text.Lines, text.Height) = (6, 0.16f);
      praise = board.Body.Text(() => well > 0 ? L.T("Geschafft!", "Well done!") : lessons[Step].Done != null ? L.T("Probier es aus.", "Try it.") : "", Ui.Size, Look.Quiet);
      progress = board.Body.Progress(0.01f);
      var row = board.Body.Row();
      var language = row.Button(Icon.None, () => L.English ? "Deutsch" : "English", () => {
        Ng.Settings.English = !Ng.Settings.English;
        Ng.Store.Save();
      });
      language.ShownIf = () => Step == 0;
      row.Button(Icon.None, () => L.T("Überspringen", "Skip all"), () => Show(false)).ShownIf = () => Left > 0;
      row.Button(Icon.Right, () => Step == 0 ? L.T("Los", "Start") : Left == 0 ? L.T("Fertig", "Finish") : L.T("Weiter", "Next"), Next);
    }

    public void Dispose() {
      board.Dispose();
      if (spot != null) UnityEngine.Object.Destroy(spot.gameObject);
    }

    bool Fits(Lesson lesson) => (!lesson.InHub || Here.Length == 0) && (!lesson.InRoom || Here.Length > 0) && (lesson.Fits?.Invoke() ?? true);
    /// <summary>How many are to come. Those for rooms count while the way into one is still ahead.</summary>
    int Left {
      get {
        var (left, enters) = (0, Here.Length > 0);
        for (var i = 0; i < lessons.Length; i++) {
          enters |= lessons[i].InHub && i >= Step;
          if (i > Step && (lessons[i].InHub ? Here.Length == 0 : !lessons[i].InRoom || enters)) left++;
        }
        return left;
      }
    }

    /// <summary>The buttons have other names now.</summary>
    internal void Reread() => board.Reread();

    /// <summary>How many miniatures there are, whoever opened them.</summary>
    static int Open {
      get {
        var (count, all) = (0, Ng.Pointing.All);
        for (var i = 0; i < all.Count; i++) if (all[i] is Crate { IsOpen: true }) count++;
        return count;
      }
    }

    public void Show(bool shown) {
      if (!shown) {
        if (!board.Shown) return;
        board.Show(false);
        spot.enabled = false;
        Seen();
        return;
      }
      hud.CloseAll();
      past = -1;
      Begin(0);
      board.Show(true);
      Place();
      Ng.Sound?.Play(Cue.Open, board.At.position);
    }

    /// <summary>The way into another crate does not count, but from there it goes on.</summary>
    bool WentUp() {
      if (Here == place) return false;
      if (Here.Length == 0 || Paths.IsInside(place, Here)) return true;
      place = Here;
      return false;
    }

    /// <summary>To the side where this board stands. Straight ahead in the hub is the desk, and beyond it the crates would be behind the user.</summary>
    void FindGoal() {
      var feet = Ng.Rig.Feet;
      var side = LeftHanded ? -1 : 1;
      goal = feet;
      foreach (var angle in new[] { 70 * side, -70 * side, 0, 110 * side, -110 * side, 180 }) {
        goal = feet + Quaternion.Euler(0, Ng.Rig.Yaw + angle, 0) * Vector3.forward * GoalFar;
        goalAngle = angle;
        if (Ng.Rig.Walkable?.Invoke(goal) ?? true) break;
      }
      spot.transform.SetPositionAndRotation(goal + Vector3.up * 0.01f, Quaternion.identity);
      spot.transform.localScale = Vector3.one * 0.7f;
      spot.sharedMaterial.SetVector("_Line", Look.Linear(Look.Gold));
      spot.sharedMaterial.SetFloat("_Bad", 0);
    }

    static void Seen() {
      if (Ng.Settings.TutorialDone) return;
      Ng.Settings.TutorialDone = true;
      Ng.Store.Save();
    }

    /// <summary>On the side of the pointing hand, as the HUD stands on the other one.</summary>
    void Place() {
      if (Mouse) {
        Ui.Place(board, LeftHanded ? Spot.Left : Spot.Right);
        return;
      }
      var eye = Look.Eye.position;
      board.At.SetParent(Ng.Rig.Room, true);
      var at = eye + Quaternion.Euler(0, Ng.Rig.Yaw + (LeftHanded ? -Angle : Angle), 0) * Vector3.forward * Far + Vector3.down * Lower;
      board.At.SetPositionAndRotation(at, Quaternion.LookRotation(at - eye, Vector3.up));
    }

    void Begin(int step) {
      Step = step;
      past++;
      if (step == 1) FindGoal();
      well = 0;
      (place, wheelSeen, marked, carried, open) = (Here, false, Ng.Selection.Count, Ng.Bag.Count, Open);
      meant = hud.Commands.Meant.Count > 0 ? hud.Commands.Meant[0].Path : null;
      var lesson = lessons[step];
      (title.Icon, title.IconColor) = (lesson.Icon, Look.Violet);
      praise.Color = Look.Quiet;
      progress.Value = past / (float)(past + 1 + Left);
      spot.enabled = step == 1;
      board.Reread();
      board.Rest();
    }

    void Next() {
      for (var step = Step + 1; step < lessons.Length; step++) {
        if (!Fits(lessons[step])) continue;
        Begin(step);
        return;
      }
      Show(false);
      Ng.Dialogs?.Notice(Mouse ? L.T("Das war’s. Mit F1 siehst du das hier wieder.", "That’s it. F1 shows this again.") : L.T("Das war’s. Unter „Mehr“ im Menü siehst du das hier wieder.", "That’s it. You find this again under “More” in the menu."), NoticeKind.Good);
    }

    public void Update(float dt) {
      if (!Shown || Ng.Rig.Fading) return;
      Follow(dt);
      if (well > 0) {
        if ((well -= dt) <= 0) Next();
        return;
      }
      if (Step == 1 && Here != place) {
        place = Here;
        FindGoal();
        board.Reread();
      }
      wheelSeen |= hud.WheelShown;
      if (!(lessons[Step].Done?.Invoke() ?? false)) return;
      well = PraiseSeconds;
      praise.Color = Look.Green;
      praise.Reread();
      progress.Value = (past + 1) / (float)(past + 1 + Left);
      spot.enabled = false;
      Ng.Sound?.Play(Cue.Done, board.At.position);
    }

    /// <summary>On a screen looking around takes it out of the picture, in VR the user may have turned round.</summary>
    void Follow(float dt) {
      var away = Mouse ? !InPicture(-1) || !InPicture(1) : Vector3.Angle(Ng.Rig.Head.forward, board.At.position - Ng.Rig.Head.position) > AsideDegrees;
      aside = away || (board.At.position - Ng.Rig.Head.position).magnitude > 2 ? aside + dt : 0;
      if (aside < AsideSeconds) return;
      aside = 0;
      Place();
    }

    /// <summary>Whether its left (-1) or right (1) edge can be seen, so that the text can be read.</summary>
    bool InPicture(int edge) {
      var at = Ng.Rig.Camera.WorldToViewportPoint(board.At.TransformPoint(new Vector3(edge * Width / 2, 0, 0)));
      return at.z > 0 && at.x > -0.02f && at.x < 1.02f;
    }
  }
}
