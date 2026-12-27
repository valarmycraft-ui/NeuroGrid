using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NeuroGrid.Core {
  /// <summary>Colours as red, green, blue and alpha, one byte each and not multiplied with alpha. Begins at the top left; Unity's textures begin at the bottom.</summary>
  public sealed class Picture {
    public readonly int Width, Height;
    public readonly byte[] Rgba;
    public Picture(int width, int height, byte[] rgba) => (Width, Height, Rgba) = (width, height, rgba);
  }

  /// <summary>
  /// What is in a file, without opening its program. Everything runs on threads of its own, ends after a few seconds even if Windows hangs, and is
  /// continued in the background. Files that are only online, links and folders are never read. The user has to ask for Open.
  /// </summary>
  public static class Previews {
    /// <summary>How much of a text is read. A larger file has more to it than Text returns.</summary>
    public const int TextBytes = 65_536;
    public const int MaxPixels = 2048;
    /// <summary>Windows would read all of such a picture into memory.</summary>
    private const long MaxImageBytes = 300L << 20;
    private const int Patience = 8000;

    /// <summary>Opening these runs code or changes the system. Windows' own list is asked, too.</summary>
    private static readonly HashSet<string> runsCode = new HashSet<string>((
      "exe com bat cmd ps1 psm1 vbs vbe js jse wsf wsh msi msp msix appx scr pif cpl hta reg lnk url jar py pyw pyc pyo pyz pyzw msc inf scf appref-ms application sh bash chm jnlp xll xlam " +
      "diagcab psc1 ps1xml psd1 sct ws wsc shb appinstaller msixbundle appxbundle msu mst website theme themepack deskthemepack rdp library-ms search-ms settingcontent-ms iso img vhd vhdx " +
      // Scripts of programs that many have installed.
      "ahk ahk2 au3 a3x rb rbw lua pl pm php phar phtml tcl tk groovy kts csx fsx mjs cjs zsh fish ksh csh awk vbscript cdxml ps2 ps2xml psc2 pssc air nw " +
      // Documents with macros, add-ins of Office, and files that make it fetch or run something.
      "docm dotm xlsm xltm xlsb xla xlw xlm pptm potm ppsm ppam ppa sldm accda accdb accde accdr accdt ade adp mda mdb mde mdw slk iqy oqy rqy dqy odc wiz vsto oxt " +
      // Projects run their build scripts as soon as they are opened, and extensions and settings install themselves.
      "sln slnx csproj vbproj fsproj vcxproj suo vsix crx xpi wsb ppkg gadget prf diagcfg diagpkg searchconnector-ms appcontent-ms xbap ica").Split(' '), StringComparer.OrdinalIgnoreCase);
    /// <summary>What windows-1252 has between 0x80 and 0x9f.</summary>
    private const string Western = "€\u0081‚ƒ„…†‡ˆ‰Š‹Œ\u008dŽ\u008f\u0090‘’“”•–—˜™š›œ\u009džŸ";

    /// <summary>Why there cannot be a preview, in the current language. "" if one may be asked for.</summary>
    public static string Problem(Entry entry) =>
      entry.IsLink ? L.T("Keine Vorschau: Das ist eine Verknüpfung", "No preview: this is a link") :
      entry.OnlineOnly ? L.T("Keine Vorschau: Liegt nur online", "No preview: only online") :
      entry.Size == 0 && !entry.IsFolder ? L.T("Die Datei ist leer", "The file is empty") : "";

    /// <summary>The beginning of a text file. Null if it is something else or must not be read. Fails with FileTrouble.</summary>
    public static Task<string> Text(Entry entry, CancellationToken stop = default) => Text(entry.Path, stop);

    public static Task<string> Text(string path, CancellationToken stop = default) =>
      ShellThreads.Run(path, "text", Patience, stop, () => {
        if (Readable(path) == null) return null;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        var bytes = Win32.ReadStart(path, TextBytes);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        var bytes = Linux.ReadStart(path, TextBytes);
#endif
        return DecodeText(bytes, bytes.Length == TextBytes);
      });

    /// <summary>
    /// The picture Windows has for a file: of a picture, a film, the first page of a PDF. Its longer side has at most `pixels`. Null if there is none.
    /// The last one asked for comes first. Cancel what nobody looks at any more. Never fails except with Trouble.Cancelled.
    /// </summary>
    public static Task<Picture> Picture(Entry entry, int pixels, CancellationToken stop = default) => Picture(entry.Path, pixels, stop);

    public static Task<Picture> Picture(string path, int pixels, CancellationToken stop = default) => Image(path, pixels, false, stop);

    /// <summary>The symbol Windows has for a file, such as that of a program. Null if there is none.</summary>
    public static Task<Picture> Icon(string path, int pixels, CancellationToken stop = default) => Image(path, pixels, true, stop);

    private static async Task<Picture> Image(string path, int pixels, bool icon, CancellationToken stop) {
      try {
        return await ShellThreads.Run(path, "picture", Patience, stop, () => {
          var entry = Readable(path);
          if (entry == null || !icon && Kinds.Of(entry) == FileKind.Picture && entry.Size > MaxImageBytes) return null;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
          var bytes = Win32.ShellImage(path, Math.Max(16, Math.Min(MaxPixels, pixels)), icon, out var width, out var height);
          if (bytes == null) return null;
          ToRgba(bytes);
          return new Picture(width, height, bytes);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
          if (icon) return null;
          var kind = Kinds.Of(entry);
          if (kind != FileKind.Picture && kind != FileKind.Film && kind != FileKind.Pdf) return null;
          var bytes = Linux.RenderPreviewRgba(path, kind, Math.Max(16, Math.Min(MaxPixels, pixels)), out var width, out var height, stop);
          return bytes == null ? null : new Picture(width, height, bytes);
#endif
        }).ConfigureAwait(false);
      } catch (FileTrouble trouble) when (trouble.Kind != Trouble.Cancelled) {
        return null;
      }
    }

    /// <summary>
    /// What there is to know about something, as names and values in the current language: type, size, dates, attributes, and what files tell
    /// about themselves, such as the size of a picture or the length of a film. Ask again after the language changed. Fails with FileTrouble.
    /// </summary>
    public static async Task<List<(string Name, string Value)>> Properties(Entry entry, CancellationToken stop = default) {
      var list = await ShellThreads.Run(entry.Path, "facts", Patience, stop, () => Facts(entry.Path)).ConfigureAwait(false);
      try {
        list.AddRange(await ShellThreads.Run(entry.Path, "details", Patience, stop, () => Details(entry.Path)).ConfigureAwait(false));
      } catch (FileTrouble trouble) when (trouble.Kind != Trouble.Cancelled) {
        // The rest is worth showing without them.
      }
      return list;
    }

    /// <summary>Whether opening it may run a program or change something, so that the user has to confirm first. Quick. Does not touch the file on Windows; Linux has to look at its rights and its first bytes.</summary>
    public static bool IsRisky(string path) {
      var extension = Kinds.Extension(Paths.Name(path));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      return extension != "" && (runsCode.Contains(extension) || Win32.AssocIsDangerous("." + extension) != 0);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      if (extension != "" && (extension.Equals("desktop", StringComparison.OrdinalIgnoreCase) ||
          extension.Equals("run", StringComparison.OrdinalIgnoreCase) ||
          extension.Equals("appimage", StringComparison.OrdinalIgnoreCase) ||
          runsCode.Contains(extension))) return true;
      return Linux.IsRiskyFile(path);
#endif
    }

    /// <summary>The same for the main thread, because a drive may take its time. One that does not answer is a reason to ask as well.</summary>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    public static Task<bool> IsRiskyAsync(string path) => Task.FromResult(IsRisky(path));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    public static async Task<bool> IsRiskyAsync(string path) {
      var asked = Disk.Run("Risk", CancellationToken.None, () => !Reach.To(path, true, Reach.Glance) || IsRisky(path));
      return await Task.WhenAny(asked, Task.Delay(RiskPatience)).ConfigureAwait(false) != asked || asked.IsFaulted || asked.Result;
    }
    private const int RiskPatience = 1500;
#endif

    /// <summary>
    /// Opens a file with its program, as a double click does. Only after the user explicitly asked for it, and if IsRisky, confirmed it. Fails with FileTrouble.
    /// While the environment variable NEUROGRID_OPEN is set, it is only noted: in the file named there, if it is an absolute path.
    /// </summary>
    public static Task Open(string path) {
      var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
      // Not one of the other threads: the program may take its time, and this must not be given up.
      ShellThreads.Start("Open", () => {
        try {
          path = Disk.Look(path).Path;
          var log = Environment.GetEnvironmentVariable("NEUROGRID_OPEN");
          if (string.IsNullOrEmpty(log)) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            var error = Win32.Execute(path);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
            var error = Linux.Execute(path);
#endif
            if (error != 0) throw Refused(error);
          } else if (Path.IsPathRooted(log)) {
            File.AppendAllText(log, path + "\n");
          } else {
            Console.WriteLine("NEUROGRID_OPEN " + path);
          }
          done.SetResult(true);
        } catch (FileTrouble trouble) {
          done.SetException(trouble);
        } catch (Exception error) {
          done.SetException(new FileTrouble(Trouble.Other, error.Message, error));
        }
      });
      return done.Task;
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    private static FileTrouble Refused(int error) => error == 1155
      ? new FileTrouble(Trouble.Other, L.T("Windows kennt kein Programm für diese Datei", "Windows has no program for this file"))
      : error == Win32.InvalidName ? new FileTrouble(Trouble.Invalid, L.T("Windows hält diese Datei wegen ihres Namens für eine andere. Benenne sie erst um", "Windows takes this file for another one because of its name. Rename it first"))
      : error == 1223 ? new FileTrouble(Trouble.Cancelled, L.T("Abgebrochen", "Cancelled"))
      : new FileTrouble(Win32.Kind(error), L.T($"Windows konnte die Datei nicht öffnen (Fehler {error})", $"Windows could not open the file (error {error})"));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    private static FileTrouble Refused(int error) => error == Linux.ENOENT
      ? new FileTrouble(Trouble.Other, L.T("Kein Programm für diese Datei gefunden", "No program found for this file"))
      : error == Linux.EINVAL ? new FileTrouble(Trouble.Invalid, L.T("Dieser Dateipfad lässt sich nicht öffnen", "This file path cannot be opened"))
      : error == Linux.ECANCELED ? new FileTrouble(Trouble.Cancelled, L.T("Abgebrochen", "Cancelled"))
      : new FileTrouble(Linux.Kind(error), L.T($"Die Datei konnte nicht geöffnet werden (Fehler {error})", $"Could not open the file (error {error})"));
#endif

    /// <summary>The text of a file, or null if it is something else. `cut` tells that the file goes on, so that the end may be half a character.</summary>
    internal static string DecodeText(byte[] bytes, bool cut) {
      var length = bytes.Length;
      if (length >= 2 && bytes[0] == 0xff && bytes[1] == 0xfe) return Encoding.Unicode.GetString(bytes, 2, length - 2 & ~1);
      if (length >= 2 && bytes[0] == 0xfe && bytes[1] == 0xff) return Encoding.BigEndianUnicode.GetString(bytes, 2, length - 2 & ~1);
      if (length >= 5 && bytes[0] == '%' && bytes[1] == 'P' && bytes[2] == 'D' && bytes[3] == 'F' && bytes[4] == '-') return null;
      var odd = 0;
      foreach (var b in bytes) {
        if (b == 0) return null;
        if (b < 9 || b > 13 && b < 32 && b != 27) odd++;
      }
      if (odd > length / 200) return null;
      var start = length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ? 3 : 0;
      try {
        return new UTF8Encoding(false, true).GetString(bytes, start, (cut ? WholeCharacters(bytes) : length) - start);
      } catch (ArgumentException) {
        var text = new char[length];
        for (var i = 0; i < length; i++) text[i] = bytes[i] >= 0x80 && bytes[i] < 0xa0 ? Western[bytes[i] - 0x80] : (char)bytes[i];
        return new string(text);
      }
    }

    /// <summary>The length without a character that is cut in half at the end.</summary>
    private static int WholeCharacters(byte[] bytes) {
      for (var back = 1; back <= 3 && back <= bytes.Length; back++) {
        var b = bytes[bytes.Length - back];
        if (b < 0x80) break;
        if (b < 0xc0) continue;
        return back < (b >= 0xf0 ? 4 : b >= 0xe0 ? 3 : 2) ? bytes.Length - back : bytes.Length;
      }
      return bytes.Length;
    }

    /// <summary>Looks again, as things may have changed since the folder was read. Null if it must not be read.</summary>
    private static Entry Readable(string path) {
      var entry = Disk.Look(path);
      return entry.IsLink || entry.OnlineOnly || entry.IsFolder ? null : entry;
    }

    /// <summary>
    /// From the BGRA of Windows. The colours are not multiplied with alpha: that was measured with half transparent pictures of all sizes and with
    /// symbols, although one often reads otherwise.
    /// </summary>
    internal static void ToRgba(byte[] pixels) {
      // Pictures without transparency may have 0 everywhere instead of 255.
      var opaque = true;
      for (var i = 3; i < pixels.Length && opaque; i += 4) opaque = pixels[i] == 0;
      for (var i = 0; i < pixels.Length; i += 4) {
        (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        if (opaque) pixels[i + 3] = 255;
      }
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    /// <summary>As Windows calls it, which often names the program. If Windows speaks another language, only for types that are not known here.</summary>
    private static string TypeOf(Entry entry) => (Win32.SpeaksAlike ? "" : Kinds.Name(entry)) is var own && own != "" ? own : Win32.TypeName(entry.Name, entry.IsFolder);

    private static List<(string, string)> Facts(string path) {
      var entry = Disk.Look(path);
      var attributes = Win32.GetFileAttributesW(Paths.Raw(path));
      var list = new List<(string, string)>();
      void Add(string name, string value) {
        if (!string.IsNullOrEmpty(value)) list.Add((name, value));
      }
      Add(L.T("Name", "Name"), entry.Name);
      Add(L.T("Art", "Type"), Paths.IsRoot(path) ? L.T("Laufwerk", "Drive") : entry.IsLink ? L.T("Verknüpfung", "Link") + (entry.IsFolder ? L.T(" zu einem Ordner", " to a folder") : L.T(" zu einer Datei", " to a file")) : TypeOf(entry));
      Add(L.T("Ort", "Location"), Paths.Parent(path));
      if (!entry.IsFolder && entry.Size >= 0) Add(L.T("Größe", "Size"), entry.Size < 1024 ? $"{Format.Number(entry.Size)} Bytes" : $"{Format.Size(entry.Size)} ({Format.Number(entry.Size)} Bytes)");
      Add(L.T("Geändert", "Modified"), Format.Date(entry.Modified));
      Add(L.T("Erstellt", "Created"), Format.Date(entry.Created));
      // Windows says that all drives are hidden.
      if (attributes != Win32.NoAttributes && !Paths.IsRoot(path)) {
        var marks = new List<string>();
        void Mark(uint bit, string name) {
          if ((attributes & bit) != 0) marks.Add(name);
        }
        // Folders have the first one for other reasons.
        if (!entry.IsFolder) Mark(0x1, L.T("schreibgeschützt", "read-only"));
        Mark(0x2, L.T("versteckt", "hidden"));
        Mark(0x4, L.T("System", "system"));
        Mark(0x800, L.T("komprimiert", "compressed"));
        Mark(0x4000, L.T("verschlüsselt", "encrypted"));
        if (entry.OnlineOnly) marks.Add(L.T("nur online", "only online"));
        Add(L.T("Merkmale", "Attributes"), string.Join(", ", marks));
      }
      return list;
    }

    /// <summary>What a file tells about itself, for the types where that is quick.</summary>
    private static List<(string, string)> Details(string path) {
      var list = new List<(string, string)>();
      var entry = Readable(path);
      if (entry == null) return list;
      var kind = Kinds.Of(entry);
      if (kind != FileKind.Picture && kind != FileKind.Film && kind != FileKind.Sound && kind != FileKind.Document && kind != FileKind.Pdf) return list;
      using (var properties = Win32.OpenProperties(path)) {
        if (properties == null) return list;
        void Add(string name, string value) {
          if (!string.IsNullOrEmpty(value)) list.Add((name, value.Length > 300 ? value.Substring(0, 300) + " …" : value));
        }
        void AddSize(ulong width, ulong height) {
          if (width > 0 && height > 0) Add(L.T("Maße", "Dimensions"), $"{width} × {height}");
        }
        if (kind == FileKind.Picture) {
          AddSize(properties.Number("System.Image.HorizontalSize"), properties.Number("System.Image.VerticalSize"));
          var taken = properties.Time("System.Photo.DateTaken");
          if (taken != default) Add(L.T("Aufgenommen", "Taken"), Format.Date(taken));
          Add(L.T("Kamera", "Camera"), properties.Text("System.Photo.CameraModel"));
        } else if (kind == FileKind.Film || kind == FileKind.Sound) {
          AddSize(properties.Number("System.Video.FrameWidth"), properties.Number("System.Video.FrameHeight"));
          var ticks = properties.Number("System.Media.Duration");
          if (ticks > 0 && ticks < long.MaxValue) Add(L.T("Dauer", "Length"), Format.Duration(TimeSpan.FromTicks((long)ticks)));
          Add(L.T("Titel", "Title"), properties.Text("System.Title"));
          Add(L.T("Interpret", "Artist"), properties.Text("System.Music.Artist"));
          Add(L.T("Album", "Album"), properties.Text("System.Music.AlbumTitle"));
        } else {
          Add(L.T("Titel", "Title"), properties.Text("System.Title"));
          Add(L.T("Verfasst von", "Author"), properties.Text("System.Author"));
          var pages = properties.Number("System.Document.PageCount");
          if (pages > 0) Add(L.T("Seiten", "Pages"), Format.Number((long)pages));
        }
      }
      return list;
    }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    private static List<(string, string)> Facts(string path) {
      var entry = Disk.Look(path);
      var facts = Linux.Look(path);
      var list = new List<(string, string)>();
      void Add(string name, string value) {
        if (!string.IsNullOrEmpty(value)) list.Add((name, value));
      }
      Add(L.T("Name", "Name"), entry.Name);
      Add(L.T("Art", "Type"), Paths.IsRoot(path) ? L.T("Datenträger", "Volume") : entry.IsLink ? L.T("Verknüpfung", "Link") + (entry.IsFolder ? L.T(" zu einem Ordner", " to a folder") : L.T(" zu einer Datei", " to a file")) : Linux.TypeName(entry));
      Add(L.T("Ort", "Location"), Paths.Parent(path));
      if (!entry.IsFolder && entry.Size >= 0) Add(L.T("Größe", "Size"), entry.Size < 1024 ? $"{Format.Number(entry.Size)} Bytes" : $"{Format.Size(entry.Size)} ({Format.Number(entry.Size)} Bytes)");
      Add(L.T("Geändert", "Modified"), Format.Date(entry.Modified));
      Add(L.T("Erstellt", "Created"), Format.Date(entry.Created));
      Add(L.T("Rechte", "Permissions"), Linux.ModeString(facts.Mode));
      if (!Paths.IsRoot(path)) {
        var marks = new List<string>();
        void Mark(bool on, string name) {
          if (on) marks.Add(name);
        }
        // The rights of a link say nothing, and those of a folder something else.
        Mark(facts.IsRegular && (facts.Mode & 0x92 /* 0222 */) == 0, L.T("schreibgeschützt", "read-only"));
        Mark(entry.Hidden, L.T("versteckt", "hidden"));
        Mark((facts.Attributes & Linux.STATX_ATTR_COMPRESSED) != 0, L.T("komprimiert", "compressed"));
        Mark((facts.Attributes & Linux.STATX_ATTR_ENCRYPTED) != 0, L.T("verschlüsselt", "encrypted"));
        Add(L.T("Merkmale", "Attributes"), string.Join(", ", marks));
      }
      if (entry.Lossy) Add(L.T("Hinweis", "Note"), L.T("Ungültige UTF-8-Bytes im Namen (Änderungen gesperrt)", "Invalid UTF-8 bytes in name (changes locked)"));
      return list;
    }

    private static List<(string, string)> Details(string path) {
      var entry = Readable(path);
      if (entry == null) return new List<(string, string)>();
      return Linux.ProbeDetails(path, Kinds.Of(entry), CancellationToken.None);
    }
#endif
  }

  /// <summary>
  /// Two threads as the Shell of Windows needs them. A damaged file or a slow drive can keep it waiting forever. Then the task fails in time, a new thread
  /// goes on with the others, and the old one is left behind until it returns.
  /// </summary>
  internal static class ShellThreads {
    private const int Threads = 2, MaxStuck = 6, MaxFailures = 3;

    private sealed class Job {
      public Action Run, GiveUp;
      public Func<bool> Done;
      public string Suspect;
      public int Patience;
    }

    private static readonly object gate = new object();
    private static readonly List<Job> waiting = new List<Job>();
    /// <summary>How often a type of file on a host kept a thread waiting.</summary>
    private static readonly Dictionary<string, int> failures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private static int running, idle, stuck;

    /// <summary>The last one asked for comes first. Fails with FileTrouble: Unreachable if it takes longer than `patience` milliseconds, Cancelled.</summary>
    public static Task<T> Run<T>(string path, string purpose, int patience, CancellationToken stop, Func<T> work) {
      var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
      var suspect = $"{purpose} {(path.Length < 3 ? path : Paths.RootOf(path))} {Kinds.Extension(path)}";
      var cancel = stop.Register(() => answer.TrySetException(Cancelled()));
      var job = new Job { Suspect = suspect, Patience = patience, Done = () => answer.Task.IsCompleted, GiveUp = () => answer.TrySetException(TooLong()) };
      job.Run = () => {
        try {
          answer.TrySetResult(work());
        } catch (FileTrouble trouble) {
          answer.TrySetException(trouble);
        } catch (Exception error) {
          answer.TrySetException(new FileTrouble(Trouble.Other, error.Message, error));
        }
        cancel.Dispose();
      };
      lock (gate) {
        if (stuck >= MaxStuck || failures.TryGetValue(suspect, out var count) && count >= MaxFailures) {
          job.GiveUp();
          return answer.Task;
        }
        waiting.Add(job);
        if (waiting.Count > idle && running < Threads) Begin();
        Monitor.Pulse(gate);
      }
      return answer.Task;
    }

    /// <summary>A thread that can use the Shell.</summary>
    public static void Start(string name, Action work) {
      var thread = new Thread(() => {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Win32.NoDialogs();
        // Single-threaded, and without the old way of talking between windows.
        var ready = Win32.CoInitializeEx(IntPtr.Zero, 2 | 4) >= 0;
        try {
          work();
        } finally {
          if (ready) Win32.CoUninitialize();
          DiskThreads.Leave();
        }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        Linux.NoDialogs();
        try {
          work();
        } finally {
          DiskThreads.Leave();
        }
#endif
      }) { IsBackground = true, Name = "NeuroGrid " + name };
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      thread.SetApartmentState(ApartmentState.STA);
#endif
      thread.Start();
    }

#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>The program ends. Mono hangs while it ends if two threads still wait for the same lock, so the idle ones leave now. After DiskThreads.LetGo.</summary>
    internal static void LetGo() {
      lock (gate) Monitor.PulseAll(gate);
    }
#endif

    /// <summary>Call with the lock.</summary>
    private static void Begin() {
      running++;
      Start("Shell", Work);
    }

    private static void Work() {
      while (true) {
        Job job;
        lock (gate) {
          // It does not stay for long: a thread like this would have to answer windows all the time.
          if (waiting.Count == 0) {
            idle++;
            var called = Monitor.Wait(gate, 3000);
            idle--;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
            if (DiskThreads.IsLetGo) {
              running--;
              return;
            }
#endif
            if (waiting.Count == 0) {
              if (called) continue;
              running--;
              return;
            }
          }
          job = waiting[waiting.Count - 1];
          waiting.RemoveAt(waiting.Count - 1);
        }
        if (job.Done()) continue;
        // 0 while at work, 1 when it is over, 2 when it was given up.
        var state = 0;
        using (new Timer(_ => {
          if (Interlocked.CompareExchange(ref state, 2, 0) != 0) return;
          lock (gate) {
            stuck++;
            running--;
            failures[job.Suspect] = failures.TryGetValue(job.Suspect, out var count) ? count + 1 : 1;
            if (stuck >= MaxStuck) {
              foreach (var other in waiting) other.GiveUp();
              waiting.Clear();
            } else if (waiting.Count > 0) {
              Begin();
            }
          }
          job.GiveUp();
        }, null, job.Patience, Timeout.Infinite)) job.Run();
        if (Interlocked.CompareExchange(ref state, 1, 0) == 0) continue;
        // Another thread has taken over.
        lock (gate) stuck--;
        return;
      }
    }

    private static FileTrouble Cancelled() => new FileTrouble(Trouble.Cancelled, L.T("Abgebrochen", "Cancelled"));
    private static FileTrouble TooLong() => new FileTrouble(Trouble.Unreachable, L.T("Antwortet nicht", "Does not answer"));
  }
}
