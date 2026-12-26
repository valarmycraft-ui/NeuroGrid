using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NeuroGrid.Core;

namespace NeuroGrid.App {
  /// <summary>The folders Windows keeps for the user, wherever they moved them to.</summary>
  static class HubPlaces {
    public sealed class Place {
      public Entry Entry;
      public Func<string> Title;
      public Icon Icon;
    }

    static readonly Guid Downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int SHGetKnownFolderPath(in Guid folder, uint flags, IntPtr token, out IntPtr path);

    static string Known(Guid folder) {
      var failed = SHGetKnownFolderPath(folder, 0, IntPtr.Zero, out var path) != 0;
      try {
        return failed ? null : Marshal.PtrToStringUni(path);
      } finally {
        Marshal.FreeCoTaskMem(path);
      }
    }

    /// <summary>Those that exist. Blocks, as a folder may lie on a slow network drive: only for background threads.</summary>
    public static List<Place> Find() {
      var found = new List<Place>();
      void Add(string path, Func<string> title, Icon icon) {
        if (string.IsNullOrEmpty(path)) return;
        try {
          var entry = Disk.Look(Paths.Normalize(path));
          if (entry.IsFolder && !found.Exists(other => Paths.Same(other.Entry.Path, entry.Path))) found.Add(new Place { Entry = entry, Title = title, Icon = icon });
        } catch (FileTrouble) {
          // Not there, or on a drive that is not.
        }
      }
      string Special(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
      Add(Special(Environment.SpecialFolder.DesktopDirectory), () => "Desktop", Icon.Slides);
      Add(Special(Environment.SpecialFolder.MyDocuments), () => L.T("Dokumente", "Documents"), Icon.Text);
      Add(Known(Downloads), () => "Downloads", Icon.Download);
      Add(Special(Environment.SpecialFolder.MyPictures), () => L.T("Bilder", "Pictures"), Icon.Image);
      Add(Special(Environment.SpecialFolder.MyMusic), () => L.T("Musik", "Music"), Icon.Sound);
      Add(Special(Environment.SpecialFolder.MyVideos), () => "Videos", Icon.Film);
      Add(Environment.GetEnvironmentVariable("OneDrive"), () => "OneDrive", Icon.Cloud);
      Add(Special(Environment.SpecialFolder.UserProfile), () => L.T("Benutzerordner", "User folder"), Icon.Person);
      return found;
    }
  }
}
