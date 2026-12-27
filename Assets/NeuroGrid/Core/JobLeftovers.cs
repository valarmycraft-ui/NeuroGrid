using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace NeuroGrid.Core {
  /// <summary>A copy that was never finished, because NeuroGrid or the computer went down in the middle of it. The original was not touched before the copy was complete.</summary>
  public sealed class Leftover {
    public string Path { get; internal set; }
    /// <summary>Where the copy should have gone.</summary>
    public string Folder => Paths.Parent(Path);
    public bool IsFolder { get; internal set; }
    /// <summary>In bytes, -1 for folders.</summary>
    public long Size { get; internal set; }
    /// <summary>UTC.</summary>
    public DateTime Created { get; internal set; }
  }

  /// <summary>
  /// Remembers which copies are being made at the moment, and writes down in which folders. What is still written there at the next start was left behind.
  /// Every program that runs has a file of its own and keeps it open (and locked with flock on Linux), so another one can tell whether it is still at work.
  /// </summary>
  sealed class TempNotes : IDisposable {
    const string Start = "unfinished-", End = ".txt";
    const string DelStart = "deleting-";
    static readonly object gate = new object();
    /// <summary>In the whole program.</summary>
    static readonly HashSet<string> making = new HashSet<string>(Paths.Comparer);
    internal static readonly string Program = NewId(6);

    readonly string home;
    readonly HashSet<string> mine = new HashSet<string>();
    HashSet<string> written = new HashSet<string>();
    FileStream file;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>Holds the lock on `file`. Each of several notes in one program has its own.</summary>
    int lockFd = -1;
#endif

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    const string Sign = "NeuroGrid-";
    static IntPtr sign;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>Where running programs and pending deletions are noted. Tests take it back before they remove that folder, or the next deletion would create it again.</summary>
    internal static string notesHome;
    static FileStream delFile;
    static readonly List<(string From, string Temp)> pendingDeletes = new List<(string, string)>();
    static int delLockFd = -1;
#endif

    /// <summary>`home` is the folder for the notes. Without one, nothing is written.</summary>
    public TempNotes(string home) {
      this.home = home;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      if (home != null) notesHome = home;
#endif
    }

    static string NewId(int length) => Guid.NewGuid().ToString("N").Substring(0, length);

    /// <summary>Whether something with this name is being made right now, here or by another NeuroGrid that runs on this computer.</summary>
    public static bool IsBeingMade(ReadOnlySpan<char> name) {
      if (!Transfer.IsTemp(name)) return false;
      lock (gate) if (making.Contains(name.ToString())) return true;
      var program = Transfer.TempId(name).Substring(0, Program.Length);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      return !program.Equals(Program, StringComparison.OrdinalIgnoreCase) && IsRunning(program);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      return !program.Equals(Program, StringComparison.Ordinal) && IsProgramAlive(program);
#endif
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    static bool IsRunning(string program) {
      var found = OpenMutexW(0x100000, 0, Sign + program.ToLowerInvariant());
      if (found == IntPtr.Zero) return false;
      Win32.CloseHandle(found);
      return true;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr CreateMutexW(IntPtr security, int own, string name);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr OpenMutexW(uint access, int inherit, string name);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    static string EscapeLine(string text) => text.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r");

    static string UnescapeLine(string line) {
      if (line.IndexOf('\\') < 0) return line;
      var sb = new StringBuilder(line.Length);
      for (var i = 0; i < line.Length; i++) {
        if (line[i] == '\\' && i + 1 < line.Length) {
          var next = line[++i];
          sb.Append(next == 't' ? '\t' : next == 'n' ? '\n' : next == 'r' ? '\r' : next);
        } else {
          sb.Append(line[i]);
        }
      }
      return sb.ToString();
    }

    static bool IsProgramAlive(string program) {
      var home = notesHome ?? Store.DefaultFolder;
      if (string.IsNullOrEmpty(home) || !Directory.Exists(home)) return false;
      try {
        foreach (var path in Directory.GetFiles(home, Start + program + "-*" + End)) {
          if (IsLockedByOther(path)) return true;
        }
      } catch { }
      return false;
    }

    static unsafe bool IsLockedByOther(string path) {
      var bytes = Linux.ToBytesZ(path);
      int fd;
      fixed (byte* p = bytes) fd = Linux.openat(Linux.AT_FDCWD, p, Linux.O_RDONLY | Linux.O_CLOEXEC, 0);
      if (fd < 0) return false;
      try {
        if (Linux.flock(fd, Linux.LOCK_EX | Linux.LOCK_NB) == 0) {
          Linux.flock(fd, Linux.LOCK_UN);
          return false;
        }
        return Linux.Errno == Linux.EAGAIN;
      } finally {
        Linux.close(fd);
      }
    }

    static unsafe int TryAcquireLock(string path) {
      var bytes = Linux.ToBytesZ(path);
      int fd;
      fixed (byte* p = bytes) fd = Linux.openat(Linux.AT_FDCWD, p, Linux.O_RDWR | Linux.O_CREAT | Linux.O_NOFOLLOW | Linux.O_CLOEXEC, 0x180 /* 0600 */);
      if (fd < 0) return -1;
      if (Linux.flock(fd, Linux.LOCK_EX | Linux.LOCK_NB) != 0) {
        Linux.close(fd);
        return -1;
      }
      return fd;
    }

    /// <summary>Records a pending safe-delete rename on disk before renaming, so SIGKILL recovery restores the original name.</summary>
    internal static void RecordPendingDelete(string from, string temp) {
      lock (gate) {
        pendingDeletes.Add((from, temp));
        WritePendingDeletes();
      }
    }

    internal static void ClearPendingDelete(string from, string temp) {
      lock (gate) {
        pendingDeletes.RemoveAll(p => p.From == from && p.Temp == temp);
        WritePendingDeletes();
      }
    }

    static void WritePendingDeletes() {
      var home = notesHome;
      if (string.IsNullOrEmpty(home)) return;
      try {
        if (delFile == null) {
          if (pendingDeletes.Count == 0) return;
          Directory.CreateDirectory(home);
          var path = Path.Combine(home, DelStart + Program + "-" + NewId(6) + End);
          delLockFd = TryAcquireLock(path);
          if (delLockFd < 0) return;
          delFile = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
          Linux.FlushDir(home);
        }
        var lines = new List<string>(pendingDeletes.Count);
        foreach (var (from, temp) in pendingDeletes) lines.Add(EscapeLine(from) + "\t" + EscapeLine(temp));
        var bytes = Encoding.UTF8.GetBytes(string.Join("\n", lines));
        delFile.Position = 0;
        delFile.Write(bytes, 0, bytes.Length);
        delFile.SetLength(bytes.Length);
        delFile.Flush(true);
        if (pendingDeletes.Count == 0) {
          var name = delFile.Name;
          delFile.Dispose();
          delFile = null;
          if (delLockFd >= 0) { Linux.close(delLockFd); delLockFd = -1; }
          Delete(name);
        }
      } catch { }
    }
#endif

    /// <summary>A path for a new copy. The folder is on the disk before anything is made there.</summary>
    public string New(string folder) {
      var path = Transfer.TempPath(folder, Program + NewId(6));
      lock (gate) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        // Goes with the program, however that ends.
        if (sign == IntPtr.Zero) sign = CreateMutexW(IntPtr.Zero, 0, Sign + Program);
#endif
        making.Add(Paths.Name(path));
      }
      mine.Add(path);
      if (home != null && !written.Contains(folder)) Write(new HashSet<string>(written) { folder });
      return path;
    }

    /// <summary>It has its real name now, or was removed.</summary>
    public void Settled(string path) {
      mine.Remove(path);
      lock (gate) making.Remove(Paths.Name(path));
    }

    /// <summary>At the end of a job. What is still there stays in the notes and is no longer hidden.</summary>
    public void Close() {
      var left = new HashSet<string>();
      foreach (var path in mine) left.Add(Paths.Parent(path));
      foreach (var path in new List<string>(mine)) Settled(path);
      if (home != null && !left.SetEquals(written)) Write(left);
    }

    void Write(HashSet<string> folders) {
      try {
        if (file == null) {
          if (folders.Count == 0) return;
          Directory.CreateDirectory(home);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
          file = new FileStream(Path.Combine(home, Start + Guid.NewGuid().ToString("N").Substring(0, 8) + End), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
          var notePath = Path.Combine(home, Start + Program + "-" + NewId(8) + End);
          lockFd = TryAcquireLock(notePath);
          if (lockFd < 0) return;
          file = new FileStream(notePath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
          Linux.FlushDir(home);
#endif
        }
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        var bytes = Encoding.UTF8.GetBytes(string.Join("\n", folders));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        var escaped = new List<string>(folders.Count);
        foreach (var f in folders) escaped.Add(EscapeLine(f));
        var bytes = Encoding.UTF8.GetBytes(string.Join("\n", escaped));
#endif
        file.Position = 0;
        file.Write(bytes, 0, bytes.Length);
        file.SetLength(bytes.Length);
        file.Flush(folders.Count > 0);
        written = folders;
      } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) {
      }
    }

    public void Dispose() {
      if (file == null) return;
      var path = file.Name;
      file.Dispose();
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      if (lockFd >= 0) { Linux.close(lockFd); lockFd = -1; }
#endif
      if (written.Count == 0) Delete(path);
      file = null;
    }

    static void Delete(string path) {
      try {
        File.Delete(path);
      } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
    }

    /// <summary>What earlier runs have left behind. On Linux, also restores pending safe-delete renames from crashed runs.</summary>
    public static List<Leftover> Find(string home) {
      var found = new List<Leftover>();
      if (home == null || !Directory.Exists(home)) return found;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      RecoverPendingDeletes(home);
#endif
      var busy = new HashSet<string>(Paths.Comparer);
      var notes = new List<(string Path, string[] Folders)>();
      foreach (var path in Directory.GetFiles(home, Start + "*" + End)) {
        try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
          var isAlive = false;
          try {
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) { }
          } catch (IOException) {
            isAlive = true;
          }
          string[] folders;
          using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) folders = reader.ReadToEnd().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
          var isAlive = IsLockedByOther(path);
          string[] rawLines;
          using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) rawLines = reader.ReadToEnd().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
          var folders = new string[rawLines.Length];
          for (var i = 0; i < rawLines.Length; i++) folders[i] = UnescapeLine(rawLines[i]);
#endif
          if (isAlive) busy.UnionWith(folders);
          else notes.Add((path, folders));
        } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
      }
      var seen = new HashSet<string>(Paths.Comparer);
      using (var reader = new FolderReader()) {
        foreach (var (path, folders) in notes) {
          var isDone = true;
          foreach (var folder in folders) {
            if (busy.Contains(folder)) {
              isDone = false;
              continue;
            }
            reader.Open(folder);
            while (reader.Next()) {
              if (!Transfer.IsTemp(reader.Name) || IsBeingMade(reader.Name)) continue;
              isDone = false;
              var entry = reader.Entry(Paths.Join(folder, ""));
              if (seen.Add(entry.Path)) found.Add(new Leftover { Path = entry.Path, IsFolder = entry.IsFolder, Size = entry.IsFolder ? -1 : entry.Size, Created = entry.Created });
            }
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (reader.Error != 0 && !(Win32.Kind(reader.Error) == Trouble.NotFound && Win32.GetFileAttributesW(Paths.Raw(Paths.RootOf(folder))) != Win32.NoAttributes)) isDone = false;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
            if (reader.Error != 0 && !(Linux.Kind(reader.Error) == Trouble.NotFound && Linux.Exists(Paths.RootOf(folder)))) isDone = false;
#endif
          }
          if (isDone) Delete(path);
        }
      }
      return found;
    }

#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>Restores any files that were renamed to `.neurogrid-del-*.rm` by a process killed with SIGKILL before unlink.</summary>
    internal static void RecoverPendingDeletes(string home) {
      if (string.IsNullOrEmpty(home) || !Directory.Exists(home)) return;
      foreach (var path in Directory.GetFiles(home, DelStart + "*" + End)) {
        var fd = TryAcquireLock(path);
        if (fd < 0) continue;
        try {
          var lines = File.ReadAllText(path, Encoding.UTF8).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
          var allDone = true;
          foreach (var line in lines) {
            var tab = line.IndexOf('\t');
            if (tab < 0) { allDone = false; continue; }
            var from = UnescapeLine(line.Substring(0, tab));
            var temp = UnescapeLine(line.Substring(tab + 1));
            try {
              if (!Linux.Exists(temp)) {
                // Keep the recovery entry if the volume holding `temp` is currently unmounted or unreachable.
                var root = Paths.RootOf(temp);
                if (!Linux.IsMountPoint(root, true)) allDone = false;
                continue;
              }
              Linux.Move(temp, from);
            } catch (Fail) {
              allDone = false;
            }
          }
          if (allDone) {
            Delete(path);
            Linux.FlushDir(home);
          }
        } catch { }
        finally {
          Linux.close(fd);
        }
      }
    }
#endif
  }
}
