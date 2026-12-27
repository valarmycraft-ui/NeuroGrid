using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NeuroGrid.Core {
  /// <summary>Something in the recycle bin of Windows.</summary>
  public sealed class RecycledItem {
    /// <summary>Where it was before.</summary>
    public string Original;
    public string Name => Paths.Name(Original);
    public bool IsFolder;
    /// <summary>Bytes, of a folder with everything inside.</summary>
    public long Size;
    /// <summary>UTC.</summary>
    public DateTime Deleted;
    /// <summary>The deleted file or folder itself, for previews. Nobody but Jobs.Restore should change it.</summary>
    public string Data;
    /// <summary>File of Windows that describes it.</summary>
    internal string Info;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>Where the drive with the bin was mounted when this was deleted, null if unknown.</summary>
    internal string Mount;
#endif
  }

  /// <summary>A recycle bin. Tests use one of their own.</summary>
  interface IBin {
    /// <summary>How many bytes something may have to end up in the bin of a volume, 0 if it has none.</summary>
    long Capacity(string root);
    /// <summary>
    /// Moves files and folders into the bin, given with their real paths. `done` is called for each one that is not there any more, with null if it cannot be found in the bin,
    /// or with what went wrong. Whatever it is not called for stays untouched, as after `cancelled`.
    /// `check` is asked right before each one goes. What it objects to stays, and `done` hears why.
    /// Both come from other threads, but `done` never twice at the same time.
    /// </summary>
    void Trash(IReadOnlyList<string> paths, Func<string, Fail> check, Func<bool> cancelled, Action<string, RecycledItem, Fail> done);
  }

  /// <summary>The recycle bin of Windows. Nothing here empties it or deletes something for good.</summary>
  public static class RecycleBin {
    const long MB = 1 << 20;
    /// <summary>Stays below the real limit, because Windows may count a little differently.</summary>
    const double SafeShare = 0.95;
    /// <summary>Windows gives the bin about five percent of a drive. Used if it has not decided yet.</summary>
    const double DefaultShare = 0.03;
    const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket", Policies = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";

    internal static readonly IBin Real =
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      new WindowsBin();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      LinuxTrash.Real;
#endif

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    sealed class WindowsBin : IBin {
      public long Capacity(string root) => RecycleBin.Capacity(root);
      public void Trash(IReadOnlyList<string> paths, Func<string, Fail> check, Func<bool> cancelled, Action<string, RecycledItem, Fail> done) => Shell.Trash(paths, check, cancelled, done);
    }

    internal static long CapacityFrom(bool isFixed, long total, uint? maxMB, bool off) {
      if (!isFixed || off) return 0;
      return maxMB.HasValue ? (long)(maxMB.Value * MB * SafeShare) : (long)(total * DefaultShare);
    }

    /// <summary>Has to be checked before every deletion: Windows deletes what does not fit for good, and reports success.</summary>
    static long Capacity(string root) {
      var isFixed = Win32.DriveType(root) == 3;
      if (!isFixed) return 0;
      var guid = Win32.VolumeGuid(root);
      if (guid == null) return 0;
      var volume = $@"{Explorer}\Volume\{guid}";
      var off = Win32.Setting(false, volume, "NukeOnDelete") == 1 || Win32.Setting(false, Policies, "NoRecycleFiles") == 1 || Win32.Setting(true, Policies, "NoRecycleFiles") == 1;
      return CapacityFrom(isFixed, Win32.Space(root).Total, Win32.Setting(false, volume, "MaxCapacity"), off);
    }

    /// <summary>
    /// Everything the user has in the recycle bins of all drives, the newest first. Bins that cannot be read are left out.
    /// Drives without one, such as USB sticks and network drives, have nothing to show.
    /// </summary>
    public static Task<List<RecycledItem>> List(CancellationToken token = default) => Task.Run(() => {
      var account = Win32.AccountId();
      var roots = new List<string>();
      var letters = Win32.GetLogicalDrives();
      for (var i = 0; i < 26; i++) {
        var root = (char)('A' + i) + ":\\";
        if ((letters & 1u << i) != 0 && Win32.DriveType(root) == 3) roots.Add(root);
      }
      var found = new List<RecycledItem>[roots.Count];
      Parallel.For(0, roots.Count, i => found[i] = ListFolder($@"{roots[i]}$Recycle.Bin\{account}", token));
      token.ThrowIfCancellationRequested();
      var all = new List<RecycledItem>();
      foreach (var part in found) all.AddRange(part);
      all.Sort((a, b) => b.Deleted.CompareTo(a.Deleted));
      return all;
    }, token);

    /// <summary>
    /// Whether the part of Windows that deletes and opens takes something for another thing because of its name, as with "nul" and "a.txt.". It says something else then,
    /// or nothing at all.
    /// </summary>
    internal static bool IsOdd(string name) => name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal) || Names.IsReserved(name);

    internal static List<RecycledItem> ListFolder(string folder, CancellationToken token = default) {
      Win32.NoDialogs();
      var infos = new List<string>();
      using (var reader = new FolderReader()) {
        reader.Open(folder);
        while (reader.Next()) if (!reader.IsFolder && !reader.IsLink && reader.Name.StartsWith("$I", StringComparison.OrdinalIgnoreCase)) infos.Add(Paths.Join(folder, reader.Name.ToString()));
      }
      var list = new List<RecycledItem>();
      foreach (var info in infos) {
        if (token.IsCancellationRequested) break;
        var item = Read(info);
        if (item != null) list.Add(item);
      }
      return list;
    }

    /// <summary>What belongs to a description. Null if one of the two is not there or makes no sense.</summary>
    internal static RecycledItem Read(string info) {
      try {
        byte[] bytes;
        using (var file = Win32.OpenRead(info)) {
          bytes = new byte[Math.Min(file.Length, 1 << 17)];
          for (var at = 0; at < bytes.Length;) {
            var count = file.Read(bytes, at, bytes.Length - at);
            if (count == 0) return null;
            at += count;
          }
        }
        var item = Parse(bytes);
        if (item == null) return null;
        var folder = Paths.Parent(info);
        item.Info = info;
        item.Data = Paths.Join(folder, "$R" + Paths.Name(info).Substring(2));
        var data = Win32.Look(item.Data);
        item.IsFolder = data.IsFolder;
        return item;
      } catch (Exception error) when (error is Fail || error is IOException) {
        return null;
      }
    }

    /// <summary>Reads a description, as Windows has written them since Vista (1) and since 10 (2).</summary>
    internal static RecycledItem Parse(byte[] info) {
      if (info.Length < 28) return null;
      var version = BitConverter.ToInt64(info, 0);
      if (version != 1 && version != 2) return null;
      var start = version == 2 ? 28 : 24;
      var path = Encoding.Unicode.GetString(info, start, (info.Length - start) & ~1);
      var end = path.IndexOf('\0');
      if (end >= 0) path = path.Substring(0, end);
      try {
        path = Paths.Normalize(path);
      } catch (FileTrouble) {
        return null;
      }
      return Paths.IsRoot(path) ? null : new RecycledItem { Original = path, Size = BitConverter.ToInt64(info, 8), Deleted = Win32.Time(BitConverter.ToInt64(info, 16)) };
    }

    /// <summary>The part of Windows that knows the recycle bin. It wants threads with an apartment of their own, so each task gets some. Works without Unity's main thread.</summary>
    static class Shell {
      const uint TypeRecycle = 0x80, Quiet = 0x4 | 0x10 | 0x200 | 0x400, AllowUndo = 0x40, NoRelatives = 0x2000, RecycleOnDelete = 0x00080000;
      const int Abort = unchecked((int)0x80004004);

      [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
      interface IFileOperation {
        [PreserveSig] int Advise(IFileOperationProgressSink sink, out uint cookie);
        [PreserveSig] int Unadvise(uint cookie);
        [PreserveSig] int SetOperationFlags(uint flags);
        [PreserveSig] int SetProgressMessage(IntPtr message);
        [PreserveSig] int SetProgressDialog(IntPtr dialog);
        [PreserveSig] int SetProperties(IntPtr properties);
        [PreserveSig] int SetOwnerWindow(IntPtr window);
        [PreserveSig] int ApplyPropertiesToItem(IntPtr item);
        [PreserveSig] int ApplyPropertiesToItems(IntPtr items);
        [PreserveSig] int RenameItem(IntPtr item, IntPtr name, IntPtr sink);
        [PreserveSig] int RenameItems(IntPtr items, IntPtr name);
        [PreserveSig] int MoveItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
        [PreserveSig] int MoveItems(IntPtr items, IntPtr folder);
        [PreserveSig] int CopyItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
        [PreserveSig] int CopyItems(IntPtr items, IntPtr folder);
        [PreserveSig] int DeleteItem(IntPtr item, IntPtr sink);
        [PreserveSig] int DeleteItems(IntPtr items);
        [PreserveSig] int NewItem(IntPtr folder, uint attributes, IntPtr name, IntPtr template, IntPtr sink);
        [PreserveSig] int PerformOperations();
        [PreserveSig] int GetAnyOperationsAborted(out int aborted);
      }

      [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
      public interface IFileOperationProgressSink {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, IntPtr item, IntPtr name);
        [PreserveSig] int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr made);
        [PreserveSig] int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        [PreserveSig] int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr made);
        [PreserveSig] int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        [PreserveSig] int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr made);
        [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
        [PreserveSig] int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr made);
        [PreserveSig] int PreNewItem(uint flags, IntPtr folder, IntPtr name);
        [PreserveSig] int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr made);
        [PreserveSig] int UpdateProgress(uint total, uint soFar);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
      }

      [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
      interface IShellItem {
        [PreserveSig] int BindToHandler(IntPtr context, ref Guid handler, ref Guid kind, out IntPtr result);
        [PreserveSig] int GetParent(out IntPtr parent);
        [PreserveSig] int GetDisplayName(uint form, out IntPtr name);
      }

      [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid kind, out IntPtr item);
      [DllImport("ole32")] static extern int CoCreateInstance(ref Guid type, IntPtr outer, uint context, ref Guid kind, out IntPtr result);
      [DllImport("ole32")] static extern int CoInitializeEx(IntPtr reserved, uint kind);
      [DllImport("ole32")] static extern void CoUninitialize();
      [DllImport("ole32")] static extern void CoTaskMemFree(IntPtr memory);

      static string PathOf(IntPtr item) {
        if (item == IntPtr.Zero) return null;
        if (((IShellItem)Marshal.GetObjectForIUnknown(item)).GetDisplayName(0x80058000, out var name) != 0) return null;
        var path = Marshal.PtrToStringUni(name);
        CoTaskMemFree(name);
        return path;
      }

      /// <summary>Agrees only to what was asked for and really gets into the bin, and notes where it is then.</summary>
      [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
      public sealed class Sink : IFileOperationProgressSink {
        /// <summary>What is still to do.</summary>
        internal HashSet<string> Waiting;
        internal Func<bool> Cancelled;
        internal Func<string, Fail> Check;
        internal Action<string, RecycledItem, Fail> Done;
        /// <summary>Made Windows stop, as it would have been deleted for good.</summary>
        internal string Refused;
        internal Exception Broken;

        /// <summary>Which of those that wait it is, or null. In a folder made for Linux, "a" and "A" are two.</summary>
        string Meant(IntPtr item) {
          var path = PathOf(item);
          if (path == null || Waiting.Contains(path)) return path;
          string found = null;
          foreach (var other in Waiting) {
            if (!Paths.Same(other, path)) continue;
            if (found != null) return null;
            found = other;
          }
          return found;
        }

        public int PreDeleteItem(uint flags, IntPtr item) {
          // An exception must not get into the code of Windows.
          try {
            if (Cancelled()) return Abort;
            var path = Meant(item);
            if (path != null && Check(path) is { } objection) {
              Waiting.Remove(path);
              Done(path, null, objection);
              return Abort;
            }
            if (path != null && (flags & TypeRecycle) != 0) return 0;
            Refused = path ?? "";
          } catch (Exception error) {
            Broken = error;
          }
          return Abort;
        }

        public int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr made) {
          try {
            var path = Meant(item);
            if (path == null || result == Abort) return 0;
            Waiting.Remove(path);
            if (result < 0) {
              Done(path, null, new Fail(Trouble.InUse, () => L.T("ließ sich nicht löschen. Vielleicht benutzt ein Programm es gerade", "could not be deleted. Perhaps a program is using it")));
              return 0;
            }
            var data = PathOf(made);
            Done(path, data != null && Paths.Name(data).StartsWith("$R", StringComparison.OrdinalIgnoreCase) ? Read(Paths.Join(Paths.Parent(data), "$I" + Paths.Name(data).Substring(2))) : null, null);
          } catch (Exception error) {
            Broken = error;
          }
          return 0;
        }

        public int StartOperations() => 0;
        public int FinishOperations(int result) => 0;
        public int PreRenameItem(uint flags, IntPtr item, IntPtr name) => Abort;
        public int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr made) => 0;
        public int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) => Abort;
        public int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr made) => 0;
        public int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) => Abort;
        public int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr made) => 0;
        public int PreNewItem(uint flags, IntPtr folder, IntPtr name) => Abort;
        public int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr made) => 0;
        public int UpdateProgress(uint total, uint soFar) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
      }

      /// <summary>Windows takes a while for each thing, but several at once are no problem.</summary>
      const int MaxThreads = 4, PerThread = 8;

      public static void Trash(IReadOnlyList<string> paths, Func<string, Fail> check, Func<bool> cancelled, Action<string, RecycledItem, Fail> done) {
        var gate = new object();
        Exception broken = null;
        var threads = new Thread[Math.Min(MaxThreads, (paths.Count + PerThread - 1) / PerThread)];
        for (var t = 0; t < threads.Length; t++) {
          var share = new List<string>();
          for (var i = t; i < paths.Count; i += threads.Length) share.Add(paths[i]);
          threads[t] = new Thread(() => {
            var started = CoInitializeEx(IntPtr.Zero, 2 | 4) >= 0;
            try {
              Work(share, check, cancelled, (path, item, fail) => {
                lock (gate) done(path, item, fail);
              });
            } catch (Exception error) {
              lock (gate) broken = error;
            } finally {
              if (started) CoUninitialize();
            }
          }) { IsBackground = true, Name = "NeuroGrid Recycle Bin" };
          threads[t].SetApartmentState(ApartmentState.STA);
          threads[t].Start();
        }
        foreach (var thread in threads) thread.Join();
        if (broken != null) throw broken;
      }

      static Fail Silent() => new Fail(Trouble.Other, () => L.T("Windows stellt den Papierkorb gerade nicht bereit", "Windows does not provide the recycle bin at the moment"));

      static void Work(IReadOnlyList<string> paths, Func<string, Fail> check, Func<bool> cancelled, Action<string, RecycledItem, Fail> done) {
        var waiting = new HashSet<string>(paths);
        // One refusal stops the whole operation, so the rest needs another one.
        while (waiting.Count > 0 && !cancelled()) {
          var before = waiting.Count;
          var sink = new Sink { Waiting = waiting, Check = check, Cancelled = cancelled, Done = done };
          Perform(sink, new List<string>(waiting));
          if (sink.Broken != null) throw sink.Broken;
          if (sink.Refused != null && waiting.Remove(sink.Refused)) {
            done(sink.Refused, null, new Fail(Trouble.Other, () => L.T("kommt nicht in den Papierkorb, und endgültig löscht NeuroGrid nichts", "does not get into the recycle bin, and NeuroGrid deletes nothing for good")));
          }
          if (waiting.Count < before) continue;
          if (cancelled()) return;
          // Windows did nothing with what is left, for reasons it does not tell. A single one among them can be the cause, as a folder with "nul " in it, so it is looked for.
          var rest = new List<string>(waiting);
          if (rest.Count == 1) {
            done(rest[0], null, Silent());
            return;
          }
          Work(rest.GetRange(0, rest.Count / 2), check, cancelled, done);
          Work(rest.GetRange(rest.Count / 2, rest.Count - rest.Count / 2), check, cancelled, done);
          return;
        }
      }

      static void Perform(Sink sink, List<string> paths) {
        Guid type = new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"), kind = typeof(IFileOperation).GUID, itemKind = typeof(IShellItem).GUID;
        if (CoCreateInstance(ref type, IntPtr.Zero, 1 | 4, ref kind, out var pointer) != 0) throw Silent();
        var operation = (IFileOperation)Marshal.GetObjectForIUnknown(pointer);
        Marshal.Release(pointer);
        var items = new List<IntPtr>();
        try {
          if (operation.Advise(sink, out var cookie) < 0 || operation.SetOperationFlags(Quiet | AllowUndo | NoRelatives | RecycleOnDelete) < 0) throw Silent();
          foreach (var path in paths) {
            var result = SHCreateItemFromParsingName(path, IntPtr.Zero, ref itemKind, out var item);
            if (result >= 0) {
              items.Add(item);
              // It must be the very same thing, whatever Windows makes of the name.
              var real = PathOf(item);
              if (real == path || Paths.Same(real, path) && Transfer.IsSameThing(real, path)) result = operation.DeleteItem(item, IntPtr.Zero);
              else result = Abort;
            }
            if (result >= 0) continue;
            sink.Waiting.Remove(path);
            sink.Done(path, null, (result & 0xffff0000) == unchecked((int)0x80070000) ? Fail.Of(result & 0xffff) : Silent());
          }
          if (sink.Waiting.Count > 0) operation.PerformOperations();
          operation.Unadvise(cookie);
        } finally {
          foreach (var item in items) Marshal.Release(item);
          Marshal.ReleaseComObject(operation);
        }
      }
    }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    public static Task<List<RecycledItem>> List(CancellationToken token = default) => LinuxTrash.List(token);
    /// <summary>Drives that did not answer when List was called last. What is in their trash is missing there.</summary>
    public static IReadOnlyList<string> Silent => LinuxTrash.Silent;
    /// <summary>Whether something lies in one of the bins of the user. Does not touch the drive.</summary>
    public static bool Holds(string path) => LinuxTrash.IsInsideTrash(path);
    internal static bool IsOdd(string name) => false;
    internal static RecycledItem Read(string info) => LinuxTrash.Read(info);
    internal static List<RecycledItem> ListFolder(string folder, CancellationToken token = default) => LinuxTrash.ListFolder(folder, null, token);
#endif
  }
}
