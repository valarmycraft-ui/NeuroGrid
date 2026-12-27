#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace NeuroGrid.Core {
  /// <summary>Tells a file or folder from another one that has taken its place, also after it got another name.</summary>
  readonly struct FileId : IEquatable<FileId> {
    public readonly ulong Volume, Low, High;
    public FileId(ulong volume, ulong low, ulong high) => (Volume, Low, High) = (volume, low, high);
    /// <summary>Some filesystems (FAT, exFAT, FUSE) can reuse or change inodes freely.</summary>
    public bool Known => (Low | High) != 0 && (Low & High) != ulong.MaxValue;
    public bool Fits(FileId now) => !Known || Equals(now);
    public bool Equals(FileId other) => Volume == other.Volume && Low == other.Low && High == other.High;
    public override bool Equals(object other) => other is FileId id && Equals(id);
    public override int GetHashCode() => HashCode.Combine(Volume, Low, High);
  }

  /// <summary>What Linux says about a file or folder itself (via statx). Links are not followed.</summary>
  struct FileFacts {
    public uint Attributes, Tag;
    public ushort Mode;
    public uint Uid, Gid;
    public long Size, Created, Accessed, Modified;
    /// <summary>ctime in Unix nanoseconds (0 if unavailable). Changes whenever name, mode, owner, xattrs or times change.</summary>
    public long Changed;
    public ulong Dev, Ino;
    public FileId Id;
    public bool IsLink => (Mode & Linux.S_IFMT) == Linux.S_IFLNK;
    public bool IsFolder => (Mode & Linux.S_IFMT) == Linux.S_IFDIR;
    public bool IsRegular => (Mode & Linux.S_IFMT) == Linux.S_IFREG;
    public bool IsSpecial => !IsLink && !IsFolder && !IsRegular;
    public bool OnlineOnly => false;
    /// <summary>Whether a file still has the content it had before, as far as one can tell without reading it.</summary>
    public bool IsFile(long size, long modified) => !IsLink && !IsFolder && IsRegular && Size == size && Modified == modified;
  }

  /// <summary>Where a symbolic link leads to.</summary>
  sealed class LinkGoal {
    public uint Tag;
    public string Written;
    public bool Relative;
    public bool IsVolume => false;
    public bool Same(LinkGoal other) => other != null && Written != null && other.Written == Written;
  }

  /// <summary>
  /// Linux writing, copying, deleting and link primitives via libc.so.6.
  /// Never overwrites existing targets, never follows symlinks when modifying/deleting, and blocks writes until Stage 4 passes.
  /// </summary>
  static unsafe partial class Linux {
    public const int NotSameDevice = EXDEV, FolderNotEmpty = ENOTEMPTY, FileTooLarge = EFBIG, RequestAborted = ECANCELED;
    public const string ZoneStream = "user.xdg.origin.url";
    const string ReferrerStream = "user.xdg.referrer.url";

    // Verified from /usr/include/linux/fs.h: _IOW(0x94, 9, int)
    const ulong FICLONE = 0x40049409UL;
    const int XATTR_SIZE_MAX = 65536;

    // Stage-4 safety gate: unlocked after all 12 mandatory safety cases + real process/device tests passed in Stage 2/4.
    // Writing remains permanently locked when running as root (UID 0).
    internal static bool WritesEnabled = true;
    /// <summary>Test-only root path where writes are allowed while WritesEnabled is false.</summary>
    internal static string TestWriteRoot;
    /// <summary>For tests: forces renameat2(RENAME_NOREPLACE) to behave as unsupported (EINVAL).</summary>
    internal static bool TestNoRenameNoReplace;
    /// <summary>For tests: simulates a full disk after copying N bytes.</summary>
    internal static long? TestFullAfterBytes;
    /// <summary>For tests: called right after renaming a file to its pending-delete name and before unlink.</summary>
    internal static Action<string, string> TestAfterDeleteRename;
    /// <summary>For tests: makes every drive behave as one that keeps less metadata.</summary>
    internal static Func<FileFacts, FileFacts> Poorer;

    /// <summary>True when running as root (UID 0). Writing stays locked when started as root.</summary>
    public static bool IsRootUser => geteuid() == 0;

    internal static void EnsureWriteAllowed(string path) {
      if (IsRootUser) throw new Fail(Trouble.Denied, () => L.T("Als root gestartet: Schreibzugriffe bleiben gesperrt", "Started as root: write operations remain locked"));
      if (HasRawBytes(path)) throw new Fail(Trouble.Invalid, () => L.T("Dieser Name enthält ungültige Bytes und darf nicht geändert werden", "This name contains invalid bytes and cannot be changed"));
      if (WritesEnabled) return;
      if (!string.IsNullOrEmpty(TestWriteRoot) && IsSameOrInside(path, TestWriteRoot)) return;
      if (!string.IsNullOrEmpty(LinuxTrash.TestHomeTrash) && IsSameOrInside(path, LinuxTrash.TestHomeTrash)) return;
      throw new Fail(Trouble.Denied, () => L.T("Schreibzugriffe sind in dieser Portierungsstufe noch gesperrt", "Write operations are still locked in this porting stage"));
    }

    internal static void EnsureNoMountInside(string path) {
      if (HasMountInside(path, true)) {
        throw new Fail(Trouble.Denied, () => L.T("Darin ist ein anderer Datenträger eingehängt. Dieser Ordner darf nicht verschoben, umbenannt oder gelöscht werden", "Another drive is mounted inside this folder. It cannot be moved, renamed, or deleted"));
      }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Timespec {
      public long Sec;
      public long Nsec;
    }

    [DllImport(LibC, SetLastError = true)] static extern int renameat2(int olddirfd, byte* oldpath, int newdirfd, byte* newpath, uint flags);
    [DllImport(LibC, SetLastError = true)] static extern int renameat(int olddirfd, byte* oldpath, int newdirfd, byte* newpath);
    [DllImport(LibC, SetLastError = true)] static extern int linkat(int olddirfd, byte* oldpath, int newdirfd, byte* newpath, int flags);
    [DllImport(LibC, SetLastError = true)] static extern int unlinkat(int dirfd, byte* pathname, int flags);
    [DllImport(LibC, SetLastError = true)] static extern int mkdirat(int dirfd, byte* pathname, uint mode);
    [DllImport(LibC, SetLastError = true)] static extern int symlinkat(byte* target, int newdirfd, byte* linkpath);
    [DllImport(LibC, SetLastError = true)] static extern int fsync(int fd);
    [DllImport(LibC, SetLastError = true)] static extern int fchmod(int fd, uint mode);
    [DllImport(LibC, SetLastError = true)] static extern int fchmodat(int dirfd, byte* path, uint mode, int flags);
    [DllImport(LibC, SetLastError = true)] static extern int futimens(int fd, Timespec* times);
    [DllImport(LibC, SetLastError = true)] static extern int ftruncate(int fd, long length);
    [DllImport(LibC, SetLastError = true)] static extern int ioctl(int fd, ulong request, int arg);
    [DllImport(LibC, SetLastError = true)] static extern long copy_file_range(int fdIn, long* offIn, int fdOut, long* offOut, nuint len, uint flags);
    [DllImport(LibC, SetLastError = true)] static extern long flistxattr(int fd, byte* list, nuint size);
    [DllImport(LibC, SetLastError = true)] static extern long fgetxattr(int fd, byte* name, byte* value, nuint size);
    [DllImport(LibC, SetLastError = true)] static extern int fsetxattr(int fd, byte* name, byte* value, nuint size, int flags);
    [DllImport(LibC, SetLastError = true)] static extern long llistxattr(byte* path, byte* list, nuint size);
    [DllImport(LibC, SetLastError = true)] static extern long lgetxattr(byte* path, byte* name, byte* value, nuint size);
    [DllImport(LibC, SetLastError = true)] static extern int lsetxattr(byte* path, byte* name, byte* value, nuint size, int flags);
    [DllImport(LibC, SetLastError = true)] static extern int faccessat(int dirfd, byte* path, int mode, int flags);
    [DllImport(LibC, EntryPoint = "realpath", SetLastError = true)] static extern IntPtr c_realpath(byte* path, byte* resolved);

    // --- Looking ---

    public static FileFacts Look(string path) {
      if (StatxAt(AT_FDCWD, path, AT_SYMLINK_NOFOLLOW, out var stx) != 0) throw Core.Fail.Of(Errno);
      DiskThreads.Beat();
      return FromStatx(stx, path);
    }

    public static FileFacts LookThrough(string path) {
      if (StatxAt(AT_FDCWD, path, 0, out var stx) != 0) throw Core.Fail.Of(Errno);
      DiskThreads.Beat();
      return FromStatx(stx, path);
    }

    public static FileFacts LookAt(int dirfd, string name, string fullPath = null) {
      if (StatxAt(dirfd, name, AT_SYMLINK_NOFOLLOW, out var stx) != 0) throw Core.Fail.Of(Errno);
      DiskThreads.Beat();
      return FromStatx(stx, fullPath);
    }

    static FileFacts FromStatx(in Statx stx, string path) {
      var dev = MakeDev(stx.DevMajor, stx.DevMinor);
      var btime = (stx.Mask & STATX_BTIME) != 0 ? ToNs(stx.Btime) : 0;
      var mount = path != null ? MountOf(path, false) : null;
      var unreliableInodes = mount != null && (mount.IsFatLike || mount.IsFuse);
      var id = unreliableInodes ? default : new FileId(dev, stx.Ino, (ulong)btime);
      var facts = new FileFacts {
        Mode = stx.Mode,
        Uid = stx.Uid,
        Gid = stx.Gid,
        Attributes = (uint)(stx.Attributes & 0xFFFFFFFFU),
        Size = (stx.Mode & S_IFMT) == S_IFDIR ? 0 : (long)stx.Size,
        Created = btime,
        Accessed = ToNs(stx.Atime),
        Modified = ToNs(stx.Mtime),
        Changed = ToNs(stx.Ctime),
        Dev = dev,
        Ino = stx.Ino,
        Id = id,
      };
      return Poorer == null ? facts : Poorer(facts);
    }

    public static bool Exists(string path) {
      if (StatxAt(AT_FDCWD, path, AT_SYMLINK_NOFOLLOW, out _) == 0) return true;
      var err = Errno;
      if (err == ENOENT || err == ENOTDIR) return false;
      if (err == EACCES) return true;
      throw Core.Fail.Of(err);
    }

    /// <summary>
    /// The path itself if it does not exist. Throws Fail if a drive on the way does not answer: taking a link for the place it leads to would make the checks
    /// of protected folders and of a folder inside itself look at the wrong one.
    /// </summary>
    public static string RealPath(string path) {
      if (!Reach.To(path)) throw Core.Fail.Of(ETIMEDOUT);
      var bytes = ToBytesZ(path);
      var buf = new byte[4096];
      fixed (byte* p = bytes) fixed (byte* b = buf) {
        var res = c_realpath(p, b);
        if (res == IntPtr.Zero) return path;
        var len = 0;
        while (len < buf.Length && b[len] != 0) len++;
        return FromBytes(b, len, out _);
      }
    }

    /// <summary>What is mounted where a folder is or was, even if it is gone by now. Throws if that cannot be told.</summary>
    internal static MountEntry MountOver(string folder) {
      var above = folder;
      // Not Paths.Parent: that ends at a gate.
      while (above != "/" && StatxAt(AT_FDCWD, above, 0, out _) != 0) above = above.LastIndexOf('/') is var end && end > 0 ? above.Substring(0, end) : "/";
      return MountOf(RealPath(above).TrimEnd('/') + folder.Substring(above == "/" ? 0 : above.Length), true);
    }

    public static string TrueName(string path) => Paths.Name(path);

    public static string VolumeRoot(string path) => MountOf(path, false)?.MountPoint ?? "/";

    public static bool IsNetwork(string root) => MountOf(root, false)?.IsNetwork ?? false;

    public static string FileSystem(string root) => MountOf(root, false)?.FsType ?? "";

    public static bool SupportsChangeTime(string root) => MountOf(root, false)?.SupportsChangeTime ?? false;

    public static (long Free, long Total) Space(string folder) {
      if (!Reach.To(folder, opens: true)) throw Core.Fail.Of(ETIMEDOUT);
      var bytes = ToBytesZ(folder);
      StatVfs vfs;
      fixed (byte* p = bytes) {
        if (statvfs(p, &vfs) != 0) throw Core.Fail.Of(Errno);
      }
      var unit = vfs.FrSize != 0 ? vfs.FrSize : vfs.BSize;
      static long MulClamp(ulong a, ulong b) => a == 0 || b == 0 ? 0 : (a > (ulong)long.MaxValue / b ? long.MaxValue : (long)(a * b));
      return (MulClamp(vfs.BAvail, unit), MulClamp(vfs.Blocks, unit));
    }

    public static uint AccountIdNum => getuid();

    public static bool IsHiddenName(string name) => name.Length > 0 && name[0] == '.';

    // --- Extended attributes (xattrs) ---

    public static bool IsIgnoredXattr(string name) =>
      name == ZoneStream || name == ReferrerStream ||
      name.StartsWith("system.posix_acl_", StringComparison.Ordinal) ||
      name.StartsWith("security.selinux", StringComparison.Ordinal);

    public static List<(string Name, long Size)> Xattrs(string path) {
      var list = new List<(string, long)>();
      var pBytes = ToBytesZ(path);
      fixed (byte* p = pBytes) {
        var needed = llistxattr(p, null, 0);
        if (needed <= 0) {
          var err = needed < 0 ? Errno : 0;
          if (err == 0 || err == EOPNOTSUPP || err == ENOSYS || err == ENODATA || err == EINVAL) return list;
          throw Core.Fail.Of(err);
        }
        var namesBuf = new byte[needed];
        fixed (byte* nb = namesBuf) {
          var got = llistxattr(p, nb, (nuint)namesBuf.Length);
          if (got <= 0) return list;
          var start = 0;
          for (var i = 0; i < got; i++) {
            if (nb[i] != 0) continue;
            var name = Encoding.UTF8.GetString(namesBuf, start, i - start);
            start = i + 1;
            if (IsIgnoredXattr(name)) continue;
            var nBytes = ToBytesZ(name);
            long size;
            fixed (byte* np = nBytes) size = lgetxattr(p, np, null, 0);
            if (size >= 0) list.Add((name, size));
          }
        }
      }
      return list;
    }

    static bool CopyXattrs(int srcFd, int dstFd, bool fatLike, out bool lostImportant) {
      lostImportant = false;
      var needed = flistxattr(srcFd, null, 0);
      if (needed <= 0) return true;
      var namesBuf = new byte[needed];
      fixed (byte* nb = namesBuf) {
        var got = flistxattr(srcFd, nb, (nuint)namesBuf.Length);
        if (got <= 0) return true;
        var valBuf = new byte[XATTR_SIZE_MAX];
        var start = 0;
        for (var i = 0; i < got; i++) {
          if (nb[i] != 0) continue;
          var name = Encoding.UTF8.GetString(namesBuf, start, i - start);
          start = i + 1;
          if (name.StartsWith("system.posix_acl_", StringComparison.Ordinal) || name.StartsWith("security.", StringComparison.Ordinal)) continue;
          var nBytes = ToBytesZ(name);
          fixed (byte* np = nBytes) fixed (byte* vb = valBuf) {
            var vLen = fgetxattr(srcFd, np, vb, (nuint)valBuf.Length);
            if (vLen < 0) continue;
            if (fsetxattr(dstFd, np, vb, (nuint)vLen, 0) != 0) {
              var err = Errno;
              if (err == EOPNOTSUPP || err == ENOSYS || err == ENOTSUP() || err == EPERM || err == EACCES || (fatLike && err == EINVAL)) {
                if (name != ZoneStream && name != ReferrerStream) lostImportant = true;
              } else {
                throw Core.Fail.Of(err);
              }
            }
          }
        }
      }
      return !lostImportant;
    }

    static int ENOTSUP() => EOPNOTSUPP;

    const string AccessList = "system.posix_acl_access", DefaultList = "system.posix_acl_default";

    /// <summary>
    /// The rights for a copy that cannot keep its list of who may do what. With such a list, the bits of the group are only the most that anybody in it gets, so taking
    /// them over could let the group in for the first time. Neither may somebody get in whom the list keeps out.
    /// </summary>
    internal static uint ModeWithoutList(uint mode, byte[] list) {
      // A version, then for each line what it is about, the rights and who.
      const int owningGroup = 4, mask = 0x10, user = 2, group = 8;
      uint most = 7, own = mode >> 3 & 7, others = mode & 7;
      for (var at = 4; at + 8 <= list.Length; at += 8) if (BitConverter.ToUInt16(list, at) == mask) most = BitConverter.ToUInt16(list, at + 2) & 7u;
      for (var at = 4; at + 8 <= list.Length; at += 8) {
        var kind = BitConverter.ToUInt16(list, at);
        var rights = BitConverter.ToUInt16(list, at + 2) & most;
        if (kind == owningGroup) own &= rights;
        else if (kind == user || kind == group) (own, others) = (own & rights, others & rights);
      }
      return mode & 0x1C0 | own << 3 | others;
    }

    static bool IsNoList(int error) => error == ENODATA || error == EOPNOTSUPP || error == ENOSYS || error == EINVAL;
    static bool CannotKeepList(int error) => error == EOPNOTSUPP || error == ENOSYS || error == EPERM || error == EINVAL;

    /// <summary>Only for the lists of who may do what.</summary>
    static byte[] ReadXattr(int fd, string name) {
      fixed (byte* n = ToBytesZ(name)) {
        // Hardly any file has one.
        if (fgetxattr(fd, n, null, 0) < 0) return IsNoList(Errno) ? null : throw Core.Fail.Of(Errno);
        var buf = new byte[XATTR_SIZE_MAX];
        long got;
        fixed (byte* b = buf) got = fgetxattr(fd, n, b, (nuint)buf.Length);
        if (got < 0) return IsNoList(Errno) ? null : throw Core.Fail.Of(Errno);
        Array.Resize(ref buf, (int)got);
        return buf;
      }
    }

    /// <summary>Whether a list says more than the rights alone.</summary>
    public static bool HasAccessList(string path) => ReadList(path, AccessList) != null;

    /// <summary>Some network drives and drives of programs say with EINVAL that they do not know such lists. That must not keep anything from being copied.</summary>
    static byte[] ReadList(string path, string name) {
      try {
        return ReadXattr(path, name);
      } catch (Fail fail) when (fail.Code == EINVAL) {
        return null;
      }
    }

    /// <summary>Gives a copied folder the rights of its original, and the lists of who may do what, also for new things in it. Returns the rights it has then.</summary>
    public static ushort CopyRights(string from, string to, ushort mode) {
      EnsureWriteAllowed(to);
      var list = ReadList(from, AccessList);
      var narrow = list == null ? mode & 0x1FFu : ModeWithoutList(mode & 0x1FFu, list);
      SetMode(to, (ushort)narrow);
      if (list != null && !WriteList(to, AccessList, list)) return (ushort)narrow;
      if (ReadList(from, DefaultList) is { } later) WriteList(to, DefaultList, later);
      return (ushort)(mode & 0x1FF);
    }

    /// <summary>False if the drive does not know such lists.</summary>
    static bool WriteList(string path, string name, byte[] list) {
      fixed (byte* p = ToBytesZ(path)) fixed (byte* n = ToBytesZ(name)) fixed (byte* l = list) if (lsetxattr(p, n, l, (nuint)list.Length, 0) == 0) return true;
      return CannotKeepList(Errno) ? false : throw Core.Fail.Of(Errno);
    }

    public static byte[] ReadXattr(string path, string name) {
      var pBytes = ToBytesZ(path);
      var nBytes = ToBytesZ(name);
      fixed (byte* p = pBytes) fixed (byte* n = nBytes) {
        var len = lgetxattr(p, n, null, 0);
        if (len < 0) {
          var err = Errno;
          if (err == ENODATA || err == EOPNOTSUPP || err == ENOSYS) return null;
          throw Core.Fail.Of(err);
        }
        var buf = new byte[len];
        fixed (byte* b = buf) {
          var got = lgetxattr(p, n, b, (nuint)buf.Length);
          if (got < 0) return null;
          if (got != buf.Length) Array.Resize(ref buf, (int)got);
          return buf;
        }
      }
    }

    public static bool TryWriteXattr(string path, string name, byte[] data) {
      EnsureWriteAllowed(path);
      var pBytes = ToBytesZ(path);
      var nBytes = ToBytesZ(name);
      fixed (byte* p = pBytes) fixed (byte* n = nBytes) fixed (byte* d = data) {
        return lsetxattr(p, n, d, (nuint)data.Length, 0) == 0;
      }
    }

    public static bool SameXattrContent(string a, string b, string name) {
      var va = ReadXattr(a, name);
      var vb = ReadXattr(b, name);
      // Never treat a double read error (null == null) as identical content.
      if (va == null || vb == null) return false;
      return va.AsSpan().SequenceEqual(vb);
    }

    // --- Reading and writing file content ---

    public static RawFile OpenRead(string path) {
      var facts = Look(path);
      if (facts.IsSpecial) throw new Fail(Trouble.Invalid, () => L.T("Gerätedateien, Pipes und Sockets lassen sich nicht lesen", "Device files, pipes and sockets cannot be read"));
      var bytes = ToBytesZ(path);
      int fd;
      fixed (byte* p = bytes) fd = openat(AT_FDCWD, p, O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC, 0);
      if (fd < 0) throw Core.Fail.Of(Errno);
      Statx stx;
      var empty = new byte[] { 0 };
      fixed (byte* e = empty) {
        if (statx(fd, e, AT_EMPTY_PATH, STATX_TYPE, &stx) != 0) {
          var err = Errno;
          close(fd);
          throw Core.Fail.Of(err);
        }
      }
      if ((stx.Mode & S_IFMT) != S_IFREG) {
        close(fd);
        throw new Fail(Trouble.Invalid, () => L.T("Gerätedateien, Pipes und Sockets lassen sich nicht lesen", "Device files, pipes and sockets cannot be read"));
      }
      return new RawFile(fd, true);
    }

    public static RawFile Create(string path, uint mode = 0x1A4 /* 0644 */) {
      EnsureWriteAllowed(path);
      var bytes = ToBytesZ(path);
      int fd;
      fixed (byte* p = bytes) fd = openat(AT_FDCWD, p, O_WRONLY | O_CREAT | O_EXCL | O_NOFOLLOW | O_CLOEXEC, mode);
      if (fd < 0) throw Core.Fail.Of(Errno);
      return new RawFile(fd, false);
    }

    public sealed class RawFile : Stream {
      readonly bool isReading;
      int fd;
      long position;

      public RawFile(int fd, bool isReading) => (this.fd, this.isReading) = (fd, isReading);
      ~RawFile() => Dispose(false);

      public override bool CanRead => isReading;
      public override bool CanWrite => !isReading;
      public override bool CanSeek => true;
      public override long Position {
        get => position;
        set => position = value;
      }

      public override long Length {
        get {
          Statx stx;
          var empty = new byte[] { 0 };
          fixed (byte* e = empty) {
            if (statx(fd, e, AT_EMPTY_PATH, STATX_SIZE, &stx) != 0) throw Core.Fail.Of(Errno);
          }
          return (long)stx.Size;
        }
      }

      public override int Read(byte[] buffer, int offset, int count) {
        if (offset < 0 || count < 0 || count > buffer.Length - offset) throw new ArgumentOutOfRangeException(nameof(count));
        if (count == 0) return 0;
        fixed (byte* b = &buffer[offset]) {
          for (;;) {
            var n = pread(fd, b, (nuint)count, position);
            if (n >= 0) {
              position += n;
              return (int)n;
            }
            if (Errno != EINTR) throw Core.Fail.Of(Errno);
          }
        }
      }

      public override void Write(byte[] buffer, int offset, int count) {
        if (offset < 0 || count < 0 || count > buffer.Length - offset) throw new ArgumentOutOfRangeException(nameof(count));
        while (count > 0) {
          fixed (byte* b = &buffer[offset]) {
            var n = pwrite(fd, b, (nuint)count, position);
            if (n < 0) {
              if (Errno == EINTR) continue;
              throw Core.Fail.Of(Errno);
            }
            position += n;
            offset += (int)n;
            count -= (int)n;
          }
        }
      }

      public override long Seek(long offset, SeekOrigin origin) => position = offset + (origin == SeekOrigin.Begin ? 0 : origin == SeekOrigin.Current ? position : Length);
      public override void SetLength(long value) {
        if (ftruncate(fd, value) != 0) throw Core.Fail.Of(Errno);
      }
      public override void Flush() { }

      protected override void Dispose(bool disposing) {
        if (fd >= 0) close(fd);
        fd = -1;
        base.Dispose(disposing);
      }
    }

    // --- Copying (FICLONE, copy_file_range, sparse-aware fallback, fsync file & dir) ---

    public static void CopyFile(string from, string to, Func<long, bool> progress) {
      EnsureWriteAllowed(to);
      var srcFacts = Look(from);
      if (srcFacts.IsLink) throw new Fail(Trouble.Invalid, () => L.T("Verknüpfungen werden nicht als Datei kopiert", "Links are not copied as files"));
      if (srcFacts.IsFolder) throw new Fail(Trouble.Invalid, () => L.T("Ordner werden nicht als Datei kopiert", "Folders are not copied as files"));
      if (srcFacts.IsSpecial) throw new Fail(Trouble.Invalid, () => L.T("Pipes, Sockets und Gerätedateien lassen sich nicht kopieren", "Pipes, sockets and device files cannot be copied"));

      var fromBytes = ToBytesZ(from);
      var toBytes = ToBytesZ(to);
      int srcFd = -1, dstFd = -1;
      var created = false;
      try {
        fixed (byte* fp = fromBytes) srcFd = openat(AT_FDCWD, fp, O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC, 0);
        if (srcFd < 0) throw Core.Fail.Of(Errno);

        // Verify opened fd is still a regular file.
        Statx openStx;
        var empty = new byte[] { 0 };
        fixed (byte* e = empty) if (statx(srcFd, e, AT_EMPTY_PATH, STATX_TYPE | STATX_MODE | STATX_SIZE | STATX_MTIME | STATX_ATIME, &openStx) != 0) throw Core.Fail.Of(Errno);
        if ((openStx.Mode & S_IFMT) != S_IFREG) throw new Fail(Trouble.Invalid, () => L.T("Pipes, Sockets und Gerätedateien lassen sich nicht kopieren", "Pipes, sockets and device files cannot be copied"));

        var mode = (uint)(openStx.Mode & 0x1FF); // rwxrwxrwx
        fixed (byte* tp = toBytes) dstFd = openat(AT_FDCWD, tp, O_WRONLY | O_CREAT | O_EXCL | O_NOFOLLOW | O_CLOEXEC, 0x180 /* 0600 */);
        if (dstFd < 0) throw Core.Fail.Of(Errno);
        created = true;

        var total = (long)openStx.Size;
        var copied = 0L;
        var cloned = !TestFullAfterBytes.HasValue && ioctl(dstFd, FICLONE, srcFd) == 0;
        if (cloned) {
          copied = total;
          DiskThreads.Beat();
          if (!progress(copied)) throw new Cancelled();
        } else {
          copied = CopyDataSparseAware(srcFd, dstFd, total, progress);
        }

        // The rights come last: attributes cannot be added to a write-protected file, not even through a handle that may write.
        var targetMount = MountOf(to, false);
        var fatLike = targetMount != null && (targetMount.IsFatLike || targetMount.IsNtfs || targetMount.IsFuse);
        CopyXattrs(srcFd, dstFd, fatLike, out _);
        var times = stackalloc Timespec[2];
        times[0] = new Timespec { Sec = openStx.Atime.Sec, Nsec = openStx.Atime.Nsec };
        times[1] = new Timespec { Sec = openStx.Mtime.Sec, Nsec = openStx.Mtime.Nsec };
        futimens(dstFd, times);
        // First without the list of who may do what, if there is one: nobody gets in who is not meant to, not even if the drive cannot keep it.
        var list = ReadXattr(srcFd, AccessList);
        if (fchmod(dstFd, list == null ? mode : ModeWithoutList(mode, list)) != 0 && !fatLike) {
          var err = Errno;
          if (err != EPERM && err != EOPNOTSUPP && err != EINVAL) throw Core.Fail.Of(err);
        }
        if (list != null) {
          fixed (byte* n = ToBytesZ(AccessList)) fixed (byte* l = list) {
            if (fsetxattr(dstFd, n, l, (nuint)list.Length, 0) != 0 && !CannotKeepList(Errno)) throw Core.Fail.Of(Errno);
          }
        }

        if (fsync(dstFd) != 0) {
          var err = Errno;
          if (err != EINVAL && err != EROFS && err != EOPNOTSUPP) throw Core.Fail.Of(err);
        }
        close(dstFd);
        dstFd = -1;
        FlushDir(Paths.Parent(to));
      } catch {
        if (dstFd >= 0) close(dstFd);
        if (created) {
          fixed (byte* tp = toBytes) unlinkat(AT_FDCWD, tp, 0);
        }
        throw;
      } finally {
        if (srcFd >= 0) close(srcFd);
      }
    }

    static long CopyDataSparseAware(int srcFd, int dstFd, long total, Func<long, bool> progress) {
      const long Chunk = 1 << 20;
      long offset = 0;
      var useCfr = true;
      var buf = new byte[Chunk];

      while (offset < total) {
        if (TestFullAfterBytes.HasValue && offset >= TestFullAfterBytes.Value) throw Core.Fail.Of(ENOSPC);

        // Skip sparse holes without allocating zeroes on disk.
        var dataStart = lseek(srcFd, offset, SEEK_DATA);
        if (dataStart < 0) {
          var err = Errno;
          if (err == ENXIO) {
            // Rest of file is a hole.
            if (ftruncate(dstFd, total) != 0) throw Core.Fail.Of(Errno);
            offset = total;
            break;
          }
          dataStart = offset;
        }
        if (dataStart > offset) {
          offset = dataStart;
          if (offset >= total) {
            if (ftruncate(dstFd, total) != 0) throw Core.Fail.Of(Errno);
            break;
          }
        }
        var holeStart = lseek(srcFd, offset, SEEK_HOLE);
        if (holeStart < 0 || holeStart > total) holeStart = total;
        var spanEnd = holeStart;

        while (offset < spanEnd) {
          var want = Math.Min(Chunk, spanEnd - offset);
          if (TestFullAfterBytes.HasValue) want = Math.Min(want, Math.Max(1, TestFullAfterBytes.Value - offset));
          long done;
          if (useCfr) {
            var inOff = offset;
            var outOff = offset;
            done = copy_file_range(srcFd, &inOff, dstFd, &outOff, (nuint)want, 0);
            if (done < 0) {
              var err = Errno;
              if (err == EXDEV || err == EINVAL || err == ENOSYS || err == EOPNOTSUPP) {
                useCfr = false;
                continue;
              }
              if (err == EINTR) continue;
              throw Core.Fail.Of(err);
            }
          } else {
            fixed (byte* b = buf) {
              done = pread(srcFd, b, (nuint)want, offset);
              if (done < 0) {
                if (Errno == EINTR) continue;
                throw Core.Fail.Of(Errno);
              }
              if (done == 0) throw new Fail(Trouble.Other, () => L.T("Die Quelldatei wurde während des Kopierens verkürzt", "The source file shrank while copying"));
              long written = 0;
              while (written < done) {
                var w = pwrite(dstFd, b + written, (nuint)(done - written), offset + written);
                if (w < 0) {
                  if (Errno == EINTR) continue;
                  throw Core.Fail.Of(Errno);
                }
                written += w;
              }
            }
          }
          if (done == 0) throw new Fail(Trouble.Other, () => L.T("Die Quelldatei wurde während des Kopierens verkürzt", "The source file shrank while copying"));
          offset += done;
          if (TestFullAfterBytes.HasValue && offset >= TestFullAfterBytes.Value) throw Core.Fail.Of(ENOSPC);
          DiskThreads.Beat();
          if (!progress(offset)) throw new Cancelled();
        }
      }
      if (ftruncate(dstFd, total) != 0) throw Core.Fail.Of(Errno);
      return offset;
    }

    /// <summary>All of it, and with `certain` until the drive has it.</summary>
    internal static void WriteAt(int fd, byte[] bytes, long position, bool certain) {
      fixed (byte* b = bytes) {
        for (long done = 0; done < bytes.Length;) {
          var n = pwrite(fd, b + done, (nuint)(bytes.Length - done), position + done);
          if (n < 0 && Errno != EINTR) throw Core.Fail.Of(Errno);
          if (n > 0) done += n;
        }
      }
      if (certain && fsync(fd) != 0) throw Core.Fail.Of(Errno);
    }

    /// <summary>Empties a file. False if that does not work.</summary>
    internal static bool Cut(int fd) => ftruncate(fd, 0) == 0;

    public static void Flush(string path) {
      var bytes = ToBytesZ(path);
      int fd;
      fixed (byte* p = bytes) fd = openat(AT_FDCWD, p, O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC, 0);
      if (fd < 0) throw Core.Fail.Of(Errno);
      try {
        if (fsync(fd) != 0) {
          var err = Errno;
          if (err != EINVAL && err != EROFS && err != EOPNOTSUPP && err != EBADF) throw Core.Fail.Of(err);
        }
      } finally {
        close(fd);
      }
    }

    public static void FlushDir(string folder) {
      if (string.IsNullOrEmpty(folder)) return;
      var bytes = ToBytesZ(folder);
      int fd;
      fixed (byte* p = bytes) fd = openat(AT_FDCWD, p, O_RDONLY | O_DIRECTORY | O_CLOEXEC, 0);
      if (fd < 0) return;
      try {
        fsync(fd);
      } finally {
        close(fd);
      }
    }

    // --- Changing ---

    public static void SetTimes(string path, long created, long modified) {
      EnsureWriteAllowed(path);
      if (modified == 0) return;
      var bytes = ToBytesZ(path);
      int fd;
      fixed (byte* p = bytes) fd = openat(AT_FDCWD, p, O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC, 0);
      if (fd < 0) return;
      try {
        var sec = modified / 1_000_000_000L;
        var nsec = modified % 1_000_000_000L;
        if (nsec < 0) { sec--; nsec += 1_000_000_000L; }
        var times = stackalloc Timespec[2];
        const long UTIME_OMIT = (1L << 30) - 2L;
        times[0] = new Timespec { Sec = 0, Nsec = UTIME_OMIT };
        times[1] = new Timespec { Sec = sec, Nsec = nsec };
        futimens(fd, times);
      } finally {
        close(fd);
      }
    }

    /// <summary>Not of links. Also works for what nobody may read, such as a folder of mode 0, so it is not opened for reading.</summary>
    public static void SetMode(string path, ushort mode) {
      EnsureWriteAllowed(path);
      var bytes = ToBytesZ(path);
      int fd;
      fixed (byte* p = bytes) fd = openat(AT_FDCWD, p, O_PATH | O_NOFOLLOW | O_CLOEXEC, 0);
      if (fd < 0) return;
      try {
        // A handle like this knows no fchmod. For a link, Linux refuses this way.
        fixed (byte* p = ToBytesZ($"/proc/self/fd/{fd}")) fchmodat(AT_FDCWD, p, (uint)(mode & 0x1FF), 0);
      } finally {
        close(fd);
      }
    }

    /// <summary>Throws if nothing can be removed from this folder: that takes rights to the folder, not to what is in it.</summary>
    public static void EnsureCanRemoveFrom(string folder) {
      const int W_OK = 2, X_OK = 1;
      fixed (byte* p = ToBytesZ(folder)) if (faccessat(AT_FDCWD, p, W_OK | X_OK, 0) != 0) throw Core.Fail.Of(Errno);
    }

    public static void CreateFolder(string path, uint mode = 0x1ED /* 0755 */) {
      EnsureWriteAllowed(path);
      var bytes = ToBytesZ(path);
      fixed (byte* p = bytes) {
        if (mkdirat(AT_FDCWD, p, mode) != 0) throw Core.Fail.Of(Errno);
      }
      FlushDir(Paths.Parent(path));
    }

    /// <summary>
    /// Moves/renames without EVER overwriting an existing target.
    /// Uses renameat2(RENAME_NOREPLACE); falls back to link+unlink (files) or mkdir+rename+rmdir (empty dirs) when unsupported.
    /// </summary>
    public static void Move(string from, string to) {
      EnsureWriteAllowed(from);
      EnsureWriteAllowed(to);
      var facts = Look(from);
      if (facts.IsFolder) EnsureNoMountInside(from);
      if (from == to) return;

      var fromB = ToBytesZ(from);
      var toB = ToBytesZ(to);
      int res;
      if (TestNoRenameNoReplace) {
        res = -1;
        SetErrnoFallback();
      } else {
        fixed (byte* fp = fromB) fixed (byte* tp = toB) res = renameat2(AT_FDCWD, fp, AT_FDCWD, tp, RENAME_NOREPLACE);
      }
      if (res == 0) {
        FlushDir(Paths.Parent(to));
        return;
      }
      var err = TestNoRenameNoReplace ? EINVAL : Errno;
      if (err != EINVAL && err != ENOSYS && err != EOPNOTSUPP) throw Core.Fail.Of(err);

      // Fallback when filesystem does not support RENAME_NOREPLACE.
      if (!facts.IsFolder) {
        // Atomic link fails with EEXIST if target already exists.
        fixed (byte* fp = fromB) fixed (byte* tp = toB) {
          if (linkat(AT_FDCWD, fp, AT_FDCWD, tp, 0) != 0) throw Core.Fail.Of(Errno);
          if (unlinkat(AT_FDCWD, fp, 0) != 0) {
            var uErr = Errno;
            try {
              var created = Look(to);
              if (created.Dev == facts.Dev && created.Ino == facts.Ino) unlinkat(AT_FDCWD, tp, 0);
            } catch (Fail) { }
            throw Core.Fail.Of(uErr);
          }
        }
        FlushDir(Paths.Parent(to));
        return;
      }

      // Directory fallback: create empty target with mkdir (EEXIST means taken!), verify it is still our empty dir, then replace with renameat.
      fixed (byte* fp = fromB) fixed (byte* tp = toB) {
        if (mkdirat(AT_FDCWD, tp, 0x1ED /* 0755 */) != 0) throw Core.Fail.Of(Errno);
        FileFacts reserved;
        try {
          reserved = Look(to);
        } catch (Fail) {
          unlinkat(AT_FDCWD, tp, AT_REMOVEDIR);
          throw;
        }
        if (!reserved.IsFolder || reserved.IsLink) {
          throw new Fail(Trouble.Conflict, () => L.T("Das Zielverzeichnis wurde inzwischen verändert", "The target directory was changed meanwhile"));
        }
        if (renameat(AT_FDCWD, fp, AT_FDCWD, tp) != 0) {
          var rErr = Errno;
          try {
            var check = Look(to);
            if (check.Dev == reserved.Dev && check.Ino == reserved.Ino && check.IsFolder && !check.IsLink) {
              if (unlinkat(AT_FDCWD, tp, AT_REMOVEDIR) != 0) {
                throw new Fail(Trouble.Conflict, () => L.T("Das Zielverzeichnis ließ sich nicht sicher reservieren", "The target directory could not be reserved safely"), rErr);
              }
            }
          } catch (Fail) { }
          throw Core.Fail.Of(rErr);
        }
      }
      FlushDir(Paths.Parent(to));
    }

    static void SetErrnoFallback() { }

    /// <summary>Atomic replace for NeuroGrid's own config/settings files only.</summary>
    public static void ReplaceOwnFile(string from, string to) {
      if (IsRootUser) throw new Fail(Trouble.Denied, () => L.T("Als root gestartet: Schreibzugriffe bleiben gesperrt", "Started as root: write operations remain locked"));
      var fromB = ToBytesZ(from);
      var toB = ToBytesZ(to);
      fixed (byte* fp = fromB) fixed (byte* tp = toB) {
        if (renameat(AT_FDCWD, fp, AT_FDCWD, tp) != 0) throw Core.Fail.Of(Errno);
      }
      FlushDir(Paths.Parent(to));
    }

    // --- Safe Delete (rename-verify-unlink protocol, Abschnitt 6) ---

    const string DelTempPrefix = ".neurogrid-del-", DelTempSuffix = ".rm";

    public static bool IsPendingDeleteName(ReadOnlySpan<char> name) =>
      name.Length == DelTempPrefix.Length + 12 + DelTempSuffix.Length &&
      name.StartsWith(DelTempPrefix.AsSpan(), StringComparison.Ordinal) &&
      name.EndsWith(DelTempSuffix.AsSpan(), StringComparison.Ordinal);

    /// <summary>Which of some files (by dev and ino) any readable process in /proc/*/fd has open for writing.</summary>
    static HashSet<(ulong Dev, ulong Ino)> OpenForWriting(HashSet<(ulong Dev, ulong Ino)> files) {
      var open = new HashSet<(ulong, ulong)>();
      if (files.Count == 0) return open;
      try {
        var myPid = System.Diagnostics.Process.GetCurrentProcess().Id.ToString();
        foreach (var procDir in Directory.EnumerateDirectories("/proc")) {
          var name = Path.GetFileName(procDir);
          if (name == myPid || name.Length == 0 || name[0] < '0' || name[0] > '9') continue;
          var fdDir = Path.Combine(procDir, "fd");
          IEnumerable<string> fds;
          try {
            fds = Directory.EnumerateFiles(fdDir);
          } catch {
            continue;
          }
          foreach (var fdPath in fds) {
            try {
              if (StatxAt(AT_FDCWD, fdPath, 0, out var stx) != 0) continue;
              var file = (MakeDev(stx.DevMajor, stx.DevMinor), stx.Ino);
              if (!files.Contains(file)) continue;
              var fdInfoPath = Path.Combine(procDir, "fdinfo", Path.GetFileName(fdPath));
              var info = File.ReadAllText(fdInfoPath);
              foreach (var line in info.Split('\n')) {
                if (!line.StartsWith("flags:", StringComparison.Ordinal)) continue;
                var octalStr = line.Substring(6).Trim();
                var flags = Convert.ToInt32(octalStr, 8);
                var acc = flags & 3; // O_ACCMODE: 0=RDONLY, 1=WRONLY, 2=RDWR
                if (acc == 1 || acc == 2) open.Add(file);
              }
            } catch { }
          }
        }
      } catch { }
      return open;
    }

    /// <summary>A file or link that is about to be removed for good. See Delete.</summary>
    public sealed class Doomed {
      public readonly string Path;
      /// <summary>Asked at the very end, with where it can be read then. It stays unless this agrees.</summary>
      public readonly Func<FileFacts, string, bool> Still;
      /// <summary>Whether it is gone. If not, Error says what went wrong, or null if Still was against it or something else was there.</summary>
      public bool Gone;
      public Exception Error;

      internal readonly string Name, Temp;
      internal readonly byte[] NameZ, TempZ;
      internal int Folder = -1;
      internal bool Renamed;
      /// <summary>It got its other name as a second one, because the drive cannot rename without replacing.</summary>
      internal bool Linked;
      internal FileFacts Before;
      /// <summary>When it was changed last, right after it got its other name.</summary>
      internal long Renaming;

      public Doomed(string path, Func<FileFacts, string, bool> still) {
        (Path, Still, Name) = (path, still, Paths.Name(path));
        var temp = DelTempPrefix + TempNotes.Program + Guid.NewGuid().ToString("N").Substring(0, 6) + DelTempSuffix;
        (Temp, NameZ, TempZ) = (Paths.Join(Paths.Parent(path) ?? "/", temp), ToBytesZ(Name), ToBytesZ(temp));
      }

      internal string TempName => Paths.Name(Temp);
    }

    /// <summary>
    /// Safely deletes a file, symlink, or empty folder ONLY if `still(facts, checkPath)` agrees. Folders go directly, everything else as with several.
    /// `isOwn` is only for what NeuroGrid has made itself and nobody else works on, such as half copies.
    /// </summary>
    public static bool Delete(string path, Func<FileFacts, string, bool> still, bool isOwn = false) {
      EnsureWriteAllowed(path);
      var parent = Paths.Parent(path) ?? "/";
      var name = Paths.Name(path);
      var dirFd = OpenFolder(parent);
      try {
        var before = LookAt(dirFd, name, path);
        if (before.IsFolder) {
          EnsureNoMountInside(path);
          if (!still(before, path)) return false;
          fixed (byte* np = ToBytesZ(name)) {
            if (unlinkat(dirFd, np, AT_REMOVEDIR) != 0) throw Core.Fail.Of(Errno);
          }
          return true;
        }
      } finally {
        close(dirFd);
      }
      var doomed = new Doomed(path, still);
      Delete(new[] { doomed }, isOwn);
      if (doomed.Error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(doomed.Error).Throw();
      return doomed.Gone;
    }

    public static bool Delete(string path, Func<FileFacts, bool> still, bool isOwn = false) => Delete(path, (facts, _) => still(facts), isOwn);

    static int OpenFolder(string path) {
      int fd;
      fixed (byte* p = ToBytesZ(path)) fd = openat(AT_FDCWD, p, O_RDONLY | O_DIRECTORY | O_CLOEXEC, 0);
      if (fd < 0) throw Core.Fail.Of(Errno);
      return fd;
    }

    /// <summary>
    /// Safely deletes files and symlinks, each ONLY if its `Still` agrees. All of them are noted on the drive first (in TempNotes), then renamed to a unique
    /// `.neurogrid-del-*.rm`. After that, /proc/*/fd is searched for writers, once for all. Each one is compared with how it was right before it was renamed, and removed.
    /// On any mismatch, exception, or cancellation, it is renamed back without overwriting. Never throws because of a single one, see Doomed.
    /// </summary>
    public static void Delete(IReadOnlyList<Doomed> all, bool isOwn = false) {
      var folders = new Dictionary<string, int>(StringComparer.Ordinal);
      var ready = new List<Doomed>(all.Count);
      void Each(Action<Doomed> step) {
        foreach (var one in ready) {
          if (one.Error != null) continue;
          try {
            step(one);
          } catch (Exception error) {
            one.Error = error;
            RestoreBack(one);
          }
        }
        ready.RemoveAll(one => one.Error != null);
      }
      try {
        ready.AddRange(all);
        Each(one => {
          EnsureWriteAllowed(one.Path);
          var parent = Paths.Parent(one.Path) ?? "/";
          if (!folders.TryGetValue(parent, out one.Folder)) folders[parent] = one.Folder = OpenFolder(parent);
          one.Before = LookAt(one.Folder, one.Name, one.Path);
        });
        // Something else is there by now.
        ready.RemoveAll(one => one.Before.IsFolder);
        if (ready.Count == 0) return;

        try {
          TempNotes.RecordPendingDeletes(ready.ConvertAll(one => (one.Path, one.Temp)), !isOwn);
        } catch (Exception error) {
          foreach (var one in ready) one.Error = error;
          return;
        }
        Each(GiveOtherName);

        // Searched AFTER all renames, so no process can open a file under its original name in a TOCTOU window.
        var files = new HashSet<(ulong, ulong)>();
        if (!isOwn) foreach (var one in ready) if (one.Before.IsRegular) files.Add((one.Before.Dev, one.Before.Ino));
        if (!isOwn) Each(one => {
          // A second name can have another number where the drive makes them up.
          if (one.Linked && LookAt(one.Folder, one.TempName, one.Temp) is { IsRegular: true } second) files.Add((second.Dev, second.Ino));
        });
        var written = OpenForWriting(files);
        Each(one => Finish(one, written));
      } finally {
        // Whatever has happened: nothing keeps the other name.
        foreach (var one in all) RestoreBack(one);
        foreach (var fd in folders.Values) close(fd);
      }
    }

    static void GiveOtherName(Doomed one) {
      try {
        // The times of the last moment count: noting took a while, and removing another name of the same file changes it.
        one.Before = LookAt(one.Folder, one.Name, one.Path);
        if (one.Before.IsFolder) throw Transfer.Changed();
        fixed (byte* fp = one.NameZ) fixed (byte* tp = one.TempZ) {
          var err = 0;
          if (TestNoRenameNoReplace) err = EINVAL;
          else if (renameat2(one.Folder, fp, one.Folder, tp, RENAME_NOREPLACE) != 0) err = Errno;
          if (err == EINVAL || err == ENOSYS || err == EOPNOTSUPP) LinkOtherName(one, fp, tp);
          else if (err != 0) throw Core.Fail.Of(err);
        }
        one.Renamed = true;
      } catch {
        TempNotes.ClearPendingDelete(one.Path, one.Temp);
        throw;
      }
      one.Renaming = LookAt(one.Folder, one.TempName, one.Temp).Changed;
      TestAfterDeleteRename?.Invoke(one.Path, one.Temp);
    }

    /// <summary>For drives that cannot rename without replacing: a second name first, then the old one goes.</summary>
    static void LinkOtherName(Doomed one, byte* name, byte* temp) {
      if (linkat(one.Folder, name, one.Folder, temp, 0) != 0) {
        var err = Errno;
        if (err == EPERM || err == EINVAL || err == ENOSYS || err == EOPNOTSUPP || err == EMLINK) {
          throw new Fail(Trouble.Other, () => L.T("auf diesem Datenträger lässt sich nichts sicher löschen", "nothing can be deleted safely on this drive"), err);
        }
        throw Core.Fail.Of(err);
      }
      try {
        // The old name must not have gone to something else meanwhile.
        FileFacts old = LookAt(one.Folder, one.Name, one.Path), second = LookAt(one.Folder, one.TempName, one.Temp);
        if (!old.Id.Fits(second.Id) || old.Mode != second.Mode || old.Size != second.Size || old.Modified != second.Modified) throw Core.Fail.Of(EBUSY);
        if (unlinkat(one.Folder, name, 0) != 0) throw Core.Fail.Of(Errno);
      } catch {
        unlinkat(one.Folder, temp, 0);
        throw;
      }
      one.Linked = true;
    }

    static void Finish(Doomed one, HashSet<(ulong, ulong)> written) {
      var after = LookAt(one.Folder, one.TempName, one.Temp);
      var isSame = one.Linked ? one.Before.Dev == after.Dev && one.Before.Id.Fits(after.Id) : one.Before.Dev == after.Dev && one.Before.Ino == after.Ino;
      // Rename updates ctime, so verify dev, ino, mode, size and mtime match, and supply pre-rename ctime to `Still`.
      if (!isSame || after.Mode != one.Before.Mode || after.Size != one.Before.Size || after.Modified != one.Before.Modified) {
        RestoreBack(one);
        return;
      }
      if (after.IsRegular && (written.Contains((after.Dev, after.Ino)) || written.Contains((one.Before.Dev, one.Before.Ino)))) throw Core.Fail.Of(EBUSY);
      // A second name without a number to tell that it is the same file: then only its content counts.
      // The same if anything has touched it since: its turn may come only after many others, and programs can set the old time again.
      after.Changed = one.Linked && !after.Id.Known || after.Changed != one.Renaming ? 0 : one.Before.Changed;

      if (!one.Still(after, one.Temp)) {
        RestoreBack(one);
        return;
      }
      fixed (byte* tp = one.TempZ) if (unlinkat(one.Folder, tp, 0) != 0) throw Core.Fail.Of(Errno);
      (one.Renamed, one.Gone) = (false, true);
      TempNotes.ClearPendingDelete(one.Path, one.Temp);
    }

    /// <summary>Without overwriting. If that does not work, the note stays, and the next start tries again.</summary>
    static void RestoreBack(Doomed one) {
      if (!one.Renamed) return;
      one.Renamed = false;
      fixed (byte* fp = one.NameZ) fixed (byte* tp = one.TempZ) {
        var ok = !TestNoRenameNoReplace && renameat2(one.Folder, tp, one.Folder, fp, RENAME_NOREPLACE) == 0;
        if (!ok) {
          var err = TestNoRenameNoReplace ? EINVAL : Errno;
          if (err == EINVAL || err == ENOSYS || err == EOPNOTSUPP) {
            if (linkat(one.Folder, tp, one.Folder, fp, 0) == 0) {
              if (unlinkat(one.Folder, tp, 0) == 0) ok = true;
              else unlinkat(one.Folder, fp, 0);
            }
          }
        }
        if (!ok) return;
      }
      // The old name has to be on the drive before the note goes.
      fsync(one.Folder);
      TempNotes.ClearPendingDelete(one.Path, one.Temp);
    }

    /// <summary>
    /// After a crash: gives back the name something had before it was about to be deleted. Fails if that is taken by something else. If both names lead to the same file,
    /// it had just got the second one, and only that one goes.
    /// </summary>
    internal static void TakeBackDelete(string from, string temp) {
      if (Exists(from)) {
        FileFacts old = Look(from), second = Look(temp);
        if (old.Id.Known && old.Dev == second.Dev && old.Ino == second.Ino) {
          EnsureWriteAllowed(temp);
          fixed (byte* p = ToBytesZ(temp)) if (unlinkat(AT_FDCWD, p, 0) != 0) throw Core.Fail.Of(Errno);
          return;
        }
      }
      Move(temp, from);
    }

    // --- Links ---

    public static LinkGoal ReadLink(string path) {
      var target = ReadLinkAt(AT_FDCWD, path);
      return new LinkGoal { Written = target, Relative = !target.StartsWith("/", StringComparison.Ordinal) };
    }

    public static void CreateSymlink(string path, string goal) {
      EnsureWriteAllowed(path);
      var goalB = ToBytesZ(goal);
      var pathB = ToBytesZ(path);
      fixed (byte* gp = goalB) fixed (byte* pp = pathB) {
        if (symlinkat(gp, AT_FDCWD, pp) != 0) throw Core.Fail.Of(Errno);
      }
    }

    // --- Patience ---

    public static void Patiently(Action attempt, bool patient = true) {
      for (var i = 1; ; i++) {
        try {
          attempt();
          return;
        } catch (Fail fail) when (patient && i < 4 && (fail.Kind == Trouble.InUse || fail.Code == EBUSY)) {
          Thread.Sleep(50 * i);
        }
      }
    }
  }
}
#endif
