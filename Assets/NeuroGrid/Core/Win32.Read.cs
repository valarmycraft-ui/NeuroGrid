#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Runtime.InteropServices;

namespace NeuroGrid.Core {
  /// <summary>What reading needs from Windows. Paths have to be given as Paths.Raw.</summary>
  static unsafe partial class Win32 {
    public static readonly IntPtr Invalid = new IntPtr(-1);

    public const uint AttributeHidden = 0x2, AttributeFolder = 0x10, AttributeReparse = 0x400, AttributeOffline = 0x1000,
      AttributeRecallOnOpen = 0x40000, AttributeRecallOnRead = 0x400000, NoAttributes = 0xffffffff;

    public const int FileNotFound = 2, PathNotFound = 3, AccessDenied = 5, InvalidDrive = 15, NoMoreFiles = 18, NotReady = 21, InvalidName = 123, NotAFolder = 267,
      IoPending = 997, TooManyChanges = 1022;

    /// <summary>Upper and lower case alike, punctuation counts, digits as numbers.</summary>
    public const uint NaturalOrder = 0x1 | 0x1000 | 0x8;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct FindData {
      public uint Attributes;
      public long Created, Accessed, Modified;
      public uint SizeHigh, SizeLow, Tag, Reserved;
      public fixed char Name[260];
      public fixed char ShortName[14];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct FileInfo {
      public uint Attributes;
      public long Created, Accessed, Modified;
      public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct AttributeData {
      public uint Attributes;
      public long Created, Accessed, Modified;
      public uint SizeHigh, SizeLow;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr FindFirstFileExW(string path, int level, FindData* data, int search, IntPtr filter, uint flags);
    [DllImport("kernel32", SetLastError = true)]
    public static extern IntPtr FindFirstFileExW(char* path, int level, FindData* data, int search, IntPtr filter, uint flags);
    [DllImport("kernel32", SetLastError = true)]
    public static extern int FindNextFileW(IntPtr find, FindData* data);
    [DllImport("kernel32")]
    public static extern int FindClose(IntPtr find);

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern uint GetFileAttributesW(string path);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int GetFileAttributesExW(string path, int level, AttributeData* data);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32")]
    public static extern int CloseHandle(IntPtr handle);
    [DllImport("kernel32", SetLastError = true)]
    public static extern int GetFileInformationByHandle(IntPtr file, FileInfo* info);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern uint GetFinalPathNameByHandleW(IntPtr file, char* path, uint length, uint flags);

    [DllImport("kernel32")]
    public static extern uint GetLogicalDrives();
    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    public static extern uint GetDriveTypeW(string root);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int GetVolumeInformationW(string root, char* label, uint labelLength, IntPtr serial, IntPtr component, IntPtr flags, IntPtr system, uint systemLength);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int GetDiskFreeSpaceExW(string folder, out long available, out long total, out long free);
    [DllImport("mpr", CharSet = CharSet.Unicode)]
    public static extern int WNetGetConnectionW(string drive, char* remote, ref int length);
    [DllImport("kernel32", SetLastError = true)]
    public static extern int DeviceIoControl(IntPtr device, uint code, void* input, uint inputLength, void* output, uint outputLength, out uint returned, IntPtr overlapped);

    [DllImport("kernel32", SetLastError = true)]
    public static extern int ReadDirectoryChangesW(IntPtr folder, void* buffer, uint length, int below, uint filter, IntPtr returned, System.Threading.NativeOverlapped* overlapped, IntPtr done);
    [DllImport("kernel32", SetLastError = true)]
    public static extern int GetOverlappedResult(IntPtr file, System.Threading.NativeOverlapped* overlapped, out uint returned, int wait);
    [DllImport("kernel32")]
    public static extern int CancelIoEx(IntPtr file, System.Threading.NativeOverlapped* overlapped);

    [DllImport("kernel32")]
    public static extern int CompareStringEx(char* locale, uint flags, char* a, int aLength, char* b, int bLength, IntPtr version, IntPtr reserved, IntPtr param);

    [DllImport("ntdll")]
    public static extern ushort RtlUpcaseUnicodeChar(ushort c);

    [DllImport("kernel32")]
    static extern int SetThreadErrorMode(uint mode, IntPtr old);
    /// <summary>Keeps Windows from asking for a disc in an empty drive with a window. Every thread that touches drives calls this first.</summary>
    public static void NoDialogs() {
      SetThreadErrorMode(0x8001, IntPtr.Zero);
      DiskThreads.Enter();
    }

    /// <summary>Junctions, symbolic links and mounted volumes, but not the placeholders of OneDrive, which are ordinary files and folders.</summary>
    public static bool IsLink(uint attributes, uint tag) => (attributes & AttributeReparse) != 0 && (tag & 0x20000000) != 0;
    public static bool IsOnlineOnly(uint attributes) => (attributes & (AttributeOffline | AttributeRecallOnOpen | AttributeRecallOnRead)) != 0;
    public static long Size(uint high, uint low) => (long)high << 32 | low;

    /// <summary>What an error number of Windows means.</summary>
    public static Trouble Kind(int error) {
      switch (error) {
        case FileNotFound: case PathNotFound: case InvalidDrive: return Trouble.NotFound;
        // The latter: only an administrator may, encrypted for somebody else, blocked by a virus scanner.
        case AccessDenied: case 19: case 65: case 1314: case 1920: case 6000: case 6002: case 225: case 1260: return Trouble.Denied;
        case 32: case 33: case 170: case 1224: return Trouble.InUse;
        case 39: case 112: case 1295: return Trouble.Full;
        case 80: case 183: return Trouble.Conflict;
        case InvalidName: case NotAFolder: case 161: case 206: return Trouble.Invalid;
        case 995: case 1223: return Trouble.Cancelled;
        // Not ready, bad unit, network errors, device or medium gone, wrong password, nobody signed in, cloud provider not running.
        case NotReady: case 20: case 31: case 51: case 52: case 53: case 54: case 55: case 58: case 59: case 64: case 67: case 71: case 121: case 86: case 1005: case 1006: case 1110: case 1112: case 1117:
        case 1167: case 1203: case 1219: case 1222: case 1225: case 1231: case 1232: case 1236: case 1311: case 1326: case 1327: case 1330: case 1331: case 1385: case 362: case 404: case 426: return Trouble.Unreachable;
        default: return Trouble.Other;
      }
    }

    /// <summary>For reading: an exception with a message for people.</summary>
    public static FileTrouble Fail(int error) {
      var kind = Kind(error);
      switch (kind) {
        case Trouble.NotFound: return new FileTrouble(kind, L.T("Nicht gefunden", "Not found"));
        case Trouble.Denied: return new FileTrouble(kind, L.T("Kein Zugriff", "No access"));
        case Trouble.InUse: return new FileTrouble(kind, L.T("Wird gerade benutzt", "In use at the moment"));
        case Trouble.Invalid when error == NotAFolder: return new FileTrouble(kind, L.T("Das ist kein Ordner", "This is not a folder"));
        case Trouble.Invalid: return new FileTrouble(kind, L.T("Dieser Pfad ist ungültig", "This path is not valid"));
        case Trouble.Cancelled: return new FileTrouble(kind, L.T("Abgebrochen", "Cancelled"));
        case Trouble.Unreachable: return new FileTrouble(kind, L.T("Nicht erreichbar", "Cannot be reached"));
        default: return new FileTrouble(kind, L.T($"Nicht lesbar (Fehler {error})", $"Cannot be read (error {error})"));
      }
    }

    public static DateTime Time(long fileTime) {
      // Some programs and devices leave nonsense there.
      return fileTime <= 0 || fileTime > 2650467743999999999 ? default : DateTime.FromFileTimeUtc(fileTime);
    }
  }
}
#endif
