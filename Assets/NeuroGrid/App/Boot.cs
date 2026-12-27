using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>Puts the program together, keeps its parts running and takes them apart at the end.</summary>
  public sealed class Boot : MonoBehaviour {
    /// <summary>A part that fails again and again is left out, so that the others stay usable.</summary>
    const int MaxFailures = 5;

    sealed class Part {
      public string Name;
      public Action<float> Update;
      public IDisposable Thing;
      public int Failures;
    }

    readonly List<Part> parts = new List<Part>();
    readonly HashSet<int> followed = new HashSet<int>();
    bool running;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create() => DontDestroyOnLoad(new GameObject("NeuroGrid").AddComponent<Boot>());

    IEnumerator Start() {
      Application.runInBackground = true;
      QualitySettings.vSyncCount = 0;
      QualitySettings.antiAliasing = 4;
      QualitySettings.anisotropicFiltering = AnisotropicFiltering.Enable;
      var store = Task.Run(() => new Store());
      while (!store.IsCompleted) yield return null;
      Ng.Store = store.Result;
      L.English = Ng.Settings.English;
      if (Ng.Store.Fresh && !Simulation.Active) yield return FitWindow();
      Ng.Jobs = new Jobs();
      Ng.Selection = new Selection();
      Ng.Bag = new Bag();
      Ng.Sizes = new Sizes();
      Main.Ends += End;
      Ng.Jobs.Changed += () => Main.Post(Follow);

      Ng.Rig = new Rig();
      Ng.Pointing = Ng.Rig.Pointing;
      Look.Eye = Ng.Rig.Head;
      ShowSettings();
      Ng.Store.Changed += ShowSettings;
      Add("Rig", Ng.Rig.Update, null);
      yield return Xr.Begin();
      if (Main.Ending) yield break;

      // One line for each part. The order is that of the updates.
      Try("Sound", () => { var part = new Sound(); Ng.Sound = part; Add("Sound", part.Update, part); });
      Try("Dialogs", () => { var part = new Dialogs(); Ng.Dialogs = part; Add("Dialogs", part.Update, part); });
      Try("Hub", () => { var part = new Hub(); Ng.Hub = part; Add("Hub", part.Update, part); });
      Try("Crates", () => { var part = new Crates(); Ng.Crates = part; Add("Crates", part.Update, part); });
      Try("Rooms", () => { var part = new Rooms(); Ng.Rooms = part; part.Changed += XrBoard.Moved; Add("Rooms", part.Update, part); });
      Try("Overview", () => { var part = new Overview(); Ng.Overview = part; Add("Overview", part.Update, part); });
      Try("Atlas", () => { var part = new Atlas(); Ng.Atlas = part; Add("Atlas", part.Update, part); });
      Try("Transfers", () => { var part = new Transfers(); Ng.Transfers = part; Add("Transfers", part.Update, part); });
      Try("Carry", () => { var part = new Carry(); Ng.Carry = part; Add("Carry", part.Update, part); });
      Try("BagView", () => { var part = new BagView(); Ng.BagView = part; Add("BagView", part.Update, part); });
      Try("Flow", () => { var part = new Flow(); Ng.Flow = part; Add("Flow", part.Update, part); });
      Try("Inspect", () => { var part = new Inspect(); Ng.Inspect = part; Add("Inspect", part.Update, part); });
      Try("Scan", () => { var part = new Scan(); Ng.Scan = part; Add("Scan", part.Update, part); });
      Try("Recycler", () => { var part = new Recycler(); Ng.Recycler = part; Add("Recycler", part.Update, part); });
      Try("Storage", () => { var part = new Storage(); Ng.Storage = part; Add("Storage", part.Update, part); });
      Try("Compressor", () => { var part = new Compressor(); Ng.Archive = part; Add("Compressor", part.Update, part); });
      Try("Hud", () => { var part = new Hud(); Ng.Hud = part; Add("Hud", part.Update, part); });

      running = true;
      // {"do":"enter","path":...} without the hub in between, and the folder to begin with for those who start the program with one.
      Simulation.On("enter", line => Ng.Rooms?.Enter((string)line["path"], (string)line["focus"]));
      // What follows an option such as -logFile belongs to that option. Ours begin with two dashes and stand alone.
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var given = Environment.GetCommandLineArgs();
      var wanted = given.Where((argument, i) => i > 0 && (!given[i - 1].StartsWith("-") || given[i - 1].StartsWith("--")) && argument.Length > 2 && (argument[1] == ':' || argument.StartsWith(@"\\"))).FirstOrDefault();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var wanted = StartArguments.Folder(Environment.GetCommandLineArgs());
#endif
      Ng.Rooms?.EnterHub();
      if (Ng.Rooms == null) yield break;
      // First arrive in the hub, so that there is a place to be if that folder cannot be entered.
      while (Ng.Rooms.Busy) yield return null;
      if (wanted != null) Ng.Rooms.Enter(wanted);
      _ = TellLeftovers();
    }

    /// <summary>At the very first start the window gets a size that suits the screen. After that Unity keeps the one the user gave it.</summary>
    static IEnumerator FitWindow() {
      if (Screen.fullScreenMode != FullScreenMode.Windowed || Environment.GetCommandLineArgs().Contains("-screen-width")) yield break;
      var display = Screen.mainWindowDisplayInfo;
      var area = display.workArea;
      // The rest is for the title bar and the edges.
      var height = area.height * 86 / 100;
      var width = Mathf.Min(area.width * 90 / 100, height * 16 / 9);
      if (width < 640 || height < 360) yield break;
      Screen.SetResolution(width, height, FullScreenMode.Windowed);
      yield return null;
      yield return null;
      yield return Screen.MoveMainWindowTo(display, new Vector2Int(area.x + (area.width - width) / 2, area.y + (area.height - height) / 2));
    }

    /// <summary>If NeuroGrid or the computer went down in the middle of a copy, half of it is still there and takes up space. Nobody would find it by themselves.</summary>
    static async Task TellLeftovers() {
      var left = await Ng.Jobs.Leftovers();
      while (Ng.Rooms.Busy) await Task.Delay(200);
      if (left.Count == 0 || Main.Ending || Ng.Dialogs == null) return;
      var (first, folder) = (left[0], RoomText.NameOf(left[0].Folder));
      var elsewhere = left.Any(one => !Paths.Same(one.Folder, first.Folder));
      Ng.Dialogs.Ask(L.T("Unfertige Kopien gefunden", "Unfinished copies found"), L.T(
        $"NeuroGrid wurde mitten im Kopieren beendet. {(left.Count == 1 ? "Eine unfertige Kopie liegt" : $"{Format.Number(left.Count)} unfertige Kopien liegen")} noch in „{folder}“{(elsewhere ? " und anderen Ordnern" : "")}. Die Originale sind unberührt.",
        $"NeuroGrid was ended in the middle of copying. {(left.Count == 1 ? "One unfinished copy is" : $"{Format.Number(left.Count)} unfinished copies are")} still in “{folder}”{(elsewhere ? " and other folders" : "")}. The originals are untouched."),
        new Answer(L.T("Zeigen", "Show"), () => Ng.Rooms.Enter(first.Folder, first.Path)),
        // Looks once more whether they are still the same, and asks.
        new Answer(L.T("In den Papierkorb", "To the recycle bin"), () => Ng.Transfers?.Trash(left.Select(one => new Entry { Path = one.Path, Name = Paths.Name(one.Path), IsFolder = one.IsFolder, Size = one.Size }).ToList())),
        new Answer(L.T("Später", "Later")));
    }

    static void Try(string name, Action make) {
      try {
        make();
      } catch (Exception error) {
        Debug.LogError(name + " konnte nicht starten");
        Debug.LogException(error);
      }
    }

    void Add(string name, Action<float> update, IDisposable thing) => parts.Add(new Part { Name = name, Update = update, Thing = thing });

    void Update() {
      var dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
      foreach (var part in parts) {
        if (part.Failures >= MaxFailures || !running && part != parts[0]) continue;
        // The picture stays while jobs tidy up, but only the note about that goes on.
        if (Main.Leaving && part.Thing is not Dialogs) continue;
        try {
          part.Update(dt);
          part.Failures = 0;
        } catch (Exception error) {
          part.Failures++;
          Debug.LogException(error);
          if (part.Failures == MaxFailures) Ng.Dialogs?.Notice(L.T($"Ein Teil von NeuroGrid ist ausgefallen ({part.Name}). Starte das Programm neu, wenn etwas fehlt.", $"A part of NeuroGrid has failed ({part.Name}). Restart the program if something is missing."), NoticeKind.Bad);
        }
      }
    }

    static void ShowSettings() => Look.Reduced = Ng.Settings.ReducedEffects;

    /// <summary>What was moved or removed is somewhere else now for everything that refers to it.</summary>
    void Follow() {
      if (Main.Ending) return;
      // The oldest first: several can end within one frame, and what was renamed twice has to be followed in that order.
      foreach (var job in Ng.Jobs.Recent.Reverse()) {
        if (!followed.Add(job.Id)) continue;
        var moved = job.Moved;
        if (moved.Count > 0) {
          Ng.Selection.Moved(moved);
          Ng.Bag.Moved(moved);
          Ng.Store.Memory.Moved(moved);
          var favorites = Ng.Settings.Favorites;
          var changed = false;
          for (var i = 0; i < favorites.Count; i++) {
            foreach (var (from, to) in moved) {
              if (!Paths.Same(favorites[i], from) && !Paths.IsInside(favorites[i], from)) continue;
              favorites[i] = to + favorites[i].Substring(from.Length);
              changed = true;
              break;
            }
          }
          if (changed) Ng.Store.Save();
        }
        if (job.Kind == JobKind.Trash) {
          var sources = job.Sources;
          Task.Factory.StartNew(() => Forget(sources), TaskCreationOptions.LongRunning);
        }
        if (job.Folders.Count > 0) {
          var folders = job.Folders.ToArray();
          Task.Run(() => Ng.Sizes.Forget(folders));
        }
      }
    }

    /// <summary>Looks which of them are really gone. On a thread of its own, or thousands of them would take a frame each.</summary>
    static void Forget(IReadOnlyList<string> paths) {
      var gone = new List<string>();
      foreach (var path in paths) {
        try {
          Disk.Look(path);
        } catch (FileTrouble trouble) {
          if (trouble.Kind == Trouble.NotFound) gone.Add(path);
          else if (trouble.Kind == Trouble.Unreachable) break;
        }
      }
      if (gone.Count == 0) return;
      Main.Post(() => {
        Ng.Selection.Gone(gone);
        Ng.Bag.Gone(gone);
      });
    }

    void End() {
      running = false;
      for (var i = parts.Count - 1; i > 0; i--) {
        try {
          parts[i].Thing?.Dispose();
        } catch (Exception error) {
          Debug.LogException(error);
        }
      }
      Ng.Sizes.Dispose();
      Ng.Jobs.Dispose();
      Ng.Store.Dispose();
    }
  }
}
