using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace NeuroGrid.Core {
  /// <summary>
  /// Tells which of the folders on show have changed on the disk.
  ///
  /// There is one watcher per drive and none for single folders: Windows refuses to rename a folder while anything below it is
  /// open, so watching single folders would get in the user's way in other programs. Network drives often stay silent about
  /// changes, so they are looked at every few seconds, as is everything that is reached through a link.
  ///
  /// Every drive has a thread of its own, which also raises the events. One that does not answer keeps nobody else waiting.
  /// </summary>
  public sealed class FolderWatch : IDisposable {
    /// <summary>How long Show waits for a drive that does not answer.</summary>
    const int ReadyTimeout = 1500;

    /// <summary>
    /// Entries of a folder are new, gone or different, or it cannot be found any more. "" stands for the drives themselves. Comes together for
    /// everything that happens within a moment, and at longer intervals if a folder never rests. New dates of subfolders do not count.
    /// On a background thread.
    /// </summary>
    public event Action<string> Changed;
    /// <summary>The folder itself, or one above it, came, went or was renamed. Nothing known about its inside may be true any more. Followed by Changed. On a background thread.</summary>
    public event Action<string> Replaced;

    readonly Dictionary<string, Drive> drives = new Dictionary<string, Drive>(Paths.Comparer);
    bool closed;

    /// <summary>
    /// Watches exactly these folders from now on, the most important ones first; "" stands for the list of drives. Folders named
    /// before go on without a gap. Changes are noted from the moment the task ends, so wait for it before reading a folder. It
    /// ends after 1.5 seconds at the latest and never fails.
    /// </summary>
    public Task Show(IEnumerable<string> folders) {
      var byRoot = new Dictionary<string, List<string>>(Paths.Comparer);
      foreach (var path in folders.Distinct(Paths.Comparer)) {
        var root = path.Length == 0 ? "" : Paths.RootOf(path);
        if (!byRoot.TryGetValue(root, out var list)) byRoot[root] = list = new List<string>();
        list.Add(path);
      }
      var waiting = new List<Task>();
      lock (drives) {
        if (closed) return Task.CompletedTask;
        foreach (var root in drives.Keys.Where(root => !byRoot.ContainsKey(root)).ToList()) {
          // Nobody looks at it any more, so it can be ejected.
          drives[root].Close();
          drives.Remove(root);
        }
        foreach (var pair in byRoot) {
          if (!drives.TryGetValue(pair.Key, out var drive)) drives[pair.Key] = drive = new Drive(this, pair.Key);
          drive.Show(pair.Value, waiting);
        }
      }
      return waiting.Count == 0 ? Task.CompletedTask : Task.WhenAny(Task.WhenAll(waiting), Task.Delay(ReadyTimeout));
    }

    public void Dispose() {
      lock (drives) {
        closed = true;
        foreach (var drive in drives.Values) drive.Close();
        drives.Clear();
      }
    }

    sealed class Folder {
      public string Path;
      /// <summary>What Windows calls it in its reports, which differs behind links and for short names.</summary>
      public string Real;
      /// <summary>Changes may not be reported, because it is reached through a link.</summary>
      public bool Polled;
      public int Place;
      /// <summary>When it was last modified, as far as known.</summary>
      public long? Time;
      public long Looked;
      public bool Prepared, Resolved, Changed, Replaced;
      public long Due, Told = long.MinValue / 2;
      public int Gap = Drive.Settle;
      public readonly TaskCompletionSource<bool> Ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Only its own thread touches anything here, except for the folders, which are locked.</summary>
    internal sealed unsafe class Drive {
      public const int Settle = 250;
      const int MaxGap = 5000;
      const int RetryTime = 5000;
      /// <summary>Everything that cannot report changes on its own is looked at this often.</summary>
      const int LookTime = 5000, LookTimeDrives = 2000;
      const int MaxLooks = 60;
      /// <summary>So many folders come first every time.</summary>
      const int First = 10;
      /// <summary>A network drive that takes longer to answer, or is gone, gets longer and longer pauses.</summary>
      const int Slow = 1000, MaxPause = 60_000;
      const int BufferSize = 256 * 1024;
      const long Gone = -1;
      /// <summary>Names, attributes, sizes, times of writing and creation. Not the time of reading, or looking at a folder would change it.</summary>
      const uint Filter = 0x1 | 0x2 | 0x4 | 0x8 | 0x10 | 0x40;

      readonly FolderWatch owner;
      readonly string root;
      readonly AutoResetEvent wake = new AutoResetEvent(false);
      readonly ManualResetEvent reported = new ManualResetEvent(false);
      readonly Dictionary<string, Folder> folders = new Dictionary<string, Folder>(Paths.Comparer);
      volatile bool closed;

      // By their real paths, and everything above them. Built anew when the folders changed.
      Dictionary<string, List<Folder>> byReal;
      HashSet<string> above;

      readonly char[] text = new char[33_000];
      IntPtr handle = Win32.Invalid;
      byte* buffer, spare;
      NativeOverlapped* overlapped;
      long retryAt, lookAt;
      int pause;

      public Drive(FolderWatch owner, string root) {
        this.owner = owner;
        this.root = root;
        pause = root.Length == 0 ? LookTimeDrives : LookTime;
        lookAt = Disk.Now + pause;
        // Only tests make drives without an owner, and report for them.
        if (owner != null) Disk.Start("Watch " + root, Run);
      }

      public void Show(List<string> paths, List<Task> waiting) {
        lock (folders) {
          foreach (var gone in folders.Keys.Except(paths, Paths.Comparer).ToList()) folders.Remove(gone);
          for (var i = 0; i < paths.Count; i++) {
            if (!folders.TryGetValue(paths[i], out var folder)) folders[paths[i]] = folder = new Folder { Path = paths[i], Real = paths[i] };
            folder.Place = i;
            if (!folder.Prepared) waiting.Add(folder.Ready.Task);
          }
          byReal = null;
        }
        wake.Set();
      }

      public void Close() {
        closed = true;
        wake.Set();
      }

      void Run() {
        buffer = (byte*)Marshal.AllocHGlobal(BufferSize);
        spare = (byte*)Marshal.AllocHGlobal(BufferSize);
        overlapped = (NativeOverlapped*)Marshal.AllocHGlobal(sizeof(NativeOverlapped));
        var both = new WaitHandle[] { wake, reported };
        while (!closed) {
          var opened = handle == Win32.Invalid && Disk.Now >= retryAt && Open();
          Prepare();
          // Nobody was watching until now.
          if (opened) CompareAll();
          if (Disk.Now >= lookAt) Look();
          Tell();
          if (closed) break;
          if (handle == Win32.Invalid) {
            wake.WaitOne(Rest());
          } else if (WaitHandle.WaitAny(both, Rest()) == 1) {
            Receive();
          }
        }
        Shut();
        Marshal.FreeHGlobal((IntPtr)buffer);
        Marshal.FreeHGlobal((IntPtr)spare);
        Marshal.FreeHGlobal((IntPtr)overlapped);
      }

      /// <summary>How long there is nothing to do.</summary>
      int Rest() {
        var next = long.MaxValue;
        lock (folders) {
          foreach (var folder in folders.Values) {
            if (folder.Changed) next = Math.Min(next, folder.Due);
            if (folder.Polled || handle == Win32.Invalid) next = Math.Min(next, lookAt);
          }
        }
        if (handle == Win32.Invalid) next = Math.Min(next, retryAt);
        return next == long.MaxValue ? Timeout.Infinite : (int)Math.Max(0, Math.Min(next - Disk.Now, MaxPause));
      }

      // Reports of Windows

      bool Open() {
        retryAt = root.Length == 0 || root[0] == '\\' ? long.MaxValue : Disk.Now + RetryTime;
        if (retryAt == long.MaxValue) return false;
        var type = Win32.GetDriveTypeW(root);
        if (type == 4) retryAt = long.MaxValue;
        // Not there right now, but it may come back.
        if (type == 4 || type <= 1) return false;
        handle = Win32.CreateFileW(Paths.Raw(root), 1, 7, IntPtr.Zero, 3, 0x42000000, IntPtr.Zero);
        if (handle == Win32.Invalid) return false;
        if (Listen()) return true;
        Shut();
        return false;
      }

      bool Listen() {
        *overlapped = new NativeOverlapped { EventHandle = reported.SafeWaitHandle.DangerousGetHandle() };
        return Win32.ReadDirectoryChangesW(handle, buffer, BufferSize, 1, Filter, IntPtr.Zero, overlapped, IntPtr.Zero) != 0;
      }

      void Shut() {
        if (handle == Win32.Invalid) return;
        // Windows must not write into the memory any more when it is given back.
        if (Win32.CancelIoEx(handle, overlapped) != 0) Win32.GetOverlappedResult(handle, overlapped, out _, 1);
        Win32.CloseHandle(handle);
        handle = Win32.Invalid;
      }

      void Receive() {
        var good = Win32.GetOverlappedResult(handle, overlapped, out var length, 0) != 0;
        var error = good ? 0 : Marshal.GetLastWin32Error();
        if (!good && error != Win32.TooManyChanges) {
          // The drive was taken out, for instance.
          Shut();
          reported.Reset();
          CompareAll();
          return;
        }
        // Listen again first, and look at what there is after that, so that less is missed.
        var full = buffer;
        buffer = spare;
        spare = full;
        if (!Listen()) {
          Shut();
          reported.Reset();
        }
        if (length == 0) {
          // Too much happened at once for Windows to list it all.
          Overflow();
          return;
        }
        for (var at = full; ; ) {
          var next = *(uint*)at;
          Report(*(int*)(at + 4), new string((char*)(at + 12), 0, (int)(*(uint*)(at + 8) / 2)));
          if (next == 0) break;
          at += next;
        }
      }

      /// <summary>`action` as in Windows: 1 new, 2 gone, 3 modified, 4 and 5 old and new name.</summary>
      internal void Report(int action, string name) {
        var file = Paths.Join(root, name.TrimStart('\\'));
        var parent = Paths.Parent(file);
        if (parent == null) return;
        List<Folder> inside;
        lock (folders) {
          if (byReal == null) Index();
          byReal.TryGetValue(parent, out inside);
          if (action != 3 && (byReal.ContainsKey(file) || above.Contains(file))) {
            // Another folder may have taken its place, with other things inside.
            foreach (var folder in folders.Values) {
              if (!Paths.Same(folder.Real, file) && !Paths.IsInside(folder.Real, file)) continue;
              folder.Replaced = true;
              Mark(folder);
            }
          }
          if (inside == null || inside.All(folder => folder.Changed)) return;
        }
        // Something inside a subfolder changed its date. That is none of our business, and happens all the time.
        if (action == 3 && IsFolder(file)) return;
        lock (folders) foreach (var folder in inside) Mark(folder);
      }

      static bool IsFolder(string path) {
        var attributes = Win32.GetFileAttributesW(Paths.Raw(path));
        return attributes != Win32.NoAttributes && (attributes & Win32.AttributeFolder) != 0;
      }

      void Index() {
        byReal = new Dictionary<string, List<Folder>>(Paths.Comparer);
        above = new HashSet<string>(Paths.Comparer);
        foreach (var folder in folders.Values) {
          if (folder.Path.Length == 0) continue;
          if (!byReal.TryGetValue(folder.Real, out var list)) byReal[folder.Real] = list = new List<Folder>();
          list.Add(folder);
          for (var up = Paths.Parent(folder.Real); up != null && above.Add(up); up = Paths.Parent(up)) { }
        }
      }

      internal void Overflow() {
        // Comparing does not reveal files that changed in place, so the first ones are read again in any case.
        lock (folders) foreach (var folder in folders.Values) if (folder.Place < First) Mark(folder);
        CompareAll();
      }

      // Telling

      static void Mark(Folder folder) {
        if (folder.Changed) return;
        folder.Changed = true;
        folder.Due = Math.Max(Disk.Now + Settle, folder.Told + folder.Gap);
      }

      void Tell() {
        List<(string Path, bool Replaced)> due = null;
        var now = Disk.Now;
        lock (folders) {
          foreach (var folder in folders.Values) {
            if (!folder.Changed || folder.Due > now) continue;
            (due ??= new List<(string, bool)>()).Add((folder.Path, folder.Replaced));
            // A folder that never rests, say with a download in it, is not read again all the time.
            folder.Gap = now - folder.Told < folder.Gap * 2 + Settle ? Math.Min(MaxGap, folder.Gap * 2) : Settle;
            folder.Told = now;
            folder.Changed = folder.Replaced = false;
          }
        }
        if (due == null) return;
        foreach (var (path, replaced) in due) {
          if (closed) return;
          if (replaced) owner.Replaced?.Invoke(path);
          owner.Changed?.Invoke(path);
        }
      }

      /// <summary>For tests: what would be told, at once.</summary>
      internal (string Changed, string Replaced) Take() {
        lock (folders) {
          var changed = folders.Values.Where(folder => folder.Changed).OrderBy(folder => folder.Place).ToList();
          var answer = (string.Join(" ", changed.Select(folder => folder.Path)), string.Join(" ", changed.Where(folder => folder.Replaced).Select(folder => folder.Path)));
          foreach (var folder in changed) folder.Changed = folder.Replaced = false;
          return answer;
        }
      }

      // Looking

      List<Folder> All() {
        lock (folders) return folders.Values.OrderBy(folder => folder.Place).ToList();
      }

      void Prepare() {
        List<Folder> fresh;
        lock (folders) fresh = folders.Values.Where(folder => !folder.Prepared || !folder.Resolved && handle != Win32.Invalid).OrderBy(folder => folder.Place).ToList();
        foreach (var folder in fresh) {
          if (closed) return;
          if (handle != Win32.Invalid) {
            var real = RealPath(folder.Path);
            lock (folders) {
              folder.Resolved = true;
              folder.Polled = !Paths.Same(real, folder.Path);
              // Where another drive reports, only looking helps.
              if (folder.Polled && Paths.IsInside(real, root)) {
                folder.Real = real;
                byReal = null;
              }
            }
          }
          Compare(folder);
          folder.Prepared = true;
          folder.Ready.TrySetResult(true);
        }
      }

      /// <summary>With every link on the way resolved.</summary>
      string RealPath(string path) {
        var folder = Win32.CreateFileW(Paths.Raw(path), 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        if (folder == Win32.Invalid) return path;
        try {
          uint length;
          fixed (char* t = text) length = Win32.GetFinalPathNameByHandleW(folder, t, (uint)text.Length, 0);
          if (length == 0 || length >= text.Length) return path;
          var real = new string(text, 0, (int)length);
          return Paths.Normalize(real.StartsWith("\\\\?\\UNC\\", StringComparison.Ordinal) ? "\\" + real.Substring(7) : real.Substring(4));
        } catch (FileTrouble) {
          // A volume without a letter.
          return path;
        } finally {
          Win32.CloseHandle(folder);
        }
      }

      void CompareAll() {
        foreach (var folder in All()) {
          if (closed) return;
          Compare(folder);
        }
      }

      /// <summary>Finds out whether a folder got or lost entries since the last look. The first look only notes the time.</summary>
      void Compare(Folder folder) {
        var time = Modified(folder.Path);
        if (time == null) return;
        lock (folders) {
          if (folder.Time != null && folder.Time != time) Mark(folder);
          folder.Time = time;
        }
      }

      /// <summary>Null if it cannot be told at the moment.</summary>
      static long? Modified(string path) {
        // Asking for more would wake sleeping drives up.
        if (path.Length == 0) return Win32.GetLogicalDrives();
        var raw = Paths.Raw(path);
        Win32.AttributeData data;
        if (Win32.GetFileAttributesExW(raw, 0, &data) == 0) return Win32.Kind(Marshal.GetLastWin32Error()) == Trouble.NotFound ? Gone : (long?)null;
        if ((data.Attributes & Win32.AttributeReparse) == 0) return data.Modified;
        // The date of a link says nothing about where it leads.
        var folder = Win32.CreateFileW(raw, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        if (folder == Win32.Invalid) return Win32.Kind(Marshal.GetLastWin32Error()) == Trouble.NotFound ? Gone : (long?)null;
        Win32.FileInfo info;
        var good = Win32.GetFileInformationByHandle(folder, &info) != 0;
        Win32.CloseHandle(folder);
        return good ? info.Modified : (long?)null;
      }

      void Look() {
        var all = All();
        if (handle != Win32.Invalid) all.RemoveAll(folder => !folder.Polled);
        var due = all.Take(First).Concat(all.Skip(First).OrderBy(folder => folder.Looked).Take(MaxLooks - First)).ToList();
        var start = Disk.Now;
        // If the whole drive is gone, that says nothing about its folders.
        var trouble = root.Length > 0 && due.Count > 0 && (Modified(root) ?? Gone) == Gone;
        foreach (var folder in due) {
          trouble |= Disk.Now - start > Slow;
          if (trouble || closed) break;
          start = Disk.Now;
          folder.Looked = start;
          Compare(folder);
        }
        var usual = root.Length == 0 ? LookTimeDrives : LookTime;
        pause = trouble ? Math.Min(MaxPause, pause * 2) : usual;
        lookAt = Disk.Now + pause;
      }
    }
  }
}
