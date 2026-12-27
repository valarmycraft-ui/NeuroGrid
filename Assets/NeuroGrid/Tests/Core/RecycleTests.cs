#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class RecycleTests : JobCase {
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
      Assert.AreEqual(("q\\a.txt", "neu", "alt", ""), (Read("q", "a.txt"), Read("b.txt"), Read("b (2).txt"), List("bin")));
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

    [Test] public void Removes_copies_one_by_one_if_they_do_not_fit_into_the_bin() {
      File.WriteAllBytes(At("gross.bin"), new byte[2000]);
      Put("klein.txt");
      var jobs = MakeWithBin();
      Good(jobs.Copy(new[] { At("gross.bin"), At("klein.txt") }, Target));
      Good(jobs.Undo());
      Assert.AreEqual(("", "", 2), (List("ziel"), jobs.UndoLabel, Directory.GetFiles(At("bin")).Length));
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
      File.WriteAllText(At("bin", "$Iwaise.txt"), "Unsinn");
      File.WriteAllBytes(At("bin", "$Iohne.txt"), FakeBin.Describe(At("ohne.txt"), 1, DateTime.UtcNow));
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
      Directory.CreateDirectory(At("bin"));
      File.WriteAllText(At("bin", "$Rx.txt"), "x");
      File.WriteAllBytes(At("bin", "$Ix.txt"), FakeBin.Describe(Environment.GetEnvironmentVariable("SystemRoot") + "\\neurogrid-test.txt", 1, DateTime.UtcNow));
      Bad(Make(new JobTools { Move = (from, to) => Assert.Fail("must not get here") }).Restore(RecycleBin.ListFolder(At("bin"))));
    }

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

    /// <summary>With the real bin of Windows. Leaves nothing in it.</summary>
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
      try {
        Assert.IsEmpty(Conflicts.CheckTrash(new[] { At("q"), At("seite.htm") }).Result);
        Job job;
        using (new FileStream(At("offen.txt"), FileMode.Open, FileAccess.Read, FileShare.Read)) {
          job = End(jobs.Trash(new[] { At("q"), At("offen.txt"), At("seite.htm"), At("schutz.txt"), At("verweis") }));
        }
        Assert.AreEqual(JobState.Partly, job.State, job.Message);
        StringAssert.Contains("offen.txt", job.Problems.Single());
        // A folder that only seems to belong to a web page stays, and so does what a link leads to.
        Assert.AreEqual(("echt offen.txt seite-Dateien ziel", "bleibt.txt"), (List(), List("echt")));
        var there = RecycleBin.List().Result.FindAll(item => Paths.IsInside(item.Original, at.Path));
        Assert.AreEqual(new[] { ("q", true), ("schutz.txt", false), ("seite.htm", false), ("verweis", true) }, there.Select(item => (item.Name, item.IsFolder)).OrderBy(item => item.Name));
        Assert.Less((DateTime.UtcNow - there[0].Deleted).Duration().TotalMinutes, 2);
        Good(jobs.Undo());
        Assert.AreEqual(("q\\innen\\ä.txt", "seite.htm", true), (Read("q", "innen", "ä.txt"), Read("seite.htm"), IsLink(At("verweis"))));
        Assert.IsFalse(RecycleBin.List().Result.Exists(item => Paths.IsInside(item.Original, at.Path)), "nothing stays in the bin");
      } finally {
        Clean();
        jobs.Dispose();
      }
    }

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

    /// <summary>Only what comes from this test.</summary>
    void Clean() {
      foreach (var item in RecycleBin.List().Result.FindAll(item => Paths.IsInside(item.Original, at.Path))) {
        Remove(item.Data);
        Win32.Delete(item.Info, _ => true);
      }
    }
  }
}
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.IO;
using System.Linq;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class RecycleTests : JobCase {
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
  }
}
#endif
