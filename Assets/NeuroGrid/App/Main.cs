using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>The way back to the main thread, and the way out of the program. Exists from the start, nobody has to create it.</summary>
  [DefaultExecutionOrder(-200)]
  public sealed class Main : MonoBehaviour {
    /// <summary>
    /// A headset or a drive that no longer answers must not keep the program from ending. Tidying up after a job that is stopped takes up to
    /// 15 seconds. After everything is saved Unity takes most of a second to end, but more than 6 on a computer that is busy. Nobody sees that any more.
    /// </summary>
    const int FarewellMs = 8000, FarewellBusyMs = 20_000, SavedMs = 15_000;

    static readonly ConcurrentQueue<Action> posts = new ConcurrentQueue<Action>();
    static Main instance;

    public static bool Ending { get; private set; }
    /// <summary>While a job tidies up at the end and the window is still there. Only on Linux, as Windows hides the window at once.</summary>
    public static bool Leaving { get; private set; }
    /// <summary>Raised once, before anything is taken apart. Whoever writes or still has to save something finishes here.</summary>
    public static event Action Ends;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Create() {
      if (!Application.isEditor && OnlyOne.ShowOther()) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        TerminateProcess(GetCurrentProcess(), 0);
#else
        _exit(0);
#endif
      }
      instance = new GameObject("Main").AddComponent<Main>();
      DontDestroyOnLoad(instance.gameObject);
      Application.wantsToQuit += MayQuit;
    }

    /// <summary>The user closed the window. While there is work going on, they are asked first, as with Jack Out.</summary>
    static bool MayQuit() {
#if !UNITY_STANDALONE_WIN && !UNITY_EDITOR_WIN
      if (Leaving) return false;
#endif
      if (Ending || Ng.Jobs is not { Busy: true } || Ng.Hub == null || Ng.Dialogs == null) {
#if !UNITY_STANDALONE_WIN && !UNITY_EDITOR_WIN
        if (!Ending && !Application.isEditor) {
          Quit();
          return false;
        }
#endif
        return true;
      }
      Ng.Hub.JackOut();
      return false;
    }

    /// <summary>Runs something on the main thread, at the beginning of the next frame. For any thread.</summary>
    public static void Post(Action action) => posts.Enqueue(action);

    public static Coroutine Run(IEnumerator steps) => instance.StartCoroutine(steps);
    public static void Stop(Coroutine running) {
      if (running != null && instance) instance.StopCoroutine(running);
    }

    /// <summary>Ends the program. Unlike Application.Quit it also gets there if something hangs on the way.</summary>
    public static void Quit(int code = 0) {
      if (Ending) return;
#if !UNITY_STANDALONE_WIN && !UNITY_EDITOR_WIN
      if (!Application.isEditor) {
        Run(Leave(code));
        return;
      }
#endif
      Finish(code);
      Application.Quit(code);
    }

#if !UNITY_STANDALONE_WIN && !UNITY_EDITOR_WIN
    /// <summary>
    /// The window cannot be hidden here, and the desktop offers to kill one that stands still, in the middle of tidying up. So what takes long is waited for while the picture goes on
    /// and says what happens.
    /// </summary>
    static IEnumerator Leave(int code) {
      Ending = Leaving = true;
      tidying = new Thread(() => {
        try {
          Ng.Store?.Flush();
          Ng.Jobs?.Dispose();
        } catch (Exception error) {
          Debug.LogException(error);
        }
      }) { IsBackground = true, Name = "NeuroGrid Leave" };
      tidying.Start();
      new Thread(() => {
        Thread.Sleep(FarewellBusyMs + FarewellMs);
        // The picture hangs, so Finish never came. The settings are saved by now, and the jobs had their time.
        if (Leaving) _exit(1);
      }) { IsBackground = true, Name = "NeuroGrid Leave watch" }.Start();
      Alarm(FarewellBusyMs + FarewellMs);
      var begin = Time.realtimeSinceStartup;
      // Not for the moment it usually takes, and again before the note goes away.
      for (var tell = begin + NoteAfter; tidying.IsAlive && Time.realtimeSinceStartup - begin < FarewellBusyMs / 1000f;) {
        if (Time.realtimeSinceStartup > tell) {
          tell = Time.realtimeSinceStartup + NoteAgain;
          try {
            Ng.Dialogs?.Notice(L.T("NeuroGrid wird beendet und räumt noch auf …", "NeuroGrid is closing and still tidying up …"));
          } catch (Exception error) {
            // Or this would stop here for good, with a window that cannot be closed any more.
            Debug.LogException(error);
          }
        }
        yield return null;
      }
      Finish(code);
      Application.Quit(code);
    }
    const float NoteAfter = 0.15f, NoteAgain = 2;
    static Thread tidying;
#endif

    void Update() {
      // Only what is there now, so that an action that posts itself again does not hold up the picture.
      for (var left = posts.Count; left > 0 && posts.TryDequeue(out var action); left--) {
        try {
          action();
        } catch (Exception error) {
          Debug.LogException(error);
        }
      }
    }

    /// <summary>The user closed the window.</summary>
    void OnApplicationQuit() {
#if !UNITY_STANDALONE_WIN && !UNITY_EDITOR_WIN
      // Unity did not ask, so there is no time for a picture. The jobs still have to tidy up.
      if (Leaving) {
        tidying.Join(FarewellBusyMs);
        Finish();
      }
#endif
      if (!Ending) Finish();
    }

    static void Finish(int code = 0) {
      Ending = true;
      Leaving = false;
      var busy = Ng.Jobs is { Busy: true };
      if (!Application.isEditor) {
        new Thread(() => {
          for (var left = busy ? FarewellBusyMs : FarewellMs; left > 0 && !saved; left -= 100) Thread.Sleep(100);
          if (saved) Thread.Sleep(SavedMs);
          // Nothing is lost if everything is saved, so that is no failure.
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
          TerminateProcess(GetCurrentProcess(), saved ? code : 1);
#else
          _exit(saved ? code : 1);
#endif
        }) { IsBackground = true, Name = "Farewell" }.Start();
        // For the user it is over now, whatever still has to be waited for.
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        HideWindow();
#else
        Alarm(busy ? FarewellBusyMs : FarewellMs);
#endif
      }
      try {
        Ng.Store?.Flush();
        Disk.LetGo();
        Xr.Close();
      } catch (Exception error) {
        Debug.LogException(error);
      }
      if (Ends != null) {
        foreach (Action each in Ends.GetInvocationList()) {
          try {
            each();
          } catch (Exception error) {
            Debug.LogException(error);
          }
        }
      }
      saved = true;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      if (!Application.isEditor) Alarm(SavedMs);
#endif
      OnlyOne.LetGo();
    }
    static volatile bool saved;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    static void HideWindow() => EnumThreadWindows(GetCurrentThreadId(), Hide, IntPtr.Zero);

    [AOT.MonoPInvokeCallback(typeof(WindowFound))]
    static bool Hide(IntPtr window, IntPtr _) {
      if (IsWindowVisible(window)) ShowWindow(window, 0);
      return true;
    }

    delegate bool WindowFound(IntPtr window, IntPtr _);
    [DllImport("user32")] static extern bool EnumThreadWindows(uint thread, WindowFound found, IntPtr _);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32")] static extern int TerminateProcess(IntPtr process, int code);
#else
    /// <summary>
    /// If a thread is stuck in the kernel, a garbage collection stops all others for good, the one that says farewell as well. Then the kernel ends the program
    /// with a signal, a little later than that thread would have. Replaces the alarm before.
    /// </summary>
    static void Alarm(int milliseconds) => alarm((uint)milliseconds / 1000 + 2);

    [DllImport("libc.so.6")] static extern uint alarm(uint seconds);
    /// <summary>At once. Environment.Exit waits for all threads, also for one that waits for a drive that does not answer.</summary>
    [DllImport("libc.so.6")] static extern void _exit(int code);
#endif
  }
}
