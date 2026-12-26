using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  /// <summary>A folder of its own for the tests of reading, and what they do to it. Paths may be longer than usual.</summary>
  sealed class TestFolder : IDisposable {
    public readonly string Path;

    public TestFolder(string name) {
      // The long form: the temporary folder may be given in its short one, but Windows reports long names.
      var temp = System.IO.Path.GetTempPath();
      var text = new char[1000];
      temp = new string(text, 0, GetLongPathNameW(temp, text, text.Length)).TrimEnd('\\');
      Path = temp + "\\neurogrid-" + name + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
      Directory.CreateDirectory(Path);
    }

    public string At(params string[] names) => Path + "\\" + string.Join("\\", names);

    public string Folder(params string[] names) {
      var path = Path;
      foreach (var name in string.Join("\\", names).Split('\\')) {
        path += "\\" + name;
        if (!CreateDirectoryW(Paths.Raw(path), IntPtr.Zero) && Marshal.GetLastWin32Error() != 183) throw new IOException($"{path}: {Marshal.GetLastWin32Error()}");
      }
      return path;
    }

    /// <summary>Also for names that .NET would change.</summary>
    public string File(string name, string text = "") {
      var path = Path + "\\" + name;
      using var file = new Microsoft.Win32.SafeHandles.SafeFileHandle(CreateFileW(Paths.Raw(path), 0x40000000, 7, IntPtr.Zero, 2, 0, IntPtr.Zero), true);
      if (file.IsInvalid) throw new IOException($"{path}: {Marshal.GetLastWin32Error()}");
      using var stream = new FileStream(file, FileAccess.Write);
      var bytes = System.Text.Encoding.UTF8.GetBytes(text);
      stream.Write(bytes, 0, bytes.Length);
      return path;
    }

    public void Junction(string link, string target) => Run("cmd.exe", $"/d /c mklink /J \"{link}\" \"{target}\"");

    /// <summary>The same folder as if it were on a network share. Skips the test where Windows does not allow that.</summary>
    public string Shared() {
      var path = $@"\\localhost\{Path[0]}$" + Path.Substring(2);
      if (!Directory.Exists(path)) Assert.Ignore("Hier gibt es keine Verwaltungsfreigabe");
      return path;
    }

    /// <summary>Takes away everyone's right to see what is in a folder, or gives it back.</summary>
    public void Lock(string folder, bool locked) => Run("icacls.exe", $"\"{folder}\" " + (locked ? "/deny *S-1-1-0:(RD)" : "/remove:d *S-1-1-0"));

    public static void Run(string program, string arguments) {
      using var process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
      process.StandardOutput.ReadToEnd();
      Assert.IsTrue(process.WaitForExit(10_000) && process.ExitCode == 0, program + " " + arguments);
    }

    public static void Until(Func<bool> done, string what, int limit = 15_000) {
      for (var end = Stopwatch.StartNew(); !done(); Thread.Sleep(5)) if (end.ElapsedMilliseconds > limit) Assert.Fail(what);
    }

    /// <summary>The trouble a task ends with.</summary>
    public static Trouble Fails(System.Threading.Tasks.Task task) {
      try {
        Assert.IsTrue(task.Wait(10_000), "takes too long");
      } catch (AggregateException error) {
        return ((FileTrouble)error.InnerException).Kind;
      }
      Assert.Fail("did not fail");
      return default;
    }

    public void Dispose() => Remove(Path);

    // By hand, because links must not be followed and names may be long or strange.
    static void Remove(string folder) {
      Listing listing;
      try {
        listing = Disk.List(folder, CancellationToken.None).Result;
      } catch (AggregateException) {
        return;
      }
      foreach (var file in listing.Files) DeleteFileW(Paths.Raw(file.Path));
      foreach (var inside in listing.Folders) if (inside.IsLink) RemoveDirectoryW(Paths.Raw(inside.Path)); else Remove(inside.Path);
      RemoveDirectoryW(Paths.Raw(folder));
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern int GetLongPathNameW(string path, [Out] char[] text, int length);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateDirectoryW(string path, IntPtr security);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool DeleteFileW(string path);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool RemoveDirectoryW(string path);
  }
}
