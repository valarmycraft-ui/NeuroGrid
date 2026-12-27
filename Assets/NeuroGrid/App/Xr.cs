#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using Debug = UnityEngine.Debug;

namespace NeuroGrid.App {
  public enum XrState { Off, Starting, Running, NoHeadset, NoAnswer, Lost }

  /// <summary>
  /// Finds the headset, and goes on with mouse and screen if there is none or it disappears. Arguments: --desktop never looks for one,
  /// --vr also starts SteamVR for it if another VR system is there too.
  /// </summary>
  public static class Xr {
    /// <summary>SteamVR may have to start first.</summary>
    const int PatienceMs = 60_000;
    /// <summary>While nobody sees the picture, nothing else keeps the graphics card from drawing as much as it can.</summary>
    const int UnseenRate = 72, IdleRate = 30;
    const float SeenSeconds = 0.3f;
    const string RuntimeVariable = "XR_RUNTIME_JSON", Again = "--vr-next=", GaveUp = "--vr-silent";

    public static XrState State { get; private set; }
    /// <summary>Raised on the main thread.</summary>
    public static event Action Changed;
    /// <summary>Name of the VR system, "" without one.</summary>
    public static string Runtime { get; private set; } = "";

    /// <summary>What the user should know about it, "" if there is nothing to say.</summary>
    public static string Reason => State switch {
      XrState.Starting => L.T("Suche die Brille …", "Looking for the headset …"),
      XrState.NoHeadset => L.T("Keine Brille gefunden. Das macht nichts: Alles geht auch hier am Bildschirm mit Maus und Tastatur. Für VR verbinde die Quest mit dem PC (Virtual Desktop, Quest Link oder Steam Link) und setz sie auf.",
        "No headset found. That is fine: everything also works here on the screen with mouse and keyboard. For VR connect the Quest to the PC (Virtual Desktop, Quest Link or Steam Link) and put it on."),
      XrState.NoAnswer => L.T("Das VR-System hat nicht geantwortet. Beende SteamVR und versuch es noch einmal.", "The VR system did not answer. Close SteamVR and try again."),
      XrState.Lost => L.T("Die Verbindung zur Brille ist weg. Du kannst hier am Bildschirm weiterarbeiten.", "The headset is gone. You can go on here on the screen."),
      _ => "",
    };

    static readonly string[] arguments = Environment.GetCommandLineArgs();
    static bool Has(string argument) => arguments.Contains(argument, StringComparer.OrdinalIgnoreCase);
    internal static bool WantsDesktop => Has("--desktop");

    /// <summary>The headset may not know where the floor is. Then the eyes start at the height of 0.</summary>
    internal static bool EyeLevel { get; private set; }

    static XRInputSubsystem input;
    static bool listening;
    static volatile bool answered;

    static void Set(XrState state) {
      State = state;
      Changed?.Invoke();
      XrBoard.Show(state);
    }

    // --- Start ---

    /// <summary>For the start of the program, after the rig is there: run it with Main.Run. The rig is in the right mode when it is done.</summary>
    public static IEnumerator Begin() {
      // {"do":"headset","state":"Lost"} only says so, as nothing may look for one while a simulation runs.
      Simulation.On("headset", line => Set((XrState)Enum.Parse(typeof(XrState), (string)line["state"])));
      if (Simulation.Active || WantsDesktop) {
        if (Has(GaveUp)) Set(XrState.NoAnswer);
        yield break;
      }
      yield return Search(true);
    }

    /// <summary>Looks for a headset once more, on a wish of the user. Everything stays as it is if there is none.</summary>
    public static IEnumerator Retry() {
      if (Simulation.Active || State == XrState.Running || State == XrState.Starting) yield break;
      yield return Search(false);
    }

    static IEnumerator Search(bool early) {
      Set(XrState.Starting);
      var systems = Task.Run(() => Systems(Has("--vr") || !early));
      while (!systems.IsCompleted) yield return null;
      var found = systems.IsFaulted ? new List<string> { null } : systems.Result;
      var next = early ? arguments.FirstOrDefault(argument => argument.StartsWith(Again, StringComparison.Ordinal)) : null;
      if (next != null) found = new List<string> { next.Length > Again.Length ? next.Substring(Again.Length) : null };
      for (var i = 0; i < found.Count; i++) {
        yield return Try(found[i], early);
        if (State == XrState.Running) yield break;
        // A second VR system wants a fresh program: the first one may have left threads and libraries behind.
        // Later on it has to do without, as the user would lose what they have open.
        if (early && i + 1 < found.Count && StartAgain(null, Again + found[i + 1])) {
          Main.Quit();
          while (true) yield return null;
        }
      }
      Set(XrState.NoHeadset);
    }

    static IEnumerator Try(string file, bool early) {
      Debug.Log("VR-System: " + (file ?? "Windows-Vorgabe"));
      if (file != null) SetEnvironmentVariableW(RuntimeVariable, file);
      Listen();
      answered = false;
      var room = early ? null : Ng.Rooms?.Path;
      new Thread(() => Watch(room)) { IsBackground = true, Name = "VR-Start" }.Start();
      // The window shall show what is going on first, as nothing moves while the VR system starts.
      for (var until = Time.realtimeSinceStartup + SeenSeconds; Time.realtimeSinceStartup < until;) yield return null;
      var manager = XRGeneralSettings.Instance.Manager;
      yield return manager.InitializeLoader();
      // Unlike StartSubsystems, this tells whether it worked. The headset may still be asleep.
      var works = manager.activeLoader != null && manager.activeLoader.Start();
      answered = true;
      if (!works) {
        if (manager.activeLoader != null) manager.DeinitializeLoader();
        if (file != null) SetEnvironmentVariableW(RuntimeVariable, null);
        yield break;
      }
      Runtime = OpenXRRuntime.name;
      input = manager.activeLoader.GetLoadedSubsystem<XRInputSubsystem>();
      if (input != null) {
        input.trackingOriginUpdated += MiddleMoved;
        input.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor);
      }
      floorTold = false;
      Ng.Rig.Switch(RigMode.Vr);
      Set(XrState.Running);
      Debug.Log("VR läuft mit " + Runtime);
    }

    static void Listen() {
      if (listening) return;
      listening = true;
      OpenXRRuntime.retryInitializationOnFormFactorErrors = false;
      // It would try to come back only once, and leave us without a headset and without a word if that fails.
      OpenXRRuntime.wantsToRestart += () => false;
      OpenXRRuntime.wantsToQuit += () => {
        // By now everything of it is shut down. It would end the program with it, but someone may be in the middle of something.
        Debug.Log(Sight.Dismissed ? "In der Brille beendet" : "Die Brille ist weg");
        if (Sight.Dismissed && Ng.Jobs is not { Busy: true }) Main.Quit();
        Forget();
        Set(XrState.Lost);
        return false;
      };
    }

    /// <summary>
    /// A VR system that hangs also stops this program, so the only way out is a new one without VR. It goes on in the same room, and not
    /// before all jobs are done, as they go on meanwhile.
    /// </summary>
    static void Watch(string room) {
      for (var waited = 0; waited < PatienceMs; waited += 100) {
        if (answered || Main.Ending) return;
        Thread.Sleep(100);
      }
      while (Ng.Jobs is { Busy: true }) {
        if (answered || Main.Ending) return;
        Thread.Sleep(100);
      }
      Ng.Store?.Flush();
      if (!answered && StartAgain(room, "--desktop", GaveUp)) Process.GetCurrentProcess().Kill();
    }

    /// <summary>`room` is where to begin, null for what this program was told.</summary>
    static bool StartAgain(string room, params string[] more) {
      // The new one finds out by itself.
      SetEnvironmentVariableW(RuntimeVariable, null);
      try {
        var kept = arguments.Skip(1).Where(argument => !argument.StartsWith(Again, StringComparison.Ordinal)).Concat(more);
        // The first folder counts.
        if (!string.IsNullOrEmpty(room)) kept = kept.Prepend(room);
        var line = new StringBuilder("\"" + ProgramFile() + "\"");
        // Backslashes before a quotation mark count only half.
        foreach (var argument in kept) line.Append(" \"").Append(argument).Append('\\', argument.Length - argument.TrimEnd('\\').Length).Append('"');
        var start = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>() };
        if (!CreateProcessW(null, line, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref start, out var made)) return false;
        CloseHandle(made.process);
        CloseHandle(made.thread);
        return true;
      } catch (Exception error) {
        Debug.LogException(error);
        return false;
      }
    }

    static string ProgramFile() {
      var name = new StringBuilder(32768);
      GetModuleFileNameW(IntPtr.Zero, name, name.Capacity);
      return name.ToString();
    }

    // --- Which system ---

    /// <summary>
    /// Description files of the VR systems to try, best one first. Null stands for the one that is set in Windows. Virtual Desktop can show us without SteamVR in between,
    /// but if SteamVR is running already, it has the headset. SteamVR is not started just to find out that it has none, unless there is nothing else.
    /// </summary>
    static List<string> Systems(bool insist) {
      // Somebody chose one for this program.
      if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(RuntimeVariable))) return new List<string> { null };
      var direct = Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files", "Virtual Desktop Streamer", "OpenXR", "virtualdesktop-openxr.json");
      var running = Process.GetProcessesByName("vrserver");
      foreach (var process in running) process.Dispose();
      return Order(File.Exists(direct) ? direct : null, WindowsRuntime(), running.Length > 0, insist);
    }

    internal static List<string> Order(string direct, string windows, bool steamRuns, bool insist) {
      var systems = new List<string>();
      if (windows != "" && !(direct != null && string.Equals(windows, direct, StringComparison.OrdinalIgnoreCase))) systems.Add(null);
      if (direct == null) return systems;
      var steam = Path.GetFileName(windows).StartsWith("steamxr", StringComparison.OrdinalIgnoreCase);
      if (steam && !steamRuns && !insist) systems.Clear();
      systems.Insert(steamRuns ? systems.Count : 0, direct);
      return systems;
    }

    static string WindowsRuntime() {
      var text = new StringBuilder(1024);
      var size = text.Capacity * 2;
      return RegGetValueW(new UIntPtr(0x80000002), @"SOFTWARE\Khronos\OpenXR\1", "ActiveRuntime", 0x2, IntPtr.Zero, text, ref size) == 0 ? text.ToString() : "";
    }

    // --- While it runs ---

    static bool floorTold;
    static int rate = int.MinValue;

    /// <summary>Once per frame: how fast to draw, and whether the floor is known by now.</summary>
    internal static void Pace(RigMode mode) {
      var wanted = mode == RigMode.Vr ? Sight.Seen ? -1 : UnseenRate
        : mode == RigMode.Desktop && !Application.isFocused && !Simulation.Active ? IdleRate
        : mode == RigMode.Desktop ? Mathf.Clamp((int)Math.Round(Screen.currentResolution.refreshRateRatio.value), 60, 144) : 90;
      if (wanted != rate) Application.targetFrameRate = rate = wanted;
      if (mode != RigMode.Vr || floorTold || !Sight.Seen || input == null) return;
      // Before the headset is awake, it may not take that yet.
      floorTold = true;
      if (input.GetTrackingOriginMode() != TrackingOriginModeFlags.Floor) input.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor);
      EyeLevel = input.GetTrackingOriginMode() == TrackingOriginModeFlags.Device;
    }

    static void MiddleMoved(XRInputSubsystem _) => Ng.Rig.MiddleMoved();

    /// <summary>From the headset to the screen, on a wish of the user.</summary>
    public static void Leave() {
      if (State != XrState.Running) return;
      Close();
      Forget();
      Set(XrState.Off);
    }

    static void Forget() {
      if (input != null) input.trackingOriginUpdated -= MiddleMoved;
      input = null;
      EyeLevel = false;
      Runtime = "";
      Ng.Rig?.Switch(RigMode.Desktop);
    }

    /// <summary>Lets go of the headset.</summary>
    internal static void Close() {
      if (State != XrState.Running || XRGeneralSettings.Instance == null) return;
      var manager = XRGeneralSettings.Instance.Manager;
      if (manager == null || manager.activeLoader == null) return;
      manager.StopSubsystems();
      manager.DeinitializeLoader();
    }

    // --- Windows ---

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo {
      public int cb;
      public string reserved, desktop, title;
      public int x, y, width, height, columns, rows, fill, flags;
      public short show, extra;
      public IntPtr extraData, input, output, error;
    }

    struct ProcessInfo {
#pragma warning disable CS0649 // Windows fills them.
      public IntPtr process, thread;
      public int processId, threadId;
#pragma warning restore CS0649
    }

    // The variable has to be where the libraries of the VR system look for it, not only where .NET does.
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetEnvironmentVariableW(string name, string value);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern int GetModuleFileNameW(IntPtr module, StringBuilder name, int size);
    [DllImport("kernel32", SetLastError = true)] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessW(string program, StringBuilder line, IntPtr processRights, IntPtr threadRights, bool inherit, int flags, IntPtr environment, string folder, ref StartupInfo start, out ProcessInfo made);
    [DllImport("advapi32", CharSet = CharSet.Unicode)]
    static extern int RegGetValueW(UIntPtr key, string path, string name, int types, IntPtr type, StringBuilder text, ref int size);
  }
}
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace NeuroGrid.App {
  public enum XrState { Off, Starting, Running, NoHeadset, NoAnswer, Lost }

  /// <summary>Linux stub: OpenXR has no native Linux library in Unity's OpenXR plugin, so NeuroGrid runs desktop-only.</summary>
  public static class Xr {
    public static XrState State => XrState.Off;
    public static event Action Changed { add { } remove { } }
    public static string Runtime => "";
    public static string Reason => "";
    internal static bool WantsDesktop => true;
    internal static bool EyeLevel => false;
    public static bool Supported => false;

    public static IEnumerator Begin() {
      yield break;
    }

    public static IEnumerator Retry() {
      yield break;
    }

    internal static List<string> Order(string direct, string windows, bool steamRuns, bool insist) => new List<string>();

    internal static void Pace(RigMode mode) {
      var wanted = !Application.isFocused && !Simulation.Active ? 30
        : Mathf.Clamp((int)Math.Round(Screen.currentResolution.refreshRateRatio.value), 60, 144);
      if (Application.targetFrameRate != wanted) Application.targetFrameRate = wanted;
    }

    public static void Leave() { }
    internal static void Close() { }
  }
}
#endif
