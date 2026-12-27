using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using NeuroGrid.Core;

namespace NeuroGrid.App {
  /// <summary>The folders the operating system keeps for the user, wherever they moved them to.</summary>
  static class HubPlaces {
    public sealed class Place {
      public Entry Entry;
      public Func<string> Title;
      public Icon Icon;
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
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
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>Reads XDG user directories from ~/.config/user-dirs.dirs (without OneDrive).</summary>
    public static List<Place> Find() {
      var found = new List<Place>();
      var home = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      var dirs = new Dictionary<string, string>(StringComparer.Ordinal);
      if (!string.IsNullOrEmpty(home)) {
        home = home.TrimEnd('/');
        var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var file = Path.Combine(string.IsNullOrEmpty(configHome) ? Path.Combine(home, ".config") : configHome, "user-dirs.dirs");
        try {
          if (File.Exists(file)) {
            foreach (var raw in File.ReadAllLines(file)) {
              var line = raw.Trim();
              if (!line.StartsWith("XDG_", StringComparison.Ordinal)) continue;
              var eq = line.IndexOf('=');
              if (eq < 0) continue;
              var key = line.Substring(0, eq).Trim();
              var val = line.Substring(eq + 1).Trim().Trim('"').Replace("$HOME", home);
              if (val.StartsWith("/", StringComparison.Ordinal)) dirs[key] = val;
            }
          }
        } catch { }
      }
      string Get(string key, string fallback) => dirs.TryGetValue(key, out var val) ? val : (!string.IsNullOrEmpty(home) ? Path.Combine(home, fallback) : null);
      void Add(string path, Func<string> title, Icon icon) {
        if (string.IsNullOrEmpty(path)) return;
        try {
          var entry = Disk.Look(Paths.Normalize(path));
          if (entry.IsFolder && !found.Exists(other => Paths.Same(other.Entry.Path, entry.Path))) found.Add(new Place { Entry = entry, Title = title, Icon = icon });
        } catch (FileTrouble) { }
      }
      Add(Get("XDG_DESKTOP_DIR", "Desktop"), () => L.T("Schreibtisch", "Desktop"), Icon.Slides);
      Add(Get("XDG_DOCUMENTS_DIR", "Documents"), () => L.T("Dokumente", "Documents"), Icon.Text);
      Add(Get("XDG_DOWNLOAD_DIR", "Downloads"), () => "Downloads", Icon.Download);
      Add(Get("XDG_PICTURES_DIR", "Pictures"), () => L.T("Bilder", "Pictures"), Icon.Image);
      Add(Get("XDG_MUSIC_DIR", "Music"), () => L.T("Musik", "Music"), Icon.Sound);
      Add(Get("XDG_VIDEOS_DIR", "Videos"), () => "Videos", Icon.Film);
      Add(home, () => L.T("Benutzerordner", "Home"), Icon.Person);
      return found;
    }
#endif
  }
}
