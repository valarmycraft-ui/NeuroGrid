using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using Win32 = NeuroGrid.Core.Linux;
#endif

namespace NeuroGrid.Tests {
  // Many of these once lost something in Filewalker, or said something wrong about it.
  public class TransferTests : JobCase {
    static readonly DateTime Past = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc).AddTicks(1234567);

    Jobs Far() => Make(new JobTools { Move = OtherDrive });

    // What the two systems say in different ways.
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    const int DiskFull = 112, DriveGone = 64, PieceMs = 5;
    const string OddName = "punkt.";
    static long Stamp(DateTime time) => time.ToFileTimeUtc();
    static string Attachment(string name) => name;
    static List<(string Name, long Size)> Attachments(string path) => Win32.Streams(path);
    static void HardLink(string link, string file) => TestFolder.Run("cmd.exe", $"/d /c mklink /H \"{link}\" \"{file}\"");
    static void RemoveLink(string link) => Directory.Delete(link);
    /// <summary>Nobody else can read it meanwhile.</summary>
    static IDisposable Closed(string path) => new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    /// <summary>A program works with it, so that it can be read but not deleted.</summary>
    static IDisposable Used(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    static IDisposable Written(string path) => new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
    static FileCopier InPieces => Win32.CopyFile;
    static FileCopier Slowly => Win32.CopyFile;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    const int DiskFull = Linux.ENOSPC, DriveGone = Linux.ENODEV, PieceMs = 20;
    const string OddName = "pun\\kt:\n.";
    static long Stamp(DateTime time) => Linux.FromDateTime(time);
    static string Attachment(string name) => "user." + name;
    static List<(string Name, long Size)> Attachments(string path) => Linux.Xattrs(path);
    static void HardLink(string link, string file) => TestFolder.Run("ln", $"\"{file}\" \"{link}\"");
    static void RemoveLink(string link) => File.Delete(link);
    /// <summary>Nobody can read it meanwhile. Open files keep nobody out here, only rights do.</summary>
    static IDisposable Closed(string path) {
      Linux.SetMode(path, 0);
      return new Later(() => Linux.SetMode(path, 0x1A4 /* 0644 */));
    }
    /// <summary>Another program has it open for writing, so that it can be read but is not deleted.</summary>
    static IDisposable Used(string path) {
      var start = new ProcessStartInfo("sh", $"-c \"exec 3<>'{path}' && echo ready && read end\"") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true };
      var program = Process.Start(start);
      Assert.AreEqual("ready", program.StandardOutput.ReadLine());
      return new Later(() => {
        program.StandardInput.Close();
        Assert.IsTrue(program.WaitForExit(10_000));
        program.Dispose();
      });
    }
    static IDisposable Written(string path) => Used(path);
    /// <summary>As between two drives: btrfs and xfs would otherwise share the content of any file at once, and there would be nothing to stop or to measure.</summary>
    static FileCopier InPieces => (from, to, progress) => {
      Linux.TestFullAfterBytes = long.MaxValue;
      try {
        Linux.CopyFile(from, to, progress);
      } finally {
        Linux.TestFullAfterBytes = null;
      }
    };
    static FileCopier Slowly => (from, to, progress) => InPieces(from, to, bytes => {
      Thread.Sleep(5);
      return progress(bytes);
    });
    sealed class Later : IDisposable {
      readonly Action work;
      public Later(Action work) => this.work = work;
      public void Dispose() => work();
    }
#endif

    [Test] public void Copies_folders_with_everything_inside_and_undoes_that_into_the_bin() {
      at.Folder("q", "innen");
      Put("q\\innen\\x.txt");
      Put("q\\x.txt");
      Attach(At("q", "x.txt"), Win32.ZoneStream, "netz");
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      File.SetAttributes(At("q", "x.txt"), FileAttributes.Hidden | FileAttributes.ReadOnly);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Win32.SetMode(At("q", "x.txt"), 0x120 /* 0440 */);
#endif
      at.Junction(At("q", "verweis"), At("q", "innen"));
      Win32.SetTimes(At("q", "innen", "x.txt"), 0, Stamp(Past));
      Win32.SetTimes(At("q"), 0, Stamp(Past));
      var jobs = MakeWithBin();
      var job = Good(jobs.Copy(One(At("q")), Target));
      Assert.AreEqual((At("ziel", "q"), 5, 5, 20L, 20L), (job.Results.Single(), job.TotalItems, job.DoneItems, job.TotalBytes, job.DoneBytes));
      Assert.AreEqual("q\\innen\\x.txt", Read("ziel", "q", "innen", "x.txt"));
      Assert.AreEqual("netz", Attached(At("ziel", "q", "x.txt"), Win32.ZoneStream));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Assert.AreEqual(FileAttributes.Hidden | FileAttributes.ReadOnly, File.GetAttributes(At("ziel", "q", "x.txt")) & (FileAttributes.Hidden | FileAttributes.ReadOnly));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Assert.AreEqual(0x120, Win32.Look(At("ziel", "q", "x.txt")).Mode & 0x1FF);
#endif
      Assert.IsTrue(IsLink(At("ziel", "q", "verweis")));
      Assert.AreEqual((Past, Past), (Directory.GetLastWriteTimeUtc(At("ziel", "q")), File.GetLastWriteTimeUtc(At("ziel", "q", "innen", "x.txt"))));

      // The same again stands next to it, and next to the original.
      Assert.AreEqual(At("ziel", "q (2)"), Good(jobs.Copy(One(At("q")), Target)).Results.Single());
      Assert.AreEqual(At("ziel", "q (2)", "innen"), Win32.ReadLink(At("ziel", "q (2)", "verweis")).Written);
      Assert.AreEqual(Past, Directory.GetLastWriteTimeUtc(At("ziel", "q (2)")));
      Assert.AreEqual(At("q (2)"), Good(jobs.Copy(One(At("q")), at.Path)).Results.Single());
      for (var i = 0; i < 3; i++) Good(jobs.Undo());
      Assert.AreEqual(("", "bin q ziel", ""), (List("ziel"), List(), jobs.UndoLabel));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Assert.AreEqual(6, Directory.GetFileSystemEntries(At("bin")).Length);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Assert.AreEqual((3, 3), (Directory.GetFileSystemEntries(At("bin", "files")).Length, Directory.GetFileSystemEntries(At("bin", "info")).Length));
#endif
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
      RemoveLink(At("ziel", "q", "verweis"));
      Put("ziel\\q\\verweis", "eigener Text");
      Bad(jobs.Undo());
      Assert.AreEqual("eigener Text", Read("ziel", "q", "verweis"));

      Good(jobs.Copy(One(At("q")), at.Path));
      RemoveLink(At("q", "verweis"));
      Directory.Delete(At("q"), true);
      Bad(jobs.Undo());
      Assert.AreEqual("leer verweis", List("q (2)"));
    }

    [Test] public void Copies_what_can_be_read_and_says_what_is_missing() {
      at.Folder("q");
      Put("q\\a.txt");
      Put("q\\zu.txt");
      using var held = Closed(At("q", "zu.txt"));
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
      Win32.SetTimes(At("q", "a.txt"), Stamp(Past), Stamp(Past));
      File.SetAttributes(At("q", "a.txt"), FileAttributes.ReadOnly);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      File.SetAttributes(At("q"), FileAttributes.ReadOnly | FileAttributes.Directory);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Win32.SetMode(At("q"), 0x1C8 /* 0710 */);
#endif
      var jobs = Far();
      var job = Good(jobs.Move(One(At("q")), Target));
      Assert.AreEqual((7L, 7L, 3, 3), (job.TotalBytes, job.DoneBytes, job.TotalItems, job.DoneItems));
      Assert.AreEqual(("ziel", "a.txt leer"), (List(), List("ziel", "q")));
      var facts = Win32.Look(At("ziel", "q", "a.txt"));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Assert.AreEqual((Stamp(Past), Stamp(Past), 1u), (facts.Created, facts.Modified, facts.Attributes & 1));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      // Nobody can choose when a file was created here.
      Assert.AreEqual((Stamp(Past), 0, 0x1C8), (facts.Modified, facts.Mode & 0x92 /* 0222 */, Win32.Look(At("ziel", "q")).Mode & 0x1FF));
#endif
      Good(jobs.Undo());
      Assert.AreEqual(("q ziel", "", "q\\a.txt"), (List(), List("ziel"), Read("q", "a.txt")));
    }

    [Test] public void Removing_an_original_leaves_other_hard_links_as_they_were() {
      Put("a.txt");
      HardLink(At("b.txt"), At("a.txt"));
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
            throw Fail.Of(DiskFull);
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
        throw Fail.Of(DriveGone);
      } });
      StringAssert.Contains("nicht erreichbar", Bad(jobs.Copy(One(At("q")), Target)).Message);
      Assert.AreEqual((1, ""), (asked, List("ziel")));
    }

    [Test] public void Stops_in_the_middle_of_a_large_file_and_tidies_up() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      PutLarge("gross.bin", 2L << 30);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      File.WriteAllBytes(At("gross.bin"), new byte[64 << 20]);
#endif
      foreach (var move in new[] { false, true }) {
        var jobs = Make(new JobTools { Move = OtherDrive, Copy = Slowly });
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
      Win32.SetTimes(At("gross.bin"), 0, Stamp(Past));
      var seen = new List<long>();
      Job job = null;
      var jobs = Make(new JobTools { Copy = (from, to, progress) => InPieces(from, to, bytes => {
        var go = progress(bytes);
        if (job != null) seen.Add(job.DoneBytes);
        // Slow enough for a measurement.
        Thread.Sleep(PieceMs);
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
      Win32.SetTimes(At("film.bin"), 0, Stamp(Past));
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
      Assert.AreEqual(new[] { (Attachment("über"), 3L) }, Attachments(At("日本 ä.txt")));
      Assert.IsEmpty(Attachments(at.Path));
      Assert.Throws<Fail>(() => Attachments(At("fehlt")));
    }

    [Test] public void A_folder_that_cannot_be_read_does_not_cost_the_others_what_belongs_to_them() {
      at.Folder("q", ".git");
      at.Folder("q", "geheim");
      Attach(At("q", ".git"), "notiz", "x");
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.SetAttributes(At("q", ".git"), Win32.AttributeHidden);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Win32.SetMode(At("q", ".git"), 0x1C8 /* 0710 */);
#endif
      at.Lock(At("q", "geheim"), true);
      try {
        StringAssert.Contains("geheim", Bad(Make().Copy(One(At("q")), Target), JobState.Partly).Message);
        Assert.AreEqual("x", Attached(At("ziel", "q", ".git"), "notiz"));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Assert.IsTrue((Win32.Look(At("ziel", "q", ".git")).Attributes & Win32.AttributeHidden) != 0);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        Assert.AreEqual(0x1C8, Win32.Look(At("ziel", "q", ".git")).Mode & 0x1FF);
#endif
        Bad(Far().Move(One(At("q")), At("ziel", "q")));
      } finally {
        at.Lock(At("q", "geheim"), false);
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        // The copy has the same rights.
        at.Lock(At("ziel", "q", "geheim"), false);
#endif
      }
    }

    [Test] public void A_move_that_left_something_behind_can_be_undone() {
      at.Folder("q");
      Put("q\\zu.txt", "zu");
      Put("q\\offen.txt", "offen");
      var jobs = Far();
      using (Used(At("q", "offen.txt"))) {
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
      using (Written(At("a.txt"))) return work();
    }

    [Test] public void Handles_very_long_paths_and_names_that_NET_would_change() {
      var deep = new List<string> { "q" };
      for (var i = 0; i < 8; i++) deep.Add(new string((char)('a' + i), 40));
      at.Folder(deep.ToArray());
      at.File(string.Join(Paths.SepText, deep) + Paths.SepText + OddName, "am Ende");
      var jobs = Far();
      Good(jobs.Copy(One(At("q")), Target));
      Good(jobs.Move(One(At("q")), At("ziel", "q")));
      Assert.IsFalse(Is("q"));
      using (var reader = new StreamReader(Win32.OpenRead(At("ziel", "q", string.Join(Paths.SepText, deep), OddName)))) Assert.AreEqual("am Ende", reader.ReadToEnd());
    }

    [Test] public void Knows_its_temporary_names() {
      var notes = new TempNotes(null);
      var path = notes.New(Paths.RootOf(at.Path));
      var name = Paths.Name(path);
      Assert.IsTrue(Jobs.IsTemporary(name) && Transfer.IsTemp(name) && Names.Problem(name) == "");
      Assert.IsFalse(Transfer.IsTemp("neurogrid.tmp") || Transfer.IsTemp(".neurogrid-x.tmp"));
      notes.Settled(path);
      Assert.IsFalse(Jobs.IsTemporary(name));
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [Test, Explicit("Needs another drive: set NEUROGRID_OTHER_DRIVE to an empty folder there.")] public void Moves_to_a_real_other_drive() {
      var other = Environment.GetEnvironmentVariable("NEUROGRID_OTHER_DRIVE");
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    [Test] public void Moves_to_a_real_other_drive() {
      // Mostly in memory, which counts as a drive of its own.
      var other = "/tmp/neurogrid-test-" + Guid.NewGuid().ToString("N");
      if (Linux.Look("/tmp").Dev == Linux.Look(at.Path).Dev) Assert.Ignore("no other drive here");
      Directory.CreateDirectory(other);
      using var tidy = new Later(() => Directory.Delete(other, true));
#endif
      Assert.IsTrue(Directory.Exists(other));
      at.Folder("q", "innen");
      Put("q\\innen\\a.txt");
      var jobs = Make();
      Good(jobs.Move(One(At("q")), other));
      Assert.IsTrue(File.Exists(Path.Combine(other, "q", "innen", "a.txt")) && !Is("q"));
      Good(jobs.Undo());
      Assert.AreEqual(("q\\innen\\a.txt", 0), (Read("q", "innen", "a.txt"), Directory.GetFileSystemEntries(other).Length));
    }

#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    // Only on Linux

    /// <summary>Not in pieces, as on btrfs and xfs, but at once.</summary>
    [Test] public void Copies_that_share_their_content_are_complete_and_independent() {
      var data = new byte[(3 << 20) + 5];
      new Random(1).NextBytes(data);
      File.WriteAllBytes(At("a.bin"), data);
      var jobs = Make();
      var job = Good(jobs.Copy(One(At("a.bin")), Target));
      Assert.AreEqual((data.LongLength, data.LongLength), (job.TotalBytes, job.DoneBytes));
      Assert.IsTrue(data.AsSpan().SequenceEqual(File.ReadAllBytes(At("ziel", "a.bin"))));
      File.WriteAllText(At("a.bin"), "neu");
      Assert.IsTrue(data.AsSpan().SequenceEqual(File.ReadAllBytes(At("ziel", "a.bin"))));
      Bad(jobs.Undo());
      Assert.AreEqual("a.bin", List("ziel"));
    }

    [Test] public void Relative_links_and_links_with_detours_keep_their_text() {
      at.Folder("q", "innen");
      at.Folder("qx");
      Put("q\\innen\\x.txt", "deep");
      var goals = new Dictionary<string, string> {
        { "a", "innen/x.txt" }, { "b", "../ziel" }, { "c", "fehlt" }, { "d", "back\\slash\n" },
        { "e", At("q") + "/../qx" }, { "f", At("qx") }, { "g", "/" },
      };
      foreach (var (name, goal) in goals) Linux.CreateSymlink(At("q", name), goal);
      Linux.CreateSymlink(At("q", "selbst"), At("q"));
      Linux.CreateSymlink(At("q", "tief"), At("q", "innen") + "/");
      var jobs = MakeWithBin(1 << 20);
      Good(jobs.Copy(One(At("q")), Target));
      foreach (var (name, goal) in goals) Assert.AreEqual(goal, Linux.ReadLink(At("ziel", "q", name)).Written);
      Assert.AreEqual((At("ziel", "q"), At("ziel", "q", "innen") + "/"), (Linux.ReadLink(At("ziel", "q", "selbst")).Written, Linux.ReadLink(At("ziel", "q", "tief")).Written));
      Assert.AreEqual("deep", Read("ziel", "q", "a"));
      Good(jobs.Undo());
      Assert.AreEqual("", List("ziel"));
    }

    [Test] public void Copies_sparse_file_without_expanding() {
      var sparse = At("sparse.bin");
      using (var fs = new FileStream(sparse, FileMode.CreateNew)) {
        fs.SetLength(64L << 20);
        fs.Position = 1024;
        fs.WriteByte(42);
      }
      foreach (var copy in new FileCopier[] { Linux.CopyFile, InPieces }) {
        var dst = At("sparse-copy.bin");
        copy(sparse, dst, _ => true);
        Assert.AreEqual(64L << 20, new FileInfo(dst).Length);
        using (var fs = File.OpenRead(dst)) {
          fs.Position = 1024;
          Assert.AreEqual(42, fs.ReadByte());
        }
        Linux.StatxAt(Linux.AT_FDCWD, dst, Linux.AT_SYMLINK_NOFOLLOW, out var stx);
        Assert.Less((long)stx.Blocks * 512L, 4L << 20, "sparse file should not allocate 64 MB");
        File.Delete(dst);
      }
    }

    /// <summary>Windows ignores this attribute of folders, but here nothing can be removed from such a folder.</summary>
    [Test] public void Write_protected_folders_are_copied_and_the_copy_goes_again() {
      at.Folder("q", "innen");
      Put("q\\innen\\a.txt");
      Linux.CreateSymlink(At("q", "innen", "verweis"), At("q", "innen", "a.txt"));
      const int closed = 0x16D /* 0555 */;
      Linux.SetMode(At("q", "innen"), closed);
      Linux.SetMode(At("q"), closed);
      try {
        var jobs = Make();
        Put("ziel\\q", "vergeben");
        Good(jobs.Copy(One(At("q")), Target));
        Assert.AreEqual((closed, closed), (Linux.Look(At("ziel", "q (2)")).Mode & 0x1FF, Linux.Look(At("ziel", "q (2)", "innen")).Mode & 0x1FF));
        Assert.AreEqual(At("ziel", "q (2)", "innen", "a.txt"), Linux.ReadLink(At("ziel", "q (2)", "innen", "verweis")).Written);
        Good(jobs.Undo());
        Assert.AreEqual("q", List("ziel"));

        // What was changed stays, and stays protected.
        Good(jobs.Copy(One(At("q")), Target));
        var changed = At("ziel", "q (2)", "innen", "a.txt");
        File.WriteAllText(changed, "bearbeitet");
        Bad(jobs.Undo());
        Assert.AreEqual(("bearbeitet", closed), (File.ReadAllText(changed), Linux.Look(At("ziel", "q (2)", "innen")).Mode & 0x1FF));
      } finally {
        foreach (var folder in new[] { At("q"), At("ziel", "q (2)") }) {
          if (!Directory.Exists(folder)) continue;
          Linux.SetMode(folder, 0x1ED);
          Linux.SetMode(Path.Combine(folder, "innen"), 0x1ED);
        }
      }
    }

    [Test] public void Rights_can_be_given_back_but_never_through_a_link() {
      at.Folder("zu");
      Linux.SetMode(At("zu"), 0);
      at.Junction(At("verweis"), At("zu"));
      Linux.SetMode(At("verweis"), 0x1ED);
      Assert.AreEqual(0, Linux.Look(At("zu")).Mode & 0x1FF);
      Linux.SetMode(At("zu"), 0x1ED);
      Assert.AreEqual(0x1ED, Linux.Look(At("zu")).Mode & 0x1FF);
    }

    [Test] public void Attributes_of_write_protected_files_come_along() {
      Put("a.txt");
      Attach(At("a.txt"), "notiz", "wichtig");
      Linux.SetMode(At("a.txt"), 0x100 /* 0400 */);
      Good(Far().Move(One(At("a.txt")), Target));
      Assert.AreEqual(("ziel", "wichtig", 0x100), (List(), Attached(At("ziel", "a.txt"), "notiz"), Linux.Look(At("ziel", "a.txt")).Mode & 0x1FF));
    }

    [Test] public void What_cannot_be_removed_is_not_copied_to_another_drive_first() {
      at.Folder("q", "innen");
      Put("q\\innen\\a.txt");
      Linux.SetMode(At("q", "innen"), 0x16D /* 0555 */);
      try {
        var jobs = Far();
        StringAssert.Contains("innen", Bad(jobs.Move(One(At("q")), Target)).Message);
        Assert.AreEqual(("", "innen", "a.txt", ""), (List("ziel"), List("q"), List("q", "innen"), jobs.UndoLabel));
      } finally {
        Linux.SetMode(At("q", "innen"), 0x1ED);
      }
    }

    [Test] public void A_finished_copy_that_is_not_wanted_goes_even_if_it_is_write_protected() {
      at.Folder("q");
      Put("q\\a.txt");
      Linux.SetMode(At("q"), 0x16D /* 0555 */);
      var jobs = Make(new JobTools { Copy = (from, to, progress) => {
        Linux.CopyFile(from, to, progress);
        Put("ziel\\q", "war schneller");
      } });
      try {
        Assert.AreEqual(1, Good(jobs.Copy(One(At("q")), Target, ConflictRule.Skip)).Skipped);
        Assert.AreEqual(("q", "war schneller"), (List("ziel"), Read("ziel", "q")));
      } finally {
        Linux.SetMode(At("q"), 0x1ED);
      }
    }
#endif
  }
}
