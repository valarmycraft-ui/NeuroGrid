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
  /// Every program that runs has a file of its own and keeps it open, so another one can tell whether it is still at work.
  /// On Linux, an open file keeps nobody out, so it is also locked with flock.
  /// </summary>
  sealed class TempNotes : IDisposable {
    const string Start = "unfinished-", End = ".txt";
    const string DelStart = "deleting-";
    static readonly object gate = new object();
    /// <summary>In the whole program.</summary>
    static readonly HashSet<string> making = new HashSet<string>(Paths.Comparer);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    /// <summary>
    /// All names of this run begin with it. As long as it runs, Windows knows a thing by that name as well, so that another NeuroGrid can tell that somebody is at work.
    /// </summary>
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>All names of this run begin with it, and so do its notes, so that another NeuroGrid can tell from their lock that somebody is at work.</summary>
#endif
    internal static readonly string Program = NewId(6);

    readonly string home;
    readonly HashSet<string> mine = new HashSet<string>();
    HashSet<string> written = new HashSet<string>();
    FileStream file;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>What was mounted at the folders in `written` when each of them was new there. Asked later, the drive could be gone.</summary>
    Dictionary<string, string> places = new Dictionary<string, string>();
    /// <summary>Holds the lock on `file`. Each of several notes in one program has its own.</summary>
    int lockFd = -1;
#endif

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    const string Sign = "NeuroGrid-";
    static IntPtr sign;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>Where running programs and pending deletions are noted. Tests take it back before they remove that folder, or the next deletion would create it again.</summary>
    internal static string notesHome;
    /// <summary>What is about to be deleted and has another name for that moment.</summary>
    static readonly HashSet<(string From, string Temp)> pendingDeletes = new HashSet<(string, string)>();
    /// <summary>The file for that, which is locked. It stays open as long as somebody holds it, and only grows until nothing is pending.</summary>
    static int delFd = -1, holders;
    static string delPath;
    static long delLength;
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

    /// <summary>
    /// Records pending safe-delete renames on disk before renaming, so SIGKILL recovery restores the original names. Throws if that does not work: then nothing may
    /// be renamed. Without `certain`, for things that are no loss, it is only tried, and nobody waits until the drive has it.
    /// </summary>
    internal static void RecordPendingDeletes(List<(string From, string Temp)> all, bool certain) {
      var home = notesHome;
      if (string.IsNullOrEmpty(home)) return;
      try {
        // Empty lines do not count. With one in front, whatever half a line an error has left there ends.
        var text = new StringBuilder("\n");
        var mounts = new Dictionary<string, string>();
        // Not with the lock: a drive that does not answer must not hold up everything on the others.
        foreach (var (from, temp) in all) {
          var folder = Paths.Parent(temp) ?? "/";
          if (!mounts.TryGetValue(folder, out var mount)) mounts[folder] = mount = Linux.MountOver(folder).MountPoint;
          text.Append(EscapeLine(from)).Append('\t').Append(EscapeLine(temp)).Append('\t').Append(EscapeLine(mount)).Append('\n');
        }
        var bytes = Encoding.UTF8.GetBytes(text.ToString());
        lock (gate) {
          try {
            if (delFd < 0) OpenDeletes(home);
            Linux.WriteAt(delFd, bytes, delLength, certain);
            delLength += bytes.Length;
            foreach (var one in all) pendingDeletes.Add(one);
          } catch {
            CloseDeletes();
            throw;
          }
        }
      } catch (Exception error) {
        if (!certain) return;
        throw new Fail(error is Fail fail ? fail.Kind : Trouble.Other, () => L.T("NeuroGrid kann sich gerade nicht notieren, was es löscht, etwa weil der Platz in deinem Benutzerordner nicht reicht. Es bleibt da", "NeuroGrid cannot note at the moment what it deletes, perhaps because there is not enough space in your home folder. It stays"));
      }
    }

    /// <summary>Call this with the lock.</summary>
    static void OpenDeletes(string home) {
      Directory.CreateDirectory(home);
      for (var i = 0; i < 3; i++) {
        var path = Path.Combine(home, DelStart + Program + "-" + NewId(6) + End);
        var fd = TryAcquireLock(path);
        if (fd < 0) continue;
        // Another program that starts just now may have taken the empty file for an old one before it was locked.
        if (File.Exists(path)) {
          (delFd, delPath, delLength) = (fd, path, 0);
          Linux.FlushDir(home);
          return;
        }
        Linux.close(fd);
      }
      throw new IOException();
    }

    /// <summary>It is gone, or has its old name again.</summary>
    internal static void ClearPendingDelete(string from, string temp) {
      lock (gate) {
        if (!pendingDeletes.Remove((from, temp)) || pendingDeletes.Count > 0) return;
        // Need not reach the drive at once: it does no harm if something is still noted that has no such name any more.
        if (Linux.Cut(delFd)) delLength = 0;
        CloseDeletes();
      }
    }

    /// <summary>For many deletions in a row: the file for their notes is made only once. Dispose it after them.</summary>
    internal static IDisposable HoldDeletes() {
      lock (gate) holders++;
      return new Hold();
    }

    sealed class Hold : IDisposable {
      bool isOver;
      public void Dispose() {
        lock (gate) {
          if (isOver) return;
          isOver = true;
          holders--;
          CloseDeletes();
        }
      }
    }

    /// <summary>Unless somebody still needs it. Call this with the lock.</summary>
    static void CloseDeletes() {
      if (delFd < 0 || holders > 0 || pendingDeletes.Count > 0) return;
      // Before the lock goes, or another program could begin to read it.
      Delete(delPath);
      Linux.close(delFd);
      delFd = -1;
    }

    /// <summary>Whether what is gone at a path is really gone, and not only its drive. `mount` is where that was mounted, null in notes of older versions.</summary>
    static bool IsDriveThere(string folder, string mount) => mount != null ? Linux.IsMountPoint(mount, true) : Linux.Exists(folder);

    /// <summary>Null if it cannot be told at the moment.</summary>
    static string MountPointOf(string folder) {
      try {
        return Linux.MountOver(folder)?.MountPoint;
      } catch (Fail) {
        return null;
      }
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
        var now = new Dictionary<string, string>();
        foreach (var folder in folders) {
          if (!places.TryGetValue(folder, out var mount)) mount = MountPointOf(folder);
          now[folder] = mount;
          escaped.Add(EscapeLine(folder) + (mount != null ? "\t" + EscapeLine(mount) : ""));
        }
        places = now;
        var bytes = Encoding.UTF8.GetBytes(string.Join("\n", escaped));
#endif
        file.Position = 0;
        file.Write(bytes, 0, bytes.Length);
        file.SetLength(bytes.Length);
        file.Flush(folders.Count > 0);
        written = folders;
      } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) {
        // Copying goes on without notes. A copy that was left behind can still be seen in its folder.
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

    /// <summary>
    /// What earlier runs have left behind. Blocks. Drops notes about folders where nothing is left; those that cannot be reached now are asked again the next time.
    /// On Linux, also restores pending safe-delete renames from crashed runs.
    /// </summary>
    public static List<Leftover> Find(string home) {
      var found = new List<Leftover>();
      if (home == null || !Directory.Exists(home)) return found;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      RecoverPendingDeletes(home);
#endif
      var busy = new HashSet<string>(Paths.Comparer);
      var notes = new List<(string Path, string[] Folders)>();
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var mounts = new Dictionary<string, string>();
#endif
      foreach (var path in Directory.GetFiles(home, Start + "*" + End)) {
        try {
          // Whoever has written it still has it open, or is gone.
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
          for (var i = 0; i < rawLines.Length; i++) {
            var fields = rawLines[i].Split('\t');
            folders[i] = UnescapeLine(fields[0]);
            if (fields.Length > 1) mounts[folders[i]] = UnescapeLine(fields[1]);
          }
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
            // A drive that is not plugged in may still have it.
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (reader.Error != 0 && !(Win32.Kind(reader.Error) == Trouble.NotFound && Win32.GetFileAttributesW(Paths.Raw(Paths.RootOf(folder))) != Win32.NoAttributes)) isDone = false;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
            if (reader.Error != 0 && Linux.Kind(reader.Error) != Trouble.NotFound) isDone = false;
            else {
              // The folder where it is mounted can exist without it, and be empty.
              mounts.TryGetValue(folder, out var mount);
              try {
                if ((reader.Error != 0 || mount != null) && !IsDriveThere(Paths.Parent(folder) ?? "/", mount)) isDone = false;
              } catch (Fail) {
                isDone = false;
              }
            }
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
            // Half a line of a note that was never finished, so nothing was renamed after it.
            if (line.IndexOf('\t') < 0) continue;
            var fields = line.Split('\t');
            string from = UnescapeLine(fields[0]), temp = UnescapeLine(fields[1]), mount = fields.Length > 2 ? UnescapeLine(fields[2]) : null;
            try {
              if (!Linux.Exists(temp)) {
                // Keep the recovery entry if the volume holding `temp` is currently unmounted or unreachable. Its folder has to be there as well.
                var folder = Paths.Parent(temp) ?? "/";
                if (!Linux.Exists(folder) || !IsDriveThere(folder, mount)) allDone = false;
                continue;
              }
              Linux.TakeBackDelete(from, temp);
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
