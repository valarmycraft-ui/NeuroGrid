using System;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NeuroGrid.Core {
  /// <summary>
  /// Keeps the settings and the Spatial Memory in files, in %APPDATA%\NeuroGrid or where the environment variable NEUROGRID_DATA points to.
  /// The constructor reads two small files, so it is better called in the background. Everything is written in the background shortly after
  /// a change; Dispose writes what is left.
  /// </summary>
  public sealed class Store : IDisposable {
    private const int Delay = 700;

    /// <summary>Where they are kept.</summary>
    public static string DefaultFolder {
      get {
        var folder = Environment.GetEnvironmentVariable("NEUROGRID_DATA");
        if (!string.IsNullOrEmpty(folder)) return Path.GetFullPath(folder);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        return Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NeuroGrid"));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (!string.IsNullOrEmpty(xdg)) return Path.GetFullPath(Path.Combine(xdg, "NeuroGrid"));
        var home = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.GetFullPath(Path.Combine(home, ".config", "NeuroGrid"));
#endif
      }
    }

    public readonly string Folder;
    public Settings Settings { get; private set; }
    public readonly Memory Memory;
    /// <summary>NeuroGrid was never used here before.</summary>
    public readonly bool Fresh;
    /// <summary>After Save(), on the same thread. Not for the memory.</summary>
    public event Action Changed;

    private readonly StoreFile settingsFile, memoryFile;
    private readonly Timer timer;
    /// <summary>Held while writing, so that an older state never replaces a newer one.</summary>
    private readonly object writing = new object();
    private JObject settingsLeft;
    private int memoryLeft;
    private bool closed;

    public Store(string folder = null) {
      Folder = string.IsNullOrEmpty(folder) ? DefaultFolder : Path.GetFullPath(folder);
      timer = new Timer(_ => Flush());
      settingsFile = new StoreFile(Path.Combine(Folder, "settings.json"));
      memoryFile = new StoreFile(Path.Combine(Folder, "memory.json"));
      var saved = settingsFile.Read();
      Settings = Settings.FromJson(saved);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      if (saved == null) Settings.English = !Win32.SpeaksGerman;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      if (saved == null) Settings.English = !Linux.SpeaksGerman;
#endif
      Fresh = saved == null && settingsFile.Failure == null;
      Memory = new Memory(() => {
        Interlocked.Exchange(ref memoryLeft, 1);
        Later();
      });
      Memory.Load(memoryFile.Read());
      L.English = Settings.English;
    }

    /// <summary>Why something could not be saved the last time. Null if all is well.</summary>
    public Exception Failure => settingsFile.Failure ?? memoryFile.Failure;

    /// <summary>How a folder is shown: as chosen there, or else like all others.</summary>
    public View ViewOf(string folder) => Memory.Of(folder).View ?? Settings.DefaultView;

    /// <summary>Call this after changing Settings. Also switches the language.</summary>
    public void Save() {
      L.English = Settings.English;
      Interlocked.Exchange(ref settingsLeft, Settings.ToJson());
      Later();
      Changed?.Invoke();
    }

    /// <summary>Back to how it was at the beginning, but keeps favourites, shares and that the tutorial was seen.</summary>
    public void ResetSettings() {
      Settings = new Settings { English = Settings.English, Favorites = Settings.Favorites, Shares = Settings.Shares, TutorialDone = Settings.TutorialDone };
      Save();
    }

    /// <summary>Writes what is left now. Returns whether everything is saved.</summary>
    public bool Flush() {
      // Not even a network that hangs at the end of the program may keep this from getting onto the disk.
      DiskThreads.Spare(true);
      try {
        return Write();
      } finally {
        DiskThreads.Spare(false);
      }
    }

    private bool Write() {
      lock (writing) {
        var settings = Interlocked.Exchange(ref settingsLeft, null);
        // Unless there is something newer by now, it is tried again with the next change.
        if (settings != null && !settingsFile.Write(settings)) Interlocked.CompareExchange(ref settingsLeft, settings, null);
        if (Interlocked.Exchange(ref memoryLeft, 0) != 0 && !memoryFile.Write(Memory.ToJson())) Interlocked.Exchange(ref memoryLeft, 1);
        return settingsLeft == null && memoryLeft == 0;
      }
    }

    public void Dispose() {
      closed = true;
      timer.Dispose();
      Flush();
    }

    private void Later() {
      if (closed) {
        Flush();
        return;
      }
      try {
        timer.Change(Delay, Timeout.Infinite);
      } catch (ObjectDisposedException) {
        Flush();
      }
    }
  }

  /// <summary>A file with JSON that is always whole, or as it was before.</summary>
  internal sealed class StoreFile {
    private const int MaxBytes = 32 << 20;
    private readonly string path;
    /// <summary>There is a file, but nothing in it could be used. It is kept beside the new one, as it may hold what somebody misses.</summary>
    private bool damaged;

    public Exception Failure { get; private set; }

    public StoreFile(string path) => this.path = path;

    /// <summary>Null if there is none or it is damaged.</summary>
    public JObject Read() {
      for (var attempt = 0; ; attempt++) {
        try {
          if (!File.Exists(path)) return null;
          string text;
          using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
            if (file.Length > MaxBytes) throw new InvalidDataException();
            using (var reader = new StreamReader(file, Encoding.UTF8)) text = reader.ReadToEnd();
          }
          using (var reader = new JsonTextReader(new StringReader(text)) { MaxDepth = 32, DateParseHandling = DateParseHandling.None }) return JObject.Load(reader);
        } catch (IOException) when (attempt < 5) {
          // A virus scanner or a backup may be at it.
          Thread.Sleep(40);
        } catch (Exception error) {
          Failure = error;
          damaged = true;
          return null;
        }
      }
    }

    public bool Write(JObject json) {
      try {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        // Written next to it first, so that a crash cannot leave half a file behind.
        var fresh = path + ".neu";
        var bytes = new UTF8Encoding(false).GetBytes(json.ToString(Formatting.Indented));
        using (var file = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None)) {
          file.Write(bytes, 0, bytes.Length);
          file.Flush(true);
        }
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if (damaged && File.Exists(path)) Win32.Replace(path, path + ".defekt");
        damaged = false;
        Win32.Replace(fresh, path);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        if (damaged && File.Exists(path)) Linux.ReplaceOwnFile(path, path + ".defekt");
        damaged = false;
        Linux.ReplaceOwnFile(fresh, path);
#endif
        Failure = null;
        return true;
      } catch (Exception error) {
        Failure = error;
        return false;
      }
    }
  }
}
