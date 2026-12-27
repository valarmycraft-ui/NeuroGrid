using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NeuroGrid.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NeuroGrid.App {
  /// <summary>
  /// The list of everything the user can do, with what it is called, when it is possible and why not, and which key does it. What changes files goes
  /// through Ng.Transfers or asks for a name first. Commands work on what is meant at the moment they are run, not on what was meant when they were shown.
  /// </summary>
  public sealed partial class Commands : IDisposable {
    const float LookSeconds = 0.2f;
    /// <summary>From here on marking asks first.</summary>
    const int Many = 200;

    static readonly IReadOnlyList<Entry> nothing = Array.Empty<Entry>();

    readonly List<Command> all = new List<Command>();
    readonly Dictionary<string, Command> byId = new Dictionary<string, Command>();
    readonly Hud hud;
    float wait;
    bool english, stale = true;

    // What the user has before them, as of the last look.
    /// <summary>What is meant: one that was pointed out beside the marked ones, or else the marked ones, or else the one last pointed out.</summary>
    public IReadOnlyList<Entry> Meant { get; private set; } = nothing;
    /// <summary>The only one that is meant, or null.</summary>
    public Entry One { get; private set; }
    /// <summary>Folder of the room, "" in the hub.</summary>
    public string Path { get; private set; } = "";
    public int Folders { get; private set; }
    public int Files { get; private set; }
    public bool Undoing => (undoLabel ?? "").Length > 0;
    bool InRoom => Path.Length > 0;
    string undoLabel;

    /// <summary>Something about the commands or what is meant changed. Not raised otherwise, so texts can wait for it.</summary>
    public event Action Changed;
    public IReadOnlyList<Command> All => all;
    public Command this[string id] => byId[id];

    public Commands(Hud hud) {
      this.hud = hud;
      AddMeant();
      AddRoom();
      AddView();
      AddWays();
      AddProgram();
      Ng.Jobs.Changed += JobsChanged;
      Ng.Selection.Changed += SelectionChanged;
      Ng.Bag.Changed += Touch;
      Ng.Store.Changed += StoreChanged;
      if (Ng.Rooms != null) Ng.Rooms.Changed += RoomChanged;
      Simulation.On("command", line => Run((string)line["id"]));
      Simulation.Report("about", () => new JArray(Meant.Take(50).Select(entry => entry.Name)));
      Simulation.Report("commands", () => {
        Look();
        return new JObject(all.Select(command => new JProperty(command.Id, command.Possible ? command.Title : command.Title + " – " + command.Problem)));
      });
    }

    public void Dispose() {
      Ng.Jobs.Changed -= JobsChanged;
      Ng.Selection.Changed -= SelectionChanged;
      Ng.Bag.Changed -= Touch;
      Ng.Store.Changed -= StoreChanged;
      if (Ng.Rooms != null) Ng.Rooms.Changed -= RoomChanged;
    }

    /// <summary>Looks again with the next frame.</summary>
    public void Touch() => stale = true;

    // --- The list ---

    Command Add(string id, Icon icon, Func<string> title, Func<string> why, Action run, string keys = null) => Add(id, () => icon, title, why, run, keys);
    Command Add(string id, Func<Icon> icon, Func<string> title, Func<string> why, Action run, string keys = null) {
      var command = new Command(id, icon, title, why ?? (() => ""), run);
      if (keys != null) command.Keys = Array.ConvertAll(keys.Split(' '), each => new Hotkey(each));
      all.Add(command);
      byId.Add(id, command);
      return command;
    }

    static bool ByMouse => Ng.Rig is { Desktop: true };

    // Reasons, in the order in which they help the most.
    string NotInHub() => InRoom ? "" : L.T("Dafür musst du erst einen Host betreten.", "Enter a host first.");
    string NeedsSome() => Meant.Count > 0 ? "" : ByMouse ? L.T("Klick zuerst auf eine Kiste oder Datei.", "Click on a crate or file first.")
      : L.T("Zeig zuerst auf eine Kiste oder Datei und drück den Trigger.", "Point at a crate or file first and pull the trigger.");
    string NeedsOne() => Meant.Count == 0 ? NeedsSome() : One == null ? L.T("Das geht nur mit einem einzelnen Eintrag.", "This works with a single entry only.") : "";
    string NeedsFolder() => NeedsOne() is { Length: > 0 } problem ? problem : One.IsFolder ? "" : L.T("Das geht nur mit Kisten, nicht mit Dateien.", "This works with crates only, not with files.");
    string NeedsFile() => NeedsOne() is { Length: > 0 } problem ? problem : !One.IsFolder ? "" : L.T("Das geht nur mit Dateien, nicht mit Kisten.", "This works with files only, not with crates.");
    string NeedsRoomFor() => NotInHub() is { Length: > 0 } problem ? problem : NeedsSome();
    static string Missing(object part) => part != null ? "" : L.T("Dieser Teil von NeuroGrid läuft gerade nicht.", "This part of NeuroGrid is not running.");
    static string Either(string first, string second) => first.Length > 0 ? first : second;

    void AddMeant() {
      var open = Add("open", () => One == null || One.IsFolder ? Icon.FolderOpen : IsZip(One) ? Icon.Archive : Icon.Eye,
        () => One is { IsFolder: true } && !InRoom ? L.T("Einklinken", "Jack in") : One == null || One.IsFolder ? L.T("Betreten", "Enter") : IsZip(One) ? L.T("Archiv öffnen", "Open archive") : L.T("Ansehen", "View"), NeedsOne, () => {
          // The hub knows which drives are ready, and says so.
          if (!InRoom && Ng.Hub?.Meant == One) Ng.Hub.Enter();
          else if (One.IsFolder) Ng.Rooms.Enter(One.Path);
          else if (IsZip(One) && Ng.Archive != null) Ng.Archive.Open(One);
          else Ng.Inspect?.Inspect(One);
        }, "enter");
      open.About = () => One == null || One.IsFolder ? L.T("Betritt die Kiste.", "Enters the crate.") : IsZip(One) ? L.T("Zeigt, was im Archiv ist.", "Shows what is in the archive.") : L.T("Zeigt die Datei hier in NeuroGrid.", "Shows the file here in NeuroGrid.");
      open.Leaves = true;

      Add("inspect", Icon.Info, () => L.T("Eigenschaften", "Properties"), () => Either(NeedsOne(), Missing(Ng.Inspect)), () => {
        // For an archive, "view" already shows what is in it.
        if (Ng.Inspect is Inspect panel) panel.Open(One);
        else Ng.Inspect.Inspect(One);
      }, "i").Leaves = true;
      this["inspect"].About = () => L.T("Zeigt Eigenschaften und Vorschau.", "Shows properties and a preview.");

      var copy = Add("copy", Icon.Copy, () => L.T("Kopieren", "Copy"), () => Either(NeedsRoomFor(), Missing(Ng.Transfers)), () => Ng.Transfers.Collect(Meant.ToArray(), Intent.Copy), "ctrl+c");
      copy.About = () => L.T("Legt es zum Kopieren in die DataBag, deine Ablage für unterwegs.", "Puts it into the DataBag, which you carry along, for copying.");
      var move = Add("move", Icon.Move, () => L.T("Verschieben", "Move"), () => Either(NeedsRoomFor(), Missing(Ng.Transfers)), () => Ng.Transfers.Collect(Meant.ToArray(), Intent.Move), "ctrl+x");
      move.About = () => L.T("Legt es zum Verschieben in die DataBag, deine Ablage für unterwegs.", "Puts it into the DataBag, which you carry along, for moving.");

      Add("rename", Icon.Rename, () => L.T("Umbenennen", "Rename"), () => Either(NotInHub(), NeedsOne()), Rename, "f2").About = () => L.T("Fragt nach einem neuen Namen.", "Asks for a new name.");

      var trash = Add("trash", Icon.Trash, () => L.T("In den Papierkorb", "To the recycle bin"), () => Either(NeedsRoomFor(), Missing(Ng.Transfers)), () => Ng.Transfers.Trash(Meant.ToArray()), "del");
      (trash.Short, trash.Grave) = (() => L.T("Löschen", "Delete"), true);
      trash.About = () => L.T("Fragt nach und legt es in den Papierkorb.", "Asks, then moves it to the recycle bin.");

      var miniature = Add("miniature", Icon.Crate, () => HasMiniature ? L.T("Miniatur schließen", "Close miniature") : L.T("Miniatur öffnen", "Open miniature"),
        () => Either(NotInHub(), Either(NeedsFolder(), Missing(Ng.Crates))), () => {
          if (HasMiniature) Ng.Crates.CloseMiniature(One.Path);
          else {
            // It may be in a section of crates that is not shown.
            if (Ng.Crates.PlaceOf(One.Path) == null) Ng.Rooms.PointOut(One.Path);
            Ng.Crates.OpenMiniature(One.Path);
          }
        }, "f6");
      (miniature.Short, miniature.OnIf) = (() => L.T("Miniatur", "Miniature"), () => HasMiniature);
      miniature.About = () => HasMiniature ? L.T("Schließt den Blick in die Kiste.", "Closes the look into the crate.") : L.T("Zeigt, was in der Kiste ist, ohne sie zu betreten.", "Shows what is in the crate without entering it.");

      var favorite = Add("favorite", () => IsFavorite ? Icon.StarFull : Icon.Star, () => IsFavorite ? L.T("Kein Favorit mehr", "Remove favourite") : L.T("Zu Favoriten", "Add to favourites"),
        () => FavoritePath == null ? Either(NotInHub(), L.T("Das geht nur mit einem einzelnen Eintrag.", "This works with a single entry only.")) : "", () => ToggleFavorite(FavoritePath), "ctrl+d");
      (favorite.Short, favorite.OnIf) = (() => L.T("Favorit", "Favourite"), () => IsFavorite);
      favorite.About = () => Meant.Count == 0 && InRoom ? L.T("Merkt sich diesen Raum für die Orte im Menü.", "Keeps this room for the places in the menu.") : L.T("Merkt es sich für die Orte im Menü.", "Keeps it for the places in the menu.");

      var pack = Add("pack", Icon.Archive, () => L.T("Als ZIP packen", "Pack as ZIP"), () => Either(NeedsRoomFor(), Missing(Ng.Archive)), () => {
        packing = (Path, Meant);
        Ng.Archive.Pack(Meant.ToArray(), Path);
      });
      (pack.Short, pack.About) = (() => L.T("Packen", "Pack"), () => L.T("Packt es in ein neues ZIP-Archiv in diesem Raum.", "Packs it into a new ZIP archive in this room."));
      var unpack = Add("unpack", Icon.Unzip, () => L.T("Entpacken", "Unpack"), () => Either(NeedsFile(), IsZip(One) ? Missing(Ng.Archive) : L.T("Das ist kein ZIP-Archiv.", "This is not a ZIP archive.")), () => Ng.Archive.Open(One));
      (unpack.About, unpack.Leaves) = (() => L.T("Zeigt den Inhalt und entpackt ihn in einen neuen Ordner.", "Shows the content and unpacks it into a new folder."), true);

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var windows = Add("windows", Icon.Program, () => L.T("Mit Windows-Programm öffnen", "Open with Windows program"), NeedsFile, () => OpenInWindows(One), "ctrl+enter");
      (windows.Short, windows.About) = (() => L.T("In Windows", "In Windows"), () => L.T("Öffnet es mit seinem Programm auf dem PC-Bildschirm.", "Opens it with its program on the PC screen."));
#else
      var windows = Add("windows", Icon.Program, () => L.T("Mit Standardprogramm öffnen", "Open with default program"), NeedsFile, () => OpenInWindows(One), "ctrl+enter");
      (windows.Short, windows.About) = (() => L.T("Öffnen", "Open"), () => L.T("Öffnet es mit seinem Standardprogramm.", "Opens it with its default program."));
#endif

      var into = Add("placeInto", Icon.Paste, () => L.T("In die Kiste ablegen", "Put into the crate"), () => Either(NeedsFolder(), Either(BagEmpty(), Missing(Ng.Transfers))), () => Ng.Transfers.Place(One.Path));
      (into.Short, into.About) = (() => L.T("In die Kiste", "Into crate"), () => L.T("Legt den Inhalt der DataBag in die Kiste. Fragt vorher nach.", "Puts what is in the DataBag into the crate. Asks first."));

      Add("mark", () => IsMarked ? Icon.Deselect : Icon.Select, () => IsMarked ? L.T("Nicht mehr markieren", "Unmark") : L.T("Markieren", "Mark"), () => Either(NotInHub(), NeedsOne()), () => Ng.Selection.Toggle(One), "m");
      this["mark"].OnIf = () => IsMarked;
      this["mark"].About = () => L.T("Markiert es für DataSelect. An der Datei ändert sich nichts.", "Marks it for DataSelect. Nothing changes about the file.");

      Add("resetCrate", Icon.Reset, () => L.T("Kiste zurücksetzen", "Reset crate"), () => Either(NotInHub(), NeedsFolder()), () => Ng.Rooms.ResetCrate(One.Path));
      this["resetCrate"].Short = () => L.T("Zurücksetzen", "Reset");
      this["resetCrate"].About = () => L.T("Schließt die Kiste und stellt sie an ihren Platz.", "Closes the crate and puts it back in its place.");
    }

    void AddRoom() {
      var place = Add("place", Icon.Paste, () => L.T("Hier ablegen", "Put here"), () => Either(NotInHub(), Either(BagEmpty(), Missing(Ng.Transfers))), () => Ng.Transfers.Place(Path), "ctrl+v");
      place.About = () => L.T("Legt den Inhalt der DataBag in diesen Raum. Fragt vorher nach.", "Puts what is in the DataBag into this room. Asks first.");
      Add("newFolder", Icon.FolderPlus, () => L.T("Neue Kiste", "New crate"), NotInHub, () => Create(true), "ctrl+shift+n").About = () => L.T("Legt hier einen neuen Ordner an.", "Makes a new folder here.");
      Add("newText", Icon.Text, () => L.T("Neue Textdatei", "New text file"), NotInHub, () => Create(false)).About = () => L.T("Legt hier eine leere Textdatei an.", "Makes an empty text file here.");
      this["newText"].Short = () => L.T("Neuer Text", "New text");

      var mode = Add("selectMode", Icon.Select, () => L.T("Auswahlmodus", "Selection mode"), NotInHub, () => Ng.Rooms.SelectMode = !Ng.Rooms.SelectMode, "ctrl+m");
      mode.Short = () => L.T("Auswählen", "Select");
      mode.OnIf = () => Ng.Rooms is { SelectMode: true };
      mode.About = () => ByMouse ? L.T("Jeder Klick markiert. Mit gedrückter Taste über mehrere streichen.", "Every click marks. Hold the button to sweep over several.") : L.T("Der Trigger markiert. Gehalten streicht er über mehrere.", "The trigger marks. Hold it to sweep over several.");
      Add("selectAll", Icon.SelectAll, () => L.T("Alles markieren", "Mark everything"), () => Either(NotInHub(), RoomEmpty()), () => MarkAll(false), "ctrl+a").Short = () => L.T("Alles", "All");
      this["selectAll"].About = () => L.T("Markiert alles in diesem Raum, auch was gerade nicht zu sehen ist.", "Marks everything in this room, also what is not in sight.");
      Add("invert", Icon.Sort, () => L.T("Auswahl umkehren", "Invert selection"), () => Either(NotInHub(), RoomEmpty()), () => MarkAll(true), "ctrl+i").Short = () => L.T("Umkehren", "Invert");
      this["invert"].About = () => L.T("Markiert genau das, was jetzt nicht markiert ist.", "Marks exactly what is not marked now.");
      Add("selectNone", Icon.Deselect, () => L.T("Auswahl aufheben", "Clear selection"), () => Ng.Selection.Count > 0 ? "" : L.T("Es ist nichts markiert.", "Nothing is marked."), () => Ng.Selection.Clear(), "ctrl+shift+a").Short = () => L.T("Aufheben", "Clear");
      this["selectNone"].About = () => L.T("Nimmt nur die Markierungen weg.", "Only takes the marks away.");

      Add("search", Icon.Search, () => "DataScan", () => Missing(Ng.Scan), () => Toggle(Ng.Scan), "ctrl+f f3").Leaves = true;
      this["search"].About = () => L.T("Suche: findet Dateien und Ordner.", "Search: finds files and folders.");
    }

    void AddView() {
      AddViewOf("", NotInHub, () => InRoom ? Ng.Rooms.View : null, SetView);
      // The same for the crate that is meant, whose sign tells how it is sorted inside.
      AddViewOf("crate", () => Either(NotInHub(), NeedsFolder()), () => InRoom && One is { IsFolder: true } ? Ng.Store.ViewOf(One.Path) : null, SetCrateView);

      var overview = Add("overview", Icon.Shelf, () => L.T("Regalübersicht", "Shelf overview"), () => Either(NotInHub(), Missing(Ng.Overview)), () => Toggle(Ng.Overview), "f7");
      (overview.Short, overview.OnIf, overview.About) = (() => L.T("Regale", "Shelves"), () => Shows(Ng.Overview), () => L.T("Springt direkt zu einem Buchstaben oder Abschnitt.", "Goes straight to a letter or section."));
      var atlas = Add("atlas", Icon.Atlas, () => L.T("Spatial Atlas", "Spatial Atlas"), () => Missing(Ng.Atlas), () => Toggle(Ng.Atlas), "f4");
      (atlas.Short, atlas.OnIf, atlas.About) = (() => "Atlas", () => Shows(Ng.Atlas), () => L.T("Karte der Ordner über und unter dir.", "Map of the folders above and below you."));
      Add("hidden", () => Ng.Settings.ShowHidden ? Icon.Eye : Icon.EyeOff, () => L.T("Verstecktes zeigen", "Show hidden"), null, () => {
        Ng.Settings.ShowHidden = !Ng.Settings.ShowHidden;
        Ng.Store.Save();
      }, "ctrl+h").OnIf = () => Ng.Settings.ShowHidden;
      this["hidden"].Short = () => L.T("Verstecktes", "Hidden");
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      this["hidden"].About = () => L.T("Zeigt auch, was Windows versteckt.", "Also shows what Windows hides.");
#else
      this["hidden"].About = () => L.T("Zeigt auch versteckte Einträge (mit Punkt am Anfang).", "Also shows hidden entries (starting with a dot).");
#endif

      Add("resetRoom", Icon.Reset, () => L.T("Raum zurücksetzen", "Reset room"), NotInHub, () => Ng.Rooms.ResetRoom()).Short = () => L.T("Zurücksetzen", "Reset room");
      this["resetRoom"].About = () => L.T("Schließt Miniaturen und stellt alle Kisten an ihren Platz.", "Closes miniatures and puts all crates back in their places.");
      Add("undoReset", Icon.Undo, () => Ng.Rooms?.UndoResetElsewhere is { } other ? L.T($"„{other}“: Zurücksetzen widerrufen", $"“{other}”: undo the reset") : L.T("Zurücksetzen widerrufen", "Undo the reset"), () => Ng.Rooms is { CanUndoReset: true } ? "" : L.T("Hier wurde nichts zurückgesetzt.", "Nothing was reset here."), () => Ng.Rooms.UndoReset()).Short = () => L.T("Widerrufen", "Undo reset");
      this["undoReset"].About = () => L.T("Stellt die Kisten wieder so hin, wie sie vor dem Zurücksetzen standen.", "Puts the crates back to where they were before the reset.");
      Add("resetAll", Icon.Reset, () => L.T("Alle Räume zurücksetzen", "Reset all rooms"), null, ResetAll).Grave = true;
      this["resetAll"].Short = () => L.T("Alle Räume", "All rooms");
      this["resetAll"].About = () => L.T("Vergisst verschobene Kisten und Miniaturen in allen Räumen. Fragt nach.", "Forgets moved crates and miniatures in all rooms. Asks first.");
    }

    void AddViewOf(string what, Func<string> why, Func<View> now, Action<Func<View, View>> set) {
      foreach (GroupBy group in Enum.GetValues(typeof(GroupBy))) {
        Add(what + "group" + group, Icon.Group, () => Named(group), why, () => set(view => view.With(group: group))).OnIf = () => now()?.Group == group;
      }
      foreach (SortBy sort in Enum.GetValues(typeof(SortBy))) {
        Add(what + "sort" + sort, Icon.Sort, () => Named(sort), why, () => set(view => view.With(sort: sort))).OnIf = () => now()?.Sort == sort;
      }
      bool Falls() => now() is { Descending: true };
      var descending = Add(what + "descending", () => Falls() ? Icon.Fall : Icon.Rise, () => Falls() ? L.T("Absteigend", "Descending") : L.T("Aufsteigend", "Ascending"), why, () => set(view => view.With(descending: !view.Descending)));
      (descending.OnIf, descending.About) = (Falls, () => L.T("Kehrt die Reihenfolge in den Gruppen um.", "Turns the order within the groups around."));
      var compact = Add(what + "compact", Icon.Compact, () => L.T("Kompakt", "Compact"), why, () => set(view => view.With(compact: !view.Compact)));
      (compact.OnIf, compact.About) = (() => now() is { Compact: true }, () => L.T("Mehr und kleinere Dateien je Regal.", "More and smaller files per shelf."));
    }

    public static string Named(GroupBy group) => group switch {
      GroupBy.Letter => L.T("Buchstabe", "Letter"), GroupBy.Type => L.T("Art", "Type"), GroupBy.None => L.T("Ohne", "None"), _ => L.T("Alter", "Age"),
    };
    public static string Named(SortBy sort) => sort == SortBy.Type ? L.T("Art", "Type") : View.Name(sort);

    void AddWays() {
      Add("up", Icon.Up, () => L.T("Hoch", "Up"), () => InRoom ? "" : L.T("Höher als der Matrix Hub geht es nicht.", "The Matrix Hub is the top."), () => Ng.Rooms.Up(), "back alt+up").About = () => L.T("Zum Ordner darüber.", "To the folder above.");
      Add("back", Icon.Back, () => L.T("Zurück", "Back"), () => Ng.Rooms is { CanBack: true } ? "" : L.T("Du warst vorher noch nirgends.", "You have not been anywhere before."), () => Ng.Rooms.Back(), "alt+left").About = () => L.T("Dorthin, wo du vorher warst.", "To where you were before.");
      Add("forward", Icon.Right, () => L.T("Vor", "Forward"), () => Ng.Rooms is { CanForward: true } ? "" : L.T("Du bist am Ende deines Weges.", "You are at the end of your way."), () => Ng.Rooms.Forward(), "alt+right").About = () => L.T("Wieder dorthin, von wo du zurückgegangen bist.", "To where you went back from.");
      Add("hub", Icon.Home, () => "Matrix Hub", () => InRoom ? "" : L.T("Du bist schon im Matrix Hub.", "You are in the Matrix Hub already."), () => Ng.Rooms.EnterHub(), "alt+home").About = () => L.T("Die Halle mit allen Laufwerken und Netzwerkordnern.", "The hall with all drives and network folders.");
      Add("refresh", Icon.Refresh, () => L.T("Aktualisieren", "Refresh"), null, () => Ng.Rooms?.Refresh(), "f5").Short = () => L.T("Neu laden", "Refresh");
      this["refresh"].About = () => L.T("Liest diesen Ort neu ein.", "Reads this place again.");
      Add("cancel", Icon.Cross, () => L.T("Abbrechen", "Cancel"), () => Loads ? "" : L.T("Es wird gerade nichts geladen.", "Nothing is being loaded."), StopLoading).About = () => L.T("Bleibt hier und lädt nicht weiter.", "Stays here and stops loading.");
      var keep = Add("keepRoom", () => InRoom && Ng.Settings.IsFavorite(Path) ? Icon.StarFull : Icon.Star, () => InRoom && Ng.Settings.IsFavorite(Path) ? L.T("Raum ist Favorit", "Room is a favourite") : L.T("Raum merken", "Keep this room"), NotInHub, () => ToggleFavorite(Path));
      (keep.OnIf, keep.About) = (() => InRoom && Ng.Settings.IsFavorite(Path), () => L.T("Merkt sich diesen Raum oder vergisst ihn wieder.", "Keeps this room or forgets it again."));
      Add("goto", Icon.Keyboard, () => L.T("Pfad eingeben", "Enter a path"), null, EnterPath, "ctrl+l").About = () => L.T("Springt zu einem Ordner, dessen Pfad du kennst.", "Goes to a folder whose path you know.");
    }

    void AddProgram() {
      Add("undo", Icon.Undo, () => Undoing ? undoLabel : L.T("Rückgängig", "Undo"), () => Undoing ? Missing(Ng.Transfers) : L.T("Es gibt nichts rückgängig zu machen.", "There is nothing to undo."), () => Ng.Transfers.Undo(), "ctrl+z").Short = () => L.T("Rückgängig", "Undo");
      this["undo"].About = () => Undoing ? undoLabel : "";
      Add("bag", Icon.Bag, () => "DataBag", () => Missing(Ng.BagView), () => Toggle(Ng.BagView), "f9").OnIf = () => Shows(Ng.BagView);
      this["bag"].About = () => L.T("Ablage zum Kopieren und Verschieben: zeigt, was du dabei hast.", "What you carry along to copy or move.");
      Add("flow", Icon.Flow, () => "DataFlow", () => Missing(Ng.Flow), () => Toggle(Ng.Flow), "f8").OnIf = () => Shows(Ng.Flow);
      this["flow"].About = () => L.T("Laufende Aufträge und was in dieser Sitzung geschah.", "Running jobs and what happened in this session.");
      Add("recycler", Icon.Trash, () => L.T("Papierkorb", "Recycle bin"), () => Missing(Ng.Recycler), () => Toggle(Ng.Recycler)).Leaves = true;
      this["recycler"].About = () => L.T("DataRecycler: Gelöschtes ansehen und wiederherstellen.", "DataRecycler: see what was deleted and restore it.");
      Add("storage", Icon.Storage, () => L.T("Speicheranalyse", "Storage analysis"), () => Missing(Ng.Storage), () => Toggle(Ng.Storage)).Leaves = true;
      (this["storage"].Short, this["storage"].About) = (() => L.T("Speicher", "Storage"), () => L.T("Zeigt, was hier am meisten Platz braucht.", "Shows what needs the most space here."));
      Add("settings", Icon.Gear, () => L.T("Einstellungen", "Settings"), null, () => hud.ShowSettings(), "f10").Leaves = true;
      this["settings"].About = () => L.T("Bewegung, Körper, Anzeige und Ton.", "Movement, body, display and sound.");
      Add("help", Icon.Help, () => L.T("Einführung", "Introduction"), null, () => hud.ShowTutorial(), "f1").Leaves = true;
      this["help"].About = () => L.T("Zeigt dir die Handgriffe Schritt für Schritt.", "Shows you how everything works, step by step.");
      Add("recenter", Icon.Person, () => L.T("Neu ausrichten", "Recentre"), null, () => Ng.Rig.Recenter()).About = () => L.T("Bringt dich zurück an den Eingang des Raums.", "Brings you back to the entrance of the room.");
      Add("wheel", Icon.Hand, () => L.T("Aktionsrad", "Action wheel"), null, () => hud.OpenWheel(Hud.Pointing)).About = () => L.T("Öffnet das Rad mit dem, was gerade am nützlichsten ist.", "Opens the wheel with what is most useful right now.");
      this["wheel"].Leaves = true;
      Add("menu", Icon.Menu, () => L.T("Menü", "Menu"), null, () => hud.Show(!hud.Shown), "tab").About = () => L.T("Alles, was du tun kannst, als Tafel.", "Everything you can do, on a board.");
      Add("quit", Icon.Power, () => "Jack Out", null, () => {
        if (Ng.Hub != null) Ng.Hub.JackOut();
        else Main.Quit();
      }).Grave = true;
      this["quit"].About = () => L.T("Beendet NeuroGrid. Fragt vorher nach.", "Ends NeuroGrid. Asks first.");
    }

    // --- When and what ---

    static bool IsZip(Entry entry) => entry is { IsFolder: false } && string.Equals(Kinds.Extension(entry.Name), "zip", StringComparison.OrdinalIgnoreCase);
    static bool Shows(IPart part) => part is { Shown: true };
    static void Toggle(IPart part) => part?.Show(!part.Shown);
    string BagEmpty() => Ng.Bag.Count > 0 ? "" : L.T("Die DataBag ist leer. Leg erst etwas hinein.", "The DataBag is empty. Put something in first.");
    static string RoomEmpty() => Ng.Rooms.Gallery is { } gallery && gallery.Folders + gallery.Files > 0 ? "" : L.T("Dieser Raum ist leer.", "This room is empty.");
    bool HasMiniature => One is { IsFolder: true } && Ng.Crates is { } crates && crates.HasMiniature(One.Path);
    bool IsMarked => One != null && Ng.Selection.Has(One.Path);
    /// <summary>Without anything else it is the room itself.</summary>
    string FavoritePath => One?.Path ?? (Meant.Count == 0 && InRoom ? Path : null);
    bool IsFavorite => FavoritePath is { } path && Ng.Settings.IsFavorite(path);

    static void ToggleFavorite(string path) {
      var now = Ng.Settings.ToggleFavorite(path);
      Ng.Store.Save();
      Ng.Dialogs?.Notice(now ? L.T($"„{Paths.Name(path)}“ ist jetzt ein Favorit.", $"“{Paths.Name(path)}” is a favourite now.") : L.T($"„{Paths.Name(path)}“ ist kein Favorit mehr.", $"“{Paths.Name(path)}” is no favourite any more."));
    }

    void SetView(Func<View, View> change) => Ng.Rooms.SetView(change(Ng.Rooms.View ?? new View()));

    void SetCrateView(Func<View, View> change) {
      var (path, view) = (One.Path, change(Ng.Store.ViewOf(One.Path)));
      Ng.Store.Memory.Change(path, memory => memory.View = view);
      Ng.Crates?.Changed(path);
      // From outside only the sign of the crate shows it.
      Ng.Dialogs?.Notice(L.T($"„{One.Name}“ innen: Gruppen {Named(view.Group)}, Reihenfolge {Named(view.Sort)}", $"Inside “{One.Name}”: groups {Named(view.Group)}, order {Named(view.Sort)}")
        + (view.Descending ? L.T(", absteigend", ", descending") : "") + (view.Compact ? L.T(", kompakt", ", compact") : "") + ".");
    }

    // --- Doing it ---

    /// <summary>Does it, or tells why not.</summary>
    public void Run(string id) {
      if (byId.TryGetValue(id ?? "", out var command)) Run(command);
      else Debug.LogError("Befehl unbekannt: " + id);
    }

    public void Run(Command command) {
      Look();
      if (!command.Possible) {
        Ng.Sound?.Play(Cue.Error);
        Ng.Dialogs?.Notice(command.Problem);
        return;
      }
      if (command.Leaves) hud.GiveWay();
      try {
        command.Run();
      } catch (FileTrouble trouble) {
        Tell(trouble);
      }
      Touch();
    }

    static void Tell(FileTrouble trouble) {
      if (trouble.Kind != Trouble.Cancelled) Ng.Dialogs?.Notice(trouble.Message, NoticeKind.Bad);
    }

    /// <summary>Continues on the main thread. What fails is told, unless it was called off.</summary>
    static async void Then<T>(Task<T> task, Action<T> next, Action<FileTrouble> failed = null) {
      try {
        var result = await task.ConfigureAwait(false);
        Main.Post(() => next(result));
      } catch (FileTrouble trouble) {
        Main.Post(() => (failed ?? Tell)(trouble));
      } catch (Exception error) {
        Main.Post(() => Debug.LogException(error));
      }
    }

    /// <summary>Whether something in the room has that name already, as far as is known without looking again.</summary>
    static string Taken(string name, string except = null) {
      var listing = Ng.Rooms?.Listing;
      if (listing == null || except != null && string.Equals(name, except, StringComparison.OrdinalIgnoreCase)) return "";
      bool Same(Entry entry) => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase);
      return listing.Folders.Any(Same) || listing.Files.Any(Same) ? L.T("Diesen Namen gibt es hier schon", "This name exists here already") : "";
    }

    void Rename() {
      var entry = One;
      var room = Path;
      Ng.Dialogs.Type(entry.IsFolder ? L.T($"Kiste „{entry.Name}“ umbenennen", $"Rename the crate “{entry.Name}”") : L.T($"Datei „{entry.Name}“ umbenennen", $"Rename the file “{entry.Name}”"), entry.Name, name =>
        Names.Problem(name) is { Length: > 0 } problem ? problem : Paths.Same(room, Path) ? Taken(name, entry.Name) : "", name => {
          if (name != entry.Name) MakeOut(Ng.Jobs.Rename(entry.Path, name), room);
        }, Names.Split(entry.Name, entry.IsFolder).Stem.Length);
    }

    void Create(bool folder) {
      var room = Path;
      var wish = folder ? L.T("Neuer Ordner", "New folder") : L.T("Neuer Text.txt", "New text.txt");
      Then(Conflicts.FreeName(room, wish, folder), name => {
        if (!Paths.Same(room, Path)) return;
        var place = Paths.Name(room);
        Ng.Dialogs.Type(folder ? L.T($"Neue Kiste in „{place}“ anlegen", $"Make a new crate in “{place}”") : L.T($"Neue Textdatei in „{place}“ anlegen", $"Make a new text file in “{place}”"), name, text => Names.Problem(text) is { Length: > 0 } problem ? problem : Paths.Same(room, Path) ? Taken(text) : "", text =>
          MakeOut(folder ? Ng.Jobs.NewFolder(room, text) : Ng.Jobs.NewTextFile(room, text), room), Names.Split(name, folder).Stem.Length);
      });
    }

    void MarkAll(bool invert) {
      var room = Path;
      var entries = Ng.Rooms.Gallery.All.Where(entry => !invert || !Ng.Selection.Has(entry.Path)).ToList();
      void Mark() {
        if (!Paths.Same(room, Path)) return;
        if (invert) Ng.Selection.Clear();
        Ng.Selection.AddRange(entries);
        Ng.Sound?.Play(Cue.Select);
      }
      if (entries.Count <= Many) Mark();
      else Ng.Dialogs.Ask(L.T($"{Format.Number(entries.Count)} Einträge markieren?", $"Mark {Format.Number(entries.Count)} entries?"),
        L.T($"Markiert alles in „{Paths.Name(room)}“, auch was gerade nicht zu sehen ist. Mit den Dateien passiert dabei nichts.", $"Marks everything in “{Paths.Name(room)}”, also what is not in sight. Nothing happens to the files."),
        new Answer(L.T("Markieren", "Mark"), Mark), new Answer(L.T("Abbrechen", "Cancel")));
    }

    static void ResetAll() => Ng.Dialogs.Ask(L.T("Alle Räume zurücksetzen?", "Reset all rooms?"),
      L.T("Alle verschobenen Kisten kommen an ihren Platz, alle Miniaturen werden geschlossen, in jedem Raum. Sortierung, Markierungen und Dateien bleiben, wie sie sind.",
        "All moved crates go back to their places and all miniatures close, in every room. Sorting, marks and files stay as they are."),
      new Answer(L.T("Alle zurücksetzen", "Reset all"), () => Ng.Rooms?.ResetAll(), true), new Answer(L.T("Abbrechen", "Cancel")));

    async void OpenInWindows(Entry entry) {
      var risky = await Previews.IsRiskyAsync(entry.Path);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      void Open() => Then(Opened(entry.Path), _ => Ng.Dialogs?.Notice(ByMouse ? L.T($"„{entry.Name}“ wird in Windows geöffnet.", $"“{entry.Name}” opens in Windows.")
        : L.T($"„{entry.Name}“ wird geöffnet. Das Fenster erscheint auf dem PC-Bildschirm, nicht hier.", $"“{entry.Name}” opens. The window appears on the PC screen, not here."), NoticeKind.Good));
#else
      void Open() => Then(Opened(entry.Path), _ => Ng.Dialogs?.Notice(L.T($"„{entry.Name}“ wird geöffnet.", $"“{entry.Name}” opens."), NoticeKind.Good));
#endif
      if (!risky && !entry.OnlineOnly) {
        Open();
        return;
      }
      var text = entry.Name + "\n\n" + (risky ? L.T("Das ist ein Programm oder kann eines starten. Öffne es nur, wenn du weißt, woher es kommt.", "This is a program or can start one. Only open it if you know where it comes from.") : "")
        + (entry.OnlineOnly ? L.T(" Die Datei liegt nur in der Cloud und wird dafür heruntergeladen.", " The file is only in the cloud and will be downloaded.") : "")
        + (ByMouse ? "" : L.T(" Das Fenster erscheint auf dem PC-Bildschirm, nicht hier.", " The window appears on the PC screen, not here."));
      Ng.Dialogs?.Ask(risky ? L.T("Programm starten?", "Start this program?") : L.T("Herunterladen und öffnen?", "Download and open?"), text, new Answer(L.T("Öffnen", "Open"), Open, risky), new Answer(L.T("Abbrechen", "Cancel")));
    }
    static async Task<bool> Opened(string path) {
      await Previews.Open(path).ConfigureAwait(false);
      return true;
    }

    void EnterPath() {
      string Read(string text, out string path) {
        path = null;
        // Nothing is wrong yet, so it only says how it is meant.
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if (text.Trim().Length == 0) return L.T("Zum Beispiel C:\\Users", "For example C:\\Users");
#else
        if (text.Trim().Length == 0) return L.T("Zum Beispiel /home", "For example /home");
#endif
        try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
          path = Paths.Normalize(text.Trim().Trim('"'));
#else
          path = Paths.Normalize(Paths.Typed(text) ?? text);
#endif
          return "";
        } catch (FileTrouble trouble) {
          return trouble.Message;
        }
      }
      Ng.Dialogs.Type(L.T("Wohin möchtest du?", "Where do you want to go?"), Path, text => Read(text, out _), text => {
        Read(text, out var path);
        Go(path);
      });
    }

    /// <summary>Enters a folder, or the one a file is in. The path may be old, so it is looked at first.</summary>
    public void Go(string path) {
      Drop();
      if (path.Length == 0) {
        Ng.Rooms?.EnterHub();
        return;
      }
      // Only the latest wish counts, as a share may take long to answer.
      if (Ng.Rooms is { Busy: true }) Ng.Rooms.Cancel();
      var wish = ++wishes;
      (waiting, from) = (true, Ng.Rooms?.Path ?? "");
      Then(Disk.Stat(path), entry => {
        if (wish != wishes) return;
        Drop();
        if (entry.IsFolder) Ng.Rooms?.Enter(entry.Path);
        else Ng.Rooms?.Enter(Paths.Parent(entry.Path), entry.Path);
      }, trouble => {
        if (wish != wishes) return;
        Drop();
        if (trouble.Kind != Trouble.NotFound) Tell(trouble);
        else if (!Ng.Settings.IsFavorite(path)) Ng.Dialogs?.Notice(L.T($"„{path}“ gibt es nicht.", $"“{path}” does not exist."), NoticeKind.Bad);
        else Ng.Dialogs?.Ask(L.T("Diesen Favoriten gibt es nicht mehr", "This favourite is gone"), path + "\n" + L.T("Soll er aus den Favoriten verschwinden?", "Shall it leave the favourites?"),
          new Answer(L.T("Vergessen", "Forget"), () => ToggleFavorite(path)), new Answer(L.T("Behalten", "Keep")));
      });
      Task.Delay(PatienceMilliseconds).ContinueWith(_ => Main.Post(() => {
        if (wish == wishes) Ng.Dialogs?.Notice(L.T($"„{Paths.Name(path)}“ antwortet noch nicht. Ich warte weiter.", $"“{Paths.Name(path)}” does not answer yet. Still waiting."));
      }));
    }
    const int PatienceMilliseconds = 1500;
    int wishes;
    bool waiting;
    string from;

    /// <summary>On the way to another room, or about to be.</summary>
    public bool Loads => waiting || Ng.Rooms is { Busy: true };

    void Drop() {
      wishes++;
      waiting = false;
    }

    public void StopLoading() {
      Drop();
      if (Ng.Rooms is { Busy: true }) Ng.Rooms.Cancel();
      Touch();
    }

    /// <summary>Whoever went another way meanwhile must not be torn out of there when the old path answers at last.</summary>
    void WatchWish() {
      if (waiting && (Ng.Rooms.Busy || !Paths.Same(Ng.Rooms.Path, from))) Drop();
    }

    // --- One frame ---

    /// <summary>Finds out what is meant and what is possible now.</summary>
    public void Look() {
      (wait, stale) = (LookSeconds, false);
      var changed = english != L.English;
      english = L.English;
      var path = Ng.Rooms?.Path ?? "";
      var meant = asideList ?? Ng.Rooms?.Meant ?? nothing;
      if (path != Path || !Alike(meant, Meant)) {
        changed = true;
        (Path, Meant, One) = (path, meant, meant.Count == 1 ? meant[0] : null);
        Folders = 0;
        for (var i = 0; i < meant.Count; i++) if (meant[i].IsFolder) Folders++;
        Files = meant.Count - Folders;
      }
      if (undoLabel == null || undoStale) {
        undoStale = false;
        var label = Ng.Jobs.UndoLabel ?? "";
        if (label != undoLabel) changed = true;
        undoLabel = label;
      }
      for (var i = 0; i < all.Count; i++) changed |= all[i].Look();
      if (changed) Changed?.Invoke();
    }
    bool undoStale = true;

    /// <summary>Rooms may hand over a new list every time.</summary>
    static bool Alike(IReadOnlyList<Entry> a, IReadOnlyList<Entry> b) => ReferenceEquals(a, b) || a.Count == b.Count && (a.Count == 0 || ReferenceEquals(a[0], b[0]) && ReferenceEquals(a[a.Count - 1], b[b.Count - 1]));

    public void Update(float dt) {
      if ((wait -= dt) > 0 && !stale) return;
      Look();
    }

    /// <summary>The command whose keys went down in this frame, or null.</summary>
    public Command Pressed(Keyboard keys) {
      if (keys == null || !keys.wasUpdatedThisFrame) return null;
      for (var i = 0; i < all.Count; i++) {
        var hotkeys = all[i].Keys;
        for (var k = 0; k < hotkeys.Length; k++) if (hotkeys[k].Pressed(keys)) return all[i];
      }
      return null;
    }
  }
}
