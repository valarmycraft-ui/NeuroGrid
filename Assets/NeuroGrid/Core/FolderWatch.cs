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

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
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
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    sealed class Folder {
      public string Path;
      /// <summary>With every link on the way resolved. The folder there is the one inotify watches.</summary>
      public string Real;
      /// <summary>Changes may not be reported, so it is looked at every now and then.</summary>
      public bool Polled;
      public int Place;
      /// <summary>When it was last modified, as far as known.</summary>
      public long? Time;
      /// <summary>Which folder it was at the last look, so that another one in its place is noticed.</summary>
      public FileId Id;
      public int Wd = -1;
      public bool Prepared, Changed, Replaced;
      public long Due, Told = long.MinValue / 2;
      public int Gap = Drive.Settle;
      public readonly TaskCompletionSource<bool> Ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>
    /// inotify tells only what happens directly in a folder, and nothing when one further up gets another name. So everything above the folders on
    /// show is watched as well, but only for names that come and go. Only its own thread touches anything here, except for the folders, which are locked.
    /// </summary>
    internal sealed unsafe class Drive {
      public const int Settle = 250;
      const int MaxGap = 5000, LookTime = 3000, LookTimeDrives = 2000, MaxPause = 30_000, BufferSize = 64 * 1024;
      /// <summary>So many folders are read again if inotify lost track.</summary>
      const int First = 10;
      const long Gone = -1;
      const uint IN_MODIFY = 0x2, IN_ATTRIB = 0x4, IN_CLOSE_WRITE = 0x8, IN_MOVED_FROM = 0x40, IN_MOVED_TO = 0x80, IN_CREATE = 0x100, IN_DELETE = 0x200,
        IN_DELETE_SELF = 0x400, IN_MOVE_SELF = 0x800, IN_UNMOUNT = 0x2000, IN_Q_OVERFLOW = 0x4000, IN_IGNORED = 0x8000,
        IN_ONLYDIR = 0x01000000, IN_MASK_ADD = 0x20000000, IN_ISDIR = 0x40000000;
      /// <summary>IN_MASK_ADD, because the same folder can be on show and above another one, and must not lose anything in between.</summary>
      const uint WatchNames = IN_MOVED_FROM | IN_MOVED_TO | IN_CREATE | IN_DELETE | IN_DELETE_SELF | IN_MOVE_SELF | IN_UNMOUNT | IN_ONLYDIR | IN_MASK_ADD;
      const uint WatchAll = WatchNames | IN_MODIFY | IN_ATTRIB | IN_CLOSE_WRITE;
      const int IN_NONBLOCK = 0x00800, IN_CLOEXEC = 0x80000;
      const short POLLIN = 0x001;

      [StructLayout(LayoutKind.Sequential)]
      struct PollFd {
        public int Fd;
        public short Events;
        public short Revents;
      }

      [DllImport(Linux.LibC, SetLastError = true)] static extern int inotify_init1(int flags);
      [DllImport(Linux.LibC, SetLastError = true)] static extern int inotify_add_watch(int fd, byte* pathname, uint mask);
      [DllImport(Linux.LibC, SetLastError = true)] static extern int inotify_rm_watch(int fd, int wd);
      [DllImport(Linux.LibC, SetLastError = true)] static extern long read(int fd, byte* buf, nuint count);
      [DllImport(Linux.LibC, SetLastError = true)] static extern long write(int fd, byte* buf, nuint count);
      [DllImport(Linux.LibC, SetLastError = true)] static extern int pipe2(int* pipefd, int flags);
      [DllImport(Linux.LibC, SetLastError = true)] static extern int poll(PollFd* fds, nuint nfds, int timeout);

      readonly FolderWatch owner;
      readonly string root;
      readonly Dictionary<string, Folder> folders = new Dictionary<string, Folder>(Paths.Comparer);
      /// <summary>What is watched, and under which paths it was reached. Links can lead to the same folder more than once.</summary>
      readonly Dictionary<string, int> watched = new Dictionary<string, int>(Paths.Comparer);
      readonly Dictionary<int, List<string>> places = new Dictionary<int, List<string>>();
      // By their paths, written and real, and everything above them. Built anew when the folders changed.
      Dictionary<string, List<Folder>> byPath;
      HashSet<string> above;
      readonly object wakeLock = new object();
      volatile bool closed;
      /// <summary>The watches no longer fit what is on show, or what is on the disk.</summary>
      volatile bool dirty;
      int inotifyFd = -1, wakeRead = -1, wakeWrite = -1;
      long lookAt;
      readonly int pause;

      public Drive(FolderWatch owner, string root) {
        this.owner = owner;
        this.root = root;
        pause = root.Length == 0 ? LookTimeDrives : LookTime;
        lookAt = Disk.Now + pause;
        // Only tests make drives without an owner, and report for them.
        if (owner == null) return;
        var fds = stackalloc int[2];
        if (pipe2(fds, Linux.O_NONBLOCK | Linux.O_CLOEXEC) == 0) {
          wakeRead = fds[0];
          wakeWrite = fds[1];
        }
        Disk.Start("Watch " + root, Run);
      }

      public void Show(List<string> paths, List<Task> waiting) {
        lock (folders) {
          foreach (var gone in folders.Keys.Except(paths, Paths.Comparer).ToList()) folders.Remove(gone);
          for (var i = 0; i < paths.Count; i++) {
            if (!folders.TryGetValue(paths[i], out var folder)) folders[paths[i]] = folder = new Folder { Path = paths[i], Real = paths[i] };
            folder.Place = i;
            if (!folder.Prepared) waiting.Add(folder.Ready.Task);
          }
          byPath = null;
          dirty = true;
        }
        Wake();
      }

      public void Close() {
        closed = true;
        Wake();
      }

      void Wake() {
        // The thread may be about to close the pipe. Its number could belong to a file of somebody else a moment later.
        lock (wakeLock) {
          if (wakeWrite < 0) return;
          byte b = 1;
          write(wakeWrite, &b, 1);
        }
      }

      void DrainWake() {
        var buf = stackalloc byte[64];
        while (read(wakeRead, buf, 64) > 0) { }
      }

      void Run() {
        if (root.Length > 0 && !Linux.IsNetwork(root)) inotifyFd = inotify_init1(IN_NONBLOCK | IN_CLOEXEC);
        var buf = new byte[BufferSize];
        var pfds = stackalloc PollFd[2];

        while (!closed) {
          if (dirty) SyncWatches();
          if (Disk.Now >= lookAt) Look();
          Tell();
          if (closed) break;
          if (dirty) continue;

          var wait = Rest();
          var n = 0;
          if (wakeRead >= 0) pfds[n++] = new PollFd { Fd = wakeRead, Events = POLLIN };
          if (inotifyFd >= 0) pfds[n++] = new PollFd { Fd = inotifyFd, Events = POLLIN };
          if (wakeRead < 0) wait = wait == Timeout.Infinite ? 250 : Math.Min(wait, 250);
          if (n == 0) {
            Thread.Sleep(wait);
            continue;
          }
          if (poll(pfds, (nuint)n, wait) <= 0) continue;
          for (var i = 0; i < n; i++) {
            if ((pfds[i].Revents & POLLIN) == 0) continue;
            if (pfds[i].Fd == wakeRead) DrainWake();
            else ReadEvents(buf);
          }
        }
        // Closing it ends all watches.
        if (inotifyFd >= 0) Linux.close(inotifyFd);
        lock (wakeLock) {
          if (wakeRead >= 0) Linux.close(wakeRead);
          if (wakeWrite >= 0) Linux.close(wakeWrite);
          wakeRead = wakeWrite = -1;
        }
      }

      /// <summary>Watches what is on show now, and everything above it. What was watched before goes on without a gap.</summary>
      void SyncWatches() {
        List<Folder> all;
        lock (folders) {
          dirty = false;
          all = folders.Values.OrderBy(folder => folder.Place).ToList();
        }
        var wanted = new HashSet<string>(Paths.Comparer);
        foreach (var folder in all) {
          if (closed) return;
          if (folder.Path.Length == 0 || inotifyFd < 0) {
            folder.Polled = true;
            if (!folder.Prepared) Compare(folder);
          } else {
            // From the top, so that nothing further down can be exchanged unnoticed once it is watched.
            var good = WatchAbove(folder.Path, wanted);
            var real = RealPath(folder.Path);
            // On another drive somebody else would have to report, for instance a server that does not.
            var near = Paths.Same(real, folder.Path) || Paths.Same(Paths.RootOf(real), root);
            if (near && !Paths.Same(real, folder.Path)) good &= WatchAbove(real, wanted);
            var wd = near ? Watch(real, WatchAll, wanted) : -1;
            lock (folders) {
              if (!Paths.Same(folder.Real, near ? real : folder.Path)) {
                folder.Real = near ? real : folder.Path;
                byPath = null;
              }
            }
            var other = wd != folder.Wd;
            folder.Wd = wd;
            folder.Polled = wd < 0 || !good;
            // Nobody was watching this one until now.
            if (other || !folder.Prepared) Compare(folder);
          }
          folder.Prepared = true;
          folder.Ready.TrySetResult(true);
        }
        foreach (var path in watched.Keys.Where(path => !wanted.Contains(path)).ToList()) Forget(path);
      }

      static string RealPath(string path) {
        try {
          return Reach.To(path, true, Reach.Glance) ? Linux.RealPath(path) : path;
        } catch (Fail) {
          return path;
        }
      }

      /// <summary>False if something above it cannot be watched, although it is there.</summary>
      bool WatchAbove(string path, HashSet<string> wanted) {
        var chain = new List<string>();
        for (var up = path; up != "/";) chain.Add(up = up.LastIndexOf('/') is var end && end <= 0 ? "/" : up.Substring(0, end));
        var good = true;
        for (var i = chain.Count - 1; i >= 0; i--) {
          var wd = Watch(chain[i], WatchNames, wanted);
          // Below it there is nothing either. It is reported when it comes.
          if (wd == -Linux.ENOENT || wd == -Linux.ENOTDIR) break;
          good &= wd >= 0;
        }
        return good;
      }

      /// <summary>The number of the watch, or the error below 0.</summary>
      int Watch(string path, uint mask, HashSet<string> wanted) {
        // Several folders have the same ones above them.
        if (!wanted.Add(path) && mask == WatchNames && watched.TryGetValue(path, out var known)) return known;
        int wd;
        if (!Reach.To(path, true, Reach.Glance)) {
          wd = -Linux.ETIMEDOUT;
        } else {
          fixed (byte* p = Linux.ToBytesZ(path)) wd = inotify_add_watch(inotifyFd, p, mask);
          if (wd < 0) wd = -Linux.Errno;
        }
        if (watched.TryGetValue(path, out var before) && before == wd) return wd;
        // Another folder is there now, or none. The old one may be elsewhere and is of no interest.
        Forget(path);
        if (wd < 0) return wd;
        watched[path] = wd;
        if (!places.TryGetValue(wd, out var list)) places[wd] = list = new List<string>();
        list.Add(path);
        return wd;
      }

      void Forget(string path) {
        if (!watched.TryGetValue(path, out var wd)) return;
        watched.Remove(path);
        if (!places.TryGetValue(wd, out var list)) return;
        list.Remove(path);
        if (list.Count > 0) return;
        places.Remove(wd);
        inotify_rm_watch(inotifyFd, wd);
      }

      void ReadEvents(byte[] buf) {
        fixed (byte* p = buf) {
          for (;;) {
            var got = read(inotifyFd, p, (nuint)buf.Length);
            if (got <= 0) break;
            for (var offset = 0; offset + 16 <= got;) {
              var wd = *(int*)(p + offset);
              var mask = *(uint*)(p + offset + 4);
              var length = (int)*(uint*)(p + offset + 12);
              var name = p + offset + 16;
              offset += 16 + length;
              if ((mask & IN_Q_OVERFLOW) != 0) {
                Overflow();
                continue;
              }
              if (!places.TryGetValue(wd, out var list)) continue;
              var count = 0;
              while (count < length && name[count] != 0) count++;
              var text = count == 0 ? null : Linux.FromBytes(name, count, out _);
              foreach (var path in list) {
                if (text != null) {
                  // Something inside a subfolder changed its date, or its rights are others. That is none of our business.
                  if ((mask & (IN_MODIFY | IN_ATTRIB | IN_CLOSE_WRITE)) != 0) {
                    if ((mask & IN_ISDIR) == 0) Note(3, Paths.Join(path, text));
                  } else {
                    Note((mask & (IN_CREATE | IN_MOVED_TO)) != 0 ? 1 : 2, Paths.Join(path, text));
                  }
                } else if ((mask & IN_ATTRIB) != 0) {
                  // Its own rights: what is inside may be readable only now, or no longer.
                  lock (folders) if (Inside(path) is { } inside) foreach (var folder in inside) Mark(folder);
                } else if ((mask & (IN_DELETE_SELF | IN_MOVE_SELF | IN_UNMOUNT)) != 0) {
                  Note(2, path);
                }
              }
              if ((mask & IN_IGNORED) != 0) {
                // It is gone, and Linux has ended the watch.
                foreach (var path in list) watched.Remove(path);
                places.Remove(wd);
                dirty = true;
              }
            }
          }
        }
      }

      /// <summary>For tests, as in Windows: 1 new, 2 gone, 3 modified, 4 and 5 old and new name.</summary>
      internal void Report(int action, string name) => Note(action, Paths.Join(root, name.TrimStart('/')));

      void Note(int action, string file) {
        lock (folders) {
          if (action != 3 && (Inside(file) != null || above.Contains(file))) {
            // Another folder may have taken its place, with other things inside.
            foreach (var folder in folders.Values) {
              if (!IsAt(folder.Path, file) && !IsAt(folder.Real, file)) continue;
              folder.Replaced = true;
              Mark(folder);
            }
            dirty = true;
          }
          if (Inside(file.LastIndexOf('/') is var end && end <= 0 ? "/" : file.Substring(0, end)) is { } inside) foreach (var folder in inside) Mark(folder);
        }
      }

      static bool IsAt(string path, string file) => Paths.Same(path, file) || Paths.IsInside(path, file);

      /// <summary>The folders on show with this path, or null. Call with the lock.</summary>
      List<Folder> Inside(string path) {
        if (byPath == null) {
          byPath = new Dictionary<string, List<Folder>>(Paths.Comparer);
          above = new HashSet<string>(Paths.Comparer);
          foreach (var folder in folders.Values) {
            if (folder.Path.Length == 0) continue;
            foreach (var one in new[] { folder.Path, folder.Real }.Distinct(Paths.Comparer)) {
              if (!byPath.TryGetValue(one, out var list)) byPath[one] = list = new List<Folder>();
              list.Add(folder);
              for (var end = one.LastIndexOf('/'); end > 0; end = one.LastIndexOf('/', end - 1)) above.Add(one.Substring(0, end));
            }
          }
        }
        return byPath.TryGetValue(path, out var found) ? found : null;
      }

      internal void Overflow() {
        // Comparing does not reveal files that changed in place, so the first ones are read again in any case.
        lock (folders) foreach (var folder in folders.Values) if (folder.Place < First) Mark(folder);
        foreach (var folder in All()) {
          if (closed) return;
          Compare(folder);
        }
        dirty = true;
      }

      List<Folder> All() {
        lock (folders) return folders.Values.OrderBy(folder => folder.Place).ToList();
      }

      /// <summary>How long there is nothing to do.</summary>
      int Rest() {
        var next = long.MaxValue;
        lock (folders) {
          foreach (var folder in folders.Values) {
            if (folder.Changed) next = Math.Min(next, folder.Due);
            if (folder.Polled) next = Math.Min(next, lookAt);
          }
        }
        return next == long.MaxValue ? Timeout.Infinite : (int)Math.Max(0, Math.Min(next - Disk.Now, MaxPause));
      }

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

      /// <summary>Finds out whether a folder got or lost entries since the last look, or is another one. The first look only notes how it is.</summary>
      void Compare(Folder folder) {
        var time = Modified(folder.Path, out var id);
        if (time == null) return;
        lock (folders) {
          if (folder.Time != null && folder.Time != time) Mark(folder);
          if (folder.Time != null && ((folder.Time == Gone) != (time == Gone) || folder.Id.Known && id.Known && !folder.Id.Equals(id))) {
            folder.Replaced = true;
            Mark(folder);
          }
          folder.Time = time;
          folder.Id = id;
        }
      }

      /// <summary>Null if it cannot be told at the moment.</summary>
      static long? Modified(string path, out FileId id) {
        id = default;
        if (path.Length == 0) {
          var hash = 14695981039346656037UL;
          foreach (var gate in Linux.ComputeGates(Linux.ReadMounts(true))) foreach (var c in gate + "\0") hash = unchecked((hash ^ c) * 1099511628211UL);
          return unchecked((long)hash);
        }
        // One that hangs must not hold up the others.
        if (!Reach.To(path, true, Reach.Glance)) return null;
        try {
          var facts = Linux.LookThrough(path);
          id = facts.Id;
          return facts.Modified;
        } catch (Fail fail) {
          return fail.Kind == Trouble.NotFound ? Gone : (long?)null;
        }
      }

      void Look() {
        foreach (var folder in All()) {
          if (closed) return;
          if (folder.Polled) Compare(folder);
        }
        lookAt = Disk.Now + pause;
      }
    }
#endif
  }
}
