using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

[assembly: InternalsVisibleTo("NeuroGrid.Tests.Core")]

namespace NeuroGrid.Core {
  /// <summary>What a crate shows of its inside: only what is directly in it.</summary>
  public sealed class Glimpse {
    public string Path;
    public int Folders, Files;
    /// <summary>Total of the files directly inside.</summary>
    public long Bytes;
    /// <summary>Files per initial, with the keys and in the order of Grouping.</summary>
    public IReadOnlyList<(string Key, int Count)> Letters = Array.Empty<(string, int)>();
    /// <summary>The first few subfolders by name.</summary>
    public IReadOnlyList<string> FolderNames = Array.Empty<string>();
  }

  /// <summary>
  /// Reads drives and folders. The tasks never keep the calling thread waiting, end at once when they are cancelled, even if
  /// Windows does not answer, and fail only with FileTrouble (cancelled: Trouble.Cancelled).
  /// </summary>
  public static class Disk {
    /// <summary>A folder with more entries is refused. Nobody finds anything in there, and it would take gigabytes.</summary>
    public const int MaxEntries = 200_000;
    const int GlimpseNames = 24;
    const int HostTimeout = 1500;
    /// <summary>So many glimpses at once per host, so that a slow one holds up neither the others nor the program.</summary>
    const int GlimpsesPerHost = 2;

    // Hosts

    static readonly object hostLock = new object();
    /// <summary>Hosts as they answered last time.</summary>
    static readonly Dictionary<string, Host> known = new Dictionary<string, Host>(Paths.Comparer);
    /// <summary>Questions that are still open. Every one of them keeps a thread waiting, so there is only one per host.</summary>
    static readonly Dictionary<string, Task<Host>> asking = new Dictionary<string, Task<Host>>(Paths.Comparer);

    public static Task<List<Host>> Hosts(CancellationToken stop) => Hosts(Array.Empty<string>(), stop);

    /// <summary>All drives, and the given network shares. Takes 1.5 seconds at most: whoever has not answered by then is not Ready, or as it was last time.</summary>
    public static Task<List<Host>> Hosts(IEnumerable<string> shares, CancellationToken stop) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var roots = new List<string>();
      var drives = Win32.GetLogicalDrives();
      for (var i = 0; i < 26; i++) if ((drives >> i & 1) != 0) roots.Add((char)('A' + i) + ":\\");
      foreach (var share in shares) {
        string path;
        try {
          path = Paths.Normalize(share);
        } catch (FileTrouble) {
          continue;
        }
        if (path[0] == '\\' && !roots.Contains(path, Paths.Comparer)) roots.Add(path);
      }
      var answers = roots.Select(Ask).ToArray();
      return Run("Hosts", stop, () => {
        try {
          Task.WaitAll(answers, HostTimeout, stop);
        } catch (OperationCanceledException) {
          throw Win32.Fail(1223);
        }
        return roots.Select((root, i) => answers[i].IsCompleted ? answers[i].Result : Late(root)).ToList();
      });
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var mounts = Linux.ReadMounts(true);
      var roots = Linux.ComputeGates(mounts);
      var answers = roots.Select(root => AskLinux(root, mounts.LastOrDefault(m => m.MountPoint == root))).ToArray();
      return Run("Hosts", stop, () => {
        try {
          Task.WaitAll(answers, HostTimeout, stop);
        } catch (OperationCanceledException) {
          throw Linux.FailRead(Linux.ECANCELED);
        }
        return roots.Select((root, i) => answers[i].IsCompleted ? answers[i].Result : Late(root)).ToList();
      });
#endif
    }

    /// <summary>What to show for a host: "Daten (D:)", or what kind of drive it is if it has no name.</summary>
    public static string Title(Host host) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      if (host.Kind == HostKind.Share) return host.Label;
      return $"{(host.Label.Length > 0 ? host.Label : KindName(host.Kind))} ({Paths.Name(host.Path)})";
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      if (host.Path == "/") return host.Label.Length > 0 ? host.Label : "System (/)";
      return host.Label.Length > 0 ? host.Label : KindName(host.Kind);
#endif
    }

    static string KindName(HostKind kind) {
      switch (kind) {
        case HostKind.Removable: return L.T("Wechseldatenträger", "Removable drive");
        case HostKind.Network: return L.T("Netzlaufwerk", "Network drive");
        case HostKind.Optical: return L.T("Disc-Laufwerk", "Disc drive");
        default: return L.T("Lokaler Datenträger", "Local disk");
      }
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    static Task<Host> Ask(string root) {
      lock (hostLock) {
        if (asking.TryGetValue(root, out var open)) return open;
        var answer = new TaskCompletionSource<Host>(TaskCreationOptions.RunContinuationsAsynchronously);
        asking[root] = answer.Task;
        Start("Host " + root, () => {
          var host = ReadHost(root);
          lock (hostLock) {
            known[root] = host;
            asking.Remove(root);
          }
          answer.SetResult(host);
        });
        return answer.Task;
      }
    }

    static Host Late(string root) {
      // One that was there before is only busy. Treating it as gone would put the user out of its folders.
      lock (hostLock) if (known.TryGetValue(root, out var host)) return host;
      return root[0] == '\\' ? new Host { Path = root, Label = ShareName(root), Kind = HostKind.Share } : new Host { Path = root, Label = "", Kind = HostKind.Network };
    }

    static unsafe Host ReadHost(string root) {
      var host = new Host { Path = root, Label = "", Kind = HostKind.Fixed };
      if (root[0] == '\\') {
        host.Kind = HostKind.Share;
        host.Label = ShareName(root);
      } else {
        switch (Win32.GetDriveTypeW(root)) {
          case 2: host.Kind = HostKind.Removable; break;
          case 4: host.Kind = HostKind.Network; break;
          case 5: host.Kind = HostKind.Optical; break;
          default: if (IsPluggedIn(root)) host.Kind = HostKind.Removable; break;
        }
        var text = stackalloc char[1024];
        if (Win32.GetVolumeInformationW(root, text, 261, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0) != 0) {
          host.Ready = true;
          host.Label = new string(text);
        }
        var length = 1024;
        if (host.Kind == HostKind.Network && Win32.WNetGetConnectionW(root.Substring(0, 2), text, ref length) == 0) {
          // As the Explorer does it. The label of the drive in the other computer says little.
          var remote = new string(text);
          if (remote.StartsWith("\\\\", StringComparison.Ordinal)) host.Label = ShareName(remote);
        }
      }
      if (Win32.GetDiskFreeSpaceExW(Paths.Join(root, ""), out var available, out var total, out _) != 0) {
        host.Ready = true;
        host.Total = total;
        host.Free = available;
      } else if (host.Kind == HostKind.Share) {
        // Some servers do not tell how much space there is.
        host.Ready = Win32.GetFileAttributesW(Paths.Raw(root)) != Win32.NoAttributes;
      }
      return host;
    }

    /// <summary>"share (server)" for \\server\share.</summary>
    static string ShareName(string path) {
      var end = path.IndexOf('\\', 2);
      return end < 0 ? path : $"{path.Substring(end + 1)} ({path.Substring(2, end - 2)})";
    }

    /// <summary>Windows takes hard disks at a USB port for built in.</summary>
    static unsafe bool IsPluggedIn(string root) {
      // Without any access rights, so that it needs no administrator and wakes nothing up.
      var volume = Win32.CreateFileW("\\\\.\\" + root.Substring(0, 2), 0, 7, IntPtr.Zero, 3, 0, IntPtr.Zero);
      if (volume == Win32.Invalid) return false;
      try {
        // STORAGE_PROPERTY_QUERY for the device, and the type of its bus in STORAGE_DEVICE_DESCRIPTOR.
        var question = stackalloc int[3];
        var answer = stackalloc int[256];
        question[0] = question[1] = question[2] = 0;
        if (Win32.DeviceIoControl(volume, 0x2d1400, question, 12, answer, 1024, out var length, IntPtr.Zero) == 0 || length < 32) return false;
        var bus = answer[7];
        return bus == 4 || bus == 7 || bus == 12 || bus == 13; // FireWire, USB, SD, MMC
      } finally {
        Win32.CloseHandle(volume);
      }
    }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    static Task<Host> AskLinux(string root, MountEntry mount) {
      lock (hostLock) {
        if (asking.TryGetValue(root, out var open)) return open;
        var answer = new TaskCompletionSource<Host>(TaskCreationOptions.RunContinuationsAsynchronously);
        asking[root] = answer.Task;
        Start("Host " + root, () => {
          Host host;
          try {
            host = ReadLinuxHost(root, mount);
          } catch (Exception) {
            // Whatever it was, an open question would keep the host from ever being asked again.
            var last = Late(root);
            host = new Host { Path = root, Label = last.Label, Kind = last.Kind };
          }
          lock (hostLock) {
            known[root] = host;
            asking.Remove(root);
          }
          answer.SetResult(host);
        });
        return answer.Task;
      }
    }

    static Host Late(string root) {
      lock (hostLock) if (known.TryGetValue(root, out var host)) return host;
      return new Host { Path = root, Label = root == "/" ? "System" : Paths.Name(root), Kind = HostKind.Network };
    }

    static Host ReadLinuxHost(string root, MountEntry mount) {
      var kind = HostKind.Fixed;
      if (mount != null && mount.IsNetwork) kind = HostKind.Network;
      else if (mount != null && mount.FsType is "iso9660" or "udf") kind = HostKind.Optical;
      else if (root.StartsWith("/run/media/", StringComparison.Ordinal) || root.StartsWith("/media/", StringComparison.Ordinal)) kind = HostKind.Removable;
      var label = root == "/" ? "System" : Paths.Name(root);
      var host = new Host { Path = root, Label = label, Kind = kind };
      try {
        if (!Reach.To(root, true, Reach.Patience, true)) return host;
        var (free, total) = Linux.Space(root);
        host.Ready = true;
        host.Free = free;
        host.Total = total;
      } catch (Fail) {
        try {
          host.Ready = Linux.Exists(root);
        } catch (Fail) {
          // Its server or the program behind it is gone.
        }
      }
      return host;
    }
#endif

    // Folders

    /// <summary>Everything directly inside a folder, in the order of names, hidden entries included. A link is followed only if it is the folder itself.</summary>
    public static Task<Listing> List(string path, CancellationToken stop) => Run("List", stop, () => Read(path, stop, MaxEntries));

    internal static Listing Read(string path, CancellationToken stop, int most) {
      path = Paths.Normalize(path);
      var folders = new List<Entry>();
      var files = new List<Entry>();
      using (var reader = new FolderReader()) {
        if (!reader.Open(path)) throw PlatformFail(reader.Error);
        var start = Paths.Join(path, "");
        while (reader.Next()) {
          if (stop.IsCancellationRequested) throw CancelledFail();
          if (IsUnfinished(reader)) continue;
          if (folders.Count + files.Count >= most) {
            throw new FileTrouble(Trouble.Other, L.T($"Dieser Ordner hat mehr als {most} Einträge, das sind zu viele", $"This folder has more than {most} entries, that is too many"));
          }
          (reader.IsFolder ? folders : files).Add(reader.Entry(start));
        }
        // Half a folder must not look like a whole one.
        if (reader.Error != 0) throw PlatformFail(reader.Error);
      }
      Sort(folders);
      Sort(files);
      return new Listing { Path = path, Folders = folders, Files = files, Self = Paths.IsRoot(path) ? null : Look(path) };
    }

    /// <summary>One file or folder. Of a link, the link itself.</summary>
    public static Task<Entry> Stat(string path) => Run("Stat", CancellationToken.None, () => Look(path));

    /// <summary>The same for callers that are on a background thread already, because it blocks. Throws FileTrouble.</summary>
    public static unsafe Entry Look(string path) {
      DiskThreads.Enter();
      path = Paths.Normalize(path);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var raw = Paths.Raw(path);
      var entry = new Entry { Path = path, Name = Paths.Name(path) };
      uint attributes, tag = 0;
      if (Paths.IsRoot(path)) {
        Win32.AttributeData data;
        if (Win32.GetFileAttributesExW(raw, 0, &data) == 0) throw Win32.Fail(Marshal.GetLastWin32Error());
        attributes = data.Attributes & ~Win32.AttributeHidden;
        (entry.Modified, entry.Created) = (Win32.Time(data.Modified), Win32.Time(data.Created));
      } else {
        Win32.FindData data;
        var find = Win32.FindFirstFileExW(raw, 1, &data, 0, IntPtr.Zero, 0);
        if (find == Win32.Invalid) throw Win32.Fail(Marshal.GetLastWin32Error());
        Win32.FindClose(find);
        (attributes, tag) = (data.Attributes, data.Tag);
        entry.Name = new string(data.Name);
        entry.Path = Paths.Join(Paths.Parent(path), entry.Name);
        entry.Size = Win32.Size(data.SizeHigh, data.SizeLow);
        (entry.Modified, entry.Created) = (Win32.Time(data.Modified), Win32.Time(data.Created));
      }
      entry.IsFolder = (attributes & Win32.AttributeFolder) != 0;
      entry.IsLink = Win32.IsLink(attributes, tag);
      entry.OnlineOnly = Win32.IsOnlineOnly(attributes) && !entry.IsLink;
      entry.Hidden = (attributes & Win32.AttributeHidden) != 0;
      if (entry.IsFolder || entry.IsLink) {
        entry.Size = -1;
      } else {
        // The folder knows the size of files with several names, or that are being written, only from some time ago. The file knows better.
        // Neither follows links nor fetches anything from the cloud. Fails for files in use by Windows itself, which is fine.
        var file = Win32.CreateFileW(raw, 0, 7, IntPtr.Zero, 3, 0x02300000, IntPtr.Zero);
        if (file != Win32.Invalid) {
          Win32.FileInfo info;
          if (Win32.GetFileInformationByHandle(file, &info) != 0) (entry.Size, entry.Modified) = (Win32.Size(info.SizeHigh, info.SizeLow), Win32.Time(info.Modified));
          Win32.CloseHandle(file);
        }
      }
      return entry;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      if (!Reach.To(path, false, Reach.Patience)) throw Linux.FailRead(Linux.ETIMEDOUT);
      Linux.Statx stx;
      try {
        if (Linux.StatxAt(Linux.AT_FDCWD, path, Linux.AT_SYMLINK_NOFOLLOW, out stx) != 0) throw Linux.FailRead(Linux.Errno);
      } catch (Fail fail) {
        throw Linux.FailRead(fail.Code);
      }
      var name = Paths.Name(path);
      var isFolder = (stx.Mode & Linux.S_IFMT) == Linux.S_IFDIR;
      var isLink = (stx.Mode & Linux.S_IFMT) == Linux.S_IFLNK;
      var isSpecial = !isFolder && !isLink && (stx.Mode & Linux.S_IFMT) != Linux.S_IFREG;
      return new Entry {
        Path = path,
        Name = name,
        IsFolder = isFolder,
        IsLink = isLink,
        OnlineOnly = false,
        Hidden = path != "/" && Linux.IsHiddenName(name),
        Lossy = Linux.HasRawBytes(name),
        Size = isFolder || isLink || isSpecial ? -1 : (long)stx.Size,
        Modified = Linux.ToDateTime(stx.Mtime),
        Created = Linux.ToDateTime(stx.Btime),
      };
#endif
    }

    /// <summary>Looks into a crate. `hidden` counts hidden entries, too, for when they are shown. Can be asked for hundreds of folders at once; they take turns.</summary>
    public static Task<Glimpse> Glimpse(string path, CancellationToken stop, bool hidden = false) {
      var answer = new TaskCompletionSource<Glimpse>(TaskCreationOptions.RunContinuationsAsynchronously);
      try {
        path = Paths.Normalize(path);
      } catch (FileTrouble trouble) {
        answer.SetException(trouble);
        return answer.Task;
      }
      var cancel = stop.Register(() => answer.TrySetException(CancelledFail()));
      Queue(Paths.RootOf(path), () => {
        if (answer.Task.IsCompleted) return;
        Complete(answer, () => ReadGlimpse(path, stop, hidden));
        cancel.Dispose();
      });
      return answer.Task;
    }

    /// <summary>A copy that is being made at the moment. It appears once it is whole. What a crash has left behind is shown, as it takes up space.</summary>
    static bool IsUnfinished(FolderReader reader) => TempNotes.IsBeingMade(reader.Name);

    static Glimpse ReadGlimpse(string path, CancellationToken stop, bool hidden) {
      var glimpse = new Glimpse { Path = path };
      var names = new List<string>();
      var letters = new Dictionary<string, int>();
      using (var reader = new FolderReader()) {
        if (!reader.Open(path)) throw PlatformFail(reader.Error);
        while (reader.Next()) {
          if (stop.IsCancellationRequested) throw CancelledFail();
          if (reader.Hidden && !hidden || IsUnfinished(reader)) continue;
          if (reader.IsFolder) {
            glimpse.Folders++;
            names.Add(reader.Name.ToString());
          } else {
            glimpse.Files++;
            glimpse.Bytes += reader.Size;
            var letter = Grouping.Letter(reader.Name.ToString());
            letters[letter] = letters.TryGetValue(letter, out var count) ? count + 1 : 1;
          }
        }
        if (reader.Error != 0) throw PlatformFail(reader.Error);
      }
      names.Sort(Paths.Compare);
      glimpse.FolderNames = names.Take(GlimpseNames).ToArray();
      glimpse.Letters = letters.OrderBy(pair => pair.Key, Comparer<string>.Create(Grouping.CompareKeys)).Select(pair => (pair.Key, pair.Value)).ToArray();
      return glimpse;
    }

    static void Sort(List<Entry> entries) => entries.Sort((a, b) => Paths.Compare(a.Name, b.Name));

    /// <summary>
    /// For the end of the program: whatever still waits for a drive or a computer in the network fails from now on, so that it does not keep the program from ending.
    /// Returns at once. Running jobs are not disturbed, and settings can still be saved. Jobs.Dispose does this, too.
    /// </summary>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    public static void LetGo() => DiskThreads.LetGo();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    public static void LetGo() {
      DiskThreads.LetGo();
      ShellThreads.LetGo();
    }
#endif

    // Threads. Not those of the pool: a drive that does not answer keeps them waiting for minutes, and the whole program would run out of them.

    sealed class Lane {
      public readonly Queue<Action> Work = new Queue<Action>();
      public int Threads;
    }
    static readonly Dictionary<string, Lane> lanes = new Dictionary<string, Lane>(Paths.Comparer);

    static void Queue(string root, Action work) {
      lock (lanes) {
        if (!lanes.TryGetValue(root, out var lane)) lanes[root] = lane = new Lane();
        lane.Work.Enqueue(work);
        if (lane.Threads >= GlimpsesPerHost) return;
        lane.Threads++;
        Start("Glimpse " + root, () => {
          for (;;) {
            Action next;
            lock (lanes) {
              if (lane.Work.Count == 0) {
                lane.Threads--;
                return;
              }
              next = lane.Work.Dequeue();
            }
            next();
          }
        });
      }
    }

    static FileTrouble PlatformFail(int error) =>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.Fail(error);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.FailRead(error);
#endif

    static FileTrouble CancelledFail() =>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.Fail(1223);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.FailRead(Linux.ECANCELED);
#endif

    internal static Task<T> Run<T>(string name, CancellationToken stop, Func<T> read) {
      var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
      var cancel = stop.Register(() => answer.TrySetException(CancelledFail()));
      Start(name, () => {
        Complete(answer, read);
        cancel.Dispose();
      });
      return answer.Task;
    }

    static void Complete<T>(TaskCompletionSource<T> answer, Func<T> read) {
      try {
        answer.TrySetResult(read());
      } catch (FileTrouble trouble) {
        answer.TrySetException(trouble);
      } catch (Exception error) {
        answer.TrySetException(new FileTrouble(Trouble.Other, error.Message, error));
      }
    }

    /// <summary>Milliseconds that never jump.</summary>
    internal static long Now => (long)(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);

    internal static Thread Start(string name, Action work, ThreadPriority priority = ThreadPriority.Normal) {
      var thread = new Thread(() => {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Win32.NoDialogs();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        Linux.NoDialogs();
#endif
        try {
          work();
        } finally {
          DiskThreads.Leave();
        }
      }) { IsBackground = true, Name = "NeuroGrid " + name, Priority = priority };
      thread.Start();
      return thread;
    }
  }
}
