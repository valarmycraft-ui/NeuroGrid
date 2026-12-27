using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using Win32 = NeuroGrid.Core.Linux;
#endif

namespace NeuroGrid.Tests {
  public class RecycleTests : JobCase {
    /// <summary>What the bin of a test has in it, things and descriptions.</summary>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    string Binned() => List("bin");
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    string Binned() => (List("bin", "files") + " " + List("bin", "info")).Trim();
#endif

    [Test] public void Deletes_into_the_bin_and_brings_it_back() {
      at.Folder("q");
      Put("q\\a.txt");
      Put("b.txt", "alt");
      var jobs = MakeWithBin();
      var job = Good(jobs.Trash(new[] { At("q"), At("b.txt"), At("q", "a.txt") }));
      Assert.AreEqual(("bin ziel", 2, 2, 0L), (List(), job.TotalItems, job.DoneItems, job.TotalBytes));
      StringAssert.Contains("im Papierkorb", job.Message);
      Put("b.txt", "neu");
      Good(jobs.Undo());
      Assert.AreEqual(("q\\a.txt", "neu", "alt", ""), (Read("q", "a.txt"), Read("b.txt"), Read("b (2).txt"), Binned()));
    }

    [Test] public void Brings_back_a_file_whose_folder_is_gone() {
      at.Folder("q");
      Put("q\\a.txt");
      var jobs = MakeWithBin();
      Good(jobs.Trash(One(At("q", "a.txt"))));
      Directory.Delete(At("q"));
      Good(jobs.Undo());
      Assert.AreEqual("a.txt", List("q"));
    }

    [Test] public void Deletes_nothing_for_good() {
      File.WriteAllBytes(At("gross.bin"), new byte[600]);
      File.WriteAllBytes(At("auch.bin"), new byte[600]);
      Put("klein.txt");
      var paths = new[] { At("gross.bin"), At("auch.bin") };
      foreach (var bin in new[] { new FakeBin(At("bin")), new FakeBin(At("bin")) { Limit = 0 }, new FakeBin(At("bin")) { Broken = true, Limit = 5000 }, new FakeBin(At("bin")) { Ask = () => throw new TimeoutException("Registry") } }) {
        var jobs = Make(new JobTools { Bin = bin });
        StringAssert.DoesNotContain("Registry", Bad(jobs.Trash(paths)).Message);
        Assert.AreEqual(("auch.bin gross.bin klein.txt ziel", ""), (List().Replace("bin ziel", "ziel").Replace("auch.bin bin ", "auch.bin "), jobs.UndoLabel));
      }
      // What does not fit alone does not keep the others.
      var last = MakeWithBin(500);
      StringAssert.Contains("zu groß", Bad(last.Trash(new[] { At("klein.txt"), At("gross.bin") }), JobState.Partly).Message);
      Assert.IsTrue(Is("gross.bin") && !Is("klein.txt"));
    }

    [Test] public void Looks_ahead_whether_something_fits() {
      File.WriteAllBytes(At("gross.bin"), new byte[600]);
      File.WriteAllBytes(At("auch.bin"), new byte[600]);
      string Look(long limit, params string[] names) => string.Join(" ", Conflicts.CheckTrash(names.Select(name => At(name)), new FakeBin(At("bin")) { Limit = limit }, CancellationToken.None).Result.Select(found => found.Kind));
      Assert.AreEqual("", Look(2000, "gross.bin", "auch.bin"));
      Assert.AreEqual("TooLarge TooLarge", Look(1000, "gross.bin", "auch.bin"));
      Assert.AreEqual("TooLarge", Look(100, "gross.bin"));
      Assert.AreEqual("NoBin", Look(0, "gross.bin"));
      Assert.AreEqual("SourceMissing", Look(100, "fehlt"));
    }

    [Test] public void Can_be_stopped_between_two_things() {
      foreach (var name in new[] { "a", "b", "c" }) Put(name);
      Job job = null;
      var jobs = Make(new JobTools { Bin = new Stopping(new FakeBin(At("bin")), () => job.Cancel()) });
      job = jobs.Trash(new[] { At("a"), At("b"), At("c") });
      Bad(job, JobState.Cancelled);
      Assert.AreEqual("b bin c ziel", List());
      Good(jobs.Undo());
      Assert.AreEqual("a b bin c ziel", List());
    }

    sealed class Stopping : IBin {
      readonly IBin bin;
      readonly Action stop;
      public Stopping(IBin bin, Action stop) => (this.bin, this.stop) = (bin, stop);
      public long Capacity(string root) => bin.Capacity(root);
      public void Trash(IReadOnlyList<string> paths, Func<string, Fail> check, Func<bool> cancelled, Action<string, RecycledItem, Fail> done) => bin.Trash(paths, check, cancelled, (path, item, fail) => {
        done(path, item, fail);
        stop();
      });
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [Test] public void Does_not_delete_what_Windows_would_mistake_for_something_else() {
      Put("foo", "gemeint ist der andere");
      at.File("foo.");
      at.Folder("ordner.");
      at.File("ordner.\\x.txt");
      var bin = new FakeBin(At("bin")) { Limit = 1 << 30 };
      Bad(Make(new JobTools { Bin = bin }).Trash(new[] { At("foo."), At("ordner.", "x.txt") }));
      Assert.IsEmpty(bin.Asked);
      Assert.IsTrue(Is("foo"));
    }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    [Test] public void Deletes_exactly_what_was_meant_whatever_its_name() {
      // All of these are ordinary names here. Windows takes some of them for "foo", for a device or for a folder.
      var names = new[] { "foo.", "foo ", "Foo", "nul", "a\\b.txt", "c:d.txt", "zwei\nZeilen.txt", "%41.txt", "$Ix.txt", ".foo", new string('ä', 127) + "x" };
      Put("foo", "gemeint ist der andere");
      foreach (var name in names) File.WriteAllText(At(name), name);
      using var jobs = new Jobs(new JobTools { Home = At(".notes") });
      Assert.IsEmpty(Conflicts.CheckTrash(names.Select(name => At(name))).Result);
      Good(jobs.Trash(names.Select(name => At(name))));
      Assert.AreEqual((false, "gemeint ist der andere"), (names.Any(name => Is(name)), Read("foo")));
      Assert.AreEqual(names.OrderBy(name => name, StringComparer.Ordinal), LinuxTrash.List().Result.Where(item => Paths.IsInside(item.Original, at.Path)).Select(item => item.Name).OrderBy(name => name, StringComparer.Ordinal));
      Good(jobs.Undo());
      foreach (var name in names) Assert.AreEqual(name, Read(name));
    }
#endif

    [Test] public void Removes_copies_one_by_one_if_they_do_not_fit_into_the_bin() {
      File.WriteAllBytes(At("gross.bin"), new byte[2000]);
      Put("klein.txt");
      var jobs = MakeWithBin();
      Good(jobs.Copy(new[] { At("gross.bin"), At("klein.txt") }, Target));
      Good(jobs.Undo());
      Assert.AreEqual(("", "", 2), (List("ziel"), jobs.UndoLabel, Binned().Split(' ').Length));
    }

    [Test] public void An_undo_stays_if_Windows_does_not_answer() {
      Put("a.txt");
      var calls = 0;
      // The second time, Windows says that there is no bin. The copy is then removed directly.
      var jobs = Make(new JobTools { Bin = new FakeBin(At("bin")) { Ask = () => calls++ > 0 ? 0 : throw new TimeoutException() } });
      Good(jobs.Copy(One(At("a.txt")), Target));
      Bad(jobs.Undo());
      Good(jobs.Undo());
      Assert.AreEqual("", List("ziel"));
    }

    [Test] public void Restores_from_the_list_and_undoes_that() {
      Put("a.txt", "eins");
      var bin = new FakeBin(At("bin"));
      var jobs = Make(new JobTools { Bin = bin });
      Good(jobs.Trash(One(At("a.txt"))));
      File.WriteAllText(FakeBin.Info(bin.Folder, "waise.txt"), "Unsinn");
      File.WriteAllBytes(FakeBin.Info(bin.Folder, "ohne.txt"), FakeBin.Describe(At("ohne.txt"), 1, DateTime.UtcNow));
      var item = RecycleBin.ListFolder(bin.Folder).Single();
      Assert.AreEqual((At("a.txt"), "a.txt", false), (item.Original, item.Name, item.IsFolder));
      Put("a.txt", "zwei");
      Assert.AreEqual(At("a (2).txt"), Good(jobs.Restore(new[] { item })).Results.Single());
      Assert.AreEqual(("zwei", "eins"), (Read("a.txt"), Read("a (2).txt")));
      StringAssert.Contains("nicht mehr im Papierkorb", Bad(jobs.Restore(new[] { item })).Message);
      Good(jobs.Undo());
      Assert.IsFalse(Is("a (2).txt"));
      Assert.AreEqual(1, RecycleBin.ListFolder(bin.Folder).Count);
    }

    [Test] public void Does_not_restore_into_Windows() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var there = Environment.GetEnvironmentVariable("SystemRoot") + "\\neurogrid-test.txt";
      Directory.CreateDirectory(At("bin"));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      const string there = "/etc/neurogrid-test.txt";
      at.Folder("bin", "files");
      at.Folder("bin", "info");
#endif
      File.WriteAllText(FakeBin.Data(At("bin"), "x.txt"), "x");
      File.WriteAllBytes(FakeBin.Info(At("bin"), "x.txt"), FakeBin.Describe(there, 1, DateTime.UtcNow));
      Assert.AreEqual(there, RecycleBin.ListFolder(At("bin")).Single().Original);
      Bad(Make(new JobTools { Move = (from, to) => Assert.Fail("must not get here") }).Restore(RecycleBin.ListFolder(At("bin"))));
      Assert.IsTrue(File.Exists(FakeBin.Data(At("bin"), "x.txt")));
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [Test] public void Knows_how_much_fits_into_a_bin() {
      const long total = 1000L << 30;
      Assert.That(RecycleBin.CapacityFrom(true, total, 100, false), NUnit.Framework.Is.InRange(90L << 20, 100L << 20));
      Assert.Greater(RecycleBin.CapacityFrom(true, total, null, false), 0);
      Assert.AreEqual((0L, 0L, 0L), (RecycleBin.CapacityFrom(false, total, 100, false), RecycleBin.CapacityFrom(true, total, 100, true), RecycleBin.CapacityFrom(true, total, 0, false)));
      Assert.IsNull(RecycleBin.Parse(new byte[10]));
      Assert.IsNull(RecycleBin.Parse(FakeBin.Describe("..\\x", 1, DateTime.UtcNow)));
      Assert.IsNull(RecycleBin.Parse(FakeBin.Describe("C:\\", 1, DateTime.UtcNow)));
      var time = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
      var item = RecycleBin.Parse(FakeBin.Describe("C:\\ä\\b.txt", 77, time));
      Assert.AreEqual(("C:\\ä\\b.txt", 77L, time), (item.Original, item.Size, item.Deleted));
      Assert.IsNotEmpty(Win32.AccountId());
    }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    [Test] public void Knows_how_much_fits_into_a_bin() {
      // Things only get another path, which needs no space, however full the drive is.
      Assert.Greater(LinuxTrash.Real.Capacity(Linux.VolumeRoot(at.Path)), Linux.Space(at.Path).Total);
      LinuxTrash.TestDisableTrash = _ => true;
      try {
        Assert.AreEqual(0L, LinuxTrash.Real.Capacity(Linux.VolumeRoot(at.Path)));
      } finally {
        LinuxTrash.TestDisableTrash = null;
      }
      RecycledItem Parse(string path, string top = null) => LinuxTrash.Parse(System.Text.Encoding.ASCII.GetString(FakeBin.Describe(path, 1, time)), top);
      Assert.IsNull(LinuxTrash.Parse("Unsinn"));
      Assert.IsNull(LinuxTrash.Parse("Path=/a/b.txt\nDeletionDate=2020-01-02T03:04:05\n"), "without its heading");
      Assert.IsNull(Parse("../x"));
      Assert.IsNull(Parse("../x", "/mnt/stick"));
      Assert.IsNull(Parse("x"));
      Assert.IsNull(Parse("/"));
      var item = Parse("/ä/b.txt");
      Assert.AreEqual(("/ä/b.txt", time), (item.Original, item.Deleted));
      Assert.AreEqual("/mnt/stick/ä/b.txt", Parse("ä/b.txt", "/mnt/stick").Original);
    }
    static long Bytes(string text) => System.Text.Encoding.UTF8.GetByteCount(text);
    static readonly DateTime time = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
#endif

    /// <summary>With the real bin of Windows. Leaves nothing in it. On Linux, the test folder has a trash of its own.</summary>
    [Test] public void Uses_the_bin_of_Windows() {
      var root = Win32.VolumeRoot(at.Path);
      if (RecycleBin.Real.Capacity(root) < 1 << 20) Assert.Ignore("no recycle bin here");
      at.Folder("q", "innen");
      at.Folder("echt");
      Put("echt\\bleibt.txt");
      Put("q\\innen\\ä.txt");
      Put("seite.htm");
      at.Folder("seite-Dateien");
      Put("schutz.txt");
      File.SetAttributes(At("schutz.txt"), FileAttributes.ReadOnly);
      at.Junction(At("verweis"), At("echt"));
      Put("offen.txt");
      var jobs = new Jobs(new JobTools());
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      // Open files can be moved here. What stays is a folder that nobody may write to.
      File.Delete(At("offen.txt"));
      Linux.SetMode(at.Folder("offen.txt"), 0x16D /* 0555 */);
#endif
      try {
        Assert.IsEmpty(Conflicts.CheckTrash(new[] { At("q"), At("seite.htm") }).Result);
        Job job;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        using (new FileStream(At("offen.txt"), FileMode.Open, FileAccess.Read, FileShare.Read)) {
          job = End(jobs.Trash(new[] { At("q"), At("offen.txt"), At("seite.htm"), At("schutz.txt"), At("verweis") }));
        }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        job = End(jobs.Trash(new[] { At("q"), At("offen.txt"), At("seite.htm"), At("schutz.txt"), At("verweis") }));
#endif
        Assert.AreEqual(JobState.Partly, job.State, job.Message);
        StringAssert.Contains("offen.txt", job.Problems.Single());
        // A folder that only seems to belong to a web page stays, and so does what a link leads to.
        Assert.AreEqual(("echt offen.txt seite-Dateien ziel", "bleibt.txt"), (List(), List("echt")));
        var there = RecycleBin.List().Result.FindAll(item => Paths.IsInside(item.Original, at.Path));
        Assert.AreEqual(new[] { ("q", true), ("schutz.txt", false), ("seite.htm", false), ("verweis", true) }, there.Select(item => (item.Name, item.IsFolder)).OrderBy(item => item.Name));
        Assert.Less((DateTime.UtcNow - there[0].Deleted).Duration().TotalMinutes, 2);
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        Assert.AreEqual((Bytes("q\\innen\\ä.txt"), Bytes("seite.htm")), (there.Single(item => item.Name == "q").Size, there.Single(item => item.Name == "seite.htm").Size));
#endif
        Good(jobs.Undo());
        Assert.AreEqual(("q\\innen\\ä.txt", "seite.htm", true), (Read("q", "innen", "ä.txt"), Read("seite.htm"), IsLink(At("verweis"))));
        Assert.IsFalse(RecycleBin.List().Result.Exists(item => Paths.IsInside(item.Original, at.Path)), "nothing stays in the bin");
      } finally {
        Clean();
        jobs.Dispose();
      }
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    /// <summary>With the real bin of Windows, which gives misleading reasons for these or none at all.</summary>
    [Test] public void Tells_which_name_Windows_cannot_move_to_the_bin() {
      if (RecycleBin.Real.Capacity(Win32.VolumeRoot(at.Path)) < 1 << 20) Assert.Ignore("no recycle bin here");
      foreach (var folder in new[] { "a", "b", "gut" }) at.Folder(folder);
      at.File("a\\punkt.");
      at.File("b\\nul");
      at.File("nul");
      Put("gut\\x.txt");
      using var jobs = new Jobs(new JobTools());
      try {
        var job = Bad(jobs.Trash(new[] { At("a"), At("b"), At("gut"), At("nul") }), JobState.Partly);
        Assert.AreEqual("a b nul ziel", List());
        Assert.AreEqual(3, job.Problems.Count, job.Message);
        foreach (var (problem, name) in job.Problems.OrderBy(text => text).Zip(new[] { "punkt.", "nul", "nul" }, (text, name) => (text, name))) {
          StringAssert.Contains(name, problem);
          StringAssert.Contains("Benenne", problem);
        }
      } finally {
        Clean();
      }
    }

    /// <summary>Windows gives up all of an order because of it, without a word.</summary>
    [Test] public void A_name_Windows_cannot_handle_does_not_keep_the_others_from_the_bin() {
      if (RecycleBin.Real.Capacity(Win32.VolumeRoot(at.Path)) < 1 << 20) Assert.Ignore("no recycle bin here");
      at.Folder("a", "nul ");
      foreach (var name in new[] { "b.txt", "c.txt", "d.txt" }) Put(name);
      using var jobs = new Jobs(new JobTools());
      try {
        var job = Bad(jobs.Trash(new[] { At("b.txt"), At("a"), At("c.txt"), At("d.txt") }), JobState.Partly);
        Assert.AreEqual("a ziel", List());
        StringAssert.Contains("„nul “", job.Problems.Single());
        Good(jobs.Undo());
        Assert.AreEqual("a b.txt c.txt d.txt ziel", List());
      } finally {
        Clean();
      }
    }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    [Test] public void Something_that_cannot_go_does_not_keep_the_others_from_the_bin() {
      Put("a\\x.txt");
      foreach (var name in new[] { "b.txt", "c.txt", "d.txt" }) Put(name);
      Linux.SetMode(At("a"), 0x16D /* 0555 */);
      using var jobs = new Jobs(new JobTools { Home = At(".notes") });
      var job = Bad(jobs.Trash(new[] { At("b.txt"), At("a"), At("c.txt"), At("d.txt") }), JobState.Partly);
      Assert.AreEqual(".notes a ziel", List());
      StringAssert.Contains("„a“", job.Problems.Single());
      Assert.AreEqual(3, LinuxTrash.List().Result.Count(item => Paths.IsInside(item.Original, at.Path)), "no description stays behind for what did not go");
      Good(jobs.Undo());
      Assert.AreEqual(".notes a b.txt c.txt d.txt ziel", List());
    }

    [Test] public void Links_go_and_come_back_as_they_are_and_not_what_they_lead_to() {
      Put("echt\\bleibt.txt");
      Linux.CreateSymlink(At("ordner"), "echt");
      Linux.CreateSymlink(At("datei"), "echt/bleibt.txt");
      Linux.CreateSymlink(At("kaputt"), "../gibt es nicht");
      using var jobs = new Jobs(new JobTools { Home = At(".notes") });
      Good(jobs.Trash(new[] { At("ordner"), At("datei"), At("kaputt") }));
      Assert.AreEqual(("echt ziel", "echt\\bleibt.txt"), (List(), Read("echt", "bleibt.txt")));
      var there = LinuxTrash.List().Result.Where(item => Paths.IsInside(item.Original, at.Path)).Select(item => (item.Name, item.IsFolder)).OrderBy(item => item.Name);
      Assert.AreEqual(new[] { ("datei", false), ("kaputt", false), ("ordner", true) }, there, "a relative link is looked at from where it was");
      Good(jobs.Undo());
      Assert.AreEqual(("echt", "echt/bleibt.txt", "../gibt es nicht"), (Linux.ReadLink(At("ordner")).Written, Linux.ReadLink(At("datei")).Written, Linux.ReadLink(At("kaputt")).Written));
    }

    [Test] public void A_long_name_gets_a_shorter_one_in_the_bin_even_twice() {
      var name = new string('ü', 123) + "\U0001F600.jpeg";
      Assert.AreEqual(255, Linux.ByteLength(name));
      using var jobs = new Jobs(new JobTools { Home = At(".notes") });
      foreach (var text in new[] { "eins", "zwei" }) {
        Put(name, text);
        Good(jobs.Trash(One(At(name))));
      }
      Assert.AreEqual(new[] { name, name }, LinuxTrash.List().Result.Where(item => Paths.IsInside(item.Original, at.Path)).Select(item => item.Name));
      Good(jobs.Undo());
      Assert.AreEqual("zwei", Read(name));
    }

    /// <summary>As on a stick: paths are given from its top there.</summary>
    [Test] public void Brings_things_back_from_the_bin_of_another_drive() {
      foreach (var shared in new[] { false, true }) {
        var top = at.Folder(shared ? "gemeinsam" : "stick");
        if (shared) Assert.AreEqual(0, Chmod(at.Folder("gemeinsam", ".Trash"), 0x3FF /* 1777 */));
        var file = Paths.Join(at.Folder(shared ? "gemeinsam" : "stick", "ä b"), "x.txt");
        File.WriteAllText(file, "x");
        var home = LinuxTrash.TestHomeTrash;
        LinuxTrash.TestHomeTrash = At("gibt es nicht", "Trash");
        LinuxTrash.TestTopDir = _ => top;
        try {
          var bin = shared ? Paths.Join(top, ".Trash/" + Linux.AccountIdNum) : Paths.Join(top, ".Trash-" + Linux.AccountIdNum);
          using var jobs = new Jobs(new JobTools { Home = At(".notes") });
          Good(jobs.Trash(One(file)));
          Assert.IsFalse(File.Exists(file));
          StringAssert.Contains("Path=%C3%A4%20b/x.txt\n", File.ReadAllText(Paths.Join(bin, "info/x.txt.trashinfo")));
          Good(jobs.Undo());
          Assert.AreEqual("x", File.ReadAllText(file));
          // The same from the list.
          Good(jobs.Trash(One(file)));
          Good(jobs.Restore(RecycleBin.ListFolder(bin)));
          Assert.AreEqual("x", File.ReadAllText(file));
          Assert.IsEmpty(Directory.GetFileSystemEntries(Paths.Join(bin, "info")));
        } finally {
          LinuxTrash.TestTopDir = null;
          LinuxTrash.TestHomeTrash = home;
        }
      }
    }
    [System.Runtime.InteropServices.DllImport("libc.so.6", EntryPoint = "chmod")] static extern int Chmod(string path, uint mode);

    [Test]
    public void Deletes_into_freedesktop_trash_and_restores() {
      var file = at.File("trash-me.txt", "keep-content");
      using var jobs = new Jobs(new JobTools { Home = At(".notes"), Bin = LinuxTrash.Real });
      var job = Good(jobs.Trash(One(file)));
      Assert.IsFalse(File.Exists(file));
      StringAssert.Contains("Papierkorb", job.Message);

      var listed = LinuxTrash.List().Result;
      var item = listed.Single(i => i.Original == file);
      Assert.AreEqual("trash-me.txt", item.Name);
      Assert.IsFalse(item.IsFolder);
      Assert.IsTrue(File.Exists(item.Info));
      Assert.IsTrue(File.Exists(item.Data));

      // Conflict at original location -> restore chooses free name without overwriting.
      File.WriteAllText(file, "new-content");
      var restore = Good(jobs.Restore(new[] { item }));
      Assert.AreEqual("new-content", File.ReadAllText(file));
      Assert.AreEqual("keep-content", File.ReadAllText(restore.Results.Single()));
    }

    [Test]
    public void Encodes_and_decodes_trash_paths_with_spaces_and_umlauts() {
      var orig = "/home/user/Büro Dateien/ä ö ü.txt";
      var enc = LinuxTrash.EncodeTrashPath(orig);
      StringAssert.DoesNotContain(" ", enc);
      Assert.AreEqual(orig, LinuxTrash.DecodeTrashPath(enc));
    }

    [Test]
    public void Does_not_use_symlink_trash_or_non_sticky_shared_trash() {
      var mountRoot = at.Folder("mount");
      var sharedTrash = at.Folder("mount", ".Trash");
      // Without sticky bit -> must fall back to .Trash-$uid!
      Linux.SetMode(sharedTrash, 0x1FF /* 0777, no sticky */);
      var prev = LinuxTrash.TestTopDir;
      var prevHome = LinuxTrash.TestHomeTrash;
      LinuxTrash.TestTopDir = _ => mountRoot;
      LinuxTrash.TestHomeTrash = at.At("other-device-home-trash");
      try {
        var resolved = LinuxTrash.FindOrPrepareTrash(Path.Combine(mountRoot, "file.txt"), false, out var relBase, out var isHome);
        Assert.AreEqual(mountRoot, relBase);
        StringAssert.EndsWith(".Trash-" + Linux.AccountIdNum, resolved);
      } finally {
        LinuxTrash.TestTopDir = prev;
        LinuxTrash.TestHomeTrash = prevHome;
      }
    }

    [Test]
    public void Deletes_nothing_when_trash_unavailable() {
      var file = at.File("stay.txt", "safe");
      var prev = LinuxTrash.TestDisableTrash;
      LinuxTrash.TestDisableTrash = _ => true;
      try {
        var jobs = Make(new JobTools { Bin = LinuxTrash.Real });
        Bad(jobs.Trash(One(file)));
        Assert.AreEqual("safe", File.ReadAllText(file));
      } finally {
        LinuxTrash.TestDisableTrash = prev;
      }
    }
#endif

    /// <summary>Only what comes from this test.</summary>
    void Clean() {
      foreach (var item in RecycleBin.List().Result.FindAll(item => Paths.IsInside(item.Original, at.Path))) {
        Remove(item.Data);
        Win32.Delete(item.Info, _ => true);
      }
    }
  }
}
