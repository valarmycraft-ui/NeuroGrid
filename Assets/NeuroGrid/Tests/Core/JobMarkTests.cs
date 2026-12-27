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
  /// <summary>What happens to files that others change between the question and the answer, or while a job runs.</summary>
  public class JobMarkTests : JobCase {
    /// <summary>To another drive. `meanwhile` comes after the last file was copied and before anything is removed.</summary>
    Jobs Far(string last, Action meanwhile) => Make(new JobTools { Move = OtherDrive, Copy = (from, to, progress) => {
      Win32.CopyFile(from, to, progress);
      if (from.EndsWith(last)) meanwhile();
    } });

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    static DateTime TimeOf(string path) => File.GetLastWriteTimeUtc(path);
    static void SetTime(string path, DateTime time) => File.SetLastWriteTimeUtc(path, time);
    static void SecondName(string path, string of) => TestFolder.Run("cmd.exe", $"/d /c mklink /H \"{path}\" \"{of}\"");
    List<RecycledItem> InBin() => RecycleBin.ListFolder(At("bin"));
    static void TouchAttributes(string path) => File.SetAttributes(path, FileAttributes.Hidden);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    // The tests are shared with Windows and separate folders with a backslash.
    new string At(params string[] names) => at.At(string.Join("\\", names).Split('\\'));
    new string Read(params string[] names) => File.ReadAllText(At(names));
    new bool Is(params string[] names) => Linux.Exists(At(names));

    /// <summary>Runs before the folder is removed. What is deleted then would be noted there again.</summary>
    [TearDown] public void Forget_the_notes() => TempNotes.notesHome = null;

    // To the nanosecond. Mono's File rounds, and then the time alone would give a change away.
    static long TimeOf(string path) => Linux.Look(path).Modified;
    static void SetTime(string path, long time) {
      Linux.SetTimes(path, 0, time);
      Assert.AreEqual(time, TimeOf(path), "the old time");
    }
    static void SecondName(string path, string of) => TestFolder.Run("ln", $"\"{of}\" \"{path}\"");
    List<RecycledItem> InBin() => LinuxTrash.ListFolder(At("bin"), null);
    static void TouchAttributes(string path) => Linux.SetMode(path, 0x180 /* 0600 */);
#endif

    static IReadOnlyList<Mark> Marks(params string[] paths) => Jobs.Remember(paths).Result;

    /// <summary>Other content of the same length, with the old time.</summary>
    void Swap(string name, string text) {
      var time = TimeOf(At(name));
      Put(name, text);
      SetTime(At(name), time);
    }

    // Moving to another drive removes the originals for good.

    [Test] public void Moving_keeps_an_original_that_was_changed_with_its_old_time() {
      at.Folder("q");
      Put("q\\a.txt", "alt");
      Put("q\\b.txt", "b");
      StringAssert.Contains("geändert", Bad(Far("b.txt", () => Swap("q\\a.txt", "neu")).Move(One(At("q")), Target)).Message);
      Assert.AreEqual(("neu", "a.txt b.txt", ""), (Read("q", "a.txt"), List("q"), List("ziel")));
    }

    [Test] public void Moving_keeps_another_file_with_the_same_size_and_time() {
      at.Folder("q");
      Put("q\\a.txt", "AAAA");
      Put("q\\b.txt", "b");
      Put("andere", "BBBB");
      SetTime(At("andere"), TimeOf(At("q", "a.txt")));
      Bad(Far("b.txt", () => {
        File.Delete(At("q", "a.txt"));
        File.Move(At("andere"), At("q", "a.txt"));
      }).Move(One(At("q")), Target));
      Assert.AreEqual(("BBBB", ""), (Read("q", "a.txt"), List("ziel")));
    }

    [Test] public void Moving_goes_on_if_only_something_unimportant_was_touched() {
      Put("a.txt");
      Put("b.txt");
      SecondName(At("c.txt"), At("b.txt"));
      // Attributes do not matter, and two names of one file are both removed.
      at.Folder("q");
      foreach (var name in new[] { "a.txt", "b.txt", "c.txt" }) File.Move(At(name), At("q", name));
      Good(Far("c.txt", () => TouchAttributes(At("q", "a.txt"))).Move(One(At("q")), Target));
      Assert.AreEqual(("ziel", "a.txt b.txt c.txt"), (List(), List("ziel", "q")));
    }

    [Test] public void Moving_removes_nothing_through_a_link_that_was_put_in_the_way() {
      foreach (var late in new[] { false, true }) {
        at.Folder("q", "inn");
        at.Folder("sicherung");
        Put("q\\inn\\a.txt", "x");
        Win32.CopyFile(At("q", "inn", "a.txt"), At("sicherung", "a.txt"), _ => true);
        void Swap() {
          Directory.Move(At("q", "inn"), At("weg"));
          at.Junction(At("q", "inn"), At("sicherung"));
        }
        if (late) {
          // Right before the originals are removed.
          var tree = Transfer.Collect(At("q"), new Quiet());
          Transfer.CopyTree(tree, At("ziel", "q"), At("ziel", "q"), new Transfer.Copying { Flow = new Quiet(), Strict = true });
          Assert.IsTrue(Transfer.OriginalsUnchanged(tree, new Quiet()));
          Swap();
          Assert.Greater(Transfer.RemoveOriginals(tree, new Quiet()).Left, 0);
        } else {
          Bad(Far("a.txt", Swap).Move(One(At("q")), Target));
        }
        Assert.AreEqual(("a.txt", "a.txt"), (List("sicherung"), List("weg")));
        foreach (var name in new[] { "q\\inn", "q", "sicherung", "weg" }) Remove(At(name));
      }
    }

    [Test] public void Moving_keeps_a_folder_with_data_that_was_attached_late() {
      at.Folder("q");
      Put("q\\a.txt");
      Attach(At("q"), "notiz", "alt");
      Bad(Far("a.txt", () => Attach(At("q"), "notiz", "neu")).Move(One(At("q")), Target));
      Assert.AreEqual(("neu", "a.txt", ""), (Attached(At("q"), "notiz"), List("q"), List("ziel")));
      Good(Make(new JobTools { Move = OtherDrive }).Move(One(At("q")), Target));
      Assert.AreEqual(("neu", "ziel"), (Attached(At("ziel", "q"), "notiz"), List()));
    }

    [Test] public void Moving_keeps_a_file_with_attached_data_that_was_changed_with_the_old_time() {
      // While the file itself is copied, and after that.
      foreach (var last in new[] { "a.txt", "b.txt" }) {
        at.Folder("q");
        Put("q\\a.txt");
        Put("q\\b.txt");
        Attach(At("q", "a.txt"), "notiz", "alt!");
        Bad(Far(last, () => AttachUnseen("q\\a.txt", "neu!")).Move(One(At("q")), Target));
        Assert.AreEqual(("neu!", "a.txt b.txt", ""), (Attached(At("q", "a.txt"), "notiz"), List("q"), List("ziel")));
        Remove(At("q"));
      }
    }

    /// <summary>Other data of the same length, with the old time.</summary>
    void AttachUnseen(string name, string text) {
      var facts = Win32.Look(At(name));
      Attach(At(name), "notiz", text);
      Win32.SetTimes(At(name), 0, facts.Modified);
    }

    /// <summary>FAT32, exFAT and many servers keep neither numbers of files nor the time of the last change of any kind. Then only comparing can tell.</summary>
    [Test] public void Moving_keeps_what_was_changed_on_drives_that_note_nothing_about_it() {
      var changes = new (string What, Action Do, Func<string> Now)[] {
        ("content", () => Swap("q\\a.txt", "neu!"), () => Read("q", "a.txt")),
        ("attached to a file", () => AttachUnseen("q\\a.txt", "neu!"), () => Attached(At("q", "a.txt"), "notiz")),
        ("attached to a folder", () => AttachUnseen("q", "neu!"), () => Attached(At("q"), "notiz")),
        ("another file", () => {
          var time = TimeOf(At("q", "a.txt"));
          File.Delete(At("q", "a.txt"));
          Put("q\\a.txt", "neu!");
          Attach(At("q", "a.txt"), "notiz", "alt!");
          SetTime(At("q", "a.txt"), time);
        }, () => Read("q", "a.txt")),
      };
      // The second kind has the time of the last writing in its place.
      foreach (var changed in new Func<FileFacts, long>[] { _ => 0, facts => facts.Modified }) {
        foreach (var (what, change, now) in changes) {
          foreach (var late in new[] { false, true }) {
            at.Folder("q");
            Put("q\\a.txt", "alt!");
            Put("q\\b.txt");
            Attach(At("q", "a.txt"), "notiz", "alt!");
            Attach(At("q"), "notiz", "alt!");
            Win32.Poorer = facts => {
              (facts.Id, facts.Changed) = (default, changed(facts));
              return facts;
            };
            try {
              var tree = Transfer.Collect(At("q"), new Quiet());
              Transfer.CopyTree(tree, At("ziel", "q"), At("ziel", "q"), new Transfer.Copying { Flow = new Quiet(), Strict = true });
              // This test runs on a drive that does note it.
              tree.NotesChanges = false;
              if (!late) change();
              var seemsSame = Transfer.OriginalsUnchanged(tree, new Quiet());
              if (late) change();
              if (seemsSame) Assert.IsTrue(Transfer.RemoveOriginals(tree, new Quiet()).Changed, what);
              Assert.AreEqual("neu!", now(), what);
            } finally {
              Win32.Poorer = null;
            }
            foreach (var name in new[] { "q", "ziel\\q" }) Remove(At(name));
          }
        }
      }
    }

    /// <summary>Does something at the n-th time it is asked whether to stop, which is while files are being compared.</summary>
    sealed class Meddler : IFlow {
      public int At;
      public Action Do;
      public bool Cancelled {
        get {
          if (At-- == 0) Do();
          return false;
        }
      }
      public void Bytes(long more) { }
      void IFlow.At(string name) { }
      public void Step() { }
    }

    [Test] public void Nothing_is_lost_that_is_attached_while_a_file_is_being_compared() {
      foreach (var original in new[] { true, false }) {
        var meddled = 0;
        for (var when = 0; when < 12; when++) {
          at.Folder("q");
          Put("q\\a.txt", "alt!");
          Attach(At("q", "a.txt"), "notiz", "alt!");
          Win32.Poorer = facts => {
            (facts.Id, facts.Changed) = (default, 0);
            return facts;
          };
          var name = original ? At("q", "a.txt") : At("ziel", "q", "a.txt");
          var did = false;
          var flow = new Meddler { At = when, Do = () => {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (!File.Exists(name)) return;
            did = true;
            var time = Win32.Look(name).Modified;
            // Only who lets others delete the file gets in now.
            using (var stream = Win32.CreateStream(name, "zweite", 7)) stream.Write(new[] { (byte)'n', (byte)'e', (byte)'u', (byte)'!' }, 0, 4);
            Win32.SetTimes(name, 0, time);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
            // While it is compared, the file has another name. Only who had it open before, or finds that name, gets in now.
            var folder = Path.GetDirectoryName(name);
            if (!Directory.Exists(folder)) return;
            var now = File.Exists(name) ? name : Directory.GetFiles(folder).SingleOrDefault(path => Linux.IsPendingDeleteName(Path.GetFileName(path).AsSpan()));
            if (now == null) return;
            did = true;
            var time = Linux.Look(now).Modified;
            Attach(now, "zweite", "neu!");
            Linux.SetTimes(now, 0, time);
#endif
          } };
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
          // One more moment: it has just got its other name.
          Linux.TestAfterDeleteRename = (_, _) => Assert.IsFalse(flow.Cancelled);
#endif
          try {
            var tree = Transfer.Collect(At("q"), new Quiet());
            Transfer.CopyTree(tree, At("ziel", "q"), At("ziel", "q"), new Transfer.Copying { Flow = new Quiet(), Strict = true });
            tree.NotesChanges = false;
            if (original) Transfer.RemoveOriginals(tree, flow);
            else Transfer.RemoveCopy(tree, flow);
          } finally {
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
            Linux.TestAfterDeleteRename = null;
#endif
            Win32.Poorer = null;
          }
          if (did) {
            meddled++;
            Assert.IsTrue(File.Exists(name), $"lost: {original} {when}");
            Assert.AreEqual("neu!", Attached(name, "zweite"), $"{original} {when}");
          }
          foreach (var left in new[] { "q", "ziel\\q" }) if (Directory.Exists(At(left))) Remove(At(left));
        }
        Assert.Greater(meddled, 2);
      }
    }

    [Test] public void Moves_from_drives_that_note_nothing_and_says_what_was_changed_there() {
      Win32.Poorer = facts => {
        (facts.Id, facts.Changed) = (default, 0);
        return facts;
      };
      try {
        at.Folder("q", "innen");
        Put("q\\innen\\a.txt");
        Put("q\\b.txt", "alt");
        Attach(At("q", "b.txt"), "notiz", "x");
        Good(Make(new JobTools { Move = OtherDrive }).Move(One(At("q")), Target));
        Assert.AreEqual(("ziel", "b.txt innen", "x"), (List(), List("ziel", "q"), Attached(At("ziel", "q", "b.txt"), "notiz")));
        Put("c.txt", "alt");
        var job = Bad(Far("c.txt", () => Swap("c.txt", "neu")).Move(One(At("c.txt")), Target), JobState.Partly);
        StringAssert.Contains("geändert", job.Message);
        Assert.AreEqual("neu", Read("c.txt"));
      } finally {
        Win32.Poorer = null;
      }
    }

    [Test] public void Removing_a_copy_for_good_keeps_what_was_attached_to_it() {
      foreach (var place in new[] { "q", "q\\a.txt" }) {
        at.Folder("q");
        Put("q\\a.txt");
        Attach(At(place), "notiz", "alt!");
        var jobs = Make();
        Good(jobs.Copy(One(At("q")), Target));
        AttachUnseen("ziel\\" + place, "neu!");
        Bad(jobs.Undo());
        Assert.AreEqual("neu!", Attached(At("ziel", place), "notiz"));
        foreach (var name in new[] { "q", "ziel\\q" }) Remove(At(name));
      }
    }

    // The question and the answer

    [Test] public void Deletes_only_what_the_user_was_asked_about() {
      foreach (var name in new[] { "plan.txt", "ordner.txt", "gut.txt", "neu.txt" }) Put(name);
      var seen = Marks(At("plan.txt"), At("gut.txt"), At("ordner.txt"), At("fehlt"));
      Assert.AreEqual(3, seen.Count);
      File.Move(At("plan.txt"), At("plan-alt.txt"));
      Put("plan.txt");
      var bin = new FakeBin(At("bin"));
      // The last one changes only when it is almost gone.
      bin.Before = path => {
        if (path == At("ordner.txt")) Put("ordner.txt", "anders");
      };
      var job = Bad(Make(new JobTools { Bin = bin }).Trash(new[] { At("plan.txt"), At("gut.txt"), At("ordner.txt"), At("neu.txt") }, seen), JobState.Partly);
      Assert.AreEqual("bin neu.txt ordner.txt plan-alt.txt plan.txt ziel", List());
      Assert.AreEqual(3, job.Problems.Count);
      Assert.IsTrue(job.Problems.All(text => text.Contains("seit der Frage geändert")), job.Message);
    }

    [Test] public void Undoing_a_copy_leaves_work_in_it_alone_until_the_user_agrees() {
      at.Folder("q", "innen");
      Put("q\\brief.txt");
      Put("q\\innen\\x.txt");
      Put("q\\y.txt");
      Put("b.txt");
      var jobs = MakeWithBin();
      Good(jobs.Copy(new[] { At("q"), At("b.txt") }, Target));
      var before = jobs.LookAtUndo().Result;
      Assert.AreEqual((JobKind.Copy, Target, false, 0, jobs.UndoStep, jobs.UndoLabel), (before.Kind, before.Folder, before.Touched, before.MissingCount, before.Step, before.Label));

      Put("ziel\\q\\brief.txt", "bearbeitet");
      Put("ziel\\q\\innen\\neu.txt");
      File.Delete(At("ziel", "q", "y.txt"));
      var now = jobs.LookAtUndo().Result;
      Assert.AreEqual((true, false, 1), (now.Touched, now.Unclear, now.MissingCount));
      Assert.AreEqual((At("ziel", "q", "brief.txt"), At("ziel", "q", "innen", "neu.txt")), (now.Changed.Single(), now.Added.Single()));

      // Without a word about it, only what is as it was made goes.
      var job = Bad(jobs.Undo(), JobState.Partly);
      Assert.AreEqual(("q", "brief.txt innen"), (List("ziel"), List("ziel", "q")));
      StringAssert.Contains("wurde seitdem geändert und bleibt da", job.Message);
      // The rest can still go, as long as there is something of it.
      Assert.AreEqual((now.Step, 1, 1), (jobs.UndoStep, jobs.LookAtUndo().Result.ChangedCount, jobs.LookAtUndo().Result.AddedCount));
      Good(jobs.Undo(now.Step, true));
      Assert.AreEqual(("", 0), (List("ziel"), jobs.UndoStep));

      Good(jobs.Copy(One(At("q")), at.Path));
      Put("q (2)\\brief.txt", "bearbeitet");
      Assert.IsNull(jobs.Undo(jobs.UndoStep - 1, true), "another step");
      Good(jobs.Undo(jobs.LookAtUndo().Result.Step, true));
      Assert.IsFalse(Is("q (2)"));
      Assert.IsTrue(Directory.GetFiles(At("bin"), "brief.txt", SearchOption.AllDirectories).Any(path => File.ReadAllText(path) == "bearbeitet"));
      Assert.IsNull(jobs.LookAtUndo().Result);
    }

    [Test] public void What_was_kept_twice_gives_way_to_older_steps_and_can_still_be_undone() {
      foreach (var name in new[] { "alt.txt", "a.txt" }) Put(name);
      var jobs = MakeWithBin();
      Good(jobs.Copy(One(At("alt.txt")), Target));
      Good(jobs.Copy(One(At("a.txt")), Target));
      Put("ziel\\a.txt", "bearbeitet");
      var step = jobs.UndoStep;
      Bad(jobs.Undo());
      Assert.AreEqual(step, jobs.UndoStep);
      Bad(jobs.Undo());
      StringAssert.Contains("alt.txt", jobs.UndoLabel);
      Good(jobs.Undo());
      Assert.AreEqual("a.txt", List("ziel"));
      Bad(jobs.Undo());
      Good(jobs.Undo(jobs.UndoStep, true));
      Assert.AreEqual(("", 0), (List("ziel"), jobs.UndoStep));

      // Nothing is left to be undone.
      Good(jobs.Copy(One(At("a.txt")), Target));
      Put("ziel\\a.txt", "bearbeitet");
      Bad(jobs.Undo());
      File.Delete(At("ziel", "a.txt"));
      Bad(jobs.Undo());
      Assert.AreEqual(0, jobs.UndoStep);
    }

    [Test] public void Undoing_archives_and_restored_things_looks_for_changes_as_well() {
      at.Folder("q");
      Put("q\\a.txt");
      var jobs = MakeWithBin(1 << 20);
      Good(jobs.Zip(One(At("q")), Target, "p"));
      Assert.IsFalse(jobs.LookAtUndo().Result.Touched);
      File.AppendAllText(At("ziel", "p.zip"), "mehr");
      Assert.AreEqual((JobKind.Zip, 1), (jobs.LookAtUndo().Result.Kind, jobs.LookAtUndo().Result.ChangedCount));
      Bad(jobs.Undo());
      Assert.IsTrue(Is("ziel", "p.zip"));

      File.Delete(At("ziel", "p.zip"));
      Good(jobs.Zip(One(At("q")), Target, "p"));
      Good(jobs.Unzip(At("ziel", "p.zip"), Target));
      Assert.IsFalse(jobs.LookAtUndo().Result.Touched);
      Put("ziel\\p\\q\\neu.txt");
      Assert.AreEqual((JobKind.Unzip, 1), (jobs.LookAtUndo().Result.Kind, jobs.LookAtUndo().Result.AddedCount));
      Bad(jobs.Undo());

      Good(jobs.Trash(One(At("q"))));
      Assert.AreEqual((JobKind.Trash, at.Path), (jobs.LookAtUndo().Result.Kind, jobs.LookAtUndo().Result.Folder));
      Good(jobs.Restore(InBin()));
      Assert.IsFalse(jobs.LookAtUndo().Result.Touched);
      Put("q\\a.txt", "weiter");
      Assert.AreEqual((JobKind.Restore, 1), (jobs.LookAtUndo().Result.Kind, jobs.LookAtUndo().Result.ChangedCount));
      Bad(jobs.Undo());
      Assert.AreEqual("weiter", Read("q", "a.txt"));
    }

    [Test] public void Steps_with_the_same_name_can_be_told_apart() {
      at.Folder("a");
      at.Folder("b");
      Put("a\\x.txt");
      Put("b\\x.txt");
      var jobs = MakeWithBin();
      Assert.AreEqual(0, jobs.UndoStep);
      Good(jobs.Trash(One(At("a", "x.txt"))));
      var (step, label) = (jobs.UndoStep, jobs.UndoLabel);
      Good(jobs.Trash(One(At("b", "x.txt"))));
      Assert.AreEqual(("„x.txt“ aus „a“ gelöscht", "„x.txt“ aus „b“ gelöscht"), (label, jobs.UndoLabel));
      Assert.IsNull(jobs.Undo(step));
      Good(jobs.Undo(jobs.UndoStep));
      Assert.AreEqual(("", "x.txt", step), (List("a"), List("b"), jobs.UndoStep));
    }

    // Names that only look alike

    [Test] public void Two_files_whose_names_look_alike_are_both_handled() {
      at.Folder("linux");
      var pairs = new List<(string, string)> { ("5 \u00b5m.txt", "5 \u03bcm.txt") };
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      try {
        TestFolder.Run("fsutil.exe", $"file setCaseSensitiveInfo \"{At("linux")}\" enable");
        pairs.Add(("linux\\Makefile", "linux\\makefile"));
      } catch (AssertionException) { }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      pairs.Add(("linux\\Makefile", "linux\\makefile"));
#endif
      foreach (var (one, two) in pairs) {
        Put(one, "eins");
        Put(two, "zwei");
        var both = new[] { At(one), At(two) };
        var jobs = MakeWithBin();
        var copy = Good(jobs.Copy(both, Target));
        Assert.AreEqual("eins zwei", string.Join(" ", copy.Results.Select(File.ReadAllText).OrderBy(text => text)));
        Assert.AreEqual(2, Archives.Read(Good(jobs.Zip(both, Target, "p")).Results.Single()).Result.Files);

        var listing = Disk.List(Path.GetDirectoryName(At(one)), CancellationToken.None).Result;
        var selection = new Selection();
        selection.AddRange(listing.Files.Where(entry => both.Contains(entry.Path)));
        var bag = new Bag();
        bag.Put(listing.Files.Where(entry => both.Contains(entry.Path)), Intent.Copy);
        Assert.AreEqual((2, 2), (selection.Total, bag.Count));
        var gallery = Gallery.Build(listing, new View());
        foreach (var path in both) Assert.IsTrue(gallery.Find(path, out var sector, out var slot) && sector.Items[slot].Path == path, path);

        Good(jobs.Trash(both, Marks(both)));
        Assert.IsFalse(Is(one) || Is(two));
        Good(jobs.Undo());
        Assert.AreEqual(("eins", "zwei"), (Read(one), Read(two)));
      }
    }

    [Test] public void The_same_thing_in_another_spelling_is_only_taken_once() {
      at.Folder("Ordner");
      Put("Ordner\\a.txt");
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Assert.AreEqual(1, Good(Make().Copy(new[] { At("Ordner"), At("ORDNER"), At("ordner", "a.txt") }, Target)).Results.Count);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      // Upper and lower case are different things here, see above. These are not.
      Assert.AreEqual(1, Good(Make().Copy(new[] { At("Ordner"), at.Path + "/./Ordner/", at.Path + "//ziel/../Ordner", at.Path + "//Ordner/a.txt" }, Target)).Results.Count);
#endif
      Assert.AreEqual("Ordner", List("ziel"));
    }

    // What is said about it

    [Test] public void Packing_says_that_attached_data_is_missing() {
      at.Folder("q");
      Put("q\\a.txt");
      Put("q\\b.txt");
      Attach(At("q", "b.txt"), Win32.ZoneStream, "netz");
      Good(Make().Zip(One(At("q")), Target, "p"));
      Attach(At("q", "a.txt"), "notiz", "wichtig");
      StringAssert.Contains("Zusatzdaten", Bad(Make().Zip(One(At("q")), Target, "p"), JobState.Partly).Problems.Single());
    }

    [Test] public void A_stopped_job_tells_what_is_where() {
      PutLarge("gross.bin", 2L << 30);
      Put("a.txt");
      foreach (var kind in new[] { JobKind.Copy, JobKind.Move }) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        var jobs = Make(new JobTools { Move = OtherDrive });
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        // Btrfs clones and holes are skipped, so that even this file would be there at once. The copy is held as soon as some of it has arrived.
        var jobs = Make(new JobTools { Move = OtherDrive, Copy = (from, to, progress) => Linux.CopyFile(from, to, bytes => {
          if (!from.EndsWith("gross.bin")) return progress(bytes);
          while (progress(100)) Thread.Sleep(5);
          return false;
        }) });
#endif
        string Stop(params string[] names) {
          var paths = names.Select(name => At(name)).ToArray();
          var job = kind == JobKind.Copy ? jobs.Copy(paths, Target) : jobs.Move(paths, Target);
          TestFolder.Until(() => job.CurrentName == "gross.bin" && job.DoneBytes > 5 || job.Finished, "started", 20_000);
          job.Cancel();
          return Bad(job, JobState.Cancelled).Message;
        }
        Assert.AreEqual("Abgebrochen. Am Ziel ist nichts angelegt. " + (kind == JobKind.Copy ? $"„gross.bin“ liegt unverändert in „{Path.GetFileName(at.Path)}“." : "„gross.bin“ ist, wo es war."), Stop("gross.bin"));
        Assert.AreEqual("Abgebrochen. " + (kind == JobKind.Copy ? "„a.txt“ ist nach „ziel“ kopiert. 1 Element ist nicht kopiert. Die Originale sind unverändert." : "„a.txt“ ist nach „ziel“ verschoben. 1 Element ist, wo es war."), Stop("a.txt", "gross.bin"));
        if (kind == JobKind.Copy) File.Delete(At("ziel", "a.txt"));
      }
    }

    [Test] public void The_speed_is_measured_and_never_guessed() {
      var bytes = new byte[8 << 20];
      File.WriteAllBytes(At("a.bin"), bytes);
      var jobs = Make(new JobTools { Copy = (from, to, progress) => {
        // 1 MB in each quarter of a second, after a slow start.
        Thread.Sleep(300);
        for (var i = 1; i <= 8; i++) {
          progress((long)i << 20);
          Thread.Sleep(250);
        }
        Win32.CopyFile(from, to, _ => true);
      } });
      var job = jobs.Copy(One(At("a.bin")), Target);
      var speeds = new List<double>();
      while (!job.Finished) {
        speeds.Add(job.BytesPerSecond);
        if (job.BytesPerSecond == 0) Assert.IsNull(job.SecondsLeft);
        Thread.Sleep(20);
      }
      Good(job);
      var told = speeds.Where(speed => speed > 0).ToList();
      Assert.IsNotEmpty(told);
      Assert.That(told.Min(), NUnit.Framework.Is.GreaterThan(2.2 * (1 << 20)));
      Assert.That(told.Max(), NUnit.Framework.Is.LessThan(5.5 * (1 << 20)));
    }

    // The end of the program, and what a crash leaves behind

    [Test] public void Says_what_a_crash_has_left_behind() {
      Put("a.txt");
      var home = At("daten");
      var left = At("ziel", ".neurogrid-0123456789ab.tmp");
      var jobs = Make(new JobTools { Home = home, Copy = (from, to, progress) => {
        Assert.AreEqual(1, Directory.GetFiles(home).Length);
        // As another program that starts just now sees it: somebody is at work there.
        Assert.IsEmpty(TempNotes.Find(home));
        Assert.IsEmpty(Disk.List(Target, CancellationToken.None).Result.Files);
        // The notes of a program that was killed at this point.
        File.WriteAllText(Paths.Join(home, "unfinished-tot.txt"), Target + "2\n" + At("fehlt"));
        Win32.CopyFile(from, to, progress);
      } });
      at.Folder("ziel2");
      File.WriteAllText(At("ziel2", Path.GetFileName(left)), "halb");
      Good(jobs.Copy(One(At("a.txt")), Target));
      var found = jobs.Leftovers().Result.Single();
      Assert.AreEqual((At("ziel2", Path.GetFileName(left)), At("ziel2"), false), (found.Path, found.Folder, found.IsFolder));
      Assert.AreEqual(1, Disk.List(At("ziel2"), CancellationToken.None).Result.Files.Count, "it can be seen");
      File.Delete(found.Path);
      Assert.IsEmpty(jobs.Leftovers().Result);
      jobs.Dispose();
      Assert.IsEmpty(Directory.GetFiles(home), "nothing to remember");
    }

    [Test] public void Another_NeuroGrid_does_not_show_what_is_being_made() {
      var name = ".neurogrid-abcdef012345.tmp";
      Put("ziel\\" + name);
      bool Seen() => Disk.List(Target, CancellationToken.None).Result.Files.Count == 1;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Assert.IsTrue(Seen(), "left behind");
      using (new Mutex(false, "NeuroGrid-abcdef")) {
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var home = at.Folder("daten");
      using var notes = new TempNotes(home);
      Assert.IsTrue(Seen(), "left behind");
      using (new OtherProgram(Paths.Join(home, "unfinished-abcdef-01234567.txt"), At("bereit"))) {
#endif
        Assert.IsTrue(!Seen() && Jobs.IsTemporary(name), "somebody is at work");
        Assert.IsFalse(Jobs.IsTemporary(".neurogrid-abcdee012345.tmp"));
      }
      Assert.IsTrue(Seen(), "that one has ended");
      // The other way round.
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var notes = new TempNotes(null);
      StringAssert.StartsWith(".neurogrid-" + TempNotes.Program, Paths.Name(notes.New(Target)));
      Assert.IsTrue(Mutex.TryOpenExisting("NeuroGrid-" + TempNotes.Program, out var mine));
      mine.Dispose();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      StringAssert.StartsWith(".neurogrid-" + TempNotes.Program, Paths.Name(notes.New(Target)));
      var mine = Directory.GetFiles(home, "unfinished-" + TempNotes.Program + "-*").Single();
      Assert.IsTrue(IsLockedForOthers(mine));
      // Notes that end do not take the sign of others with them.
      var more = new TempNotes(home);
      more.New(Target);
      notes.Dispose();
      Assert.IsFalse(IsLockedForOthers(mine), "ended");
      Assert.IsTrue(IsLockedForOthers(Directory.GetFiles(home, "unfinished-" + TempNotes.Program + "-*").Single(path => path != mine)), "still at work");
      more.Dispose();
#endif
    }

#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>A real process that keeps its notes locked, as a running NeuroGrid does.</summary>
    sealed class OtherProgram : IDisposable {
      readonly System.Diagnostics.Process process;
      public OtherProgram(string notes, string ready) {
        process = System.Diagnostics.Process.Start(Linux.CleanStartInfo(Linux.FindTool("python3"), "-c",
          "import fcntl, sys, time\n" +
          "f = open(sys.argv[1], 'w')\n" +
          "fcntl.flock(f, fcntl.LOCK_EX)\n" +
          "open(sys.argv[2], 'w').close()\n" +
          "time.sleep(20)\n", notes, ready));
        TestFolder.Until(() => File.Exists(ready), "the other program runs");
      }
      public void Dispose() {
        process.Kill();
        process.WaitForExit(3000);
        process.Dispose();
      }
    }

    static bool IsLockedForOthers(string path) {
      using var process = System.Diagnostics.Process.Start(Linux.CleanStartInfo(Linux.FindTool("flock"), "-n", "-E", "9", path, "true"));
      Assert.IsTrue(process.WaitForExit(5000) && process.ExitCode is 0 or 9, "flock");
      return process.ExitCode == 9;
    }
#endif

    [Test] public void Ends_soon_even_if_a_drive_does_not_answer() {
      Put("a.txt");
      var home = At("daten");
      using var hang = new ManualResetEventSlim();
      var jobs = Make(new JobTools { Home = home, Copy = (from, to, progress) => {
        File.WriteAllText(to, "halb");
        hang.Wait(20_000);
        throw new Cancelled();
      } });
      var job = jobs.Copy(One(At("a.txt")), Target);
      TestFolder.Until(() => List("ziel") != "", "started");
      var watch = System.Diagnostics.Stopwatch.StartNew();
      jobs.Dispose();
      Assert.Less(watch.ElapsedMilliseconds, 2500);
      Assert.AreEqual(1, Directory.GetFiles(home).Length, "it is noted for the next start");
      hang.Set();
      Assert.IsTrue(job.Ending.Wait(5000));
      Assert.AreEqual("", List("ziel"));
      TestFolder.Until(() => Directory.GetFiles(home).Length == 0, "nothing to remember");
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [Test] public void Calls_back_threads_that_wait_for_a_dead_computer() {
      // An address of private networks, always another one, as Windows remembers for a while who did not answer. If somebody does, this has nothing to show.
      var watch = System.Diagnostics.Stopwatch.StartNew();
      var asking = Disk.Stat($"\\\\10.255.{new Random().Next(1, 255)}.{new Random().Next(1, 255)}\\weg\\x");
      Thread.Sleep(300);
      if (asking.IsCompleted) Assert.Ignore("the network answers at once");
      try {
        Disk.LetGo();
        Assert.IsTrue(((IAsyncResult)asking).AsyncWaitHandle.WaitOne(3000), "called back");
      } finally {
        DiskThreads.Stay();
        Thread.Sleep(200);
      }
      Assert.Less(watch.ElapsedMilliseconds, 3500);
    }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>
    /// Linux cannot call such a thread back, and needs not: it does not keep the program from ending. What remains is that nobody waits for it.
    /// </summary>
    [Test] public void Nobody_waits_for_threads_that_a_dead_drive_holds() {
      Put("a.txt");
      var pipe = At("tot");
      TestFolder.Run("mkfifo", $"\"{pipe}\"");
      var isWaiting = false;
      // Opening a pipe with nobody at the other end gets stuck in the system, as a drive that is gone.
      var stuck = Disk.Start("Stuck", () => {
        isWaiting = true;
        using (new FileStream(pipe, FileMode.Open, FileAccess.Write)) { }
      });
      try {
        TestFolder.Until(() => isWaiting, "started");
        Assert.IsFalse(stuck.Join(300), "stuck");
        Assert.IsTrue(stuck.IsBackground, "would keep the program from ending");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Disk.LetGo();
        Assert.Less(watch.ElapsedMilliseconds, 100);
        Assert.AreEqual("a.txt", Disk.Stat(At("a.txt")).Result.Name, "others go on");
        Assert.Less(watch.ElapsedMilliseconds, 3500);
      } finally {
        DiskThreads.Stay();
        TestFolder.Run("timeout", $"5 cat \"{pipe}\"");
        Assert.IsTrue(stuck.Join(3000), "free again");
        File.Delete(pipe);
      }
    }
#endif
  }
}
