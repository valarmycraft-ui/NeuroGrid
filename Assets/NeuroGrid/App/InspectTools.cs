using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>What the panels about files have in common.</summary>
  public static class InspectTools {
    /// <summary>A panel makes room in front of the user for what it opens. Where the user put it at the side it stays.</summary>
    public static void Aside(Board board) {
      if (Look.Eye is { } eye && Vector3.Angle(eye.forward, board.At.position - eye.position) < 28) Ui.Place(board, Ng.Settings.LeftHanded ? Spot.Right : Spot.Left);
    }

    /// <summary>After it took the user somewhere, a panel must not cover what it pointed out. On a screen there is no room for it beside that, so it goes away; it keeps what it found.</summary>
    public static void MakeWay(IPart part, Board board) {
      if (Ng.Rig is { Desktop: true }) part.Show(false);
      else Aside(board);
    }

    /// <summary>Things in the bin have made-up names. They can be looked at, but nothing else is to be done with them there.</summary>
    public static bool IsRecycled(string path) =>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      path.IndexOf(@":\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase) == 1;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      RecycleBin.Holds(path);
#endif

    /// <summary>Takes the user to the room something lies in and points it out there. Never opens anything.</summary>
    public static void GoTo(Entry entry) {
      if (entry == null || Ng.Rooms == null) return;
      var folder = Paths.Parent(entry.Path);
      if (folder == null) Ng.Rooms.Enter(entry.Path);
      else if (Ng.Rooms.Listing != null && Paths.Same(folder, Ng.Rooms.Path)) Ng.Rooms.PointOut(entry.Path);
      else Ng.Rooms.Enter(folder, entry.Path);
    }

    /// <summary>
    /// Opens a file with its Windows program, because the user pressed a button that says so. Asks first if that could run something or would download it.
    /// </summary>
    public static async void OpenOutside(Entry entry) {
      if (entry == null || entry.IsFolder || IsRecycled(entry.Path)) return;
      void Open() => _ = Start(entry);
      if (await Previews.IsRiskyAsync(entry.Path)) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Ng.Dialogs?.Ask(L.T("Programm ausführen?", "Run this program?"), L.T(
          $"„{entry.Name}“ kann Programmcode ausführen oder Windows verändern. Öffne es nur, wenn du seiner Herkunft vertraust. Das Fenster erscheint auf dem Bildschirm des PCs.",
          $"“{entry.Name}” can run code or change Windows. Only open it if you trust where it comes from. Its window appears on the screen of the PC."),
          new Answer(L.T("Trotzdem öffnen", "Open anyway"), Open, true), new Answer(L.T("Abbrechen", "Cancel")));
#else
        Ng.Dialogs?.Ask(L.T("Programm ausführen?", "Run this program?"), L.T(
          $"„{entry.Name}“ kann Programmcode ausführen oder das System verändern. Öffne es nur, wenn du seiner Herkunft vertraust.",
          $"“{entry.Name}” can run code or change the system. Only open it if you trust where it comes from."),
          new Answer(L.T("Trotzdem öffnen", "Open anyway"), Open, true), new Answer(L.T("Abbrechen", "Cancel")));
#endif
      } else if (entry.OnlineOnly) {
        Ng.Dialogs?.Ask(L.T("Aus der Cloud laden?", "Download from the cloud?"), L.T(
          $"„{entry.Name}“ liegt nur online. Beim Öffnen lädt Windows die Datei herunter ({Format.Size(entry.Size)}).",
          $"“{entry.Name}” is only online. Windows downloads it when it is opened ({Format.Size(entry.Size)})."),
          new Answer(L.T("Laden und öffnen", "Download and open"), Open), new Answer(L.T("Abbrechen", "Cancel")));
      } else Open();
    }

    static async Task Start(Entry entry) {
      try {
        await Previews.Open(entry.Path);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Ng.Dialogs?.Notice(L.T($"„{entry.Name}“ wird auf dem Bildschirm des PCs geöffnet", $"“{entry.Name}” is opening on the screen of the PC"));
#else
        Ng.Dialogs?.Notice(L.T($"„{entry.Name}“ wird geöffnet.", $"“{entry.Name}” opens."), NoticeKind.Good);
#endif
      } catch (FileTrouble trouble) {
        if (trouble.Kind != Trouble.Cancelled) Ng.Dialogs?.Notice(trouble.Message, NoticeKind.Bad);
      }
    }

    public static void Collect(IReadOnlyList<Entry> entries, Intent intent) {
      if (entries.Count > 0) Ng.Transfers?.Collect(entries, intent);
    }

    /// <summary>"1 Treffer", "1.234 Treffer".</summary>
    public static string Count(long count, string one, string many) => count == 1 ? "1 " + one : $"{Format.Number(count)} {many}";
  }
}
