using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Whoever clicks on NeuroGrid once more wants to see what is open already. Two windows would also overwrite each other's settings, as each keeps them all.
  /// </summary>
  static class OnlyOne {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    const int Restore = 9, WaitMs = 2500;
    static IntPtr sign;

    /// <summary>
    /// Shows the NeuroGrid that is open already and tells whether there is one. A start with an argument, such as a folder, goes on by itself,
    /// and so does the start that Xr makes, as the program before it is still about to end then.
    /// </summary>
    public static bool ShowOther() {
      sign = CreateMutexW(IntPtr.Zero, 0, Sign());
      if (sign == IntPtr.Zero || Marshal.GetLastWin32Error() != AlreadyExists || Environment.GetCommandLineArgs().Length > 1) return false;
      // The other one may be about to begin, or to end.
      for (var waited = 0; waited < WaitMs; waited += 100) {
        var window = Find();
        if (window != IntPtr.Zero) {
          if (IsIconic(window)) ShowWindow(window, Restore);
          SetForegroundWindow(window);
          return true;
        }
        if (!OtherRuns()) return false;
        Thread.Sleep(100);
      }
      return false;
    }

    /// <summary>Everything is saved, so the next one may begin.</summary>
    public static void LetGo() {
      if (sign != IntPtr.Zero) CloseHandle(sign);
      sign = IntPtr.Zero;
    }

    /// <summary>Only for those that keep their settings in the same place. A name must not have a backslash.</summary>
    static string Sign() {
      var number = 14695981039346656037UL;
      foreach (var letter in Store.DefaultFolder.ToUpperInvariant()) number = (number ^ letter) * 1099511628211UL;
      return "NeuroGrid-Window-" + number.ToString("x16");
    }

    static bool OtherRuns() {
      CloseHandle(sign);
      sign = CreateMutexW(IntPtr.Zero, 0, Sign());
      return Marshal.GetLastWin32Error() == AlreadyExists;
    }

    /// <summary>One that hangs is of no use.</summary>
    static IntPtr Find() {
      for (var window = IntPtr.Zero; (window = FindWindowExW(IntPtr.Zero, window, "UnityWndClass", Application.productName)) != IntPtr.Zero;) {
        GetWindowThreadProcessId(window, out var process);
        if (process != GetCurrentProcessId() && IsWindowVisible(window) && !IsHungAppWindow(window)) return window;
      }
      return IntPtr.Zero;
    }

    const int AlreadyExists = 183;
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateMutexW(IntPtr security, int own, string name);
    [DllImport("kernel32")] static extern int CloseHandle(IntPtr handle);
    [DllImport("kernel32")] static extern uint GetCurrentProcessId();
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string kind, string title);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr window);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    const int WaitMs = 2500;
    static SingleStart start;

    /// <summary>
    /// Shows the NeuroGrid that is open already and tells whether there is one. A start with an argument, such as a folder, goes on by itself.
    /// Whether it does or not, it takes the lock if that is free, so that the next start finds it.
    /// </summary>
    public static bool ShowOther() {
      var folder = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
      if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) folder = Store.DefaultFolder;
      try {
        Directory.CreateDirectory(folder);
      } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) {
        return false;
      }
      start = new SingleStart(folder, "neurogrid-" + Sign(), Show);
      if (start.Take()) return false;
      if (Environment.GetCommandLineArgs().Length == 1 && start.ShowOther(WaitMs)) return true;
      start.TakeLater();
      return false;
    }

    /// <summary>Wayland does not let a window come to the front by itself, so a note has to do. One that hangs or is about to end does not answer.</summary>
    static void Show(Action answer) => Main.Post(() => {
      if (Main.Ending) return;
      Ng.Dialogs?.Notice(L.T("NeuroGrid ist bereits geöffnet.", "NeuroGrid is already open."), NoticeKind.Good);
      answer();
    });

    /// <summary>Everything is saved, so the next one may begin.</summary>
    public static void LetGo() => start?.LetGo();

    static string Sign() {
      var number = 14695981039346656037UL;
      foreach (var letter in Store.DefaultFolder) number = (number ^ letter) * 1099511628211UL;
      return number.ToString("x16");
    }
#endif
  }
}
