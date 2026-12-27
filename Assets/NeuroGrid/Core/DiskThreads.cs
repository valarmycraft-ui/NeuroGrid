using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace NeuroGrid.Core {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
  /// <summary>
  /// The threads that may have to wait for a drive. A computer in the network that is switched off keeps them for 20 seconds and longer, and the program could
  /// not end before that. At the end they are called back.
  /// </summary>
  static class DiskThreads {
    const int PauseMs = 50;

    internal sealed class Known {
      public IntPtr Handle;
      /// <summary>Must not be disturbed. Changes only with a lock on this.</summary>
      public int Spared;
      /// <summary>Counts what Windows has answered, to tell slow from stuck.</summary>
      public volatile int Beats;
      public volatile bool Gone;
    }

    [ThreadStatic] static Known mine;
    static readonly List<Known> all = new List<Known>();
    static bool ending;

    /// <summary>The calling thread, once it has entered.</summary>
    public static Known Mine => mine;

    /// <summary>Every thread calls this before it touches a drive. Quick if it has done so before.</summary>
    public static void Enter() {
      if (mine != null) return;
      // To cancel what it waits for, and to see whether it still exists.
      mine = new Known { Handle = OpenThread(0x1 | 0x100000, 0, GetCurrentThreadId()) };
      lock (all) {
        // Those of the pool come and go without a word.
        all.RemoveAll(other => {
          if (WaitForSingleObject(other.Handle, 0) != 0) return false;
          Close(other);
          return true;
        });
        all.Add(mine);
        if (ending) Chase(mine);
      }
    }

    /// <summary>For threads that end.</summary>
    public static void Leave() {
      if (mine == null) return;
      lock (all) if (all.Remove(mine)) Close(mine);
      mine = null;
    }

    static void Close(Known known) {
      lock (known) {
        known.Gone = true;
        Win32.CloseHandle(known.Handle);
      }
    }

    public static void Beat() {
      if (mine != null) mine.Beats++;
    }

    /// <summary>While something is written that must not get lost.</summary>
    public static void Spare(bool spare) {
      Enter();
      lock (mine) mine.Spared += spare ? 1 : -1;
    }

    /// <summary>
    /// From now on until the end of the program, whatever these threads wait for is cancelled. Returns at once. Cancelling can get stuck itself, so each of
    /// them has another thread for that.
    /// </summary>
    public static void LetGo() {
      lock (all) {
        if (ending) return;
        ending = true;
        // Whoever ends the program may still have something to save.
        foreach (var known in all) if (known != mine) Chase(known);
      }
    }

    /// <summary>The same once for one of them, even if it was to be spared.</summary>
    public static void CallBack(Known known) => new Thread(() => {
      lock (known) if (!known.Gone) CancelSynchronousIo(known.Handle);
    }, 1 << 18) { IsBackground = true, Name = "NeuroGrid Call Back" }.Start();

    /// <summary>It is not spared any longer.</summary>
    public static void GiveUp(Known known) {
      if (known == null) return;
      lock (all) if (ending) Chase(known, true);
    }

    /// <summary>For tests, where the program goes on.</summary>
    internal static void Stay() {
      lock (all) ending = false;
    }

    static void Chase(Known known, bool always = false) {
      new Thread(() => {
        while (!known.Gone && ending) {
          lock (known) if (!known.Gone && (always || known.Spared == 0)) CancelSynchronousIo(known.Handle);
          Thread.Sleep(PauseMs);
        }
      }, 1 << 18) { IsBackground = true, Name = "NeuroGrid Let Go" }.Start();
    }

    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32")] static extern IntPtr OpenThread(uint access, int inherit, uint id);
    [DllImport("kernel32")] static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32", SetLastError = true)] static extern int CancelSynchronousIo(IntPtr thread);
  }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
  /// <summary>
  /// The threads that may have to wait for a drive. Linux cannot call them back, but Reach sees to it that they do not wait for one that does not answer, and
  /// at the end of the program it gives up sooner. One that got stuck in the kernel all the same keeps even Environment.Exit from ending the program,
  /// background thread or not, so Main ends it without asking .NET.
  /// </summary>
  static class DiskThreads {
    internal sealed class Known {
      public int Spared;
      public volatile int Beats;
      public volatile bool Gone;
    }

    [ThreadStatic] static Known mine;
    static volatile bool ending;

    public static Known Mine => mine;

    public static void Enter() {
      if (mine == null) mine = new Known();
    }

    public static void Leave() {
      if (mine != null) mine.Gone = true;
      mine = null;
    }

    public static void Beat() {
      if (mine != null) mine.Beats++;
    }

    public static void Spare(bool spare) {
      Enter();
      lock (mine) mine.Spared += spare ? 1 : -1;
    }

    public static void LetGo() => ending = true;
    public static void CallBack(Known known) { }
    public static void GiveUp(Known known) { }
    internal static void Stay() => ending = false;
    /// <summary>The program ends, and the calling thread has nothing to do that must not get lost.</summary>
    public static bool IsLetGo => ending && (mine == null || mine.Spared == 0);
  }
#endif
}
