#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace NeuroGrid.Core {
  /// <summary>
  /// Only one program may keep the settings of a folder. It holds a lock that the kernel takes back however the program ends, and listens on a socket, where another start asks it
  /// to show itself. The other one only believes an answer, as the program that holds the lock may hang or be about to end.
  /// </summary>
  public sealed unsafe class SingleStart {
    const int StepMs = 100, AnswerMs = 300;
    enum Grip { Mine, Theirs, None }

    readonly string lockPath, socketPath;
    readonly Action<Action> asked;
    readonly object gate = new object();
    int held = -1;
    Socket listener;
    bool gone;

    /// <summary>`asked` hears, on a thread of its own, that another start wants to see this program. It calls what it is given as soon as the user really sees something, or never.</summary>
    public SingleStart(string folder, string name, Action<Action> asked) {
      (lockPath, socketPath) = (Path.Combine(folder, name + ".lock"), Path.Combine(folder, name + ".sock"));
      this.asked = asked;
    }

    /// <summary>Becomes the one that others ask, if there is none yet.</summary>
    public bool Take() => Try() == Grip.Mine;

    /// <summary>
    /// Whether another program shows itself. Waits for one that is about to begin or to end, and takes its place if it goes.
    /// False means that this program has to go on by itself.
    /// </summary>
    public bool ShowOther(int patienceMs) {
      for (var begin = Disk.Now;;) {
        if (Try() != Grip.Theirs) return false;
        if (Ask()) return true;
        if (Disk.Now - begin >= patienceMs) return false;
        Thread.Sleep(StepMs);
      }
    }

    /// <summary>For a program that goes on beside the other one: as soon as that ends, the next start has to find this one.</summary>
    public void TakeLater() {
      if (Try() != Grip.Theirs) return;
      new Thread(() => {
        do Thread.Sleep(StepMs); while (Try() == Grip.Theirs);
      }) { IsBackground = true, Name = "NeuroGrid OnlyOne wait" }.Start();
    }

    /// <summary>Everything is saved, so the next one may begin.</summary>
    public void LetGo() {
      lock (gate) {
        gone = true;
        if (held < 0) return;
        try { listener?.Dispose(); } catch (SocketException) { }
        listener = null;
        // Only while the lock is held, or it could be the socket of the next one.
        RemoveSocket();
        Linux.close(held);
        held = -1;
      }
    }

    Grip Try() {
      lock (gate) {
        if (gone) return Grip.None;
        if (held >= 0) return Grip.Mine;
        int file;
        fixed (byte* path = Linux.ToBytesZ(lockPath)) file = Linux.openat(Linux.AT_FDCWD, path, Linux.O_RDWR | Linux.O_CREAT | Linux.O_NOFOLLOW | Linux.O_CLOEXEC, 0x180 /* 0600 */);
        if (file < 0) return Grip.None;
        if (Linux.flock(file, Linux.LOCK_EX | Linux.LOCK_NB) != 0) {
          var isTaken = Linux.Errno == Linux.EAGAIN;
          Linux.close(file);
          return isTaken ? Grip.Theirs : Grip.None;
        }
        held = file;
        Listen();
        return Grip.Mine;
      }
    }

    void Listen() {
      // Left by one that did not end well. Nobody listens there any more, as the lock was free.
      RemoveSocket();
      Socket mine = null;
      try {
        mine = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        mine.Bind(new UnixDomainSocketEndPoint(socketPath));
        mine.Listen(8);
      } catch (Exception error) when (error is SocketException || error is ArgumentException) {
        // Without it the lock still works. Whoever asks gets no answer and goes on.
        mine?.Dispose();
        return;
      }
      listener = mine;
      new Thread(() => {
        while (true) {
          Socket other;
          try {
            other = mine.Accept();
          } catch (Exception error) when (error is SocketException || error is ObjectDisposedException) {
            lock (gate) if (gone) return;
            Thread.Sleep(StepMs);
            continue;
          }
          try {
            other.ReceiveTimeout = AnswerMs;
            if (other.Receive(new byte[16]) > 0) asked(() => Answer(other));
            else other.Dispose();
          } catch (SocketException) {
            other.Dispose();
          }
        }
      }) { IsBackground = true, Name = "NeuroGrid OnlyOne" }.Start();
    }

    static void Answer(Socket other) {
      try {
        other.Send(Encoding.ASCII.GetBytes("ok\n"));
      } catch (Exception error) when (error is SocketException || error is ObjectDisposedException) {
        // It did not wait that long.
      } finally {
        other.Dispose();
      }
    }

    bool Ask() {
      try {
        using var other = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified) { ReceiveTimeout = AnswerMs, SendTimeout = AnswerMs };
        other.Connect(new UnixDomainSocketEndPoint(socketPath));
        other.Send(Encoding.ASCII.GetBytes("show\n"));
        return other.Receive(new byte[16]) > 0;
      } catch (Exception error) when (error is SocketException || error is ArgumentException) {
        return false;
      }
    }

    void RemoveSocket() {
      try {
        File.Delete(socketPath);
      } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
    }
  }

  /// <summary>What the program was started with.</summary>
  public static class StartArguments {
    /// <summary>The options of Unity that are followed by a value. tools/pack.sh knows the same ones for AppRun.</summary>
    static readonly HashSet<string> withValue = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
      "-logFile", "-screen-width", "-screen-height", "-screen-fullscreen", "-screen-quality", "-monitor", "-job-worker-count", "-force-device-index", "-profiler-log-file", "-profiler-maxusedmemory",
    };

    /// <summary>The first absolute path that is not the value of an option, or null. The first argument is the program itself.</summary>
    public static string Folder(IReadOnlyList<string> arguments) {
      for (var i = 1; i < arguments.Count; i++) {
        if (withValue.Contains(arguments[i])) i++;
        else if (arguments[i].StartsWith("/", StringComparison.Ordinal)) return arguments[i];
      }
      return null;
    }
  }

  /// <summary>The folders the desktop keeps for the user, from user-dirs.dirs.</summary>
  public sealed class UserFolders {
    /// <summary>Null if the user has none.</summary>
    public readonly string Home;
    readonly Dictionary<string, string> named = new Dictionary<string, string>(StringComparer.Ordinal);

    public UserFolders() {
      var home = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      if (string.IsNullOrEmpty(home) || home[0] != '/') return;
      Home = Paths.Normalize(home);
      var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
      var file = Path.Combine(string.IsNullOrEmpty(config) ? Paths.Join(Home, ".config") : config, "user-dirs.dirs");
      try {
        if (!File.Exists(file)) return;
        foreach (var raw in File.ReadAllLines(file)) {
          var line = raw.Trim();
          var equals = line.IndexOf('=');
          if (equals < 0 || !line.StartsWith("XDG_", StringComparison.Ordinal)) continue;
          var path = line.Substring(equals + 1).Trim().Trim('"').Replace("$HOME", Home);
          if (path.StartsWith("/", StringComparison.Ordinal)) named[line.Substring(0, equals).Trim()] = Paths.Normalize(path);
        }
      } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is FileTrouble) { }
    }

    /// <summary>Null for one that is switched off: xdg-user-dirs then gives the home folder itself for it.</summary>
    public string Find(string key, string usual) {
      if (Home == null) return null;
      if (!named.TryGetValue(key, out var path)) return Paths.Join(Home, usual);
      return path == Home ? null : path;
    }
  }
}
#endif
