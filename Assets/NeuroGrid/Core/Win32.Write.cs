#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace NeuroGrid.Core {
  /// <summary>Tells a file or folder from another one that has taken its place, also after it got another name.</summary>
  readonly struct FileId : IEquatable<FileId> {
    public readonly ulong Volume, Low, High;
    public FileId(ulong volume, ulong low, ulong high) => (Volume, Low, High) = (volume, low, high);
    /// <summary>Some network drives have no numbers for their files.</summary>
    public bool Known => (Low | High) != 0 && (Low & High) != ulong.MaxValue;
    /// <summary>Whether it can still be the same thing. Without numbers, nobody can tell.</summary>
    public bool Fits(FileId now) => !Known || Equals(now);
    public bool Equals(FileId other) => Volume == other.Volume && Low == other.Low && High == other.High;
    public override bool Equals(object other) => other is FileId id && Equals(id);
    public override int GetHashCode() => HashCode.Combine(Volume, Low, High);
  }

  /// <summary>What Windows says about a file or folder itself. Links are not followed.</summary>
  struct FileFacts {
    public uint Attributes, Tag;
    public long Size, Created, Accessed, Modified;
    /// <summary>When anything about it was changed, also its name, its rights or its other times. Programs that set an old time again do not reach this one. 0 if the drive does not keep it.</summary>
    public long Changed;
    public FileId Id;
    public bool IsLink => Win32.IsLink(Attributes, Tag);
    public bool IsFolder => (Attributes & Win32.AttributeFolder) != 0;
    public bool OnlineOnly => !IsLink && Win32.IsOnlineOnly(Attributes);
    /// <summary>Whether a file still has the content it had before, as far as one can tell without reading it.</summary>
    public bool IsFile(long size, long modified) => !IsLink && !IsFolder && Size == size && Modified == modified;
  }

  /// <summary>Where a junction or symbolic link leads to.</summary>
  sealed class LinkGoal {
    public uint Tag;
    /// <summary>As it is written in the link, without \??\. Null for kinds of links that are not known here.</summary>
    public string Written;
    public bool Relative;
    /// <summary>Not a link to a folder, but another drive that is mounted here.</summary>
    public bool IsVolume => Written != null && Written.StartsWith("Volume{", StringComparison.OrdinalIgnoreCase);
    public bool Same(LinkGoal other) => other != null && other.Tag == Tag && Written != null && other.Written == Written;
  }

  /// <summary>
  /// What writing needs from Windows. The methods take ordinary paths and throw Fail. None of them ever replaces something that exists.
  /// </summary>
  static unsafe partial class Win32 {
    public const int NotSameDevice = 17, FolderNotEmpty = 145, FileTooLarge = 223, RequestAborted = 1235;
    public const uint AttributeReadOnly = 0x1, AttributeSystem = 0x4, TagJunction = 0xA0000003, TagSymlink = 0xA000000C;
    const uint ItselfW = 0x02000000 | 0x00200000, ShareAllW = 7;

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern int MoveFileExW(string from, string to, uint flags);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern int CreateDirectoryW(string path, IntPtr security);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern int SetFileAttributesW(string path, uint attributes);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern byte CreateSymbolicLinkW(string path, string goal, uint flags);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern int CopyFileExW(string from, string to, CopyProgressW progress, IntPtr data, IntPtr cancel, uint flags);
    [DllImport("kernel32", SetLastError = true)] static extern int GetFileInformationByHandleEx(IntPtr file, int kind, void* data, uint length);
    [DllImport("kernel32", SetLastError = true)] static extern int SetFileInformationByHandle(IntPtr file, int kind, void* data, uint length);
    [DllImport("kernel32", SetLastError = true)] static extern int SetFileTime(IntPtr file, long* created, long* accessed, long* modified);
    [DllImport("kernel32", SetLastError = true)] static extern int FlushFileBuffers(IntPtr file);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr FindFirstStreamW(string path, int level, StreamDataW* data, uint flags);
    [DllImport("kernel32", SetLastError = true)] static extern int FindNextStreamW(IntPtr find, StreamDataW* data);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern int GetVolumePathNameW(string path, char* root, uint length);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern int GetVolumeNameForVolumeMountPointW(string root, char* name, uint length);
    [DllImport("advapi32", CharSet = CharSet.Unicode)] static extern int RegGetValueW(IntPtr root, string key, string name, uint kinds, IntPtr kind, uint* data, uint* length);
    [DllImport("kernel32")] static extern IntPtr GetCurrentProcess();
    [DllImport("advapi32", SetLastError = true)] static extern int OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32", SetLastError = true)] static extern int GetTokenInformation(IntPtr token, int kind, void* data, uint length, out uint needed);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] static extern int ConvertSidToStringSidW(IntPtr sid, out IntPtr text);
    [DllImport("kernel32")] static extern IntPtr LocalFree(IntPtr memory);
    [DllImport("kernel32", SetLastError = true)] static extern int MultiByteToWideChar(uint page, uint flags, byte* bytes, int length, char* text, int size);

    [DllImport("kernel32", SetLastError = true)] static extern int ReadFile(IntPtr file, byte* buffer, int length, out int done, NativeOverlapped* place);
    [DllImport("kernel32", SetLastError = true)] static extern int WriteFile(IntPtr file, byte* buffer, int length, out int done, NativeOverlapped* place);
    [DllImport("kernel32", SetLastError = true)] static extern int GetFileSizeEx(IntPtr file, out long size);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate uint CopyProgressW(long total, long copied, long streamSize, long streamCopied, uint stream, uint reason, IntPtr source, IntPtr target, IntPtr data);

    [StructLayout(LayoutKind.Sequential)] struct StreamDataW { public long Size; public fixed char Name[296]; }
    [StructLayout(LayoutKind.Sequential)] struct BasicInfoW { public long Created, Accessed, Modified, Changed; public uint Attributes; }

    static int LastErrorW => Marshal.GetLastWin32Error();

    // Looking

    static IntPtr OpenW(string path, uint access, uint share, uint flags, uint creation = 3) {
      var handle = CreateFileW(Paths.Raw(path), access, share, IntPtr.Zero, creation, flags, IntPtr.Zero);
      if (handle == Invalid) throw Core.Fail.Of(LastErrorW);
      DiskThreads.Beat();
      return handle;
    }

    /// <summary>About the file, folder or link itself. Asks the file and not its folder, where Windows keeps old numbers for hard links and open files.</summary>
    public static FileFacts Look(string path) {
      IntPtr file;
      try {
        file = OpenW(path, 0x80, ShareAllW, ItselfW);
      } catch (Fail fail) when (fail.Code == AccessDenied || fail.Code == 32) {
        return LookFromAbove(path) ?? throw Core.Fail.Of(fail.Code);
      }
      try {
        return Look(file);
      } finally {
        CloseHandle(file);
      }
    }

    static FileFacts Look(IntPtr file) {
      FileInfo info;
      if (GetFileInformationByHandle(file, &info) == 0) throw Core.Fail.Of(LastErrorW);
      var facts = new FileFacts { Attributes = info.Attributes, Size = Size(info.SizeHigh, info.SizeLow), Created = info.Created, Accessed = info.Accessed, Modified = info.Modified };
      if ((info.Attributes & AttributeReparse) != 0) {
        var tag = stackalloc uint[2];
        if (GetFileInformationByHandleEx(file, 9, tag, 8) != 0) facts.Tag = tag[1];
      }
      BasicInfoW basic;
      if (GetFileInformationByHandleEx(file, 0, &basic, (uint)sizeof(BasicInfoW)) != 0) facts.Changed = basic.Changed;
      var id = stackalloc ulong[3];
      facts.Id = GetFileInformationByHandleEx(file, 18, id, 24) != 0 ? new FileId(id[0], id[1], id[2]) : new FileId(info.Volume, (ulong)info.IndexHigh << 32 | info.IndexLow, 0);
      if (facts.IsFolder) facts.Size = 0;
      return Poorer == null ? facts : Poorer(facts);
    }
    /// <summary>For tests: makes every drive one that keeps less about its files.</summary>
    internal static Func<FileFacts, FileFacts> Poorer;

    static FileFacts? LookFromAbove(string path) {
      FindData data;
      var find = FindFirstFileExW(Paths.Raw(path), 1, &data, 0, IntPtr.Zero, 0);
      if (find == Invalid) return null;
      FindClose(find);
      return new FileFacts { Attributes = data.Attributes, Tag = data.Tag, Size = Size(data.SizeHigh, data.SizeLow), Created = data.Created, Accessed = data.Accessed, Modified = data.Modified };
    }

    /// <summary>Whether there is something with this name, even if one may not look at it.</summary>
    public static bool Exists(string path) {
      if (GetFileAttributesW(Paths.Raw(path)) != NoAttributes) return true;
      var error = LastErrorW;
      if (error == FileNotFound || error == PathNotFound) return false;
      if (error == AccessDenied || error == 32) return true;
      throw Core.Fail.Of(error);
    }

    /// <summary>Like Look, but at what a link leads to.</summary>
    public static FileFacts LookThrough(string path) {
      var file = OpenW(path, 0x80, ShareAllW, 0x02000000);
      try {
        return Look(file);
      } finally {
        CloseHandle(file);
      }
    }

    /// <summary>The name as it is written in the folder, if the given one is short like "PROGRA~1" or has other capitals.</summary>
    public static string TrueName(string path) {
      FindData data;
      var find = FindFirstFileExW(Paths.Raw(path), 1, &data, 0, IntPtr.Zero, 0);
      if (find == Invalid) throw Core.Fail.Of(LastErrorW);
      FindClose(find);
      return new string(data.Name);
    }

    /// <summary>Where something really is, with all links, mapped drives and short names on the way resolved.</summary>
    public static string RealPath(string path) {
      var file = OpenW(path, 0, ShareAllW, 0x02000000);
      try {
        var size = 600u;
        for (;;) {
          var text = new char[size];
          fixed (char* t = text) {
            var length = GetFinalPathNameByHandleW(file, t, size, 0);
            // Some drivers of virtual drives do not know. Then the path that was asked for is the best there is.
            if (length == 0) return path;
            if (length < size) return PlainW(new string(t, 0, (int)length));
            size = length + 1;
          }
        }
      } finally {
        CloseHandle(file);
      }
    }

    static string PlainW(string raw) {
      if (raw.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) raw = @"\\" + raw.Substring(8);
      else if (raw.StartsWith(@"\\?\", StringComparison.Ordinal)) raw = raw.Substring(4);
      return raw.Length > 3 ? raw.TrimEnd('\\') : raw;
    }

    /// <summary>The top of the volume something is on: "C:\", a folder where a volume is mounted, or a share.</summary>
    public static string VolumeRoot(string path) {
      var text = stackalloc char[1100];
      return GetVolumePathNameW(Paths.Raw(path), text, 1100) != 0 ? PlainW(new string(text)) : Paths.RootOf(path);
    }

    public static string WithSlash(string folder) => folder[folder.Length - 1] == '\\' ? folder : folder + "\\";

    public static uint DriveType(string root) => GetDriveTypeW(WithSlash(root));
    public static bool IsNetwork(string root) => root[0] == '\\' || DriveType(root) == 4;

    /// <summary>"{…}" of a volume, or null.</summary>
    public static string VolumeGuid(string root) {
      var text = stackalloc char[100];
      if (GetVolumeNameForVolumeMountPointW(WithSlash(root), text, 100) == 0) return null;
      var name = new string(text);
      int start = name.IndexOf('{'), end = name.IndexOf('}');
      return start >= 0 && end > start ? name.Substring(start, end - start + 1) : null;
    }

    /// <summary>"NTFS", "exFAT" and so on. "" if unknown.</summary>
    public static string FileSystem(string root) {
      var text = stackalloc char[64];
      return GetVolumeInformationW(WithSlash(root), null, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, (IntPtr)text, 64) != 0 ? new string(text) : "";
    }

    public static (long Free, long Total) Space(string folder) =>
      GetDiskFreeSpaceExW(WithSlash(Paths.Raw(folder)), out var available, out var total, out _) != 0 ? (available, total) : throw Core.Fail.Of(LastErrorW);

    /// <summary>A number from the registry, or null.</summary>
    public static uint? Setting(bool machine, string key, string name) {
      uint value, length = 4;
      return RegGetValueW((IntPtr)unchecked((int)(machine ? 0x80000002 : 0x80000001)), key, name, 0x10, IntPtr.Zero, &value, &length) == 0 ? value : (uint?)null;
    }

    /// <summary>The number of the account, "S-1-5-21-…". Windows names the folders in the recycle bin after it.</summary>
    public static string AccountId() {
      if (OpenProcessToken(GetCurrentProcess(), 8, out var token) == 0) throw Core.Fail.Of(LastErrorW);
      try {
        var data = stackalloc byte[256];
        if (GetTokenInformation(token, 1, data, 256, out _) == 0 || ConvertSidToStringSidW(*(IntPtr*)data, out var text) == 0) throw Core.Fail.Of(LastErrorW);
        var id = Marshal.PtrToStringUni(text);
        LocalFree(text);
        return id;
      } finally {
        CloseHandle(token);
      }
    }

    /// <summary>Text in the old character set that programs of this country use, for names in archives.</summary>
    public static string OldText(byte[] bytes) {
      if (bytes.Length == 0) return "";
      var text = new char[bytes.Length * 2];
      fixed (byte* b = bytes) fixed (char* t = text) return new string(t, 0, MultiByteToWideChar(1, 0, b, bytes.Length, t, text.Length));
    }

    // Data that programs have attached

    public const string ZoneStream = "Zone.Identifier";

    /// <summary>Names and sizes of the additional streams of a file or folder.</summary>
    public static List<(string Name, long Size)> Streams(string path) {
      var list = new List<(string, long)>();
      StreamDataW data;
      var find = FindFirstStreamW(Paths.Raw(path), 0, &data, 0);
      if (find == Invalid) {
        var error = LastErrorW;
        // No streams at all, or a drive that does not know them.
        return error == 38 || error == 87 || error == 1 || error == 50 ? list : throw Core.Fail.Of(error);
      }
      try {
        do {
          var name = new string(data.Name);
          if (name != "::$DATA") list.Add((name.Substring(1, name.LastIndexOf(':') - 1), data.Size));
        } while (FindNextStreamW(find, &data) != 0);
        var error = LastErrorW;
        return error == 38 || error == NoMoreFiles ? list : throw Core.Fail.Of(error);
      } finally {
        FindClose(find);
      }
    }

    // Reading and writing content

    public static RawFile OpenRead(string path, string stream = null) => RawW(path, stream, 0x80000000, ShareAllW, 3);
    /// <summary>Creates a file. Fails if there is something with this name.</summary>
    public static RawFile Create(string path) => RawW(path, null, 0x40000000, 1, 1);
    public static RawFile CreateStream(string path, string stream, uint share = 1) => RawW(path, stream, 0x40000000, share, 2);

    static RawFile RawW(string path, string stream, uint access, uint share, uint creation) {
      var handle = CreateFileW(Paths.Raw(path) + (stream == null ? "" : ":" + stream), access, share, IntPtr.Zero, creation, 0x08000000, IntPtr.Zero);
      if (handle == Invalid) throw Core.Fail.Of(LastErrorW);
      return new RawFile(handle, access == 0x80000000);
    }

    /// <summary>
    /// An open file. FileStream takes no paths with \\?\, and with the .NET of Unity it does not close a file that was opened for it.
    /// </summary>
    public sealed class RawFile : Stream {
      readonly bool isReading;
      IntPtr file;
      long position;
      public RawFile(IntPtr file, bool isReading) => (this.file, this.isReading) = (file, isReading);
      ~RawFile() => Dispose(false);

      public override bool CanRead => isReading;
      public override bool CanWrite => !isReading;
      public override bool CanSeek => true;
      public override long Position {
        get => position;
        set => position = value;
      }
      public override long Length => GetFileSizeEx(file, out var size) != 0 ? size : throw Core.Fail.Of(LastErrorW);

      public override int Read(byte[] buffer, int offset, int count) {
        if (offset < 0 || count < 0 || count > buffer.Length - offset) throw new ArgumentOutOfRangeException(nameof(count));
        if (count == 0) return 0;
        var place = At();
        int done;
        fixed (byte* b = &buffer[offset]) {
          if (ReadFile(file, b, count, out done, &place) == 0) {
            var error = LastErrorW;
            return error == 38 ? 0 : throw Core.Fail.Of(error);
          }
        }
        position += done;
        return done;
      }

      public override void Write(byte[] buffer, int offset, int count) {
        if (offset < 0 || count < 0 || count > buffer.Length - offset) throw new ArgumentOutOfRangeException(nameof(count));
        while (count > 0) {
          var place = At();
          int done;
          fixed (byte* b = &buffer[offset]) if (WriteFile(file, b, count, out done, &place) == 0) throw Core.Fail.Of(LastErrorW);
          position += done;
          offset += done;
          count -= done;
        }
      }

      NativeOverlapped At() => new NativeOverlapped { OffsetLow = (int)position, OffsetHigh = (int)(position >> 32) };

      public override long Seek(long offset, SeekOrigin origin) => position = offset + (origin == SeekOrigin.Begin ? 0 : origin == SeekOrigin.Current ? position : Length);
      public override void SetLength(long value) => throw new NotSupportedException();
      public override void Flush() { }
      protected override void Dispose(bool disposing) {
        if (file != Invalid) CloseHandle(file);
        file = Invalid;
        base.Dispose(disposing);
      }
    }

    /// <summary>
    /// Copies one file with its streams, attributes and time to a path that must not exist. `progress` gets the bytes copied so far and returns
    /// false to stop. Nothing stays behind if it fails.
    /// </summary>
    public static void CopyFile(string from, string to, Func<long, bool> progress) {
      // Without the cache of Windows, large files show how fast the drive really is, and do not push everything else out of memory.
      var flags = 1u;
      if (Look(from).Size > 64 << 20 && !IsNetwork(Paths.RootOf(from)) && !IsNetwork(Paths.RootOf(to))) flags |= 0x1000;
      Exception broken = null;
      CopyProgressW report = (total, copied, streamSize, streamCopied, stream, reason, source, target, data) => {
        // An exception must not get into the code of Windows.
        try {
          DiskThreads.Beat();
          return progress(copied) ? 0u : 1u;
        } catch (Exception error) {
          broken = error;
          return 1;
        }
      };
      var done = CopyFileExW(Paths.Raw(from), Paths.Raw(to), report, IntPtr.Zero, IntPtr.Zero, flags);
      var code = LastErrorW;
      GC.KeepAlive(report);
      if (broken != null) throw broken;
      if (done != 0) return;
      throw code == RequestAborted ? new Cancelled() : (Exception)Core.Fail.Of(code);
    }

    /// <summary>Waits until everything about a file or folder is really on the drive.</summary>
    public static void Flush(string path) {
      var facts = Look(path);
      var isLocked = (facts.Attributes & AttributeReadOnly) != 0 && !facts.IsFolder;
      if (isLocked) SetAttributes(path, facts.Attributes & ~AttributeReadOnly);
      try {
        var file = OpenW(path, 0x40000000, ShareAllW, ItselfW);
        try {
          if (FlushFileBuffers(file) != 0) return;
          var error = LastErrorW;
          // Not every drive knows this.
          if (error != 1 && error != 50 && error != 87) throw Core.Fail.Of(error);
        } finally {
          CloseHandle(file);
        }
      } finally {
        if (isLocked) SetAttributes(path, facts.Attributes);
      }
    }

    // Changing

    const uint SettableW = 0x1 | 0x2 | 0x4 | 0x20 | 0x2000;
    public static void SetAttributes(string path, uint attributes) {
      attributes &= SettableW;
      if (SetFileAttributesW(Paths.Raw(path), attributes == 0 ? 0x80 : attributes) == 0) throw Core.Fail.Of(LastErrorW);
    }

    /// <summary>0 leaves a time as it is.</summary>
    public static void SetTimes(string path, long created, long modified) {
      var file = OpenW(path, 0x100, ShareAllW, ItselfW);
      try {
        if (SetFileTime(file, created == 0 ? null : &created, null, modified == 0 ? null : &modified) == 0) throw Core.Fail.Of(LastErrorW);
      } finally {
        CloseHandle(file);
      }
    }

    public static void CreateFolder(string path) {
      if (CreateDirectoryW(Paths.Raw(path), IntPtr.Zero) == 0) throw Core.Fail.Of(LastErrorW);
    }

    /// <summary>Gives something another path on the same volume. Fails with Conflict if that is taken, even if only just now, and with NotSameDevice on another volume.</summary>
    public static void Move(string from, string to) {
      // Windows refuses names that are taken, except for another hard link to the same file: that would quietly be gone.
      if (!Paths.Same(from, to) && Exists(to)) throw Core.Fail.Of(183);
      Patiently(() => {
        if (MoveFileExW(Paths.Raw(from), Paths.Raw(to), 0) == 0) throw Core.Fail.Of(LastErrorW);
      });
    }

    /// <summary>
    /// Deletes a file, a link or an empty folder for good, but only if `still` agrees with what it is right now. While it looks, nobody can change it.
    /// Returns false if `still` did not agree. This is only for what NeuroGrid made itself or has copied before.
    /// </summary>
    public static bool Delete(string path, Func<FileFacts, bool> still) {
      IntPtr file;
      var isFolder = Look(path).IsFolder;
      try {
        file = OpenW(path, 0x10000 | 0x80 | 0x100, isFolder ? 7u : 5u, ItselfW);
      } catch (Fail fail) when (fail.Code == AccessDenied) {
        file = OpenW(path, 0x10000 | 0x80, isFolder ? 7u : 5u, ItselfW);
      }
      try {
        var facts = Look(file);
        if (!still(facts)) return false;
        // Also takes write-protected files, without touching the protection that other hard links to them share.
        var how = 0x1u | 0x2u | 0x10u;
        if (SetFileInformationByHandle(file, 21, &how, 4) != 0) return true;
        var error = LastErrorW;
        if (error != 1 && error != 50 && error != 87 && error != 124) throw Core.Fail.Of(error);
        // Older ways for drives that do not know this.
        var isLocked = (facts.Attributes & AttributeReadOnly) != 0;
        if (isLocked) ProtectW(file, facts.Attributes & ~AttributeReadOnly);
        byte yes = 1;
        if (SetFileInformationByHandle(file, 4, &yes, 1) != 0) return true;
        error = LastErrorW;
        if (isLocked) ProtectW(file, facts.Attributes);
        throw Core.Fail.Of(error);
      } finally {
        CloseHandle(file);
      }
    }

    static void ProtectW(IntPtr file, uint attributes) {
      attributes &= SettableW;
      var info = new BasicInfoW { Attributes = attributes == 0 ? 0x80 : attributes };
      SetFileInformationByHandle(file, 0, &info, (uint)sizeof(BasicInfoW));
    }

    // Links

    public static LinkGoal ReadLink(string path) {
      var file = OpenW(path, 0x80, ShareAllW, ItselfW);
      try {
        var data = stackalloc byte[16384];
        if (DeviceIoControl(file, 0x900A8, null, 0, data, 16384, out var length, IntPtr.Zero) == 0) throw Core.Fail.Of(LastErrorW);
        var goal = new LinkGoal { Tag = *(uint*)data };
        if (goal.Tag != TagJunction && goal.Tag != TagSymlink) return goal;
        var start = goal.Tag == TagSymlink ? 20 : 16;
        int offset = *(ushort*)(data + 8), size = *(ushort*)(data + 10);
        if (start + offset + size > length) throw Core.Fail.Of(4392);
        var text = new string((char*)(data + start + offset), 0, size / 2);
        goal.Relative = goal.Tag == TagSymlink && (*(uint*)(data + 16) & 1) != 0;
        if (text.StartsWith(@"\??\UNC\", StringComparison.OrdinalIgnoreCase)) text = @"\\" + text.Substring(8);
        else if (text.StartsWith(@"\??\", StringComparison.Ordinal)) text = text.Substring(4);
        goal.Written = text;
        return goal;
      } finally {
        CloseHandle(file);
      }
    }

    /// <summary>A junction needs no special rights, but can only lead to a folder on this computer.</summary>
    public static void CreateJunction(string path, string goal) {
      CreateFolder(path);
      try {
        var file = OpenW(path, 0x40000000, 0, ItselfW);
        try {
          string inner = @"\??\" + goal;
          int first = inner.Length * 2, second = goal.Length * 2, length = 16 + first + 2 + second + 2;
          if (length > 16384) throw Core.Fail.Of(206);
          var bytes = new byte[length];
          fixed (byte* data = bytes) fixed (char* a = inner, b = goal) {
            *(uint*)data = TagJunction;
            *(ushort*)(data + 4) = (ushort)(length - 8);
            *(ushort*)(data + 10) = (ushort)first;
            *(ushort*)(data + 12) = (ushort)(first + 2);
            *(ushort*)(data + 14) = (ushort)second;
            Buffer.MemoryCopy(a, data + 16, first, first);
            Buffer.MemoryCopy(b, data + 18 + first, second, second);
            if (DeviceIoControl(file, 0x900A4, data, (uint)length, null, 0, out _, IntPtr.Zero) == 0) throw Core.Fail.Of(LastErrorW);
          }
        } finally {
          CloseHandle(file);
        }
      } catch {
        Delete(path, facts => facts.IsFolder);
        throw;
      }
    }

    /// <summary>Only works for administrators or with the developer mode of Windows.</summary>
    public static void CreateSymlink(string path, string goal, bool isFolder) {
      if (CreateSymbolicLinkW(Paths.Raw(path), goal, (isFolder ? 1u : 0u) | 2u) == 0) throw Core.Fail.Of(LastErrorW);
    }

    // Patience

    const int TriesW = 6, WaitW = 90;

    /// <summary>Virus scanners and previews keep files open for a moment.</summary>
    public static void Patiently(Action attempt, bool patient = true) {
      for (var i = 1; ; i++) {
        try {
          attempt();
          return;
        } catch (Fail fail) when (patient && i < TriesW && (fail.Code == AccessDenied || fail.Kind == Trouble.InUse || fail.Code == FolderNotEmpty)) {
          Thread.Sleep(WaitW * i);
        }
      }
    }
  }
}
#endif
