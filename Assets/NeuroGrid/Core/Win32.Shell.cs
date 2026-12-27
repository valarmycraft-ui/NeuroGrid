#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace NeuroGrid.Core {
  /// <summary>What pictures, properties and opening need from Windows, and replacing files. The Shell takes paths as they are, not as Paths.Raw.</summary>
  static unsafe partial class Win32 {
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IImageFactoryS {
      [PreserveSig] int GetImage(SizeS size, int flags, out IntPtr bitmap);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPropertyStoreS {
      [PreserveSig] int GetCount(out uint count);
      [PreserveSig] int GetAt(uint index, out PropertyKeyS key);
      [PreserveSig] int GetValue(ref PropertyKeyS key, out PropVariantS value);
      [PreserveSig] int SetValue(ref PropertyKeyS key, ref PropVariantS value);
      [PreserveSig] int Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SizeS { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct PropertyKeyS { public Guid Format; public uint Id; }

    [StructLayout(LayoutKind.Sequential)]
    public struct PropVariantS { public long Kind; public IntPtr Value, More; }

    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapS { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public IntPtr Bits; }

    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapHeaderS { public int Size, Width, Height; public ushort Planes, BitCount; public int Compression, SizeImage, XPerMeter, YPerMeter, Used, Important; }

    [StructLayout(LayoutKind.Sequential)]
    public struct ExecuteInfoS {
      public int Size; public uint Mask; public IntPtr Window, Verb, File, Parameters, Directory; public int Show; public IntPtr Instance, IdList, Class, Key; public uint HotKey; public IntPtr Icon, Process;
    }

    /// <summary>Icon handle, icon index and attributes, name, type.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FileInfoS { public IntPtr Icon; public int Index; public uint Attributes; public fixed char Name[260]; public fixed char Type[80]; }

    [DllImport("ole32")] public static extern int CoInitializeEx(IntPtr reserved, uint flags);
    [DllImport("ole32")] public static extern void CoUninitialize();
    [DllImport("ole32", EntryPoint = "CoTaskMemFree")] static extern void FreeS(IntPtr memory);
    [DllImport("ole32")] static extern int PropVariantClear(ref PropVariantS value);
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid kind, out IntPtr item);
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr context, int flags, ref Guid kind, out IntPtr store);
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfoW(string path, uint attributes, FileInfoS* info, int size, uint flags);
    [DllImport("shell32", SetLastError = true)] static extern int ShellExecuteExW(ref ExecuteInfoS info);
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string path, IntPtr context, out IntPtr list, uint ask, IntPtr answer);
    [DllImport("shell32")] static extern int SHGetNameFromIDList(IntPtr list, uint form, out IntPtr name);
    [DllImport("kernel32")] static extern ushort GetUserDefaultUILanguage();
    [DllImport("shlwapi", CharSet = CharSet.Unicode)] public static extern int AssocIsDangerous(string extension);
    [DllImport("propsys", CharSet = CharSet.Unicode)] static extern int PSGetPropertyKeyFromName(string name, out PropertyKeyS key);
    [DllImport("propsys")] static extern int PropVariantToUInt64(ref PropVariantS value, out ulong number);
    [DllImport("propsys")] static extern int PropVariantToFileTime(ref PropVariantS value, int flags, out long time);
    [DllImport("propsys")] static extern int PropVariantToStringAlloc(ref PropVariantS value, out IntPtr text);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr device);
    [DllImport("gdi32")] static extern int DeleteDC(IntPtr device);
    [DllImport("gdi32", EntryPoint = "DeleteObject")] static extern int DeleteBitmap(IntPtr bitmap);
    [DllImport("gdi32", EntryPoint = "GetObjectW")] static extern int DescribeBitmap(IntPtr bitmap, int size, out BitmapS description);
    [DllImport("gdi32")] static extern int GetDIBits(IntPtr device, IntPtr bitmap, uint start, uint lines, byte* bits, ref BitmapHeaderS header, uint usage);
    [DllImport("kernel32", EntryPoint = "ReadFile", SetLastError = true)] static extern int ReadFileS(IntPtr file, byte* buffer, int length, out int read, IntPtr overlapped);
    [DllImport("kernel32", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, SetLastError = true)] static extern int MoveFileExS(string from, string to, uint flags);

    /// <summary>Puts a file in the place of another in one step. Only for files that belong to NeuroGrid itself.</summary>
    public static void Replace(string from, string to) {
      for (var attempt = 0; ; attempt++) {
        // Replace, and return only when it is on the disk.
        if (MoveFileExS(from, to, 1 | 8) != 0) return;
        var error = Marshal.GetLastWin32Error();
        // A virus scanner or a backup may be at it.
        if (attempt >= 10 || error != AccessDenied && error != 32) throw new Win32Exception(error);
        System.Threading.Thread.Sleep(30);
      }
    }

    /// <summary>The first bytes of a file. Never fetches it from the cloud. Throws FileTrouble.</summary>
    public static byte[] ReadStart(string path, int length) {
      var file = CreateFileW(Paths.Raw(path), 0x80000000, 7, IntPtr.Zero, 3, 0x00100000, IntPtr.Zero);
      if (file == Invalid) throw Fail(Marshal.GetLastWin32Error());
      try {
        var bytes = new byte[length];
        var done = 0;
        fixed (byte* start = bytes)
          while (done < length) {
            if (ReadFileS(file, start + done, length - done, out var read, IntPtr.Zero) == 0) throw Fail(Marshal.GetLastWin32Error());
            if (read == 0) break;
            done += read;
          }
        Array.Resize(ref bytes, done);
        return bytes;
      } finally {
        CloseHandle(file);
      }
    }

    /// <summary>Whether Windows speaks the language that is set here.</summary>
    public static bool SpeaksAlike => (GetUserDefaultUILanguage() & 0x3ff) == (L.English ? 9 : 7);
    public static bool SpeaksGerman => (GetUserDefaultUILanguage() & 0x3ff) == 7;

    /// <summary>What Windows calls this type of file, in the language of Windows. Goes by the name only and does not touch the file.</summary>
    public static string TypeName(string name, bool folder) {
      FileInfoS info;
      return SHGetFileInfoW(name, folder ? 0x10u : 0x80u, &info, sizeof(FileInfoS), 0x400 | 0x10) == IntPtr.Zero ? "" : new string(info.Type);
    }

    /// <summary>The picture Windows has for a file, as BGRA with the top row first. Null if there is none.</summary>
    public static byte[] ShellImage(string path, int pixels, bool icon, out int width, out int height) {
      width = height = 0;
      var kind = typeof(IImageFactoryS).GUID;
      if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref kind, out var item) < 0) return null;
      var factory = Take<IImageFactoryS>(item);
      IntPtr bitmap;
      try {
        // Only a real preview or only the symbol, never one for the other without a word.
        if (factory.GetImage(new SizeS { Width = pixels, Height = pixels }, icon ? 0x4 : 0x8, out bitmap) < 0 || bitmap == IntPtr.Zero) return null;
      } finally {
        Marshal.ReleaseComObject(factory);
      }
      var device = CreateCompatibleDC(IntPtr.Zero);
      try {
        if (DescribeBitmap(bitmap, sizeof(BitmapS), out var found) == 0) return null;
        (width, height) = (found.Width, Math.Abs(found.Height));
        if (width < 1 || height < 1 || width > 8192 || height > 8192) return null;
        var bytes = new byte[width * height * 4];
        // Windows keeps pictures from bottom to top. A negative height asks for the other way round.
        var header = new BitmapHeaderS { Size = sizeof(BitmapHeaderS), Width = width, Height = -height, Planes = 1, BitCount = 32 };
        fixed (byte* bits = bytes) return GetDIBits(device, bitmap, 0, (uint)height, bits, ref header, 0) == height ? bytes : null;
      } finally {
        DeleteDC(device);
        DeleteBitmap(bitmap);
      }
    }

    /// <summary>Reads what a file tells about itself. Null if nothing can be read from this type.</summary>
    public static ShellProperties OpenProperties(string path) {
      var kind = typeof(IPropertyStoreS).GUID;
      // Whatever can be found, even if one of several sources fails.
      return SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0x40, ref kind, out var store) < 0 ? null : new ShellProperties(Take<IPropertyStoreS>(store));
    }

    public sealed class ShellProperties : IDisposable {
      private readonly IPropertyStoreS store;
      internal ShellProperties(IPropertyStoreS store) => this.store = store;

      public ulong Number(string name) => Read(name, (ref PropVariantS value) => PropVariantToUInt64(ref value, out var number) < 0 ? 0 : number);
      public DateTime Time(string name) => Read(name, (ref PropVariantS value) => PropVariantToFileTime(ref value, 0, out var time) < 0 ? default : Win32.Time(time));
      public string Text(string name) => Read(name, (ref PropVariantS value) => {
        if (PropVariantToStringAlloc(ref value, out var text) < 0) return "";
        var found = Marshal.PtrToStringUni(text);
        FreeS(text);
        return found.Trim();
      });

      private delegate T Reader<T>(ref PropVariantS value);

      private T Read<T>(string name, Reader<T> read) {
        if (PSGetPropertyKeyFromName(name, out var key) < 0 || store.GetValue(ref key, out var value) < 0) return default;
        try {
          return value.Kind == 0 ? default : read(ref value);
        } finally {
          PropVariantClear(ref value);
        }
      }

      public void Dispose() => Marshal.ReleaseComObject(store);
    }

    /// <summary>Whether they only differ in how the folders above are written, as with "PROGRA~1".</summary>
    static bool IsShortFor(string path, string real) {
      try {
        return Paths.Comparer.Equals(Paths.Name(path), Paths.Name(real)) && Transfer.IsSameThing(path, real);
      } catch (Fail) {
        return false;
      }
    }

    /// <summary>
    /// Opens something with its program, like a double click. Needs a thread for COM. Returns the number of the error, or 0; InvalidName if Windows cannot tell it from
    /// something else. It gets the very thing and not its name: with "setup", it would look for "setup.exe" and "setup.bat" next to it and run that.
    /// </summary>
    public static int Execute(string path) {
      if (RecycleBin.IsOdd(Paths.Name(path))) return InvalidName;
      var result = SHParseDisplayName(path, IntPtr.Zero, out var list, 0, IntPtr.Zero);
      if (result < 0) return (result & 0xffff0000) == unchecked((int)0x80070000) ? result & 0xffff : FileNotFound;
      try {
        if (SHGetNameFromIDList(list, 0x80058000, out var name) < 0) return InvalidName;
        var real = Marshal.PtrToStringUni(name);
        FreeS(name);
        if (!Paths.Same(real.TrimEnd('\\'), path.TrimEnd('\\')) && !IsShortFor(path, real)) return InvalidName;
        fixed (char* folder = Paths.Parent(path) ?? path) {
          // The thread ends soon, so nothing may go on in the background; and no windows with errors, as nobody would see them in the headset.
          var info = new ExecuteInfoS { Size = sizeof(ExecuteInfoS), Mask = 0x4 | 0x100 | 0x400, IdList = list, Directory = (IntPtr)folder, Show = 1 };
          return ShellExecuteExW(ref info) != 0 ? 0 : Marshal.GetLastWin32Error();
        }
      } finally {
        FreeS(list);
      }
    }

    private static T Take<T>(IntPtr item) {
      try {
        return (T)Marshal.GetObjectForIUnknown(item);
      } finally {
        Marshal.Release(item);
      }
    }
  }
}
#endif
