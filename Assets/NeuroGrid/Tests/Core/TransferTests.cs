#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  // Many of these once lost something in Filewalker, or said something wrong about it.
  public class TransferTests : JobCase {
    static readonly DateTime Past = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc).AddTicks(1234567);

    Jobs Far() => Make(new JobTools { Move = OtherDrive });

    [Test] public void Copies_folders_with_everything_inside_and_undoes_that_into_the_bin() {
      at.Folder("q", "innen");
      Put("q\\innen\\x.txt");
      Put("q\\x.txt");
      Attach(At("q", "x.txt"), Win32.ZoneStream, "netz");
      File.SetAttributes(At("q", "x.txt"), FileAttributes.Hidden | FileAttributes.ReadOnly);
      at.Junction(At("q", "verweis"), At("q", "innen"));
      Win32.SetTimes(At("q", "innen", "x.txt"), 0, Past.ToFileTimeUtc());
      Win32.SetTimes(At("q"), 0, Past.ToFileTimeUtc());
      var jobs = MakeWithBin();
      var job = Good(jobs.Copy(One(At("q")), Target));
      Assert.AreEqual((At("ziel", "q"), 5, 5, 20L, 20L), (job.Results.Single(), job.TotalItems, job.DoneItems, job.TotalBytes, job.DoneBytes));
      Assert.AreEqual("q\\innen\\x.txt", Read("ziel", "q", "innen", "x.txt"));
      Assert.AreEqual("netz", Attached(At("ziel", "q", "x.txt"), Win32.ZoneStream));
      Assert.AreEqual(FileAttributes.Hidden | FileAttributes.ReadOnly, File.GetAttributes(At("ziel", "q", "x.txt")) & (FileAttributes.Hidden | FileAttributes.ReadOnly));
      Assert.IsTrue(IsLink(At("ziel", "q", "verweis")));
      Assert.AreEqual((Past, Past), (Directory.GetLastWriteTimeUtc(At("ziel", "q")), File.GetLastWriteTimeUtc(At("ziel", "q", "innen", "x.txt"))));

      // The same again stands next to it, and next to the original.
      Assert.AreEqual(At("ziel", "q (2)"), Good(jobs.Copy(One(At("q")), Target)).Results.Single());
      Assert.AreEqual(At("ziel", "q (2)", "innen"), Win32.ReadLink(At("ziel", "q (2)", "verweis")).Written);
      Assert.AreEqual(Past, Directory.GetLastWriteTimeUtc(At("ziel", "q (2)")));
      Assert.AreEqual(At("q (2)"), Good(jobs.Copy(One(At("q")), at.Path)).Results.Single());
      for (var i = 0; i < 3; i++) Good(jobs.Undo());
      Assert.AreEqual(("", "bin q ziel", ""), (List("ziel"), List(), jobs.UndoLabel));
      Assert.AreEqual(6, Directory.GetFileSystemEntries(At("bin")).Length);
    }

    [Test] public void Leaves_out_what_is_there_already_if_asked_to() {
      Put("a.txt", "neu");
      Put("b.txt");
      Put("ziel\\a.txt", "alt");
      var jobs = Make();
      var job = Good(jobs.Copy(new[] { At("a.txt"), At("b.txt") }, Target, ConflictRule.Skip));
      Assert.AreEqual((1, 1, "alt", "a.txt b.txt"), (job.Skipped, job.Results.Count, Read("ziel", "a.txt"), List("ziel")));
      StringAssert.Contains("übersprungen", job.Message);
      job = Good(jobs.Move(One(At("a.txt")), Target, ConflictRule.Skip));
      Assert.AreEqual((1, "alt", "neu"), (job.Skipped, Read("ziel", "a.txt"), Read("a.txt")));
    }

    [Test] public void Gives_way_if_a_name_is_taken_while_it_copies() {
      at.Folder("q", "innen");
      Put("q\\a.txt");
      at.Junction(At("q", "verweis"), At("q", "innen"));
      foreach (var rule in new[] { ConflictRule.Rename, ConflictRule.Skip }) {
        var jobs = Make(new JobTools { Move = OtherDrive, Copy = (from, to, progress) => {
          Win32.CopyFile(from, to, progress);
          if (!Is("ziel", "q")) Put("ziel\\q", "war schneller");
        } });
        var job = Good(jobs.Copy(One(At("q")), Target, rule));
        Assert.AreEqual("war schneller", Read("ziel", "q"));
        if (rule == ConflictRule.Skip) {
          Assert.AreEqual((1, "q"), (job.Skipped, List("ziel")));
          continue;
        }
        Assert.AreEqual(("q q (2)", At("ziel", "q (2)", "innen")), (List("ziel"), Win32.ReadLink(At("ziel", "q (2)", "verweis")).Written));
        Good(jobs.Undo());
        File.Delete(At("ziel", "q"));
      }
    }

    [Test] public void Undoes_a_copy_without_a_bin_only_as_long_as_both_sides_are_untouched() {
      at.Folder("q");
      Put("q\\a.txt");
      Put("q\\b.txt");
      var jobs = Make();
      Good(jobs.Copy(One(At("q")), Target));
      Put("ziel\\q\\a.txt", "bearbeitet");
      Bad(jobs.Undo());
      Assert.AreEqual(("a.txt b.txt", "a.txt b.txt"), (List("ziel", "q"), List("q")));

      Good(jobs.Copy(One(At("q")), at.Path));
      File.Delete(At("q", "b.txt"));
      Bad(jobs.Undo());
      Assert.AreEqual("b.txt", List("q (2)"), "the last one of its kind stays");

      Put("klein.txt");
      Good(jobs.Copy(One(At("klein.txt")), Target));
      Good(jobs.Undo());
      Assert.AreEqual("q", List("ziel"));
    }

    [Test] public void Undoing_a_copy_keeps_it_if_the_original_is_now_a_link_to_it() {
      at.Folder("spiel");
      Put("spiel\\a.txt", "einzig");
      var jobs = Make();
      Good(jobs.Copy(One(At("spiel")), Target));
      Directory.Delete(At("spiel"), true);
      at.Junction(At("spiel"), At("ziel", "spiel"));
      Bad(jobs.Undo());
      Assert.AreEqual("einzig", Read("ziel", "spiel", "a.txt"));
    }

    [Test] public void Undoing_a_copy_keeps_what_was_changed_in_it_even_with_the_old_time() {
      Put("box.hc", "alter Inhalt");
      var jobs = Make();
      Good(jobs.Copy(One(At("box.hc")), Target));
      var time = File.GetLastWriteTimeUtc(At("ziel", "box.hc"));
      Put("ziel\\box.hc", "neuer Inhalt");
      File.SetLastWriteTimeUtc(At("ziel", "box.hc"), time);
      Bad(jobs.Undo());
      Assert.AreEqual("neuer Inhalt", Read("ziel", "box.hc"));
    }

    [Test] public void Undoing_a_copy_keeps_files_in_place_of_links_and_links_and_folders_that_are_the_last() {
      at.Folder("echt");
      at.Folder("q", "leer");
      at.Junction(At("q", "verweis"), At("echt"));
      var jobs = Make();
      Good(jobs.Copy(One(At("q")), Target));
      Directory.Delete(At("ziel", "q", "verweis"));
      Put("ziel\\q\\verweis", "eigener Text");
      Bad(jobs.Undo());
      Assert.AreEqual("eigener Text", Read("ziel", "q", "verweis"));

      Good(jobs.Copy(One(At("q")), at.Path));
      Directory.Delete(At("q", "verweis"));
      Directory.Delete(At("q"), true);
      Bad(jobs.Undo());
      Assert.AreEqual("leer verweis", List("q (2)"));
    }

    [Test] public void Copies_what_can_be_read_and_says_what_is_missing() {
      at.Folder("q");
      Put("q\\a.txt");
      Put("q\\zu.txt");
      using var held = new FileStream(At("q", "zu.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
      var jobs = Make();
      var job = Bad(jobs.Copy(new[] { At("q"), At("fehlt") }, Target), JobState.Partly);
      Assert.AreEqual(("q", "a.txt", 2), (List("ziel"), List("ziel", "q"), job.Problems.Count));
      StringAssert.Contains("zu.txt", job.Message);
      Bad(jobs.Copy(One(At("q", "zu.txt")), Target));
      Assert.AreEqual("q", List("ziel"));
      // Without all of it, nothing goes to another drive.
      Bad(Far().Move(One(At("q")), Target));
      Assert.AreEqual(("q", "a.txt zu.txt"), (List("ziel"), List("q")));
    }

    [Test] public void Moves_together_with_what_is_inside_and_back() {
      at.Folder("q");
      Put("q\\a.txt");
      Put("b.txt", "neu");
      Put("ziel\\b.txt", "alt");
      var jobs = Make();
      var job = Good(jobs.Move(new[] { At("q"), At("q", "a.txt"), At("b.txt") }, Target));
      Assert.AreEqual(("b (2).txt b.txt q", "alt", 0L), (List("ziel"), Read("ziel", "b.txt"), job.TotalBytes));
      Assert.AreEqual(new[] { at.Path, Target }, job.Folders);
      Assert.AreEqual(new[] { (At("q"), At("ziel", "q")), (At("b.txt"), At("ziel", "b (2).txt")) }, job.Moved);
      Good(jobs.Undo());
      Assert.AreEqual(("b.txt q ziel", "b.txt", "neu"), (List(), List("ziel"), Read("b.txt")));
    }

    [Test] public void Does_not_put_a_folder_into_itself_or_to_where_it_is() {
      at.Folder("q", "innen");
      at.Junction(At("umweg"), At("q", "innen"));
      var jobs = Make();
      foreach (var target in new[] { At("q"), At("q", "innen"), At("umweg"), at.Path, At("fehlt") }) Bad(jobs.Move(One(At("q")), target));
      foreach (var target in new[] { At("q"), At("umweg") }) Bad(jobs.Copy(One(At("q")), target));
      Assert.AreEqual("", List("q", "innen"));
    }

    [Test] public void Moves_a_link_and_not_what_it_leads_to() {
      at.Folder("echt");
      Put("echt\\a.txt");
      at.Junction(At("verweis"), At("echt"));
      foreach (var jobs in new[] { Make(), Far() }) {
        Good(jobs.Move(One(At("verweis")), Target));
        Assert.IsTrue(IsLink(At("ziel", "verweis")));
        Assert.IsFalse(Is("verweis"));
        Good(jobs.Undo());
        Assert.IsTrue(IsLink(At("verweis")));
        Assert.AreEqual("a.txt", List("echt"));
      }
    }

    [Test] public void Links_inside_a_folder_lead_to_the_copy_next_to_them() {
      at.Folder("proj", "daten");
      at.Folder("fremd");
      Put("proj\\daten\\a.txt", "a");
      at.Junction(At("proj", "innen"), At("proj", "daten"));
      at.Junction(At("proj", "aussen"), At("fremd"));
      var jobs = Far();
      Good(jobs.Move(One(At("proj")), Target));
      Assert.AreEqual(("a", At("fremd")), (Read("ziel", "proj", "innen", "a.txt"), Win32.ReadLink(At("ziel", "proj", "aussen")).Written));
      Good(jobs.Undo());
      Assert.AreEqual("a", Read("proj", "innen", "a.txt"));
    }

    [Test] public void Moves_to_another_drive_and_back() {
      at.Folder("q", "leer");
      Put("q\\a.txt");
      Win32.SetTimes(At("q", "a.txt"), Past.ToFileTimeUtc(), Past.ToFileTimeUtc());
      File.SetAttributes(At("q", "a.txt"), FileAttributes.ReadOnly);
      File.SetAttributes(At("q"), FileAttributes.ReadOnly | FileAttributes.Directory);
      var jobs = Far();
      var job = Good(jobs.Move(One(At("q")), Target));
      Assert.AreEqual((7L, 7L, 3, 3), (job.TotalBytes, job.DoneBytes, job.TotalItems, job.DoneItems));
      Assert.AreEqual(("ziel", "a.txt leer"), (List(), List("ziel", "q")));
      var facts = Win32.Look(At("ziel", "q", "a.txt"));
      Assert.AreEqual((Past.ToFileTimeUtc(), Past.ToFileTimeUtc(), 1u), (facts.Created, facts.Modified, facts.Attributes & 1));
      Good(jobs.Undo());
      Assert.AreEqual(("q ziel", "", "q\\a.txt"), (List(), List("ziel"), Read("q", "a.txt")));
    }

    [Test] public void Removing_an_original_leaves_other_hard_links_as_they_were() {
      Put("a.txt");
      TestFolder.Run("cmd.exe", $"/d /c mklink /H \"{At("b.txt")}\" \"{At("a.txt")}\"");
      File.SetAttributes(At("a.txt"), FileAttributes.ReadOnly);
      Good(Far().Move(One(At("a.txt")), Target));
      Assert.AreEqual(("b.txt ziel", "a.txt"), (List(), Read("b.txt")));
      Assert.IsTrue((File.GetAttributes(At("b.txt")) & FileAttributes.ReadOnly) != 0);
    }

    [Test] public void Keeps_the_originals_if_one_of_them_changes_meanwhile() {
      at.Folder("q");
      Put("q\\a.txt");
      Put("q\\b.txt");
      var jobs = Make(new JobTools { Move = OtherDrive, Copy = (from, to, progress) => {
        if (from.EndsWith("b.txt")) Put("q\\a.txt", "inzwischen geändert");
        Win32.CopyFile(from, to, progress);
      } });
      StringAssert.Contains("geändert", Bad(jobs.Move(One(At("q")), Target)).Message);
      Assert.AreEqual(("", "a.txt b.txt", "inzwischen geändert", ""), (List("ziel"), List("q"), Read("q", "a.txt"), jobs.UndoLabel));
    }

    [Test] public void A_file_that_changes_while_it_is_copied_does_not_count_as_copied() {
      Put("a.txt");
      var jobs = Make(new JobTools { Copy = (from, to, progress) => {
        Win32.CopyFile(from, to, progress);
        Put("a.txt", "neu!!");
      } });
      StringAssert.Contains("geändert", Bad(jobs.Copy(One(At("a.txt")), Target)).Message);
      Assert.AreEqual("", List("ziel"));
    }

    [Test] public void Half_a_copy_does_not_count() {
      at.Folder("q");
      Put("q\\a.txt");
      foreach (var move in new[] { false, true }) {
        var jobs = Make(new JobTools { Move = OtherDrive, Copy = (from, to, progress) => File.WriteAllText(to, "q\\") });
        if (move) Bad(jobs.Move(One(At("q", "a.txt")), Target));
        else Bad(jobs.Copy(One(At("q", "a.txt")), Target));
        Assert.AreEqual(("", "q\\a.txt"), (List("ziel"), Read("q", "a.txt")));
      }
    }

    [Test] public void Something_new_in_a_moved_folder_stays() {
      at.Folder("q");
      Put("q\\a.txt");
      var jobs = Make(new JobTools { Move = OtherDrive, Copy = (from, to, progress) => {
        Win32.CopyFile(from, to, progress);
        Put("q\\neu.txt");
      } });
      StringAssert.Contains("nicht ganz löschen", Bad(jobs.Move(One(At("q")), Target), JobState.Partly).Message);
      Assert.AreEqual(("neu.txt", "a.txt"), (List("q"), List("ziel", "q")));
    }

    [Test] public void A_full_drive_leaves_nothing_behind_and_the_originals_alone() {
      at.Folder("q");
      Put("q\\a.txt");
      Put("q\\b.txt");
      foreach (var move in new[] { false, true }) {
        var jobs = Make(new JobTools { Move = OtherDrive, Copy = (from, to, progress) => {
          if (from.EndsWith("b.txt")) {
            File.WriteAllText(to, "halb");
            throw Fail.Of(112);
          }
          Win32.CopyFile(from, to, progress);
        } });
        var job = Bad(move ? jobs.Move(One(At("q")), Target) : jobs.Copy(One(At("q")), Target));
        StringAssert.Contains("Platz", job.Message);
        Assert.AreEqual(("", "a.txt b.txt", ""), (List("ziel"), List("q"), jobs.UndoLabel));
      }
      var full = Make(new JobTools { Move = OtherDrive, Free = _ => 10, Copy = (from, to, progress) => Assert.Fail("must not get here") });
      StringAssert.Contains("Platz", Bad(full.Copy(One(At("q")), Target)).Message);
      StringAssert.Contains("Platz", Bad(full.Move(One(At("q")), Target)).Message);
    }

    [Test] public void Gives_up_when_the_drive_is_gone() {
      at.Folder("q");
      for (var i = 0; i < 5; i++) Put("q\\" + i);
      var asked = 0;
      var jobs = Make(new JobTools { Copy = (from, to, progress) => {
        asked++;
        throw Fail.Of(64);
      } });
      StringAssert.Contains("nicht erreichbar", Bad(jobs.Copy(One(At("q")), Target)).Message);
      Assert.AreEqual((1, ""), (asked, List("ziel")));
    }

    [Test] public void Stops_in_the_middle_of_a_large_file_and_tidies_up() {
      PutLarge("gross.bin", 2L << 30);
      foreach (var move in new[] { false, true }) {
        var jobs = Far();
        var job = move ? jobs.Move(One(At("gross.bin")), Target) : jobs.Copy(One(At("gross.bin")), Target);
        TestFolder.Until(() => job.DoneBytes > 0 || job.Finished, "started", 20_000);
        job.Cancel();
        StringAssert.StartsWith("Abgebrochen", Bad(job, JobState.Cancelled).Message);
        Assert.AreEqual(("gross.bin ziel", "", ""), (List(), List("ziel"), jobs.UndoLabel));
      }
    }

    [Test] public void Can_be_stopped_at_every_point() {
      // Stops at the nth question whether to go on. Whenever that is, everything is either as before or finished.
      for (var n = 0; n < 60; n++) {
        at.Folder("q");
        Put("q\\a.txt");
        Put("q\\b.txt");
        Job job = null;
        var asked = 0;
        using var known = new ManualResetEventSlim();
        void Count() {
          known.Wait();
          if (asked++ == n) job.Cancel();
        }
        var jobs = Make(new JobTools { Move = (from, to) => { Count(); OtherDrive(from, to); }, Free = _ => { Count(); return 1 << 20; }, Copy = (from, to, progress) => {
          Count();
          Win32.CopyFile(from, to, bytes => { Count(); return progress(bytes); });
          Count();
        } });
        job = jobs.Move(One(At("q")), Target);
        known.Set();
        End(job);
        if (job.State == JobState.Done) {
          Assert.AreEqual(("ziel", "a.txt b.txt"), (List(), List("ziel", "q")));
          Assert.Greater(n, 5);
          return;
        }
        Assert.AreEqual((JobState.Cancelled, "", "a.txt b.txt", ""), (job.State, List("ziel"), List("q"), jobs.UndoLabel), n.ToString());
      }
      Assert.Fail("never got to the end");
    }

    [Test] public void Copies_large_files_completely_and_measures_that() {
      var data = new byte[90 << 20];
      new Random(1).NextBytes(data);
      File.WriteAllBytes(At("gross.bin"), data);
      Attach(At("gross.bin"), "notiz", "an gross");
      Win32.SetTimes(At("gross.bin"), 0, Past.ToFileTimeUtc());
      var seen = new List<long>();
      Job job = null;
      var jobs = Make(new JobTools { Copy = (from, to, progress) => Win32.CopyFile(from, to, bytes => {
        var go = progress(bytes);
        if (job != null) seen.Add(job.DoneBytes);
        // Slow enough for a measurement.
        Thread.Sleep(5);
        return go;
      }) });
      job = jobs.Copy(One(At("gross.bin")), Target);
      double? left = null;
      TestFolder.Until(() => (left ??= job.SecondsLeft) != null || job.Finished, "measured");
      Good(job);
      Assert.IsTrue(data.AsSpan().SequenceEqual(File.ReadAllBytes(At("ziel", "gross.bin"))));
      Assert.AreEqual(("an gross", Past), (Attached(At("ziel", "gross.bin"), "notiz"), File.GetLastWriteTimeUtc(At("ziel", "gross.bin"))));
      Assert.AreEqual((90L << 20, 90L << 20), (job.TotalBytes, job.DoneBytes));
      Assert.Greater(seen.Distinct().Count(), 5);
      CollectionAssert.IsOrdered(seen);
      Assert.Greater(left ?? 0, 0);
      Assert.Greater(job.BytesPerSecond, 1e6);
      Assert.IsNull(job.SecondsLeft);
    }

    [Test] public void A_large_copy_still_counts_as_untouched_after_its_original_was_away() {
      File.WriteAllBytes(At("film.bin"), new byte[3 << 20]);
      Win32.SetTimes(At("film.bin"), 0, Past.ToFileTimeUtc());
      at.Folder("fern");
      var jobs = Far();
      Good(jobs.Copy(One(At("film.bin")), Target));
      Good(jobs.Move(One(At("film.bin")), At("fern")));
      Good(jobs.Undo());
      Good(jobs.Undo());
      Assert.AreEqual(("fern film.bin ziel", ""), (List(), List("ziel")));
    }

    [Test] public void Takes_along_what_programs_have_attached() {
      at.Folder("ördner");
      Attach(At("ördner"), "notiz", "am Ordner");
      Put("ördner\\klein.txt");
      Attach(At("ördner", "klein.txt"), "über", "an klein");
      Good(Far().Move(One(At("ördner")), Target));
      Assert.AreEqual(("am Ordner", "an klein", "ziel"), (Attached(At("ziel", "ördner"), "notiz"), Attached(At("ziel", "ördner", "klein.txt"), "über"), List()));
    }

    [Test] public void Says_if_a_drive_cannot_keep_what_is_attached() {
      Put("a.txt");
      Attach(At("a.txt"), "notiz", "wichtig");
      JobTools Poor() => new JobTools { Move = OtherDrive, Copy = (from, to, progress) => File.WriteAllBytes(to, File.ReadAllBytes(from)) };
      StringAssert.Contains("Zusatzdaten", Bad(Make(Poor()).Copy(One(At("a.txt")), Target), JobState.Partly).Message);
      File.Delete(At("ziel", "a.txt"));
      StringAssert.Contains("Zusatzdaten", Bad(Make(Poor()).Move(One(At("a.txt")), Target)).Message);
      Assert.AreEqual(("", "a.txt"), (List("ziel"), Read("a.txt")));
    }

    [Test] public void Lists_streams() {
      Put("日本 ä.txt");
      Attach(At("日本 ä.txt"), "über", "xyz");
      Assert.AreEqual(new[] { ("über", 3L) }, Win32.Streams(At("日本 ä.txt")));
      Assert.IsEmpty(Win32.Streams(at.Path));
      Assert.Throws<Fail>(() => Win32.Streams(At("fehlt")));
    }

    [Test] public void A_folder_that_cannot_be_read_does_not_cost_the_others_what_belongs_to_them() {
      at.Folder("q", ".git");
      at.Folder("q", "geheim");
      Attach(At("q", ".git"), "notiz", "x");
      Win32.SetAttributes(At("q", ".git"), Win32.AttributeHidden);
      at.Lock(At("q", "geheim"), true);
      try {
        StringAssert.Contains("geheim", Bad(Make().Copy(One(At("q")), Target), JobState.Partly).Message);
        Assert.AreEqual("x", Attached(At("ziel", "q", ".git"), "notiz"));
        Assert.IsTrue((Win32.Look(At("ziel", "q", ".git")).Attributes & Win32.AttributeHidden) != 0);
        Bad(Far().Move(One(At("q")), At("ziel", "q")));
      } finally {
        at.Lock(At("q", "geheim"), false);
      }
    }

    [Test] public void A_move_that_left_something_behind_can_be_undone() {
      at.Folder("q");
      Put("q\\zu.txt", "zu");
      Put("q\\offen.txt", "offen");
      var jobs = Far();
      using (new FileStream(At("q", "offen.txt"), FileMode.Open, FileAccess.Read, FileShare.Read)) {
        Bad(jobs.Move(One(At("q")), Target), JobState.Partly);
        Assert.AreEqual(("offen.txt", "offen.txt zu.txt"), (List("q"), List("ziel", "q")));
      }
      Good(jobs.Undo());
      Assert.AreEqual(("offen.txt", "offen.txt zu.txt", ""), (List("q"), List("q (2)"), List("ziel")));
    }

    [Test] public void Removing_copies_can_be_stopped_and_finished_later() {
      at.Folder("q");
      foreach (var name in new[] { "a", "b", "c" }) File.WriteAllBytes(At("q", name), new byte[40 << 20]);
      var jobs = Make();
      Good(jobs.Copy(One(At("q")), Target));
      var undo = jobs.Undo();
      TestFolder.Until(() => undo.DoneBytes > 45 << 20 || undo.Finished, "half");
      undo.Cancel();
      StringAssert.Contains("Ein Teil der Kopie ist schon weg", Bad(undo, JobState.Cancelled).Message);
      Assert.That(Directory.GetFiles(At("ziel", "q")).Length, NUnit.Framework.Is.InRange(1, 2));
      Good(jobs.Undo());
      Assert.AreEqual(("", "a b c"), (List("ziel"), List("q")));
    }

    [Test] public void Does_not_delete_or_replace_what_was_changed_since() {
      Put("a.txt");
      var facts = Win32.Look(At("a.txt"));
      Put("a.txt", "geändert");
      Assert.IsFalse(Win32.Delete(At("a.txt"), now => now.IsFile(facts.Size, facts.Modified)));
      Put("b.txt");
      Assert.AreEqual(Trouble.Conflict, Assert.Throws<Fail>(() => Win32.Move(At("a.txt"), At("b.txt"))).Kind);
      Assert.AreEqual(Trouble.Conflict, Assert.Throws<Fail>(() => Win32.CopyFile(At("a.txt"), At("b.txt"), _ => true)).Kind);
      Assert.AreEqual(("geändert", "b.txt"), (Read("a.txt"), Read("b.txt")));
      Assert.AreEqual(Trouble.InUse, Held(() => Assert.Throws<Fail>(() => Win32.Delete(At("a.txt"), _ => true)).Kind));
    }
    Trouble Held(Func<Trouble> work) {
      using (new FileStream(At("a.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) return work();
    }

    [Test] public void Handles_very_long_paths_and_names_that_NET_would_change() {
      var deep = new List<string> { "q" };
      for (var i = 0; i < 8; i++) deep.Add(new string((char)('a' + i), 40));
      at.Folder(deep.ToArray());
      at.File(string.Join("\\", deep) + "\\punkt.", "am Ende");
      var jobs = Far();
      Good(jobs.Copy(One(At("q")), Target));
      Good(jobs.Move(One(At("q")), At("ziel", "q")));
      Assert.IsFalse(Is("q"));
      using (var reader = new StreamReader(Win32.OpenRead(At("ziel", "q", string.Join("\\", deep), "punkt.")))) Assert.AreEqual("am Ende", reader.ReadToEnd());
    }

    [Test] public void Knows_its_temporary_names() {
      var notes = new TempNotes(null);
      var path = notes.New("C:\\");
      var name = Paths.Name(path);
      Assert.IsTrue(Jobs.IsTemporary(name) && Transfer.IsTemp(name) && Names.Problem(name) == "");
      Assert.IsFalse(Transfer.IsTemp("neurogrid.tmp") || Transfer.IsTemp(".neurogrid-x.tmp"));
      notes.Settled(path);
      Assert.IsFalse(Jobs.IsTemporary(name));
    }

    [Test, Explicit("Needs another drive: set NEUROGRID_OTHER_DRIVE to an empty folder there.")] public void Moves_to_a_real_other_drive() {
      var other = Environment.GetEnvironmentVariable("NEUROGRID_OTHER_DRIVE");
      Assert.IsTrue(Directory.Exists(other));
      at.Folder("q", "innen");
      Put("q\\innen\\a.txt");
      var jobs = Make();
      Good(jobs.Move(One(At("q")), other));
      Assert.IsTrue(File.Exists(Path.Combine(other, "q", "innen", "a.txt")) && !Is("q"));
      Good(jobs.Undo());
      Assert.AreEqual(("q\\innen\\a.txt", 0), (Read("q", "innen", "a.txt"), Directory.GetFileSystemEntries(other).Length));
    }
  }
}
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.IO;
using System.Linq;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class TransferTests : JobCase {
    [Test]
    public void Copies_moves_and_undoes_on_linux() {
      at.Folder("q", "innen");
      Put(At("q", "innen", "x.txt"), "deep");
      Put(At("q", "x.txt"), "top");
      Linux.CreateSymlink(At("q", "rel-link"), "innen/x.txt");

      var jobs = MakeWithBin(1 << 20);
      var copy = Good(jobs.Copy(One(At("q")), Target));
      Assert.AreEqual("deep", Read("ziel", "q", "innen", "x.txt"));
      Assert.AreEqual("top", Read("ziel", "q", "x.txt"));
      Assert.AreEqual("innen/x.txt", Linux.ReadLink(At("ziel", "q", "rel-link")).Written);
      Assert.IsTrue(IsLink(At("ziel", "q", "rel-link")));

      Good(jobs.Undo());
      Assert.AreEqual("", List("ziel"));
    }

    [Test]
    public void Copies_sparse_file_without_expanding() {
      var sparse = At("sparse.bin");
      using (var fs = new FileStream(sparse, FileMode.CreateNew)) {
        fs.SetLength(64L << 20);
        fs.Position = 1024;
        fs.WriteByte(42);
      }
      var dst = At("sparse-copy.bin");
      Linux.CopyFile(sparse, dst, _ => true);
      Assert.AreEqual(64L << 20, new FileInfo(dst).Length);
      using (var fs = File.OpenRead(dst)) {
        fs.Position = 1024;
        Assert.AreEqual(42, fs.ReadByte());
      }
      Linux.StatxAt(Linux.AT_FDCWD, dst, Linux.AT_SYMLINK_NOFOLLOW, out var stx);
      Assert.Less((long)stx.Blocks * 512L, 4L << 20, "sparse file should not allocate 64 MB");
    }

    [Test]
    public void Knows_temporary_names() {
      var notes = new TempNotes(null);
      var path = notes.New(at.Path);
      var name = Paths.Name(path);
      Assert.IsTrue(Jobs.IsTemporary(name) && Transfer.IsTemp(name) && Names.Problem(name) == "");
      notes.Settled(path);
      Assert.IsFalse(Jobs.IsTemporary(name));
    }
  }
}
#endif
