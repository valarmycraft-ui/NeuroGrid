using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using Win32 = NeuroGrid.Core.Linux;
#endif

namespace NeuroGrid.Tests {
  /// <summary>A recycle bin like the one of Windows or, on Linux, of freedesktop.org, but in a test folder.</summary>
  sealed class FakeBin : IBin {
    readonly string folder;
    int count;
    public long Limit = 1000;
    public Func<long> Ask;
    public bool Broken;
    public Action<string> Before;
    public readonly List<string> Asked = new List<string>();
    public string Folder => folder;

    public FakeBin(string folder) => this.folder = folder;
    public long Capacity(string root) => Ask != null ? Ask() : Limit;

    public void Trash(IReadOnlyList<string> paths, Func<string, Fail> check, Func<bool> cancelled, Action<string, RecycledItem, Fail> done) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Directory.CreateDirectory(folder);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Directory.CreateDirectory(Paths.Join(folder, "files"));
      Directory.CreateDirectory(Paths.Join(folder, "info"));
#endif
      foreach (var path in paths) {
        if (cancelled()) return;
        Asked.Add(path);
        Before?.Invoke(path);
        if (check(path) is { } objection) {
          done(path, null, objection);
          continue;
        }
        if (Broken) {
          done(path, null, Fail.Of(InUse));
          continue;
        }
        var id = ++count + Path.GetExtension(path);
        Win32.Move(path, Data(folder, id));
        var info = Info(folder, id);
        File.WriteAllBytes(info, Describe(path, 1, DateTime.UtcNow));
        done(path, RecycleBin.Read(info), null);
      }
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    const int InUse = 32;
    /// <summary>Where the bin keeps the thing itself, and what describes it.</summary>
    public static string Data(string folder, string id) => Paths.Join(folder, "$R" + id);
    public static string Info(string folder, string id) => Paths.Join(folder, "$I" + id);

    public static byte[] Describe(string path, long size, DateTime time) =>
      BitConverter.GetBytes(2L).Concat(BitConverter.GetBytes(size)).Concat(BitConverter.GetBytes(time.ToFileTimeUtc())).Concat(BitConverter.GetBytes(path.Length + 1)).Concat(Encoding.Unicode.GetBytes(path + "\0")).ToArray();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    const int InUse = Linux.EBUSY;
    /// <summary>Where the bin keeps the thing itself, and what describes it.</summary>
    public static string Data(string folder, string id) => Paths.Join(Paths.Join(folder, "files"), id);
    public static string Info(string folder, string id) => Paths.Join(Paths.Join(folder, "info"), id + ".trashinfo");

    /// <summary>The size is not part of the description here.</summary>
    public static byte[] Describe(string path, long size, DateTime time) =>
      Encoding.ASCII.GetBytes($"[Trash Info]\nPath={LinuxTrash.EncodeTrashPath(path)}\nDeletionDate={time.ToLocalTime():yyyy-MM-ddTHH:mm:ss}\n");
#endif
  }

  /// <summary>What the tests of writing have in common.</summary>
  public abstract class JobCase {
    internal TestFolder at;
    readonly List<Jobs> used = new List<Jobs>();
    protected string Target;

    [SetUp] public void Before() {
      at = new TestFolder("jobs");
      Target = at.Folder("ziel");
    }

    [TearDown] public void After() {
      foreach (var jobs in used) jobs.Dispose();
      used.Clear();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Remove(at.Path);
#endif
      at.Dispose();
    }

    /// <summary>Also takes what is write-protected.</summary>
    protected static void Remove(string path) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var tree = Transfer.Collect(path, new Quiet());
      for (var i = tree.Parts.Count - 1; i >= 0; i--) Win32.Delete(tree.FromOf(tree.Parts[i]), _ => true);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      if (!Linux.Exists(path)) return;
      var tree = Transfer.Collect(path, new Quiet());
      // Nothing can be taken out of a write-protected folder here.
      foreach (var part in tree.Parts) if (part.Kind == PartKind.Folder) Linux.SetMode(tree.FromOf(part), 0x1ED /* 0755 */);
      for (var i = tree.Parts.Count - 1; i >= 0; i--) {
        try { Linux.Delete(tree.FromOf(tree.Parts[i]), _ => true); } catch (Fail) { }
      }
#endif
    }

    protected string At(params string[] names) => at.At(names);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    protected void Put(string name, string text = null) => File.WriteAllText(At(name), text ?? name);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>The tests are shared with Windows and separate folders with a backslash.</summary>
    protected void Put(string name, string text = null) {
      var path = name.StartsWith("/", StringComparison.Ordinal) ? name : At(name.Split('\\'));
      Directory.CreateDirectory(Path.GetDirectoryName(path));
      File.WriteAllText(path, text ?? name);
    }
#endif
    protected string Read(params string[] names) => File.ReadAllText(At(names));
    protected string List(params string[] names) => string.Join(" ", Directory.GetFileSystemEntries(names.Length == 0 ? at.Path : At(names)).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal));
    protected bool Is(params string[] names) => Win32.Exists(At(names));
    protected static bool IsLink(string path) => Win32.Look(path).IsLink;

    /// <summary>A file with holes, which takes no time to make.</summary>
    protected void PutLarge(string name, long size) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      using var file = new FileStream(At(name), FileMode.CreateNew);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      using var file = new FileStream(At(name.Split('\\')), FileMode.CreateNew);
#endif
      file.SetLength(size);
    }
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    protected static void Attach(string path, string stream, string text) {
      using var file = Win32.CreateStream(path, stream);
      var bytes = Encoding.UTF8.GetBytes(text);
      file.Write(bytes, 0, bytes.Length);
    }
    protected static string Attached(string path, string stream) {
      using var reader = new StreamReader(Win32.OpenRead(path, stream));
      return reader.ReadToEnd();
    }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>What Windows keeps in a stream is an extended attribute here.</summary>
    static string Xattr(string name) => name.StartsWith("user.", StringComparison.Ordinal) ? name : "user." + name;
    protected static void Attach(string path, string name, string text) => Assert.IsTrue(Linux.TryWriteXattr(path, Xattr(name), Encoding.UTF8.GetBytes(text)), "attached");
    protected static string Attached(string path, string name) => Linux.ReadXattr(path, Xattr(name)) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;
#endif

    /// <summary>Without a bin, unless one is given.</summary>
    internal Jobs Make(JobTools tools = null) {
      tools ??= new JobTools();
      if (tools.Bin == RecycleBin.Real) tools.Bin = new FakeBin(At("bin")) { Limit = 0 };
      var jobs = new Jobs(tools);
      used.Add(jobs);
      return jobs;
    }
    internal Jobs MakeWithBin(long limit = 1000) => Make(new JobTools { Bin = new FakeBin(At("bin")) { Limit = limit } });
    /// <summary>Pretends that every move leads to another drive.</summary>
    internal static void OtherDrive(string from, string to) => throw Fail.Of(Win32.NotSameDevice);

    protected static Job End(Job job) {
      Assert.IsNotNull(job);
      Assert.IsTrue(job.Ending.Wait(30_000), "finished");
      return job;
    }
    protected static Job Good(Job job) {
      Assert.AreEqual(JobState.Done, End(job).State, job.Message);
      Assert.IsEmpty(job.Problems);
      return job;
    }
    protected static Job Bad(Job job, JobState state = JobState.Failed) {
      Assert.AreEqual(state, End(job).State, job.Message);
      Assert.IsNotEmpty(job.Message);
      return job;
    }
    protected static string[] One(string path) => new[] { path };
  }

  public class JobsTests : JobCase {
    /// <summary>Names that cannot exist, or that something called "neu" has taken, and what a drive says that cannot read.</summary>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    static string SystemFolder => Environment.GetEnvironmentVariable("SystemRoot");
    const string Impossible = "x?", Reserved = "con", Taken = "NEU";
    const int ReadError = 1117;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    const string SystemFolder = "/usr";
    const string Impossible = "x/y", Reserved = "..", Taken = "neu";
    const int ReadError = Linux.EIO;
#endif

    [Test] public void Renames_never_over_something_else_and_undoes_it() {
      Put("a.txt");
      Put("b.txt");
      at.Folder("ordner");
      var jobs = Make();
      StringAssert.Contains("gibt es hier schon", Bad(jobs.Rename(At("a.txt"), "b.txt")).Message);
      Bad(jobs.Rename(At("ordner"), "b.txt"));
      Bad(jobs.Rename(At("a.txt"), "ordner"));
      Bad(jobs.Rename(At("fehlt"), "x"));
      Assert.AreEqual(("a.txt", "b.txt", ""), (Read("a.txt"), Read("b.txt"), jobs.UndoLabel));
      Assert.Throws<FileTrouble>(() => jobs.Rename(At("a.txt"), Impossible));

      var job = Good(jobs.Rename(At("a.txt"), "A.txt"));
      Assert.AreEqual((At("A.txt"), at.Path, At("a.txt")), (job.Results.Single(), job.Folders.Single(), job.Moved.Single().From));
      Good(jobs.Rename(At("A.txt"), "c.txt"));
      Assert.AreEqual("b.txt c.txt ordner ziel", List());
      Good(jobs.Undo());
      Assert.AreEqual("A.txt b.txt ordner ziel", List());
      Good(jobs.Undo());
      Assert.AreEqual("a.txt b.txt ordner ziel", List());
      Assert.IsNull(jobs.Undo());
    }

    [Test] public void Undoing_a_new_name_gives_way_if_the_old_one_is_taken() {
      Put("a.txt", "alt");
      var jobs = Make();
      Good(jobs.Rename(At("a.txt"), "b.txt"));
      Put("a.txt", "neu");
      StringAssert.Contains("a (2).txt", Good(jobs.Undo()).Message);
      Assert.AreEqual(("neu", "alt"), (Read("a.txt"), Read("a (2).txt")));
    }

    [Test] public void Does_not_undo_when_something_else_has_taken_the_place() {
      Put("a.txt", "alt");
      var jobs = Make();
      Good(jobs.Rename(At("a.txt"), "b.txt"));
      Put("fremd");
      File.Delete(At("b.txt"));
      File.Move(At("fremd"), At("b.txt"));
      Bad(jobs.Undo());
      Assert.AreEqual(("fremd", ""), (Read("b.txt"), jobs.UndoLabel));
    }

    [Test] public void Letters_that_only_look_alike_are_different_names() {
      foreach (var (one, two) in new[] { ("\u212b.txt", "\u00e5.txt"), ("\u212a.txt", "k.txt"), ("\u2126.txt", "\u03c9.txt") }) {
        Put(one, "eins");
        Put(two, "zwei");
        Bad(Make().Rename(At(one), two));
        Assert.AreEqual(("eins", "zwei"), (Read(one), Read(two)));
      }
    }

    [Test] public void Another_name_of_the_same_file_is_taken() {
      Put("a.txt");
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      TestFolder.Run("cmd.exe", $"/d /c mklink /H \"{At("b.txt")}\" \"{At("a.txt")}\"");
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      TestFolder.Run("ln", $"\"{At("a.txt")}\" \"{At("b.txt")}\"");
#endif
      Bad(Make().Rename(At("a.txt"), "b.txt"));
      Assert.AreEqual("a.txt b.txt ziel", List());
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      // The same where a drive cannot rename without replacing.
      Linux.TestNoRenameNoReplace = true;
      try {
        Bad(Make().Rename(At("a.txt"), "b.txt"));
      } finally {
        Linux.TestNoRenameNoReplace = false;
      }
      Assert.AreEqual("a.txt b.txt ziel", List());
#endif
    }

    [Test] public void A_folder_may_tell_upper_from_lower_case() {
      at.Folder("linux");
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      try {
        TestFolder.Run("fsutil.exe", $"file setCaseSensitiveInfo \"{At("linux")}\" enable");
      } catch (AssertionException) {
        Assert.Ignore("not possible here");
      }
#endif
      Put("linux\\README.md", "gross");
      Put("linux\\readme.md", "klein");
      Bad(Make().Rename(At("linux", "README.md"), "readme.md"));
      Assert.AreEqual(("gross", "klein"), (Read("linux", "README.md"), Read("linux", "readme.md")));
    }

    [Test] public void Leaves_drives_Windows_and_the_folders_of_the_user_alone() {
      var bin = new FakeBin(At("bin")) { Limit = long.MaxValue, Broken = true };
      void Refused(Job job) {
        Bad(job);
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        // Jobs report what is thrown inside of them, so the message tells whether it got that far.
        StringAssert.DoesNotContain("must not get here", job.Message);
#endif
      }
      var jobs = Make(new JobTools { Bin = bin, Move = (from, to) => Assert.Fail("must not get here"), Copy = (from, to, progress) => Assert.Fail("must not get here") });
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var windows = Environment.GetEnvironmentVariable("SystemRoot");
      var home = Environment.GetEnvironmentVariable("USERPROFILE");
      var kept = new[] {
        "C:\\", windows, Path.Combine(windows, "notepad.exe"), home, Path.GetDirectoryName(home), Path.Combine(home, "AppData"), "C:\\$Recycle.Bin", "C:\\Program Files", "C:\\PROGRA~1",
        "C:\\Documents and Settings\\" + Path.GetFileName(home), "\\\\localhost\\C$\\Windows\\notepad.exe", "\\\\localhost\\C$\\Program Files", "c:/users/./x/../" + Path.GetFileName(home),
      };
      const string drive = "C:\\";
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      const string windows = "/usr", drive = "/";
      var home = Environment.GetEnvironmentVariable("HOME");
      // Also when a link leads to the folder above it.
      at.Junction(At("umweg"), Path.GetDirectoryName(home));
      var kept = new[] {
        "/", windows, "/usr/bin/env", home, Path.GetDirectoryName(home), Path.Combine(home, ".config"), "/etc", "/etc/passwd", "/boot", "/efi", "/dev", "/dev/shm", "/proc", "/sys", "/run", "/var", "/opt", "/root",
        Path.Combine(home, ".local"), Path.Combine(home, ".local/share"), Path.Combine(home, ".local/share/Trash"), Path.Combine(home, ".ssh"), Path.Combine(home, ".gnupg"),
        At("umweg", Path.GetFileName(home)), "/proc/self/root" + home, "/" + Path.GetDirectoryName(home) + "/./x/../" + Path.GetFileName(home),
      };
#endif
      foreach (var path in kept) {
        Refused(jobs.Trash(One(path)));
        Refused(jobs.Rename(path, "x"));
        Refused(jobs.Move(One(path), Target));
      }
      Assert.IsEmpty(bin.Asked);
      Put("a.txt");
      Bad(jobs.Copy(One(At("a.txt")), windows));
      Bad(jobs.NewFolder(windows, "neu"));
      Bad(jobs.Copy(One(drive), Target));
      Assert.Throws<FileTrouble>(() => jobs.Trash(One("relativ")));
      Assert.Throws<FileTrouble>(() => jobs.Trash(new string[0]));
      Assert.AreEqual("", jobs.UndoLabel);
    }

#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    [Test] public void Leaves_the_named_folders_of_the_user_alone() {
      var home = Environment.GetEnvironmentVariable("HOME");
      Put(Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"), "user-dirs.dirs"), "# XDG_VIDEOS_DIR=\"$HOME/nicht\"\nXDG_DOCUMENTS_DIR=\"$HOME/Meine Dokumente\"\nXDG_DOWNLOAD_DIR=\"/mnt/daten/Neues\"\n");
      var kept = Guard.BuildProtected();
      Assert.AreEqual((true, true, false), (kept.Contains(home + "/Meine Dokumente"), kept.Contains("/mnt/daten/Neues"), kept.Contains(home + "/nicht")));
    }
#endif

    [Test] public void Takes_away_a_dot_at_the_end_of_a_name() {
      at.File("foo.", "mit Punkt");
      Put("foo", "ohne");
      Good(Make().Rename(At("foo."), "bar"));
      Assert.AreEqual(("mit Punkt", "ohne"), (Read("bar"), Read("foo")));
    }

    [Test] public void Creates_folders_and_files_and_takes_back_only_empty_ones() {
      var jobs = Make();
      Assert.AreEqual(At("neu"), Good(jobs.NewFolder(at.Path, "neu")).Results.Single());
      Good(jobs.NewTextFile(At("neu"), "a.txt"));
      StringAssert.Contains("gibt es hier schon", Bad(jobs.NewFolder(at.Path, Taken)).Message);
      Bad(jobs.NewTextFile(at.Path, "neu"));
      Bad(jobs.NewTextFile(At("fehlt"), "a.txt"));
      Assert.Throws<FileTrouble>(() => jobs.NewFolder(at.Path, Reserved));
      Put("neu\\a.txt", "jetzt steht etwas drin");
      StringAssert.Contains("nicht mehr leer", Bad(jobs.Undo()).Message);
      Bad(jobs.Undo());
      Assert.AreEqual("a.txt", List("neu"));
      Good(jobs.NewFolder(at.Path, "leer"));
      Good(jobs.NewTextFile(at.Path, "leer.txt"));
      Good(jobs.Undo());
      Good(jobs.Undo());
      Assert.AreEqual("neu ziel", List());
      Assert.AreEqual("a (2).txt", Conflicts.FreeName(At("neu"), "a.txt", false).Result);
      Assert.AreEqual("b", Conflicts.FreeName(At("neu"), "b", true).Result);
    }

    [Test] public void Older_changes_can_still_be_undone_after_moving_to_another_drive_and_back() {
      Put("a.txt", "a");
      var far = false;
      var jobs = Make(new JobTools { Move = (from, to) => { if (far) OtherDrive(from, to); else Win32.Move(from, to); } });
      Good(jobs.Copy(One(At("a.txt")), Target));
      Good(jobs.Rename(At("ziel", "a.txt"), "b.txt"));
      far = true;
      Good(jobs.Move(One(At("ziel", "b.txt")), at.Path));
      Assert.AreEqual("a.txt b.txt ziel", List());
      Good(jobs.Undo());
      far = false;
      Good(jobs.Undo());
      Assert.AreEqual("a.txt", List("ziel"));
      Good(jobs.Undo());
      Assert.AreEqual(("a.txt ziel", ""), (List(), List("ziel")));
    }

    [Test] public void Keeps_an_undo_that_did_not_work_for_later() {
      Put("a.txt");
      var broken = false;
      var jobs = Make(new JobTools { Move = (from, to) => { if (broken) throw Fail.Of(ReadError); Win32.Move(from, to); } });
      Good(jobs.Rename(At("a.txt"), "b.txt"));
      broken = true;
      Bad(jobs.Undo());
      broken = false;
      Good(jobs.Undo());
      Assert.IsTrue(Is("a.txt"));
    }

    [Test] public void An_undo_that_cannot_work_gives_way_to_older_ones_at_the_second_try() {
      Put("x.txt");
      at.Folder("stick");
      Put("stick\\a.txt");
      var jobs = Make();
      Good(jobs.Rename(At("x.txt"), "y.txt"));
      Good(jobs.Move(One(At("stick", "a.txt")), Target));
      Directory.Move(At("stick"), At("weg"));
      Put("stick", "im Weg");
      StringAssert.Contains("alte Ort", Bad(jobs.Undo()).Message);
      StringAssert.Contains("a.txt", jobs.UndoLabel);
      StringAssert.Contains("nicht noch einmal", Bad(jobs.Undo()).Message);
      Good(jobs.Undo());
      Assert.AreEqual(("a.txt", true), (List("ziel"), Is("x.txt")));
    }

    [Test] public void Goes_back_to_the_top_of_a_drive() {
      Jobs.MakeFolder(Path.GetPathRoot(at.Path));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Assert.Throws(Is_Gone, () => Jobs.MakeFolder("B:\\gibt es\\nicht"));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      // As with /run/media/somebody, where only the system can create the place of a drive.
      Linux.SetMode(at.Folder("fest"), 0x16D /* 0555 */);
      Assert.Throws(Is_Gone, () => Jobs.MakeFolder(At("fest", "gibt es", "nicht")));
      Assert.AreEqual("", List("fest"));
#endif
      Jobs.MakeFolder(At("neu", "tief", "tiefer"));
      Assert.AreEqual("tiefer", List("neu", "tief"));
    }
    static NUnit.Framework.Constraints.IResolveConstraint Is_Gone => NUnit.Framework.Is.InstanceOf<Exception>().With.Message.Contains("alte Ort");

    [Test] public void Works_on_one_job_after_the_other_and_drops_those_that_wait() {
      foreach (var name in new[] { "a", "b", "c" }) Put(name);
      using var open = new ManualResetEventSlim();
      var jobs = Make(new JobTools { Move = (from, to) => { open.Wait(10_000); Win32.Move(from, to); } });
      var changes = 0;
      jobs.Changed += () => Interlocked.Increment(ref changes);
      var first = jobs.Rename(At("a"), "a2");
      TestFolder.Until(() => first.State == JobState.Running, "started");
      var second = jobs.Rename(At("b"), "b2");
      var third = jobs.Rename(At("c"), "c2");
      Assert.AreEqual((JobState.Waiting, first, 3, true), (second.State, jobs.Current, jobs.Queue.Count, jobs.Busy));
      Assert.AreEqual("", first.Message);
      second.Cancel();
      StringAssert.StartsWith("Abgebrochen", Bad(second, JobState.Cancelled).Message);
      Assert.AreEqual(new[] { first, third }, jobs.Queue);
      open.Set();
      Good(first);
      Good(third);
      Assert.AreEqual("a2 b c2 ziel", List());
      TestFolder.Until(() => !jobs.Busy, "idle");
      Assert.AreEqual(new[] { third, first, second }, jobs.Recent);
      TestFolder.Until(() => changes == 8, "every step was told");
      Assert.AreEqual(3, new[] { first.Id, second.Id, third.Id }.Distinct().Count());
    }

    [Test] public void Undoes_what_was_shown_even_if_other_jobs_wait() {
      Put("a");
      Put("b");
      using var open = new ManualResetEventSlim(true);
      var jobs = Make(new JobTools { Move = (from, to) => { open.Wait(10_000); Win32.Move(from, to); } });
      Good(jobs.Rename(At("a"), "a2"));
      open.Reset();
      var second = jobs.Rename(At("b"), "b2");
      var undo = jobs.Undo();
      Assert.AreEqual("", jobs.UndoLabel);
      undo.Cancel();
      StringAssert.Contains("a2", jobs.UndoLabel);
      undo = jobs.Undo();
      open.Set();
      Good(second);
      Good(undo);
      Assert.AreEqual("a b2 ziel", List());
      StringAssert.Contains("b2", jobs.UndoLabel);
    }

    [Test] public void Ends_in_the_middle_of_work_without_leftovers() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      PutLarge("gross.bin", 400L << 20);
      var jobs = Make();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      // Some drives copy without delay, however large it is. This one takes its time before the copy is finished.
      Put("gross.bin");
      var jobs = Make(new JobTools { Copy = (from, to, progress) => Linux.CopyFile(from, to, done => !SpinWait.SpinUntil(() => !progress(done), 10_000)) });
#endif
      var first = jobs.Copy(One(At("gross.bin")), Target);
      var second = jobs.Copy(One(At("gross.bin")), at.Path);
      TestFolder.Until(() => first.DoneBytes > 0 || first.Finished, "started");
      jobs.Dispose();
      Assert.AreEqual((JobState.Cancelled, JobState.Cancelled), (first.State, second.State));
      Assert.AreEqual(("gross.bin ziel", ""), (List(), List("ziel")));
      Assert.Throws<ObjectDisposedException>(() => jobs.NewFolder(at.Path, "x"));
      Assert.IsNull(jobs.Undo());
    }

    [Test] public void Texts_follow_the_language() {
      Put("a.txt");
      var jobs = Make();
      var job = Good(jobs.Copy(One(At("a.txt")), Target));
      var bad = Bad(jobs.Rename(At("fehlt"), "x"));
      try {
        StringAssert.Contains("kopiert", job.Message);
        Assert.AreEqual("nicht gefunden", bad.Problems.Single());
        L.English = true;
        StringAssert.Contains("copied", job.Message);
        StringAssert.Contains("copied", job.Label);
        StringAssert.Contains("copied", jobs.UndoLabel);
        Assert.AreEqual("not found", bad.Problems.Single());
      } finally {
        L.English = false;
      }
    }

    [Test] public void Looks_ahead_without_changing_anything() {
      at.Folder("q", "innen");
      at.Folder("andere");
      Put("a.txt");
      Put("ziel\\a.txt");
      Put("andere\\a.txt");
      Put("andere\\b.txt");
      string Look(string target, bool move, params string[] paths) => string.Join(" ", Conflicts.Check(paths, target, move).Result.Select(found => found.Kind + (found.Blocks ? "!" : "")));
      Assert.AreEqual("", Look(Target, true, At("q"), At("andere", "b.txt")));
      Assert.AreEqual("NameTaken NameTaken", Look(Target, false, At("a.txt"), At("andere", "a.txt")));
      Assert.AreEqual("NameTaken", Look(At("q"), false, At("a.txt"), At("andere", "a.txt")));
      Assert.AreEqual("SourceMissing!", Look(Target, false, At("fehlt")));
      Assert.AreEqual("TargetMissing!", Look(At("fehlt"), false, At("a.txt")));
      Assert.AreEqual("IntoItself!", Look(At("q", "innen"), true, At("q")));
      Assert.AreEqual("SameFolder", Look(at.Path, false, At("a.txt")));
      Assert.AreEqual("SameFolder!", Look(at.Path, true, At("a.txt")));
      Assert.AreEqual("Protected!", Look(Target, true, SystemFolder));
      var taken = Conflicts.Check(One(At("a.txt")), Target).Result.Single();
      Assert.AreEqual((At("a.txt"), At("ziel", "a.txt")), (taken.Path, taken.Existing));
      StringAssert.Contains("a.txt", taken.Text);
      Assert.AreEqual(Trouble.Cancelled, TestFolder.Fails(Conflicts.Check(One(At("a.txt")), Target, false, new CancellationToken(true))));
      Assert.AreEqual("a.txt", List("ziel"));
    }
  }
}
