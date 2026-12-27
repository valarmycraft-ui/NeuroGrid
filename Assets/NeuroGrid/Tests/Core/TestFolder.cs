using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  /// <summary>A folder of its own for the tests of reading and writing. On Linux, always under ~/.cache/neurogrid-test-* (never /tmp).</summary>
  sealed class TestFolder : IDisposable {
    public readonly string Path;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    readonly string prevWriteRoot;
    readonly string prevDataHome;
    readonly string prevConfigHome;
    readonly string prevNeuroGridData;
    readonly string prevOpen;
    readonly string prevHomeTrash;
    readonly string sandboxDir;
#endif

    public TestFolder(string name) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      // The long form: the temporary folder may be given in its short one, but Windows reports long names.
      var temp = System.IO.Path.GetTempPath();
      var text = new char[1000];
      temp = new string(text, 0, GetLongPathNameW(temp, text, text.Length)).TrimEnd('\\');
      Path = temp + "\\neurogrid-" + name + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
      Directory.CreateDirectory(Path);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var home = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      var cacheBase = System.IO.Path.Combine(home, ".cache");
      Directory.CreateDirectory(cacheBase);
      Path = System.IO.Path.Combine(cacheBase, "neurogrid-test-" + name + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
      sandboxDir = Path + ".xdg";
      Directory.CreateDirectory(Path);
      var sandboxData = System.IO.Path.Combine(sandboxDir, "data");
      var sandboxCfg = System.IO.Path.Combine(sandboxDir, "config");
      var sandboxTrash = System.IO.Path.Combine(sandboxData, "Trash");
      Directory.CreateDirectory(sandboxData);
      Directory.CreateDirectory(sandboxCfg);
      Directory.CreateDirectory(sandboxTrash);

      prevWriteRoot = Linux.TestWriteRoot;
      prevHomeTrash = LinuxTrash.TestHomeTrash;
      prevDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
      prevConfigHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
      prevNeuroGridData = Environment.GetEnvironmentVariable("NEUROGRID_DATA");
      prevOpen = Environment.GetEnvironmentVariable("NEUROGRID_OPEN");

      Linux.TestWriteRoot = Path;
      LinuxTrash.TestHomeTrash = sandboxTrash;
      Environment.SetEnvironmentVariable("XDG_DATA_HOME", sandboxData);
      Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", sandboxCfg);
      Environment.SetEnvironmentVariable("NEUROGRID_DATA", System.IO.Path.Combine(sandboxCfg, "NeuroGrid"));
      Environment.SetEnvironmentVariable("NEUROGRID_OPEN", System.IO.Path.Combine(sandboxDir, "opened.log"));
#endif
    }

    public string At(params string[] names) => Path + Paths.SepText + string.Join(Paths.SepText, names);

    public string Folder(params string[] names) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var path = Path;
      foreach (var name in string.Join("\\", names).Split('\\')) {
        path += "\\" + name;
        if (!CreateDirectoryW(Paths.Raw(path), IntPtr.Zero) && Marshal.GetLastWin32Error() != 183) throw new IOException($"{path}: {Marshal.GetLastWin32Error()}");
      }
      return path;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var path = Path;
      foreach (var name in names) {
        path = Paths.Join(path, name);
        Directory.CreateDirectory(path);
      }
      return path;
#endif
    }

    public string File(string name, string text = "") {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var path = Path + "\\" + name;
      using var file = new Microsoft.Win32.SafeHandles.SafeFileHandle(CreateFileW(Paths.Raw(path), 0x40000000, 7, IntPtr.Zero, 2, 0, IntPtr.Zero), true);
      if (file.IsInvalid) throw new IOException($"{path}: {Marshal.GetLastWin32Error()}");
      using var stream = new FileStream(file, FileAccess.Write);
      var bytes = System.Text.Encoding.UTF8.GetBytes(text);
      stream.Write(bytes, 0, bytes.Length);
      return path;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var path = Paths.Join(Path, name);
      System.IO.File.WriteAllText(path, text, new System.Text.UTF8Encoding(false));
      return path;
#endif
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    public void Junction(string link, string target) => Run("cmd.exe", $"/d /c mklink /J \"{link}\" \"{target}\"");

    public string Shared() {
      var path = $@"\\localhost\{Path[0]}$" + Path.Substring(2);
      if (!Directory.Exists(path)) Assert.Ignore("Hier gibt es keine Verwaltungsfreigabe");
      return path;
    }

    public void Lock(string folder, bool locked) => Run("icacls.exe", $"\"{folder}\" " + (locked ? "/deny *S-1-1-0:(RD)" : "/remove:d *S-1-1-0"));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    public void Junction(string link, string target) => Linux.CreateSymlink(link, target);

    public string Shared() {
      Assert.Ignore("Windows-Verwaltungsfreigabe existiert unter Linux nicht");
      return null;
    }

    public void Lock(string folder, bool locked) => Linux.SetMode(folder, locked ? (ushort)0 : (ushort)0x1ED /* 0755 */);
#endif

    public static void Run(string program, string arguments) {
      using var process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
      process.StandardOutput.ReadToEnd();
      Assert.IsTrue(process.WaitForExit(10_000) && process.ExitCode == 0, program + " " + arguments);
    }

    public static void Until(Func<bool> done, string what, int limit = 15_000) {
      for (var end = Stopwatch.StartNew(); !done(); Thread.Sleep(5)) if (end.ElapsedMilliseconds > limit) Assert.Fail(what);
    }

    public static Trouble Fails(System.Threading.Tasks.Task task) {
      try {
        Assert.IsTrue(task.Wait(10_000), "takes too long");
      } catch (AggregateException error) {
        return ((FileTrouble)error.InnerException).Kind;
      }
      Assert.Fail("did not fail");
      return default;
    }

    public void Dispose() {
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      TempNotes.notesHome = null;
#endif
      Remove(Path);
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      if (!string.IsNullOrEmpty(sandboxDir)) Remove(sandboxDir);
      Linux.TestWriteRoot = prevWriteRoot;
      LinuxTrash.TestHomeTrash = prevHomeTrash;
      Environment.SetEnvironmentVariable("XDG_DATA_HOME", prevDataHome);
      Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", prevConfigHome);
      Environment.SetEnvironmentVariable("NEUROGRID_DATA", prevNeuroGridData);
      Environment.SetEnvironmentVariable("NEUROGRID_OPEN", prevOpen);
#endif
    }

    static void Remove(string folder) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Listing listing;
      try {
        listing = Disk.List(folder, CancellationToken.None).Result;
      } catch (AggregateException) {
        return;
      }
      foreach (var file in listing.Files) DeleteFileW(Paths.Raw(file.Path));
      foreach (var inside in listing.Folders) if (inside.IsLink) RemoveDirectoryW(Paths.Raw(inside.Path)); else Remove(inside.Path);
      RemoveDirectoryW(Paths.Raw(folder));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      try { Linux.SetMode(folder, 0x1ED /* 0755 */); } catch { }
      Listing listing;
      try {
        listing = Disk.List(folder, CancellationToken.None).Result;
      } catch {
        return;
      }
      foreach (var file in listing.Files) {
        try { System.IO.File.Delete(file.Path); } catch { }
      }
      foreach (var inside in listing.Folders) {
        if (inside.IsLink) {
          try { System.IO.File.Delete(inside.Path); } catch { }
        } else {
          Remove(inside.Path);
        }
      }
      try { Directory.Delete(folder, false); } catch { }
#endif
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern int GetLongPathNameW(string path, [Out] char[] text, int length);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateDirectoryW(string path, IntPtr security);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool DeleteFileW(string path);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool RemoveDirectoryW(string path);
#endif
  }
}
