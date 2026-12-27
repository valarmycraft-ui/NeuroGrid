#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  /// <summary>What can go wrong only on Linux when something is moved or deleted: drives that come and go, rights, notes, and filesystems that can do less.</summary>
  public class LinuxWriteTests : JobCase {
    [TearDown] public void Forget() {
      Linux.TestMounts = null;
      Linux.TestNoRenameNoReplace = false;
      Linux.TestAfterDeleteRename = null;
      TempNotes.notesHome = null;
      Linux.InvalidateMountCache();
    }

    static List<MountEntry> Table(params string[] points) =>
      points.Prepend("/").Select((point, i) => new MountEntry { MountPoint = point, FsType = "ext4", Source = "/dev/sd" + i, DevText = "8:" + i }).ToList();
    static void Mount(params string[] points) {
      Linux.TestMounts = () => Table(points);
      Linux.ReadMounts(true);
    }
    /// <summary>As if a drive was pulled out: its content is gone, and the folder it was mounted at stays.</summary>
    void Unmount(string name) {
      Directory.Move(At(name), At(name + " weg"));
      at.Folder(name);
      Mount();
    }
    void MountAgain(string name) {
      Remove(At(name));
      Directory.Move(At(name + " weg"), At(name));
      Mount(At(name));
    }
    Jobs Far(string home = null, FileCopier copy = null) => Make(new JobTools { Move = OtherDrive, Home = home, Copy = copy ?? Linux.CopyFile });
    static void Fifo(string path) => TestFolder.Run("mkfifo", $"\"{path}\"");

    // The mount table

    [Test] public void Nothing_is_touched_while_it_is_unknown_what_is_mounted() {
      at.Folder("q", "daten");
      Mount(At("q", "daten"));
      Linux.TestMounts = () => new List<MountEntry>();
      Assert.Catch<Fail>(() => Linux.HasMountInside(At("q")));
      Assert.Catch<Fail>(() => Linux.IsMountPoint(At("q"), true));
      Assert.Catch<Fail>(() => Guard.Touchable(At("q")));
      Assert.Catch<Fail>(() => Linux.Move(At("q"), At("w")));
      Assert.Catch<Fail>(() => Linux.Delete(At("q"), _ => true));
      Bad(Make().Rename(At("q"), "w"));
      Assert.IsTrue(Is("q", "daten"));
      // To show something, what was known last is better than nothing.
      Assert.IsTrue(Linux.ReadMounts(true).Exists(mount => mount.MountPoint == At("q", "daten")));
      Assert.IsTrue(Linux.IsMountPoint(At("q", "daten")));
    }

    [Test] public void Copying_and_packing_stop_at_another_drive_even_behind_a_link() {
      at.Folder("echt", "d", "stick");
      Put("echt\\d\\stick\\fremd.txt");
      Put("echt\\d\\a.txt");
      at.Junction(At("verweis"), At("echt"));
      Mount(At("echt", "d", "stick"));
      StringAssert.Contains("eingehängt", Bad(Make().Copy(One(At("verweis", "d")), Target), JobState.Partly).Message);
      Assert.AreEqual("a.txt", List("ziel", "d"));
      Bad(Make().Zip(One(At("verweis", "d")), Target, "x"), JobState.Partly);
      Assert.IsFalse(Archives.Read(At("ziel", "x.zip")).Result.Entries.Any(entry => entry.Path.Contains("fremd")));
    }

    [Test] public void Folders_around_those_of_the_user_are_protected_as_well() {
      var documents = At("Daten", "Dokumente");
      Directory.CreateDirectory(documents);
      File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"), "user-dirs.dirs"), $"XDG_DOCUMENTS_DIR=\"{documents}\"\n");
      var kept = Guard.BuildProtected();
      Assert.IsTrue(Guard.IsKept(kept, documents));
      Assert.IsTrue(Guard.IsKept(kept, At("Daten")));
      Assert.IsFalse(Guard.IsKept(kept, At("Daten2")));
      Assert.IsFalse(Guard.IsKept(kept, Path.Combine(documents, "Brief.txt")));
    }

    // Undoing without the drive

    [Test] public void Undoing_a_move_waits_for_the_drive_it_came_from() {
      at.Folder("nas", "x");
      Put("nas\\x\\a.txt", "einzig");
      Put("nas\\b.txt", "oben");
      Mount(At("nas"));
      var jobs = Make();
      Good(jobs.Move(One(At("nas", "x", "a.txt")), Target));
      Good(jobs.Move(One(At("nas", "b.txt")), Target));
      Unmount("nas");
      // Its folder is there, but it is another one.
      StringAssert.Contains("nicht erreichbar", Bad(jobs.Undo()).Message);
      Assert.AreEqual(("", "a.txt b.txt"), (List("nas"), List("ziel")));
      MountAgain("nas");
      Good(jobs.Undo());
      Unmount("nas");
      Bad(jobs.Undo());
      Assert.AreEqual(("", "a.txt"), (List("nas"), List("ziel")));
      MountAgain("nas");
      // The folder itself may be gone, as long as the drive is there.
      Directory.Delete(At("nas", "x"));
      Good(jobs.Undo());
      Assert.AreEqual(("einzig", "b.txt x", ""), (Read("nas", "x", "a.txt"), List("nas"), List("ziel")));
    }

    [Test] public void Undoing_a_deletion_waits_for_the_drive_with_the_bin() {
      at.Folder("nas", "x");
      Put("nas\\x\\a.txt", "einzig");
      Mount(At("nas"));
      var home = LinuxTrash.TestHomeTrash;
      LinuxTrash.TestHomeTrash = At("gibt es nicht", "Trash");
      LinuxTrash.TestTopDir = _ => At("nas");
      try {
        using var jobs = new Jobs(new JobTools { Home = At(".notes") });
        Good(jobs.Trash(One(At("nas", "x", "a.txt"))));
        Unmount("nas");
        StringAssert.Contains("nicht erreichbar", Bad(jobs.Undo()).Message);
        Assert.AreEqual("", List("nas"));
        MountAgain("nas");
        Good(jobs.Undo());
        Assert.AreEqual("einzig", Read("nas", "x", "a.txt"));
      } finally {
        LinuxTrash.TestTopDir = null;
        LinuxTrash.TestHomeTrash = home;
      }
    }

    // Notes

    [Test] public void Notes_about_a_drive_that_is_not_there_are_kept() {
      foreach (var hasFolder in new[] { false, true }) {
        at.Folder("nas", "x");
        Put("nas\\x\\a.txt", "original");
        Mount(At("nas"));
        var home = at.Folder("daten");
        using (var temps = new TempNotes(home)) {
          // What a program leaves behind that is killed in the middle of both.
          string file = At("nas", "x", "a.txt"), temp = At("nas", "x", ".neurogrid-del-dead00112233.rm");
          TempNotes.RecordPendingDeletes(new List<(string, string)> { (file, temp) }, true);
          var copy = temps.New(At("nas", "x"));
          foreach (var note in Directory.GetFiles(home)) File.Copy(note, Paths.Join(home, Paths.Name(note).StartsWith("deleting-", StringComparison.Ordinal) ? "deleting-dead00-1.txt" : "unfinished-dead00-1.txt"));
          TempNotes.ClearPendingDelete(file, temp);
          temps.Settled(copy);
          temps.Close();
          File.Move(file, temp);
          File.WriteAllText(At("nas", "x", ".neurogrid-dead00112233.tmp"), "halb");
        }
        Assert.AreEqual("deleting-dead00-1.txt unfinished-dead00-1.txt", List("daten"));

        Unmount("nas");
        if (hasFolder) at.Folder("nas", "x");
        Assert.IsEmpty(TempNotes.Find(home));
        Assert.AreEqual("deleting-dead00-1.txt unfinished-dead00-1.txt", List("daten"), "still to do");

        MountAgain("nas");
        Assert.AreEqual(At("nas", "x", ".neurogrid-dead00112233.tmp"), TempNotes.Find(home).Single().Path);
        Assert.AreEqual(("original", "unfinished-dead00-1.txt"), (Read("nas", "x", "a.txt"), List("daten")));
        File.Delete(At("nas", "x", ".neurogrid-dead00112233.tmp"));
        Assert.IsEmpty(TempNotes.Find(home));
        Assert.AreEqual("", List("daten"));
        Remove(At("nas"));
      }
    }

    [Test] public void Notes_still_know_the_drive_when_it_went_during_the_work() {
      var folder = at.Folder("nas", "x");
      Mount(At("nas"));
      var home = at.Folder("daten");
      using (var temps = new TempNotes(home)) {
        File.WriteAllText(temps.New(folder), "halb");
        Unmount("nas");
        // Both write the note again, now that the drive is gone.
        temps.Settled(temps.New(at.Path));
        temps.Close();
      }
      Assert.IsEmpty(TempNotes.Find(home));
      Assert.AreEqual(1, Directory.GetFiles(home).Length, "still to do");
      MountAgain("nas");
      Assert.AreEqual(folder, Paths.Parent(TempNotes.Find(home).Single().Path));
    }

    [Test] public void What_was_changed_under_its_other_name_stays() {
      at.Folder("q");
      foreach (var name in new[] { "a", "b", "c" }) Put("q\\" + name, "alt");
      Linux.TestAfterDeleteRename = (from, temp) => {
        if (from != At("q", "b")) return;
        // Same size, and the old time again.
        var time = File.GetLastWriteTimeUtc(temp);
        TestFolder.Run("sh", $"-c \"touch -r '{temp}' '{At("zeit")}'; printf neu > '{temp}'; touch -r '{At("zeit")}' '{temp}'\"");
        Assert.AreEqual(time, File.GetLastWriteTimeUtc(temp));
      };
      Bad(Far(At("daten")).Move(One(At("q")), Target), JobState.Partly);
      Assert.AreEqual(("b", "neu", "a b c", "alt"), (List("q"), Read("q", "b"), List("ziel", "q"), Read("ziel", "q", "b")));
    }

    [Test] public void Nothing_loses_its_name_without_a_note() {
      Put("datei");
      Put("a.txt");
      // No folder for notes can be made there, as if the drive was full.
      var home = At("datei", "daten");
      var renamed = 0;
      Linux.TestAfterDeleteRename = (_, _) => renamed++;
      StringAssert.Contains("notieren", Assert.Catch<Fail>(() => {
        using var notes = new TempNotes(home);
        Linux.Delete(At("a.txt"), _ => true);
      }).Message);
      Assert.AreEqual(0, renamed);
      Bad(Far(home).Move(One(At("a.txt")), Target), JobState.Partly);
      Assert.AreEqual(("a.txt", 0), (Read("a.txt"), renamed));
      // What is no loss still goes: that is what the drive may be full of.
      Bad(Far(home, (from, to, progress) => {
        Linux.CopyFile(from, to, progress);
        throw Fail.Of(Linux.ENOSPC);
      }).Copy(One(At("a.txt")), At("ziel")));
      Assert.AreEqual("a.txt", List("ziel"));
    }

    [Test] public void Originals_are_noted_before_and_removed_many_at_once() {
      at.Folder("q", "innen");
      for (var i = 0; i < 250; i++) Put($"q\\{(i % 2 == 0 ? "innen\\" : "")}{i:000}.txt");
      var home = At("daten");
      var notes = new HashSet<string>();
      var count = 0;
      var watch = new Stopwatch();
      Linux.TestAfterDeleteRename = (from, temp) => {
        if (count++ == 0) watch.Start();
        var note = Directory.GetFiles(home, "deleting-*").Single();
        notes.Add(note);
        StringAssert.Contains($"\n{from}\t{temp}\t", File.ReadAllText(note));
      };
      Good(Far(home).Move(One(At("q")), Target));
      Assert.AreEqual((250, 1, "daten ziel", 126), (count, notes.Count, List(), Directory.GetFileSystemEntries(At("ziel", "q")).Length));
      // It took 53 ms for each before.
      Assert.Less(watch.ElapsedMilliseconds, 5000);
      Assert.IsEmpty(Directory.GetFiles(home, "deleting-*"));
    }

    [Test] public void One_that_cannot_go_does_not_keep_the_others() {
      at.Folder("q");
      foreach (var name in new[] { "a", "b", "c", "d", "e" }) Put("q\\" + name);
      Process program = null;
      Linux.TestAfterDeleteRename = (from, _) => {
        if (from == At("q", "d")) throw new Cancelled();
        if (program != null) return;
        // After all were looked at, and before it is the turn of this one.
        program = Process.Start(new ProcessStartInfo("sh", $"-c \"exec 3<>'{At("q", "b")}' && echo ready && read end\"") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true });
        Assert.AreEqual("ready", program.StandardOutput.ReadLine());
      };
      try {
        Bad(Far(At("daten")).Move(One(At("q")), Target), JobState.Partly);
        Assert.AreEqual(("b d", "a b c d e", "b"), (List("q"), List("ziel", "q"), Read("q", "b").Substring(2)));
        Assert.IsEmpty(Directory.GetFiles(At("daten"), "deleting-*"));
      } finally {
        program?.StandardInput.Close();
        program?.WaitForExit(10_000);
        program?.Dispose();
      }
    }

    // Filesystems that can do less

    [Test] public void Moves_and_tidies_up_where_renaming_without_replacing_is_unknown() {
      at.Folder("q", "innen");
      Put("q\\innen\\a.txt");
      Put("q\\b.txt");
      at.Junction(At("q", "verweis"), "b.txt");
      Linux.TestNoRenameNoReplace = true;
      Good(Far(At("daten")).Move(One(At("q")), Target));
      Assert.AreEqual(("daten ziel", "b.txt innen verweis"), (List(), List("ziel", "q")));
      // A half copy goes as well.
      Bad(Far(At("daten"), (from, to, progress) => {
        Linux.CopyFile(from, to, progress);
        if (Paths.Name(from) == "a.txt") throw Fail.Of(Linux.ENOSPC);
      }).Copy(One(At("ziel", "q")), at.Folder("voll")));
      Assert.AreEqual("", List("voll"));
      // What is not meant keeps its name.
      Assert.IsFalse(Linux.Delete(At("ziel", "q", "b.txt"), _ => false));
      Assert.AreEqual(("b.txt innen verweis", "q\\b.txt"), (List("ziel", "q"), Read("ziel", "q", "b.txt")));
    }

    [Test] public void A_crash_between_two_names_of_one_file_is_tidied_up() {
      var home = at.Folder("daten");
      Put("a.txt", "x");
      var temp = At(".neurogrid-del-dead00112233.rm");
      TestFolder.Run("ln", $"\"{At("a.txt")}\" \"{temp}\"");
      File.WriteAllText(Paths.Join(home, "deleting-dead00-1.txt"), $"{At("a.txt")}\t{temp}\t/\n");
      TempNotes.RecoverPendingDeletes(home);
      Assert.AreEqual(("a.txt daten ziel", "x", ""), (List(), Read("a.txt"), List("daten")));
      // Something else with that name is not touched, and neither is the original.
      File.WriteAllText(temp, "y");
      File.WriteAllText(Paths.Join(home, "deleting-dead00-1.txt"), $"{At("a.txt")}\t{temp}\t/\n");
      TempNotes.RecoverPendingDeletes(home);
      Assert.AreEqual(("x", "y", "deleting-dead00-1.txt"), (Read("a.txt"), File.ReadAllText(temp), List("daten")));
    }

    // Rights

    /// <summary>One line of a list of who may do what.</summary>
    static byte[] Line(ushort kind, ushort rights, uint who = uint.MaxValue) => BitConverter.GetBytes(kind).Concat(BitConverter.GetBytes(rights)).Concat(BitConverter.GetBytes(who)).ToArray();
    static byte[] Rights(params byte[][] lines) => BitConverter.GetBytes(2).Concat(lines.SelectMany(line => line)).ToArray();
    /// <summary>u::rwx, u:1:rw-, g::---, m::rw-, o::---: the group has no access, although its bits say so.</summary>
    static byte[] ForOne => Rights(Line(1, 7), Line(2, 6, 1), Line(4, 0), Line(0x10, 6), Line(0x20, 0));

    [Test] public void Lists_of_who_may_do_what_come_along() {
      const string access = "system.posix_acl_access", later = "system.posix_acl_default";
      at.Folder("q");
      if (!Linux.TryWriteXattr(At("q"), access, ForOne)) Assert.Ignore("no such lists here");
      Assert.IsTrue(Linux.TryWriteXattr(At("q"), later, ForOne));
      Put("q\\a.txt");
      Assert.IsTrue(Linux.TryWriteXattr(At("q", "a.txt"), access, ForOne));
      Good(Far().Move(One(At("q")), Target));
      foreach (var path in new[] { At("ziel", "q"), At("ziel", "q", "a.txt") }) {
        CollectionAssert.AreEqual(ForOne, Linux.ReadXattr(path, access), path);
        Assert.AreEqual(0x1F0 /* rwxrw---- */, Linux.Look(path).Mode & 0x1FF, path);
      }
      CollectionAssert.AreEqual(ForOne, Linux.ReadXattr(At("ziel", "q"), later));
    }

    [Test] public void Without_such_a_list_nobody_gets_more_rights() {
      Assert.AreEqual(0x1C0, Linux.ModeWithoutList(0x1F0, ForOne));
      // The mask limits the group: g::rwx, m::r--, o::r--.
      Assert.AreEqual(0x1E4, Linux.ModeWithoutList(0x1E4, Rights(Line(1, 7), Line(2, 7, 1), Line(4, 7), Line(0x10, 4), Line(0x20, 4))));
      // One is kept out: u:1:---.
      Assert.AreEqual(0x1C0, Linux.ModeWithoutList(0x1ED, Rights(Line(1, 7), Line(2, 0, 1), Line(4, 5), Line(0x10, 5), Line(0x20, 5))));
    }

    // The bin

    [Test] public void Pipes_and_locked_folders_go_into_the_bin() {
      Fifo(At("rohr"));
      at.Folder("projekt", "zu");
      Fifo(At("projekt", "rohr"));
      at.Lock(At("projekt", "zu"), true);
      // What a link leads to is on another drive.
      at.Junction(At("verweis"), "/proc/self");
      var all = new[] { At("rohr"), At("projekt"), At("verweis") };
      using var jobs = new Jobs(new JobTools { Home = At(".notes") });
      Assert.IsEmpty(Conflicts.CheckTrash(all).Result);
      Good(jobs.Trash(all));
      Assert.IsFalse(Is("rohr") || Is("projekt") || Is("verweis"));
      Good(jobs.Undo());
      Assert.AreEqual("/proc/self", Linux.ReadLink(At("verweis")).Written);
      Assert.IsTrue(Linux.Look(At("rohr")).IsSpecial && Linux.Look(At("projekt", "rohr")).IsSpecial);
      at.Lock(At("projekt", "zu"), false);
    }
  }
}
#endif
