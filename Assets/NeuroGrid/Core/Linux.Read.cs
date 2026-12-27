#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace NeuroGrid.Core {
  /// <summary>One parsed line from /proc/self/mountinfo.</summary>
  internal sealed class MountEntry {
    public int MountId, ParentId;
    public ulong Dev;
    public string DevText;
    public string Root;
    public string MountPoint;
    public string Options;
    public string FsType;
    public string Source;
    public string SuperOptions;

    /// <summary>What happens there on other computers is not reported here. Of FUSE only the types known to keep everything on this computer are not taken for one.</summary>
    public bool IsNetwork => FsType is "nfs" or "nfs4" or "cifs" or "smb2" or "smb3" or "smbfs" or "9p" or "ceph" or "glusterfs" or "afpfs" or "beegfs" or "lustre" or "virtiofs" or "vboxsf"
      || IsFuse && !IsPseudo && !(FsType is "fuseblk" or "fuse.ntfs" or "fuse.ntfs-3g" or "fuse.exfat" or "fuse.exfat-fuse" or "fuse.ext2" or "fuse.fuse-ext2" or "fuse.apfs-fuse" or "fuse.bindfs"
        or "fuse.gocryptfs" or "fuse.encfs" or "fuse.cryfs" or "fuse.veracrypt" or "fuse.mergerfs" or "fuse.unionfs" or "fuse.fuse-overlayfs" or "fuse.lxcfs" or "fuse.squashfuse" or "fuse.archivemount" or "fuse.fuseiso");
    public bool IsBtrfs => FsType == "btrfs";
    public bool IsFatLike => FsType is "vfat" or "msdos" or "exfat" or "fat";
    public bool IsNtfs => FsType is "ntfs" or "ntfs3" or "fuseblk";
    public bool IsFuse => FsType == "fuse" || FsType.StartsWith("fuse.", StringComparison.Ordinal) || FsType == "fuseblk";
    /// <summary>A running AppImage, such as this program. Its type has the name of its file in it.</summary>
    public bool IsAppImage => IsFuse && MountPoint.Contains("/.mount_");
    public bool IsPseudo => IsAppImage || Linux.IsPseudoFs(FsType, MountPoint, Source);
    public bool IsReadOnly => HasOption(Options, "ro") || HasOption(SuperOptions, "ro");
    public bool SupportsChangeTime => !IsNetwork && FsType is "ext4" or "btrfs" or "xfs" or "f2fs" or "tmpfs";

    static bool HasOption(string list, string opt) {
      if (string.IsNullOrEmpty(list)) return false;
      foreach (var part in list.Split(',')) if (part == opt) return true;
      return false;
    }
  }

  /// <summary>
  /// Linux x86_64 reading, mountinfo, errno mapping, byte-exact UTF-8 handling and CP850 decoding.
  /// Uses libc.so.6 directly with fixed statx layout (never struct stat).
  /// </summary>
  static unsafe partial class Linux {
    public const string LibC = "libc.so.6";

    // Verified from /usr/include/asm-generic/errno-base.h and errno.h (Linux x86_64).
    public const int
      EPERM = 1,
      ENOENT = 2,
      ESRCH = 3,
      EINTR = 4,
      EIO = 5,
      ENXIO = 6,
      EBADF = 9,
      EAGAIN = 11,
      ENOMEM = 12,
      EACCES = 13,
      EFAULT = 14,
      EBUSY = 16,
      EEXIST = 17,
      EXDEV = 18,
      ENODEV = 19,
      ENOTDIR = 20,
      EISDIR = 21,
      EINVAL = 22,
      ENFILE = 23,
      EMFILE = 24,
      EFBIG = 27,
      ENOSPC = 28,
      EROFS = 30,
      EMLINK = 31,
      EPIPE = 32,
      ENAMETOOLONG = 36,
      ENOSYS = 38,
      ENOTEMPTY = 39,
      ELOOP = 40,
      ENODATA = 61,
      EPROTO = 71,
      EBADMSG = 74,
      EOPNOTSUPP = 95,
      ENETDOWN = 100,
      ENETUNREACH = 101,
      ECONNRESET = 104,
      ENOTCONN = 107,
      ESHUTDOWN = 108,
      ETIMEDOUT = 110,
      ECONNREFUSED = 111,
      EHOSTDOWN = 112,
      EHOSTUNREACH = 113,
      ESTALE = 116,
      EREMOTEIO = 121,
      EDQUOT = 122,
      ECANCELED = 125;

    // Verified from /usr/include/bits/stat.h and /usr/include/dirent.h.
    public const ushort
      S_IFMT = 0xF000,
      S_IFIFO = 0x1000,
      S_IFCHR = 0x2000,
      S_IFDIR = 0x4000,
      S_IFBLK = 0x6000,
      S_IFREG = 0x8000,
      S_IFLNK = 0xA000,
      S_IFSOCK = 0xC000,
      S_ISVTX = 0x0200,
      S_IXUSR = 0x0040,
      S_IXGRP = 0x0008,
      S_IXOTH = 0x0001;

    public const byte
      DT_UNKNOWN = 0,
      DT_FIFO = 1,
      DT_CHR = 2,
      DT_DIR = 4,
      DT_BLK = 6,
      DT_REG = 8,
      DT_LNK = 10,
      DT_SOCK = 12;

    // Verified from /usr/include/fcntl.h and /usr/include/linux/stat.h.
    public const int
      O_RDONLY = 0x00000,
      O_WRONLY = 0x00001,
      O_RDWR = 0x00002,
      O_CREAT = 0x00040,
      O_EXCL = 0x00080,
      O_TRUNC = 0x00200,
      O_NONBLOCK = 0x00800,
      O_DIRECTORY = 0x10000,
      O_NOFOLLOW = 0x20000,
      O_CLOEXEC = 0x80000,
      O_PATH = 0x200000,
      AT_FDCWD = -100,
      AT_SYMLINK_NOFOLLOW = 0x100,
      AT_REMOVEDIR = 0x200,
      AT_NO_AUTOMOUNT = 0x800,
      AT_EMPTY_PATH = 0x1000,
      RENAME_NOREPLACE = 1;

    public const uint
      STATX_TYPE = 0x00000001U,
      STATX_MODE = 0x00000002U,
      STATX_NLINK = 0x00000004U,
      STATX_UID = 0x00000008U,
      STATX_GID = 0x00000010U,
      STATX_ATIME = 0x00000020U,
      STATX_MTIME = 0x00000040U,
      STATX_CTIME = 0x00000080U,
      STATX_INO = 0x00000100U,
      STATX_SIZE = 0x00000200U,
      STATX_BLOCKS = 0x00000400U,
      STATX_BASIC_STATS = 0x000007FFU,
      STATX_BTIME = 0x00000800U,
      STATX_MNT_ID = 0x00001000U,
      STATX_ATTR_COMPRESSED = 0x00000004U,
      STATX_ATTR_IMMUTABLE = 0x00000010U,
      STATX_ATTR_APPEND = 0x00000020U,
      STATX_ATTR_ENCRYPTED = 0x00000800U,
      STATX_ATTR_MOUNT_ROOT = 0x00002000U;

    public const int SEEK_SET = 0, SEEK_CUR = 1, SEEK_END = 2, SEEK_DATA = 3, SEEK_HOLE = 4;

    public const int LOCK_SH = 1, LOCK_EX = 2, LOCK_NB = 4, LOCK_UN = 8;

    public const int MaxNameBytes = 255;

    [StructLayout(LayoutKind.Sequential)]
    public struct StatxTimestamp {
      public long Sec;
      public uint Nsec;
      public int Reserved;
    }

    // Verified exact layout (0x100 = 256 bytes) from /usr/include/linux/stat.h.
    [StructLayout(LayoutKind.Sequential)]
    public struct Statx {
      public uint Mask;                   // 0x00
      public uint BlkSize;                // 0x04
      public ulong Attributes;            // 0x08
      public uint Nlink;                  // 0x10
      public uint Uid;                    // 0x14
      public uint Gid;                    // 0x18
      public ushort Mode;                 // 0x1C
      public ushort Spare0;               // 0x1E
      public ulong Ino;                   // 0x20
      public ulong Size;                  // 0x28
      public ulong Blocks;                // 0x30
      public ulong AttributesMask;        // 0x38
      public StatxTimestamp Atime;        // 0x40
      public StatxTimestamp Btime;        // 0x50
      public StatxTimestamp Ctime;        // 0x60
      public StatxTimestamp Mtime;        // 0x70
      public uint RdevMajor;              // 0x80
      public uint RdevMinor;              // 0x84
      public uint DevMajor;               // 0x88
      public uint DevMinor;               // 0x8C
      public ulong MntId;                 // 0x90
      public uint DioMemAlign;            // 0x98
      public uint DioOffsetAlign;         // 0x9C
      public ulong Subvol;                // 0xA0
      public uint AtomicWriteUnitMin;     // 0xA8
      public uint AtomicWriteUnitMax;     // 0xAC
      public uint AtomicWriteSegmentsMax; // 0xB0
      public uint DioReadOffsetAlign;     // 0xB4
      public uint AtomicWriteUnitMaxOpt;  // 0xB8
      public uint Spare2;                 // 0xBC
      public fixed ulong Spare3[8];       // 0xC0..0xFF
    }

    // Verified layout from /usr/include/bits/statvfs.h (x86_64 glibc).
    [StructLayout(LayoutKind.Sequential)]
    public struct StatVfs {
      public ulong BSize;
      public ulong FrSize;
      public ulong Blocks;
      public ulong BFree;
      public ulong BAvail;
      public ulong Files;
      public ulong FFree;
      public ulong FAvail;
      public ulong FsId;
      public ulong Flag;
      public ulong NameMax;
      public uint Type;
      public fixed int Spare[5];
    }

    [DllImport(LibC, SetLastError = true)] public static extern int statx(int dirfd, byte* pathname, int flags, uint mask, Statx* buf);
    [DllImport(LibC, SetLastError = true)] public static extern int statvfs(byte* path, StatVfs* buf);
    [DllImport(LibC, SetLastError = true)] public static extern int fstatvfs(int fd, StatVfs* buf);
    [DllImport(LibC, SetLastError = true)] public static extern IntPtr opendir(byte* name);
    [DllImport(LibC, SetLastError = true)] public static extern IntPtr fdopendir(int fd);
    [DllImport(LibC, SetLastError = true)] public static extern byte* readdir(IntPtr dirp);
    [DllImport(LibC, SetLastError = true)] public static extern int closedir(IntPtr dirp);
    [DllImport(LibC)] public static extern int dirfd(IntPtr dirp);
    [DllImport(LibC, SetLastError = true)] public static extern int openat(int dirfd, byte* pathname, int flags, uint mode);
    [DllImport(LibC, SetLastError = true)] public static extern int close(int fd);
    [DllImport(LibC, SetLastError = true)] public static extern long readlinkat(int dirfd, byte* pathname, byte* buf, nuint bufsiz);
    [DllImport(LibC)] public static extern uint getuid();
    [DllImport(LibC)] public static extern uint geteuid();
    [DllImport(LibC, SetLastError = true)] public static extern int flock(int fd, int operation);
    [DllImport(LibC, SetLastError = true)] public static extern long pread(int fd, byte* buf, nuint count, long offset);
    [DllImport(LibC, SetLastError = true)] public static extern long pwrite(int fd, byte* buf, nuint count, long offset);
    [DllImport(LibC, SetLastError = true)] public static extern long lseek(int fd, long offset, int whence);

    [DllImport(LibC)] static extern int* __errno_location();
    public static int Errno => Marshal.GetLastWin32Error();
    public static void ClearErrno() => *__errno_location() = 0;

    public static void NoDialogs() => DiskThreads.Enter();

    // --- Timestamps ---

    const long MinNsSec = -6776804060L; // ~1755 (safely inside long ns range)
    const long MaxNsSec = 9223372035L;  // ~2262

    public static long ToNs(StatxTimestamp ts) {
      if (ts.Sec == 0 && ts.Nsec == 0) return 0;
      if (ts.Sec <= MinNsSec || ts.Sec >= MaxNsSec) return 0;
      return ts.Sec * 1_000_000_000L + ts.Nsec;
    }

    public static DateTime ToDateTime(long ns) {
      if (ns == 0) return default;
      return DateTime.UnixEpoch.AddTicks(ns / 100);
    }

    public static DateTime ToDateTime(StatxTimestamp ts) {
      if (ts.Sec == 0 && ts.Nsec == 0) return default;
      try {
        return DateTime.UnixEpoch.AddSeconds(ts.Sec).AddTicks(ts.Nsec / 100);
      } catch (ArgumentOutOfRangeException) {
        return default;
      }
    }

    public static long FromDateTime(DateTime dt) {
      if (dt == default) return 0;
      var utc = dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
      var ticks = utc.Ticks - DateTime.UnixEpoch.Ticks;
      if (ticks < MinNsSec * 10_000_000L || ticks > MaxNsSec * 10_000_000L) return 0;
      return ticks * 100;
    }

    public static ulong MakeDev(uint major, uint minor) => ((ulong)major << 32) | minor;

    // --- Byte-exact path / name encoding (PEP 383 surrogateescape for invalid UTF-8) ---

    static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

    /// <summary>Encodes a path or name into a null-terminated byte array, preserving surrogate-escaped invalid UTF-8 bytes verbatim.</summary>
    public static byte[] ToBytesZ(string text) {
      if (string.IsNullOrEmpty(text)) return new byte[] { 0 };
      var result = new List<byte>(text.Length + 1);
      for (var i = 0; i < text.Length; i++) {
        var c = text[i];
        if (c >= '\uDC80' && c <= '\uDCFF') {
          result.Add((byte)(c - '\uDC00'));
          continue;
        }
        if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) {
          var code = char.ConvertToUtf32(c, text[++i]);
          AppendUtf8(result, code);
          continue;
        }
        if (char.IsSurrogate(c)) {
          // Non-escape lone surrogate cannot be encoded verbatim; replace safely.
          result.Add((byte)'?');
          continue;
        }
        AppendUtf8(result, c);
      }
      result.Add(0);
      return result.ToArray();
    }

    static void AppendUtf8(List<byte> target, int codePoint) {
      if (codePoint < 0x80) {
        target.Add((byte)codePoint);
      } else if (codePoint < 0x800) {
        target.Add((byte)(0xC0 | (codePoint >> 6)));
        target.Add((byte)(0x80 | (codePoint & 0x3F)));
      } else if (codePoint < 0x10000) {
        target.Add((byte)(0xE0 | (codePoint >> 12)));
        target.Add((byte)(0x80 | ((codePoint >> 6) & 0x3F)));
        target.Add((byte)(0x80 | (codePoint & 0x3F)));
      } else {
        target.Add((byte)(0xF0 | (codePoint >> 18)));
        target.Add((byte)(0x80 | ((codePoint >> 12) & 0x3F)));
        target.Add((byte)(0x80 | ((codePoint >> 6) & 0x3F)));
        target.Add((byte)(0x80 | (codePoint & 0x3F)));
      }
    }

    /// <summary>Decodes raw filename bytes. Invalid UTF-8 bytes are mapped losslessly to U+DC80..U+DCFF and lossless is set to false.</summary>
    public static string FromBytes(byte* bytes, int length, out bool lossless) {
      if (length <= 0) {
        lossless = true;
        return "";
      }
      var raw = new byte[length];
      Marshal.Copy((IntPtr)bytes, raw, 0, length);
      return FromBytes(raw, out lossless);
    }

    public static string FromBytes(byte[] raw, out bool lossless) {
      if (raw.Length == 0) {
        lossless = true;
        return "";
      }
      try {
        var decoded = StrictUtf8.GetString(raw);
        // Reject literal surrogateescape code points (not valid UTF-8 anyway, StrictUtf8 throws).
        lossless = true;
        return decoded;
      } catch (DecoderFallbackException) {
        lossless = false;
        var sb = new StringBuilder(raw.Length);
        var i = 0;
        while (i < raw.Length) {
          var b = raw[i];
          if (b < 0x80) {
            sb.Append((char)b);
            i++;
            continue;
          }
          var len = b >= 0xF0 && b <= 0xF4 ? 4 : b >= 0xE0 && b <= 0xEF ? 3 : b >= 0xC2 && b <= 0xDF ? 2 : 0;
          if (len > 0 && i + len <= raw.Length) {
            try {
              sb.Append(StrictUtf8.GetString(raw, i, len));
              i += len;
              continue;
            } catch (DecoderFallbackException) { }
          }
          sb.Append((char)(0xDC00 + b));
          i++;
        }
        return sb.ToString();
      }
    }

    /// <summary>True when a string contains surrogate-escaped raw bytes from invalid UTF-8.</summary>
    public static bool HasRawBytes(string text) {
      if (string.IsNullOrEmpty(text)) return false;
      foreach (var c in text) if (c >= '\uDC80' && c <= '\uDCFF') return true;
      return false;
    }

    public static string DisplaySafe(string text) {
      if (string.IsNullOrEmpty(text) || !HasRawBytes(text)) return text;
      var chars = text.ToCharArray();
      for (var i = 0; i < chars.Length; i++) if (chars[i] >= '\uDC80' && chars[i] <= '\uDCFF') chars[i] = '\uFFFD';
      return new string(chars);
    }

    public static int ByteLength(string text) => ToBytesZ(text).Length - 1;

    // --- CP850 table for legacy ZIP filenames ---

    static readonly char[] Cp850High = {
      // 0x80..0x8F
      '\u00C7','\u00FC','\u00E9','\u00E2','\u00E4','\u00E0','\u00E5','\u00E7','\u00EA','\u00EB','\u00E8','\u00EF','\u00EE','\u00EC','\u00C4','\u00C5',
      // 0x90..0x9F
      '\u00C9','\u00E6','\u00C6','\u00F4','\u00F6','\u00F2','\u00FB','\u00F9','\u00FF','\u00D6','\u00DC','\u00F8','\u00A3','\u00D8','\u00D7','\u0192',
      // 0xA0..0xAF
      '\u00E1','\u00ED','\u00F3','\u00FA','\u00F1','\u00D1','\u00AA','\u00BA','\u00BF','\u00AE','\u00AC','\u00BD','\u00BC','\u00A1','\u00AB','\u00BB',
      // 0xB0..0xBF
      '\u2591','\u2592','\u2593','\u2502','\u2524','\u00C1','\u00C2','\u00C0','\u00A9','\u2563','\u2551','\u2557','\u255D','\u00A2','\u00A5','\u2510',
      // 0xC0..0xCF
      '\u2514','\u2534','\u252C','\u251C','\u2500','\u253C','\u00E3','\u00C3','\u255A','\u2554','\u2569','\u2566','\u2560','\u2550','\u256C','\u00A4',
      // 0xD0..0xDF
      '\u00F0','\u00D0','\u00CA','\u00CB','\u00C8','\u0131','\u00CD','\u00CE','\u00CF','\u2518','\u250C','\u2588','\u2584','\u00A6','\u00CC','\u2580',
      // 0xE0..0xEF
      '\u00D3','\u00DF','\u00D4','\u00D2','\u00F5','\u00D5','\u00B5','\u00FE','\u00DE','\u00DA','\u00DB','\u00D9','\u00FD','\u00DD','\u00AF','\u00B4',
      // 0xF0..0xFF
      '\u00AD','\u00B1','\u2017','\u00BE','\u00B6','\u00A7','\u00F7','\u00B8','\u00B0','\u00A8','\u00B7','\u00B9','\u00B3','\u00B2','\u25A0','\u00A0',
    };

    public static string OldText(byte[] bytes) {
      if (bytes == null || bytes.Length == 0) return "";
      var chars = new char[bytes.Length];
      for (var i = 0; i < bytes.Length; i++) {
        var b = bytes[i];
        chars[i] = b < 0x80 ? (char)b : Cp850High[b - 0x80];
      }
      return new string(chars);
    }

    // --- Locale ---

    static string LangEnv => Environment.GetEnvironmentVariable("LC_ALL") ?? Environment.GetEnvironmentVariable("LC_MESSAGES") ?? Environment.GetEnvironmentVariable("LANG") ?? "";
    public static bool SpeaksGerman => LangEnv.StartsWith("de", StringComparison.OrdinalIgnoreCase);
    public static bool SpeaksAlike {
      get {
        var lang = LangEnv;
        return lang.StartsWith(L.English ? "en" : "de", StringComparison.OrdinalIgnoreCase);
      }
    }

    // --- Error mapping ---

    public static Trouble Kind(int error) {
      switch (error) {
        case ENOENT: case ENXIO: return Trouble.NotFound;
        case EACCES: case EPERM: case EROFS: return Trouble.Denied;
        case EBUSY: return Trouble.InUse;
        case ENOSPC: case EDQUOT: case EFBIG: return Trouble.Full;
        case EEXIST: case ENOTEMPTY: return Trouble.Conflict;
        case EINVAL: case ENAMETOOLONG: case ENOTDIR: case EISDIR: case ELOOP: return Trouble.Invalid;
        case ECANCELED: case EINTR: return Trouble.Cancelled;
        case EIO: case ENODEV: case ESTALE: case ETIMEDOUT: case EHOSTDOWN: case EHOSTUNREACH:
        case ENETDOWN: case ENETUNREACH: case ECONNREFUSED: case ECONNRESET: case ENOTCONN: case ESHUTDOWN: case EREMOTEIO: case EPROTO: return Trouble.Unreachable;
        default: return Trouble.Other;
      }
    }

    public static FileTrouble FailRead(int error) {
      var kind = Kind(error);
      switch (kind) {
        case Trouble.NotFound: return new FileTrouble(kind, L.T("Nicht gefunden", "Not found"));
        case Trouble.Denied: return new FileTrouble(kind, L.T("Kein Zugriff", "No access"));
        case Trouble.InUse: return new FileTrouble(kind, L.T("Wird gerade benutzt", "In use at the moment"));
        case Trouble.Invalid when error == ENOTDIR: return new FileTrouble(kind, L.T("Das ist kein Ordner", "This is not a folder"));
        case Trouble.Invalid when error == ELOOP: return new FileTrouble(kind, L.T("Verknüpfungsschleife", "Symbolic link loop"));
        case Trouble.Invalid when error == ENAMETOOLONG: return new FileTrouble(kind, L.T("Dieser Name oder Pfad ist zu lang", "This name or path is too long"));
        case Trouble.Invalid: return new FileTrouble(kind, L.T("Dieser Pfad ist ungültig", "This path is not valid"));
        case Trouble.Cancelled: return new FileTrouble(kind, L.T("Abgebrochen", "Cancelled"));
        case Trouble.Unreachable: return new FileTrouble(kind, L.T("Nicht erreichbar", "Cannot be reached"));
        default: return new FileTrouble(kind, L.T($"Nicht lesbar (Fehler {error})", $"Cannot be read (error {error})"));
      }
    }

    // --- Mount table (/proc/self/mountinfo) ---

    static readonly HashSet<string> PseudoFsTypes = new HashSet<string>(StringComparer.Ordinal) {
      "proc", "sysfs", "devtmpfs", "devpts", "tmpfs", "cgroup", "cgroup2", "pstore", "efivarfs",
      "bpf", "autofs", "mqueue", "hugetlbfs", "debugfs", "tracefs", "securityfs", "configfs",
      "fusectl", "ramfs", "rpc_pipefs", "nsfs", "overlay", "squashfs", "binfmt_misc",
      "fuse.portal", "fuse.gvfsd-fuse", "selinuxfs", "pipefs", "sockfs", "anon_inodefs",
      "sunrpc", "dev", "xenfs", "fuse.snapfuse", "fuse.appimage",
    };

    public static bool IsPseudoFs(string fsType, string mountPoint, string source) {
      if (string.IsNullOrEmpty(fsType) || PseudoFsTypes.Contains(fsType)) return true;
      if (mountPoint.StartsWith("/proc/", StringComparison.Ordinal) || mountPoint == "/proc") return true;
      if (mountPoint.StartsWith("/sys/", StringComparison.Ordinal) || mountPoint == "/sys") return true;
      if (mountPoint.StartsWith("/dev/", StringComparison.Ordinal) || mountPoint == "/dev") return true;
      if (mountPoint.StartsWith("/run/", StringComparison.Ordinal) && !mountPoint.StartsWith("/run/media/", StringComparison.Ordinal)) return true;
      if (mountPoint == "/run") return true;
      if (mountPoint.StartsWith("/boot/efi", StringComparison.Ordinal)) return true;
      return false;
    }

    static readonly object mountLock = new object();
    static List<MountEntry> cachedMounts;
    static List<string> cachedGates = new List<string> { "/" };
    static long cachedMountsAt;
    const long MountCacheMs = 2000;

    /// <summary>For tests: replaces /proc/self/mountinfo with a controlled mount table. Null restores real mountinfo.</summary>
    internal static Func<List<MountEntry>> TestMounts;

    /// <summary>
    /// If the table cannot be read, what was read last is good enough to show something. `certain` is for decisions about data: it throws then, because
    /// an empty table would say that nothing is mounted anywhere.
    /// </summary>
    internal static List<MountEntry> ReadMounts(bool fresh = false, bool certain = false) {
      var now = Disk.Now;
      if (!fresh && TestMounts == null) {
        lock (mountLock) {
          if (cachedMounts != null && now - cachedMountsAt < MountCacheMs) return cachedMounts;
        }
      }
      var list = TestMounts != null ? TestMounts() : ParseMountInfo(TryReadProcMountInfo());
      // Something is always mounted at the top.
      if (!list.Exists(m => m.MountPoint == "/")) {
        if (certain) throw new Fail(Trouble.Other, () => L.T("Linux sagt gerade nicht, was eingehängt ist. Versuch es gleich noch einmal", "Linux does not say what is mounted at the moment. Try again in a moment"));
        lock (mountLock) return cachedMounts ?? list;
      }
      UpdateCache(list);
      return list;
    }

    static string TryReadProcMountInfo() {
      try {
        return File.ReadAllText("/proc/self/mountinfo", Encoding.UTF8);
      } catch {
        return "";
      }
    }

    static void UpdateCache(List<MountEntry> mounts) {
      var gates = ComputeGates(mounts);
      Reach.Know(mounts);
      lock (mountLock) {
        cachedMounts = mounts;
        cachedGates = gates;
        cachedMountsAt = Disk.Now;
      }
    }

    internal static void InvalidateMountCache() {
      lock (mountLock) cachedMountsAt = 0;
    }

    internal static List<MountEntry> ParseMountInfo(string content) {
      var list = new List<MountEntry>();
      if (string.IsNullOrEmpty(content)) return list;
      foreach (var rawLine in content.Split('\n')) {
        var line = rawLine.TrimEnd('\r');
        if (line.Length == 0) continue;
        var sep = line.IndexOf(" - ", StringComparison.Ordinal);
        if (sep < 0) continue;
        var left = line.Substring(0, sep).Split(' ');
        var right = line.Substring(sep + 3).Split(' ');
        if (left.Length < 6 || right.Length < 3) continue;
        int.TryParse(left[0], out var mntId);
        int.TryParse(left[1], out var parentId);
        ulong dev = 0;
        var devParts = left[2].Split(':');
        if (devParts.Length == 2 && uint.TryParse(devParts[0], out var maj) && uint.TryParse(devParts[1], out var min)) {
          dev = MakeDev(maj, min);
        }
        var entry = new MountEntry {
          MountId = mntId,
          ParentId = parentId,
          Dev = dev,
          DevText = left[2],
          Root = UnescapeMount(left[3]),
          MountPoint = UnescapeMount(left[4]),
          Options = left[5],
          FsType = right[0],
          Source = UnescapeMount(right[1]),
          SuperOptions = right[2],
        };
        list.Add(entry);
      }
      return list;
    }

    static string UnescapeMount(string text) {
      if (text.IndexOf('\\') < 0) return text;
      var sb = new StringBuilder(text.Length);
      for (var i = 0; i < text.Length; i++) {
        if (text[i] == '\\' && i + 3 < text.Length && IsOctal(text[i + 1]) && IsOctal(text[i + 2]) && IsOctal(text[i + 3])) {
          var value = ((text[i + 1] - '0') << 6) | ((text[i + 2] - '0') << 3) | (text[i + 3] - '0');
          sb.Append((char)value);
          i += 3;
        } else {
          sb.Append(text[i]);
        }
      }
      return sb.ToString();
    }

    static bool IsOctal(char c) => c >= '0' && c <= '7';

    /// <summary>
    /// Computes the Matrix Hub gate paths: / plus real disks and mounted network shares. A local drive that is mounted several times appears once, as do Btrfs
    /// subvolumes. Folders of the same server share a device number as well, but are different things, and each needs a queue of its own in case it hangs.
    /// </summary>
    internal static List<string> ComputeGates(List<MountEntry> mounts) {
      var gates = new List<string>();
      var seenDev = new HashSet<string>(StringComparer.Ordinal);
      var seenPaths = new HashSet<string>(StringComparer.Ordinal);

      // Always prefer "/" first if present.
      var rootEntry = mounts.FindLast(m => m.MountPoint == "/");
      if (rootEntry != null) {
        gates.Add("/");
        seenPaths.Add("/");
        if (rootEntry.IsBtrfs && !string.IsNullOrEmpty(rootEntry.Source)) seenDev.Add("btrfs:" + rootEntry.Source);
        else if (!string.IsNullOrEmpty(rootEntry.DevText)) seenDev.Add("dev:" + rootEntry.DevText);
      }

      // Only what is mounted last at a place can be seen there, such as the server above the autofs of systemd.
      var visible = new Dictionary<string, MountEntry>(StringComparer.Ordinal);
      foreach (var m in mounts) visible[m.MountPoint] = m;
      // Sort by mount path length so shorter paths win for deduplication.
      var sorted = new List<MountEntry>(visible.Values);
      sorted.Sort((a, b) => a.MountPoint.Length != b.MountPoint.Length ? a.MountPoint.Length - b.MountPoint.Length : string.CompareOrdinal(a.MountPoint, b.MountPoint));

      foreach (var m in sorted) {
        if (m.MountPoint == "/" || m.IsPseudo) continue;
        // Deduplicate Btrfs subvolumes of the same underlying block device (e.g. /home, /srv, /var/log on /dev/sdb2).
        var key = m.IsBtrfs && !string.IsNullOrEmpty(m.Source) ? "btrfs:" + m.Source : m.IsNetwork || m.IsFuse && m.FsType != "fuseblk" ? "at:" + m.MountPoint : "dev:" + m.DevText;
        if (seenDev.Contains(key)) continue;
        seenDev.Add(key);
        if (seenPaths.Add(m.MountPoint)) gates.Add(m.MountPoint);
      }

      if (gates.Count == 0) gates.Add("/");
      return gates;
    }

    /// <summary>Deepest cached Matrix Hub gate containing path. Never touches disk.</summary>
    public static string RootOfCached(string path) {
      if (string.IsNullOrEmpty(path) || path[0] != '/') return "/";
      List<string> gates;
      lock (mountLock) gates = cachedGates;
      var best = "/";
      foreach (var gate in gates) {
        if (gate.Length > best.Length && IsSameOrInside(path, gate)) best = gate;
      }
      return best;
    }

    public static bool IsGateCached(string path) {
      if (path == "/") return true;
      List<string> gates;
      lock (mountLock) gates = cachedGates;
      return gates.Contains(path);
    }

    public static bool IsSameOrInside(string path, string dir) {
      if (dir == "/") return path.StartsWith("/", StringComparison.Ordinal);
      if (path == dir) return true;
      return path.Length > dir.Length && path[dir.Length] == '/' && path.StartsWith(dir, StringComparison.Ordinal);
    }

    /// <summary>Real mount entry for a path (deepest mountpoint, including Btrfs subvolumes). Of several at the same place the last one, which covers the others. With `fresh`, it throws rather than guess.</summary>
    internal static MountEntry MountOf(string path, bool fresh = false) {
      var mounts = ReadMounts(fresh, fresh);
      MountEntry best = null;
      foreach (var m in mounts) {
        if (!IsSameOrInside(path, m.MountPoint)) continue;
        if (best == null || m.MountPoint.Length >= best.MountPoint.Length) best = m;
      }
      return best;
    }

    /// <summary>Checks freshly parsed mountinfo to see whether any mount point lies strictly inside folder. Throws if it cannot be read.</summary>
    public static bool HasMountInside(string folder, bool fresh = true) {
      var mounts = ReadMounts(fresh, fresh);
      foreach (var m in mounts) {
        if (m.MountPoint == folder) continue;
        if (IsSameOrInside(m.MountPoint, folder)) return true;
      }
      return false;
    }

    public static bool IsMountPoint(string path, bool fresh = false) {
      if (path == "/") return true;
      var mounts = ReadMounts(fresh, fresh);
      foreach (var m in mounts) if (m.MountPoint == path) return true;
      return false;
    }

    /// <summary>True when Search/Sizes should skip entering this subfolder (pseudo-FS or another gate, while keeping Btrfs subvolumes of the same device).</summary>
    public static bool ShouldSkipInWalk(string path, string startRoot) {
      var mounts = ReadMounts(false);
      var startMount = MountOf(startRoot, false);
      var m = mounts.FindLast(mount => mount.MountPoint == path);
      if (m == null) return false;
      // Same Btrfs source/device subvolume: walk into it. Another real gate/filesystem: skip.
      return m.IsPseudo || !(startMount != null && startMount.IsBtrfs && m.IsBtrfs && startMount.Source == m.Source);
    }

    /// <summary>
    /// Calls statx relative to dirfd (or AT_FDCWD) without following symlinks by default. Looking at something never mounts it.
    /// Throws Fail if a drive on the way does not answer.
    /// </summary>
    public static int StatxAt(int dirfd, string path, int flags, out Statx buf) {
      if (dirfd == AT_FDCWD && !Reach.To(path, (flags & AT_SYMLINK_NOFOLLOW) == 0)) throw Core.Fail.Of(ETIMEDOUT);
      flags |= AT_NO_AUTOMOUNT;
      var bytes = ToBytesZ(path);
      fixed (byte* p = bytes) fixed (Statx* b = &buf) {
        return statx(dirfd, p, flags, STATX_BASIC_STATS | STATX_BTIME | STATX_MNT_ID, b);
      }
    }

    public static string ReadLinkAt(int dirfd, string name) {
      var bytes = ToBytesZ(name);
      var size = 4096;
      for (;;) {
        var buf = new byte[size];
        long len;
        fixed (byte* p = bytes) fixed (byte* b = buf) {
          len = readlinkat(dirfd, p, b, (nuint)size);
        }
        if (len < 0) throw Core.Fail.Of(Errno);
        if (len < size) {
          Array.Resize(ref buf, (int)len);
          return FromBytes(buf, out _);
        }
        size *= 2;
        if (size > 65536) throw Core.Fail.Of(ENAMETOOLONG);
      }
    }
  }
}
#endif
