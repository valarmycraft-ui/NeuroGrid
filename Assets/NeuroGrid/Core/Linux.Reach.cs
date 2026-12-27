#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace NeuroGrid.Core {
  /// <summary>
  /// Finds out whether a drive answers before any of our threads touches it. A server that is switched off keeps a thread inside the kernel, where not even a
  /// signal reaches it. The garbage collector stops all threads with signals, so a single one that waits there stops the whole program, picture included.
  /// So the question "statfs" is put by a thread that .NET knows nothing about, and only its answer is waited for. If there is none, the drive is left alone
  /// until it answers after all: there is never more than one question per drive.
  /// Only drives behind a server or another program are asked. For all others nothing changes. What remains is that a drive stops answering in the moment
  /// between its answer and the access.
  /// </summary>
  static unsafe class Reach {
    /// <summary>
    /// Milliseconds a question may be open until the drive counts as gone. A glance is for what merely leads elsewhere, and mounts nothing. The others are
    /// for what the user asked for, and for jobs: a server that is only busy, or has to wake its disks up, must not make them fail.
    /// </summary>
    public const int Glance = 1500, Patience = 5000, Long = 20_000;
    /// <summary>An answer is good for this long.</summary>
    const int Fresh = 1000;
    /// <summary>At the end of the program nobody waits for longer.</summary>
    const int Farewell = 300;
    const int MaxLinks = 40;

    /// <summary>For tests: mount points that do not answer.</summary>
    internal static Func<string, bool> TestSilent;

    // Which drives

    static volatile Dictionary<string, MountEntry> doubtful = new Dictionary<string, MountEntry>();

    /// <summary>Drives that wait for a server or another program. Not the ones that are always there and serve only this computer, as the AppImage this program comes from.</summary>
    internal static bool IsDoubtful(MountEntry mount) => mount.FsType == "autofs" ? !Linux.IsSameOrInside(mount.MountPoint, "/proc")
      : mount.IsNetwork || mount.FsType == "fuse.gvfsd-fuse" || mount.IsFuse && mount.FsType != "fuseblk" && !mount.IsAppImage && !Linux.IsPseudoFs(mount.FsType, "", "");

    /// <summary>From every new table of mounts. Only what is mounted last at a place can be seen there.</summary>
    internal static void Know(List<MountEntry> mounts) {
      var found = new Dictionary<string, MountEntry>(Paths.Comparer);
      foreach (var mount in mounts) if (IsDoubtful(mount)) found[mount.MountPoint] = mount; else found.Remove(mount.MountPoint);
      doubtful = found;
    }

    static Dictionary<string, MountEntry> Doubtful {
      get {
        Linux.ReadMounts();
        return doubtful;
      }
    }

    /// <summary>The drives in doubt that are mounted directly in a folder, by their names there. Null if there are none.</summary>
    public static Dictionary<string, MountEntry> Inside(string folder) {
      Dictionary<string, MountEntry> found = null;
      foreach (var pair in Doubtful) {
        var end = pair.Key.LastIndexOf('/');
        if (pair.Key.Length > 1 && string.CompareOrdinal(pair.Key, 0, folder, 0, Math.Max(1, end)) == 0 && folder.Length == Math.Max(1, end)) (found ??= new Dictionary<string, MountEntry>(Paths.Comparer))[pair.Key.Substring(end + 1)] = pair.Value;
      }
      return found;
    }

    /// <summary>The drive something with a real path lies on, if it is in doubt, or null.</summary>
    public static MountEntry DriveOf(string real) => Doubtful.Count > 0 && Linux.MountOf(real) is { } mount && IsDoubtful(mount) ? mount : null;

    /// <summary>There is at least one drive in doubt. Otherwise nobody has to look where a link leads.</summary>
    public static bool Any => Doubtful.Count > 0;

    // The way there

    /// <summary>
    /// Whether every drive on the way to a path answers. Never touches one that does not. `follow`: also the way behind the path itself, if it is a link.
    /// `opens`: a drive that is mounted on demand is to be mounted, even if it is the path itself. True as well if the path does not exist.
    /// </summary>
    public static bool To(string path, bool follow = true, int patience = Long, bool opens = false) =>
      To(path, out _, follow, patience, opens);

    /// <summary>`real`: the path with every link resolved, or null if there are no drives in doubt.</summary>
    public static bool To(string path, out string real, bool follow = true, int patience = Long, bool opens = false) {
      real = null;
      return !Any || string.IsNullOrEmpty(path) || path[0] != '/' || Walk("", path, follow, patience, opens, out _, out real);
    }

    /// <summary>The same as a glance at a link in a folder with a real path. `drive`: it leads to a drive itself, which is a folder in any case.</summary>
    public static bool ToGoal(string folder, string link, out bool drive) => Walk(folder == "/" ? "" : folder, link, true, Glance, false, out drive, out _);

    /// <summary>
    /// Where a walk of this thread has just been without meeting a link or a drive in doubt. Searching goes through hundreds of thousands of folders, and
    /// most of the way to the next one is the same.
    /// </summary>
    [ThreadStatic] static string plain;
    [ThreadStatic] static Dictionary<string, MountEntry> plainFor;
    [ThreadStatic] static long plainUntil;

    static bool Walk(string at, string path, bool follow, int patience, bool opens, out bool drive, out string real) {
      drive = false;
      real = null;
      var table = doubtful;
      var isPlain = at.Length == 0;
      if (isPlain && plain != null && plainFor == table && Disk.Now < plainUntil) {
        at = plain.Substring(0, Shared(plain, path));
        path = path.Substring(at.Length);
      }
      var rest = new List<string>();
      Push(rest, path);
      var goal = stackalloc byte[4096];
      void Note(string there) {
        if (isPlain && !(plainFor == table && plain == there && Disk.Now < plainUntil)) (plain, plainFor, plainUntil) = (there, table, Disk.Now + Fresh);
      }
      for (var links = 0; rest.Count > 0;) {
        var name = rest[rest.Count - 1];
        rest.RemoveAt(rest.Count - 1);
        if (name.Length == 0 || name == ".") continue;
        if (name == "..") {
          at = Above(at);
          continue;
        }
        at += "/" + name;
        drive = false;
        if (table.TryGetValue(at, out var mount)) {
          drive = rest.Count == 0;
          isPlain = false;
          if (mount.FsType == "autofs") {
            if (patience <= Glance) return false;
            // Looking at it mounts nothing. But whoever looks while somebody else has it mounted waits, too.
            if (drive && !opens) return !IsAsked(mount);
          }
          if (!Answers(mount, patience)) return false;
          continue;
        }
        if (rest.Count == 0 && !follow) {
          Note(Above(at));
          return true;
        }
        long length;
        fixed (byte* p = Linux.ToBytesZ(at)) length = Linux.readlinkat(Linux.AT_FDCWD, p, goal, 4096);
        if (length < 0) {
          if (Linux.Errno == Linux.EINVAL) continue;
          // Whoever goes there finds out what is wrong.
          return true;
        }
        isPlain = false;
        if (++links > MaxLinks) return true;
        at = goal[0] == '/' ? "" : Above(at);
        Push(rest, Linux.FromBytes(goal, (int)length, out _));
      }
      real = at.Length == 0 ? "/" : at;
      Note(at);
      return true;
    }

    /// <summary>How much of a path is the same, in whole names.</summary>
    static int Shared(string plain, string path) {
      var end = 0;
      for (var i = 0;; i++) {
        var (a, b) = (i < plain.Length ? plain[i] : '/', i < path.Length ? path[i] : '/');
        if (a != b) return end;
        if (a == '/') end = i;
        if (i >= plain.Length || i >= path.Length) return end;
      }
    }

    static string Above(string at) => at.Length == 0 ? "" : at.Substring(0, at.LastIndexOf('/'));

    /// <summary>The first one is at the end.</summary>
    static void Push(List<string> rest, string path) {
      for (var end = path.Length; end > 0;) {
        var start = path.LastIndexOf('/', end - 1);
        if (start + 1 < end) rest.Add(path.Substring(start + 1, end - start - 1));
        end = start;
      }
    }

    // The question

    sealed class Question {
      public string MountPoint;
      /// <summary>Path and answer, for as long as the question is open. Belongs to the thread that asks.</summary>
      public IntPtr Memory;
      public ulong Thread;
      public long Asked, Seen;
      /// <summary>When the last answer came. Long ago if nobody was looking, as it may have been then.</summary>
      public long Answered = long.MinValue / 2;
    }
    static readonly Dictionary<string, Question> questions = new Dictionary<string, Question>();

    static Question About(MountEntry mount) {
      // What is mounted there later is another drive.
      var key = $"{mount.MountId} {mount.DevText} {mount.FsType} {mount.MountPoint}";
      lock (questions) return questions.TryGetValue(key, out var question) ? question : questions[key] = new Question { MountPoint = mount.MountPoint };
    }

    static bool IsAsked(MountEntry mount) {
      var question = About(mount);
      lock (question) {
        Collect(question);
        return question.Memory != IntPtr.Zero;
      }
    }

    /// <summary>Whether a drive answers. Waits until its question has been open for `patience`, so for the next one who asks it fails at once.</summary>
    public static bool Answers(MountEntry mount, int patience) {
      var question = About(mount);
      for (;;) {
        long open;
        lock (question) {
          Collect(question);
          var now = Disk.Now;
          if (now - question.Answered < Fresh) return true;
          // If it cannot be asked, there is only one way to find out.
          if (question.Memory == IntPtr.Zero && !Ask(question)) return true;
          open = now - question.Asked;
          if (open >= (DiskThreads.IsLetGo ? Farewell : patience)) return false;
        }
        Thread.Sleep(open < 20 ? 1 : 15);
      }
    }

    /// <summary>Takes the answer, if there is one by now.</summary>
    static void Collect(Question question) {
      var now = Disk.Now;
      var last = question.Seen;
      question.Seen = now;
      if (question.Memory == IntPtr.Zero || TestSilent?.Invoke(question.MountPoint) == true || pthread_tryjoin_np(question.Thread, null) != 0) return;
      Marshal.FreeHGlobal(question.Memory);
      question.Memory = IntPtr.Zero;
      if (now - last < Fresh) question.Answered = now;
    }

    static bool Ask(Question question) {
      var code = Code.Value;
      if (code == IntPtr.Zero) return false;
      var path = Linux.ToBytesZ(question.MountPoint);
      var memory = Marshal.AllocHGlobal(AnswerSize + path.Length);
      Marshal.Copy(path, 0, memory + AnswerSize, path.Length);
      ulong thread = 0;
      int error;
      try {
        error = pthread_create(&thread, IntPtr.Zero, code, memory);
      } catch (EntryPointNotFoundException) {
        // Before glibc 2.34 threads were in a library of their own.
        error = -1;
      }
      if (error != 0) {
        Marshal.FreeHGlobal(memory);
        return false;
      }
      (question.Memory, question.Thread, question.Asked) = (memory, thread, Disk.Now);
      return true;
    }

    /// <summary>struct statfs has 120 bytes. The path comes behind it.</summary>
    const int AnswerSize = 256;

    /// <summary>
    /// What the thread runs. Nothing of .NET may run there, or it would be one of its threads, and no function of libc asks a server with a single argument.
    /// So these are the few instructions for statfs(memory + AnswerSize, memory), for x86-64 as everything here.
    /// </summary>
    static readonly byte[] instructions = {
      0x48, 0x89, 0xFE,                         // mov rsi, rdi
      0x48, 0x81, 0xC7, 0x00, 0x01, 0x00, 0x00, // add rdi, AnswerSize
      0xB8, 0x89, 0x00, 0x00, 0x00,             // mov eax, 137 (SYS_statfs, asm/unistd_64.h)
      0x0F, 0x05,                               // syscall
      0xC3,                                     // ret
    };
    static readonly Lazy<IntPtr> Code = new Lazy<IntPtr>(() => {
      const int size = 4096, read = 1, write = 2, execute = 4, ownMemory = 0x22 /* MAP_PRIVATE | MAP_ANONYMOUS */;
      var page = mmap(IntPtr.Zero, size, read | write, ownMemory, -1, 0);
      if (page == new IntPtr(-1)) return IntPtr.Zero;
      Marshal.Copy(instructions, 0, page, instructions.Length);
      return mprotect(page, size, read | execute) == 0 ? page : IntPtr.Zero;
    });

    [DllImport(Linux.LibC)] static extern IntPtr mmap(IntPtr address, nuint length, int protection, int flags, int fd, long offset);
    [DllImport(Linux.LibC)] static extern int mprotect(IntPtr address, nuint length, int protection);
    [DllImport(Linux.LibC)] static extern int pthread_create(ulong* thread, IntPtr attributes, IntPtr start, IntPtr argument);
    [DllImport(Linux.LibC)] static extern int pthread_tryjoin_np(ulong thread, void** result);
  }
}
#endif
