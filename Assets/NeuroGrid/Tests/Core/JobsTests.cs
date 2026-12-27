#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  /// <summary>A recycle bin like the one of Windows, but in a test folder.</summary>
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
      Directory.CreateDirectory(folder);
      foreach (var path in paths) {
        if (cancelled()) return;
        Asked.Add(path);
        Before?.Invoke(path);
        if (check(path) is { } objection) {
          done(path, null, objection);
          continue;
        }
        if (Broken) {
          done(path, null, Fail.Of(32));
          continue;
        }
        var id = ++count + Path.GetExtension(path);
        Win32.Move(path, Paths.Join(folder, "$R" + id));
        var info = Paths.Join(folder, "$I" + id);
        File.WriteAllBytes(info, Describe(path, 1, DateTime.UtcNow));
        done(path, RecycleBin.Read(info), null);
      }
    }

    public static byte[] Describe(string path, long size, DateTime time) =>
      BitConverter.GetBytes(2L).Concat(BitConverter.GetBytes(size)).Concat(BitConverter.GetBytes(time.ToFileTimeUtc())).Concat(BitConverter.GetBytes(path.Length + 1)).Concat(Encoding.Unicode.GetBytes(path + "\0")).ToArray();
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
      Remove(at.Path);
      at.Dispose();
    }

    /// <summary>Also takes what is write-protected.</summary>
    protected static void Remove(string path) {
      var tree = Transfer.Collect(path, new Quiet());
      for (var i = tree.Parts.Count - 1; i >= 0; i--) Win32.Delete(tree.FromOf(tree.Parts[i]), _ => true);
    }

    protected string At(params string[] names) => at.At(names);
    protected void Put(string name, string text = null) => File.WriteAllText(At(name), text ?? name);
    protected string Read(params string[] names) => File.ReadAllText(At(names));
    protected string List(params string[] names) => string.Join(" ", Directory.GetFileSystemEntries(names.Length == 0 ? at.Path : At(names)).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal));
    protected bool Is(params string[] names) => Win32.Exists(At(names));
    protected static bool IsLink(string path) => Win32.Look(path).IsLink;

    /// <summary>A file with holes, which takes no time to make.</summary>
    protected void PutLarge(string name, long size) {
      using var file = new FileStream(At(name), FileMode.CreateNew);
      file.SetLength(size);
    }
    protected static void Attach(string path, string stream, string text) {
      using var file = Win32.CreateStream(path, stream);
      var bytes = Encoding.UTF8.GetBytes(text);
      file.Write(bytes, 0, bytes.Length);
    }
    protected static string Attached(string path, string stream) {
      using var reader = new StreamReader(Win32.OpenRead(path, stream));
      return reader.ReadToEnd();
    }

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
      Assert.Throws<FileTrouble>(() => jobs.Rename(At("a.txt"), "x?"));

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
      TestFolder.Run("cmd.exe", $"/d /c mklink /H \"{At("b.txt")}\" \"{At("a.txt")}\"");
      Bad(Make().Rename(At("a.txt"), "b.txt"));
      Assert.AreEqual("a.txt b.txt ziel", List());
    }

    [Test] public void A_folder_may_tell_upper_from_lower_case() {
      at.Folder("linux");
      try {
        TestFolder.Run("fsutil.exe", $"file setCaseSensitiveInfo \"{At("linux")}\" enable");
      } catch (AssertionException) {
        Assert.Ignore("not possible here");
      }
      Put("linux\\README.md", "gross");
      Put("linux\\readme.md", "klein");
      Bad(Make().Rename(At("linux", "README.md"), "readme.md"));
      Assert.AreEqual(("gross", "klein"), (Read("linux", "README.md"), Read("linux", "readme.md")));
    }

    [Test] public void Leaves_drives_Windows_and_the_folders_of_the_user_alone() {
      var bin = new FakeBin(At("bin")) { Limit = long.MaxValue, Broken = true };
      var jobs = Make(new JobTools { Bin = bin, Move = (from, to) => Assert.Fail("must not get here"), Copy = (from, to, progress) => Assert.Fail("must not get here") });
      var windows = Environment.GetEnvironmentVariable("SystemRoot");
      var home = Environment.GetEnvironmentVariable("USERPROFILE");
      var kept = new[] {
        "C:\\", windows, Path.Combine(windows, "notepad.exe"), home, Path.GetDirectoryName(home), Path.Combine(home, "AppData"), "C:\\$Recycle.Bin", "C:\\Program Files", "C:\\PROGRA~1",
        "C:\\Documents and Settings\\" + Path.GetFileName(home), "\\\\localhost\\C$\\Windows\\notepad.exe", "\\\\localhost\\C$\\Program Files", "c:/users/./x/../" + Path.GetFileName(home),
      };
      foreach (var path in kept) {
        Bad(jobs.Trash(One(path)));
        Bad(jobs.Rename(path, "x"));
        Bad(jobs.Move(One(path), Target));
      }
      Assert.IsEmpty(bin.Asked);
      Put("a.txt");
      Bad(jobs.Copy(One(At("a.txt")), windows));
      Bad(jobs.NewFolder(windows, "neu"));
      Bad(jobs.Copy(One("C:\\"), Target));
      Assert.Throws<FileTrouble>(() => jobs.Trash(One("relativ")));
      Assert.Throws<FileTrouble>(() => jobs.Trash(new string[0]));
      Assert.AreEqual("", jobs.UndoLabel);
    }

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
      StringAssert.Contains("gibt es hier schon", Bad(jobs.NewFolder(at.Path, "NEU")).Message);
      Bad(jobs.NewTextFile(at.Path, "neu"));
      Bad(jobs.NewTextFile(At("fehlt"), "a.txt"));
      Assert.Throws<FileTrouble>(() => jobs.NewFolder(at.Path, "con"));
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
      var jobs = Make(new JobTools { Move = (from, to) => { if (broken) throw Fail.Of(1117); Win32.Move(from, to); } });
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
      Assert.Throws(Is_Gone, () => Jobs.MakeFolder("B:\\gibt es\\nicht"));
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
      PutLarge("gross.bin", 400L << 20);
      var jobs = Make();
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
      Assert.AreEqual("Protected!", Look(Target, true, Environment.GetEnvironmentVariable("SystemRoot")));
      var taken = Conflicts.Check(One(At("a.txt")), Target).Result.Single();
      Assert.AreEqual((At("a.txt"), At("ziel", "a.txt")), (taken.Path, taken.Existing));
      StringAssert.Contains("a.txt", taken.Text);
      Assert.AreEqual(Trouble.Cancelled, TestFolder.Fails(Conflicts.Check(One(At("a.txt")), Target, false, new CancellationToken(true))));
      Assert.AreEqual("a.txt", List("ziel"));
    }
  }
}
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  /// <summary>Linux FakeBin backed by freedesktop Trash layout inside the test folder.</summary>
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
      var filesDir = Path.Combine(folder, "files");
      var infoDir = Path.Combine(folder, "info");
      Directory.CreateDirectory(filesDir);
      Directory.CreateDirectory(infoDir);
      foreach (var path in paths) {
        if (cancelled()) return;
        Asked.Add(path);
        Before?.Invoke(path);
        if (check(path) is { } objection) {
          done(path, null, objection);
          continue;
        }
        if (Broken) {
          done(path, null, Fail.Of(Linux.EBUSY));
          continue;
        }
        var id = ++count + "_" + Paths.Name(path);
        var dataPath = Path.Combine(filesDir, id);
        var infoPath = Path.Combine(infoDir, id + ".trashinfo");
        Linux.Move(path, dataPath);
        var encoded = LinuxTrash.EncodeTrashPath(path);
        File.WriteAllText(infoPath, $"[Trash Info]\nPath={encoded}\nDeletionDate={DateTime.Now:yyyy-MM-ddTHH:mm:ss}\n", new UTF8Encoding(false));
        done(path, LinuxTrash.Read(infoPath), null);
      }
    }
  }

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
      // Also takes what is write-protected.
      at.Dispose();
    }

    protected static void Remove(string path) {
      if (!Linux.Exists(path)) return;
      var tree = Transfer.Collect(path, new Quiet());
      for (var i = tree.Parts.Count - 1; i >= 0; i--) {
        try { Linux.Delete(tree.FromOf(tree.Parts[i]), _ => true); } catch (Fail) { }
      }
    }

    protected string At(params string[] names) => at.At(names);
    protected void Put(string name, string text = null) {
      // The tests are shared with Windows and separate folders with a backslash.
      var p = name.StartsWith("/", StringComparison.Ordinal) ? name : At(name.Split('\\'));
      Directory.CreateDirectory(Path.GetDirectoryName(p));
      File.WriteAllText(p, text ?? name);
    }
    protected string Read(params string[] names) => File.ReadAllText(At(names));
    protected string List(params string[] names) => string.Join(" ", Directory.GetFileSystemEntries(names.Length == 0 ? at.Path : At(names)).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal));
    protected bool Is(params string[] names) => Linux.Exists(At(names));
    protected static bool IsLink(string path) => Linux.Look(path).IsLink;
    /// <summary>A file with holes, which takes no time to make.</summary>
    protected void PutLarge(string name, long size) {
      using var file = new FileStream(At(name.Split('\\')), FileMode.CreateNew);
      file.SetLength(size);
    }
    /// <summary>What Windows keeps in a stream is an extended attribute here.</summary>
    static string Xattr(string name) => name.StartsWith("user.", StringComparison.Ordinal) ? name : "user." + name;
    protected static void Attach(string path, string name, string text) => Assert.IsTrue(Linux.TryWriteXattr(path, Xattr(name), Encoding.UTF8.GetBytes(text)), "attached");
    protected static string Attached(string path, string name) => Linux.ReadXattr(path, Xattr(name)) is { } b ? Encoding.UTF8.GetString(b) : null;

    internal Jobs Make(JobTools tools = null) {
      tools ??= new JobTools();
      if (tools.Bin == LinuxTrash.Real) tools.Bin = new FakeBin(At("bin")) { Limit = 0 };
      var jobs = new Jobs(tools);
      used.Add(jobs);
      return jobs;
    }
    internal Jobs MakeWithBin(long limit = 1000) => Make(new JobTools { Bin = new FakeBin(At("bin")) { Limit = limit } });
    internal static void OtherDrive(string from, string to) => throw Fail.Of(Linux.NotSameDevice);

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
      Assert.Throws<FileTrouble>(() => jobs.Rename(At("a.txt"), "a/b"));

      var job = Good(jobs.Rename(At("a.txt"), "c.txt"));
      Assert.AreEqual((At("c.txt"), at.Path, At("a.txt")), (job.Results.Single(), job.Folders.Single(), job.Moved.Single().From));
      Good(jobs.Undo());
      Assert.AreEqual("a.txt b.txt ordner ziel", List());
      Assert.IsNull(jobs.Undo());
    }

    [Test] public void Protects_linux_system_and_user_folders() {
      var bin = new FakeBin(At("bin")) { Limit = long.MaxValue, Broken = true };
      var jobs = Make(new JobTools { Bin = bin, Move = (_, _) => Assert.Fail("must not get here"), Copy = (_, _, _) => Assert.Fail("must not get here") });
      var home = Environment.GetEnvironmentVariable("HOME");
      var kept = new[] { "/", "/usr", "/etc", "/boot", "/home", home, Path.Combine(home, ".config"), Path.Combine(home, ".ssh"), Path.Combine(home, ".gnupg") };
      foreach (var path in kept) {
        Bad(jobs.Trash(One(path)));
        Bad(jobs.Rename(path, "x"));
        Bad(jobs.Move(One(path), Target));
      }
      Assert.IsEmpty(bin.Asked);
    }

    [Test] public void Creates_folders_and_files_and_takes_back_only_empty_ones() {
      var jobs = Make();
      Assert.AreEqual(At("neu"), Good(jobs.NewFolder(at.Path, "neu")).Results.Single());
      Good(jobs.NewTextFile(At("neu"), "a.txt"));
      StringAssert.Contains("gibt es hier schon", Bad(jobs.NewFolder(at.Path, "neu")).Message);
      Put(At("neu", "a.txt"), "content");
      StringAssert.Contains("nicht mehr leer", Bad(jobs.Undo()).Message);
      Good(jobs.NewFolder(at.Path, "leer"));
      Good(jobs.NewTextFile(at.Path, "leer.txt"));
      Good(jobs.Undo());
      Good(jobs.Undo());
      Assert.IsFalse(Is("leer"));
      Assert.IsFalse(Is("leer.txt"));
    }
  }
}
#endif
