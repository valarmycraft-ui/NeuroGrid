using System;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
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
    const int O_RDWR = 0x2, O_CREAT = 0x40, O_CLOEXEC = 0x80000, LOCK_EX = 2, LOCK_NB = 4;
    static int lockFd = -1;
    static string sockPath;
    static Socket listener;
    static volatile bool stopServer;

    public static bool ShowOther() {
      if (Environment.GetCommandLineArgs().Length > 1) return false;
      var dir = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
      if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = Store.DefaultFolder;
      try { Directory.CreateDirectory(dir); } catch { return false; }

      var id = Sign();
      var lockPath = Path.Combine(dir, "neurogrid-" + id + ".lock");
      sockPath = Path.Combine(dir, "neurogrid-" + id + ".sock");

      lockFd = open(lockPath, O_RDWR | O_CREAT | O_CLOEXEC, 0x180 /* 0600 */);
      if (lockFd < 0) return false;
      if (flock(lockFd, LOCK_EX | LOCK_NB) != 0) {
        close(lockFd);
        lockFd = -1;
        // Another instance holds the lock: notify it via Unix socket.
        NotifyOther(sockPath);
        return true;
      }

      StartListener(sockPath);
      return false;
    }

    static void NotifyOther(string path) {
      try {
        using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        client.Connect(new UnixDomainSocketEndPoint(path));
        var msg = Encoding.UTF8.GetBytes("show\n");
        client.Send(msg);
      } catch { }
    }

    static void StartListener(string path) {
      try { if (File.Exists(path)) File.Delete(path); } catch { }
      try {
        listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen(4);
        new Thread(() => {
          while (!stopServer) {
            try {
              using var client = listener.Accept();
              var buf = new byte[64];
              var n = client.Receive(buf);
              if (n > 0) {
                Main.Post(() => Ng.Dialogs?.Notice(L.T("NeuroGrid ist bereits geöffnet.", "NeuroGrid is already open."), NoticeKind.Good));
              }
            } catch {
              if (stopServer) break;
            }
          }
        }) { IsBackground = true, Name = "NeuroGrid OnlyOne" }.Start();
      } catch { }
    }

    public static void LetGo() {
      stopServer = true;
      try { listener?.Dispose(); } catch { }
      listener = null;
      if (!string.IsNullOrEmpty(sockPath)) {
        try { if (File.Exists(sockPath)) File.Delete(sockPath); } catch { }
      }
      if (lockFd >= 0) {
        close(lockFd);
        lockFd = -1;
      }
    }

    static string Sign() {
      var number = 14695981039346656037UL;
      foreach (var letter in Store.DefaultFolder) number = (number ^ letter) * 1099511628211UL;
      return number.ToString("x16");
    }

    [DllImport("libc.so.6", SetLastError = true)] static extern int open(string pathname, int flags, uint mode);
    [DllImport("libc.so.6", SetLastError = true)] static extern int close(int fd);
    [DllImport("libc.so.6", SetLastError = true)] static extern int flock(int fd, int operation);
#endif
  }
}
