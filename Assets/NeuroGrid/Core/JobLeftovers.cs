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
  /// </summary>
  sealed class TempNotes : IDisposable {
    const string Start = "unfinished-", End = ".txt";
    static readonly object gate = new object();
    /// <summary>In the whole program.</summary>
    static readonly HashSet<string> making = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// All names of this run begin with it. As long as it runs, Windows knows a thing by that name as well, so that another NeuroGrid can tell that somebody is at work.
    /// </summary>
    internal static readonly string Program = NewId(6);
    const string Sign = "NeuroGrid-";
    static IntPtr sign;

    readonly string home;
    readonly HashSet<string> mine = new HashSet<string>();
    HashSet<string> written = new HashSet<string>();
    FileStream file;

    /// <summary>`home` is the folder for the notes. Without one, nothing is written.</summary>
    public TempNotes(string home) => this.home = home;

    static string NewId(int length) => Guid.NewGuid().ToString("N").Substring(0, length);

    /// <summary>Whether something with this name is being made right now, here or by another NeuroGrid that runs on this computer.</summary>
    public static bool IsBeingMade(ReadOnlySpan<char> name) {
      if (!Transfer.IsTemp(name)) return false;
      lock (gate) if (making.Contains(name.ToString())) return true;
      var program = Transfer.TempId(name).Substring(0, Program.Length);
      return !program.Equals(Program, StringComparison.OrdinalIgnoreCase) && IsRunning(program);
    }

    static bool IsRunning(string program) {
      var found = OpenMutexW(0x100000, 0, Sign + program.ToLowerInvariant());
      if (found == IntPtr.Zero) return false;
      Win32.CloseHandle(found);
      return true;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr CreateMutexW(IntPtr security, int own, string name);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr OpenMutexW(uint access, int inherit, string name);

    /// <summary>A path for a new copy. The folder is on the disk before anything is made there.</summary>
    public string New(string folder) {
      var path = Transfer.TempPath(folder, Program + NewId(6));
      lock (gate) {
        // Goes with the program, however that ends.
        if (sign == IntPtr.Zero) sign = CreateMutexW(IntPtr.Zero, 0, Sign + Program);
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
          file = new FileStream(Path.Combine(home, Start + Guid.NewGuid().ToString("N").Substring(0, 8) + End), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        }
        var bytes = Encoding.UTF8.GetBytes(string.Join("\n", folders));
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
      file.Dispose();
      if (written.Count == 0) Delete(file.Name);
      file = null;
    }

    static void Delete(string path) {
      try {
        File.Delete(path);
      } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
    }

    /// <summary>What earlier runs have left behind. Blocks. Drops notes about folders where nothing is left; those that cannot be reached now are asked again the next time.</summary>
    public static List<Leftover> Find(string home) {
      var found = new List<Leftover>();
      if (home == null || !Directory.Exists(home)) return found;
      var busy = new HashSet<string>(Paths.Comparer);
      var notes = new List<(string Path, string[] Folders)>();
      foreach (var path in Directory.GetFiles(home, Start + "*" + End)) {
        try {
          // Whoever has written it still has it open, or is gone.
          var isAlive = false;
          try {
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) { }
          } catch (IOException) {
            isAlive = true;
          }
          string[] folders;
          using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) folders = reader.ReadToEnd().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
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
            if (reader.Error != 0 && !(Win32.Kind(reader.Error) == Trouble.NotFound && Win32.GetFileAttributesW(Paths.Raw(Paths.RootOf(folder))) != Win32.NoAttributes)) isDone = false;
          }
          if (isDone) Delete(path);
        }
      }
      return found;
    }
  }
}
