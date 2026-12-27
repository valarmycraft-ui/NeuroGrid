using System;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System.Collections.Generic;
#endif
using System.Runtime.InteropServices;

namespace NeuroGrid.Core {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
  /// <summary>
  /// Reads the entries of a folder one after the other, without memory for each of them. Blocks, so only for background threads.
  /// Can be opened again for the next folder. What it says about an entry is valid until the next call of Next.
  /// </summary>
  sealed unsafe class FolderReader : IDisposable {
    Win32.FindData data;
    IntPtr find = Win32.Invalid;
    bool first;
    char[] path = new char[600];

    /// <summary>Why it could not be opened, or could not be read to the end. 0 if all went well.</summary>
    public int Error { get; private set; }

    public bool Open(string folder) {
      Dispose();
      // Written by hand, because searching and measuring open hundreds of thousands of folders, and strings for each of them would keep the garbage collector busy.
      var skip = folder[0] == '\\' ? 1 : 0;
      var prefix = skip == 1 ? "\\\\?\\UNC" : "\\\\?\\";
      var length = prefix.Length + folder.Length - skip;
      if (path.Length < length + 3) path = new char[length + 200];
      prefix.CopyTo(0, path, 0, prefix.Length);
      folder.CopyTo(skip, path, prefix.Length, folder.Length - skip);
      if (path[length - 1] != '\\') path[length++] = '\\';
      path[length++] = '*';
      path[length] = '\0';
      fixed (char* p = path) fixed (Win32.FindData* d = &data) find = Win32.FindFirstFileExW(p, 1, d, 0, IntPtr.Zero, 2);
      Error = find == Win32.Invalid ? Marshal.GetLastWin32Error() : 0;
      first = Error == 0;
      if (Error == Win32.FileNotFound || Error == Win32.PathNotFound || Error == Win32.NoMoreFiles) {
        // An empty drive has not even "." inside, and below a file nothing can be found either.
        var attributes = Win32.GetFileAttributesW(Paths.Raw(folder));
        if (attributes != Win32.NoAttributes) {
          if ((attributes & Win32.AttributeFolder) == 0) Error = Win32.NotAFolder;
          // Otherwise it is a link that leads nowhere.
          else if ((attributes & Win32.AttributeReparse) == 0) Error = 0;
        }
      }
      return Error == 0;
    }

    /// <summary>False at the end. Then Error tells whether it was really the end.</summary>
    public bool Next() {
      if (find == Win32.Invalid) return false;
      do {
        if (first) {
          first = false;
        } else {
          int more;
          fixed (Win32.FindData* d = &data) more = Win32.FindNextFileW(find, d);
          if (more == 0) {
            var error = Marshal.GetLastWin32Error();
            Error = error == Win32.NoMoreFiles ? 0 : error;
            Dispose();
            return false;
          }
        }
      } while (IsDots());
      return true;
    }

    public ReadOnlySpan<char> Name {
      get {
        var all = MemoryMarshal.CreateReadOnlySpan(ref data.Name[0], 260);
        return all.Slice(0, all.IndexOf('\0'));
      }
    }
    public bool IsLink => Win32.IsLink(data.Attributes, data.Tag);
    public bool IsFolder => (data.Attributes & Win32.AttributeFolder) != 0;
    public bool Hidden => (data.Attributes & Win32.AttributeHidden) != 0;
    /// <summary>Bytes of a file. 0 for folders and links.</summary>
    public long Size => IsFolder || IsLink ? 0 : Win32.Size(data.SizeHigh, data.SizeLow);
    public DateTime Modified => Win32.Time(data.Modified);
    /// <summary>As Windows counts it.</summary>
    public long ModifiedTime => data.Modified;

    /// <summary>`start` is the folder with a backslash at the end.</summary>
    public Entry Entry(string start) {
      var name = Name.ToString();
      return new Entry {
        Path = start + name,
        Name = name,
        IsFolder = IsFolder,
        IsLink = IsLink,
        OnlineOnly = Win32.IsOnlineOnly(data.Attributes) && !IsLink,
        Hidden = Hidden,
        Size = IsFolder || IsLink ? -1 : Size,
        Modified = Modified,
        Created = Win32.Time(data.Created),
      };
    }

    public void Dispose() {
      if (find != Win32.Invalid) Win32.FindClose(find);
      find = Win32.Invalid;
    }

    bool IsDots() => data.Name[0] == '.' && (data.Name[1] == '\0' || data.Name[1] == '.' && data.Name[2] == '\0');
  }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
  /// <summary>
  /// Reads entries of a Linux directory via opendir/readdir/statx(dirfd, ..., AT_SYMLINK_NOFOLLOW).
  /// Preserves invalid UTF-8 bytes losslessly and flags them via Lossy.
  /// </summary>
  sealed unsafe class FolderReader : IDisposable {
    IntPtr dir = IntPtr.Zero;
    int fd = -1;
    string currentName = "";
    bool currentLossy;
    Linux.Statx stx;
    bool hasStatx;
    bool linkToFolder;
    byte dType;
    /// <summary>Where the folder really is, if there are drives that may not answer. Otherwise null, and nothing below matters.</summary>
    string real;
    /// <summary>Such drives mounted directly in the folder, by name.</summary>
    Dictionary<string, MountEntry> mounted;
    /// <summary>The one the folder itself lies on.</summary>
    MountEntry drive;

    public int Error { get; private set; }
    public bool Lossy => currentLossy;

    public bool Open(string folder) {
      Dispose();
      if (!Reach.To(folder, out var there, true, Reach.Patience, true)) {
        Error = Linux.ETIMEDOUT;
        return false;
      }
      var bytes = Linux.ToBytesZ(folder);
      fixed (byte* p = bytes) dir = Linux.opendir(p);
      if (dir == IntPtr.Zero) {
        Error = Linux.Errno;
        return false;
      }
      fd = Linux.dirfd(dir);
      Error = 0;
      LookAround(there);
      return true;
    }

    void LookAround(string there) {
      real = there;
      mounted = there == null ? null : Reach.Inside(there);
      drive = there == null ? null : Reach.DriveOf(there);
    }

    /// <summary>Whether the current entry, a link, leads to another one here that is no link and no drive in doubt. Most links do, and this needs no strings.</summary>
    bool StaysHere(byte* name) {
      var goal = stackalloc byte[Linux.MaxNameBytes + 1];
      var length = Linux.readlinkat(fd, name, goal, Linux.MaxNameBytes + 1);
      if (length <= 0 || length > Linux.MaxNameBytes || mounted != null) return false;
      for (var i = 0; i < length; i++) if (goal[i] == '/') return false;
      goal[length] = 0;
      if (length <= 2 && goal[0] == '.' && (length == 1 || goal[1] == '.')) return false;
      byte next;
      return Linux.readlinkat(fd, goal, &next, 1) < 0;
    }

    /// <summary>Opens a directory relative to an already-open dirfd without following symlinks (safe recursive walk).</summary>
    public bool OpenAt(int parentFd, string name) {
      Dispose();
      var bytes = Linux.ToBytesZ(name);
      int subFd;
      fixed (byte* p = bytes) subFd = Linux.openat(parentFd, p, Linux.O_RDONLY | Linux.O_DIRECTORY | Linux.O_NOFOLLOW | Linux.O_CLOEXEC, 0);
      if (subFd < 0) {
        Error = Linux.Errno;
        return false;
      }
      dir = Linux.fdopendir(subFd);
      if (dir == IntPtr.Zero) {
        Error = Linux.Errno;
        Linux.close(subFd);
        return false;
      }
      fd = Linux.dirfd(dir);
      Error = 0;
      string there = null;
      try {
        if (Reach.Any) there = Linux.ReadLinkAt(Linux.AT_FDCWD, "/proc/self/fd/" + fd);
      } catch (Fail) {
        // Without /proc there is no table of mounts either.
      }
      LookAround(there);
      return true;
    }

    public int DirFd => fd;

    public bool Next() {
      if (dir == IntPtr.Zero) return false;
      // It may go away in the middle of a long folder.
      if (drive != null && !Reach.Answers(drive, Reach.Patience)) {
        Error = Linux.ETIMEDOUT;
        Dispose();
        return false;
      }
      for (;;) {
        // Clear errno before readdir so EOF can be distinguished from error.
        Linux.ClearErrno();
        var ent = Linux.readdir(dir);
        if (ent == null) {
          var err = Linux.Errno;
          Error = err;
          Dispose();
          return false;
        }
        // Verified offsets on Linux x86_64 glibc: d_ino(0..7), d_off(8..15), d_reclen(16..17), d_type(18), d_name(19..).
        var reclen = *(ushort*)(ent + 16);
        dType = *(ent + 18);
        var namePtr = ent + 19;
        var maxLen = reclen > 19 ? reclen - 19 : 256;
        var len = 0;
        while (len < maxLen && namePtr[len] != 0) len++;
        if (len == 1 && namePtr[0] == '.') continue;
        if (len == 2 && namePtr[0] == '.' && namePtr[1] == '.') continue;

        currentName = Linux.FromBytes(namePtr, len, out currentLossy);
        linkToFolder = false;
        if (mounted != null && mounted.TryGetValue(currentName, out var other) && (other.FsType == "autofs" || !Reach.Answers(other, Reach.Glance))) {
          // Looking at it would mean asking that drive. What is mounted on is a folder.
          hasStatx = false;
          dType = Linux.DT_DIR;
          return true;
        }
        fixed (Linux.Statx* s = &stx) {
          hasStatx = Linux.statx(fd, namePtr, Linux.AT_SYMLINK_NOFOLLOW | Linux.AT_NO_AUTOMOUNT, Linux.STATX_BASIC_STATS | Linux.STATX_BTIME, s) == 0;
          if (hasStatx && (stx.Mode & Linux.S_IFMT) == Linux.S_IFLNK) {
            Linux.Statx targetStx;
            var isDrive = false;
            if ((real == null || StaysHere(namePtr) || Reach.ToGoal(real, currentName, out isDrive)) && Linux.statx(fd, namePtr, Linux.AT_NO_AUTOMOUNT, Linux.STATX_TYPE, &targetStx) == 0) {
              linkToFolder = (targetStx.Mode & Linux.S_IFMT) == Linux.S_IFDIR;
            } else {
              // If where it leads does not answer, only of the drive itself it is certain what it is.
              linkToFolder = isDrive;
            }
          }
        }
        return true;
      }
    }

    public ReadOnlySpan<char> Name => currentName.AsSpan();
    public bool IsLink => hasStatx ? (stx.Mode & Linux.S_IFMT) == Linux.S_IFLNK : dType == Linux.DT_LNK;
    public bool IsFolder => hasStatx ? ((stx.Mode & Linux.S_IFMT) == Linux.S_IFDIR || linkToFolder) : dType == Linux.DT_DIR;
    public bool IsSpecial => hasStatx && !linkToFolder && (stx.Mode & Linux.S_IFMT) != Linux.S_IFREG && (stx.Mode & Linux.S_IFMT) != Linux.S_IFDIR && (stx.Mode & Linux.S_IFMT) != Linux.S_IFLNK;
    public bool Hidden => Linux.IsHiddenName(currentName);
    public long Size => !hasStatx || IsFolder || IsLink || IsSpecial ? 0 : (long)stx.Size;
    public DateTime Modified => hasStatx ? Linux.ToDateTime(stx.Mtime) : default;
    public long ModifiedTime => hasStatx ? Linux.ToNs(stx.Mtime) : 0;

    public Entry Entry(string start) {
      var name = currentName;
      return new Entry {
        Path = start + name,
        Name = name,
        IsFolder = IsFolder,
        IsLink = IsLink,
        OnlineOnly = false,
        Hidden = Hidden,
        Lossy = currentLossy,
        Size = IsFolder || IsLink || IsSpecial ? -1 : Size,
        Modified = Modified,
        Created = hasStatx ? Linux.ToDateTime(stx.Btime) : default,
      };
    }

    public void Dispose() {
      if (dir != IntPtr.Zero) Linux.closedir(dir);
      dir = IntPtr.Zero;
      fd = -1;
    }
  }
#endif
}
