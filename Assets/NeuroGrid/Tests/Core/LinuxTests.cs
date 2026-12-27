#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  /// <summary>Linux-specific tests covering reading edge cases, CP850, mountinfo, freedesktop Trash, and all 12 Stage-4 mandatory safety cases.</summary>
  public class LinuxTests {
    [Test]
    public void RunTool_preserves_special_characters_in_arguments() {
      var tricky = new[] { "with space", "with'quote", "with\"double", "back\\slash", "äöü ß", "a,b", "new\nline", "$HOME" };
      var (rc, stdout, stderr) = Linux.RunTool("python3", new[] { "-c", "import sys; sys.stdout.buffer.write(b'\\0'.join(a.encode('utf-8') for a in sys.argv[1:]))" }.Concat(tricky).ToArray(), 5000, default);
      Assert.AreEqual(0, rc, stderr);
      var parsed = Encoding.UTF8.GetString(stdout).Split('\0');
      CollectionAssert.AreEqual(tricky, parsed);
    }

    [Test]
    public void Cp850_decodes_german_umlauts_without_editor_codepages() {
      // CP850: ä=0x84, ö=0x94, ü=0x81, Ä=0x8E, Ö=0x99, Ü=0x9A, ß=0xE1
      var decoded = Linux.OldText(new byte[] { 0x84, 0x94, 0x81, 0x8E, 0x99, 0x9A, 0xE1 });
      Assert.AreEqual("äöüÄÖÜß", decoded);
    }

    [Test]
    public void MountInfo_deduplicates_btrfs_subvolumes_and_filters_pseudo_fs() {
      const string sample =
        "27 1 0:25 /@ / rw,noatime shared:1 - btrfs /dev/sdb2 rw,subvol=/@\n" +
        "58 27 0:25 /@home /home rw,noatime shared:2 - btrfs /dev/sdb2 rw,subvol=/@home\n" +
        "51 27 0:26 / /proc rw,nosuid - proc proc rw\n" +
        "45 27 0:27 / /sys rw,nosuid - sysfs sysfs rw\n" +
        "62 27 0:31 / /tmp rw,nosuid - tmpfs tmpfs rw\n" +
        "90 27 8:33 / /run/media/user/USB\\040Stick rw - vfat /dev/sdc1 rw\n" +
        "95 27 0:94 / /run/user/1000/doc rw - fuse.portal portal rw\n";
      var mounts = Linux.ParseMountInfo(sample);
      var gates = Linux.ComputeGates(mounts);
      CollectionAssert.AreEqual(new[] { "/", "/run/media/user/USB Stick" }, gates);
    }

    [Test]
    public void Names_follow_linux_rules() {
      Assert.AreEqual("", Names.Problem("a\\b:c\nd."));
      Assert.AreEqual("", Names.Problem("con"));
      Assert.AreEqual("", Names.Problem("aux "));
      Assert.AreEqual("", Names.Problem(new string('a', 255)));
      Assert.AreNotEqual("", Names.Problem(new string('a', 256)));
      Assert.AreNotEqual("", Names.Problem("ä".PadRight(128, 'ä'))); // > 255 bytes
      Assert.AreNotEqual("", Names.Problem("a/b"));
      Assert.AreNotEqual("", Names.Problem("a\0b"));
      Assert.AreNotEqual("", Names.Problem("."));
      Assert.AreNotEqual("", Names.Problem(".."));
    }

    [Test]
    public void Invalid_utf8_round_trips_and_blocks_mutations() {
      var raw = new byte[] { (byte)'b', (byte)'a', (byte)'d', 0xFF, 0xFE, (byte)'x' };
      var decoded = Linux.FromBytes(raw, out var lossless);
      Assert.IsFalse(lossless);
      Assert.IsTrue(Linux.HasRawBytes(decoded));
      var back = Linux.ToBytesZ(decoded);
      CollectionAssert.AreEqual(raw.Concat(new byte[] { 0 }).ToArray(), back);
      Assert.AreNotEqual("", Names.Problem(decoded));
    }

    [Test]
    public void Special_filenames_and_10000_entries_can_be_listed() {
      using var test = new TestFolder("linux-read");
      test.File("back\\slash.txt", "1");
      test.File("new\nline.txt", "2");
      test.File("A.txt", "upper");
      test.File("a.txt", "lower");
      var big = test.Folder("many");
      for (var i = 0; i < 10_000; i++) File.WriteAllBytes(Path.Combine(big, $"f{i:00000}.txt"), Array.Empty<byte>());

      var listing = Disk.List(test.Path, CancellationToken.None).Result;
      Assert.IsTrue(listing.Files.Any(f => f.Name == "back\\slash.txt"));
      Assert.IsTrue(listing.Files.Any(f => f.Name == "new\nline.txt"));
      Assert.IsTrue(listing.Files.Any(f => f.Name == "A.txt"));
      Assert.IsTrue(listing.Files.Any(f => f.Name == "a.txt"));

      var bigListing = Disk.List(big, CancellationToken.None).Result;
      Assert.AreEqual(10_000, bigListing.Files.Count);
    }

    [Test]
    public void Symlink_loop_and_locked_folder_do_not_hang() {
      using var test = new TestFolder("linux-loop");
      var a = test.Folder("a");
      var b = test.Folder("b");
      test.Junction(Path.Combine(a, "to-b"), b);
      test.Junction(Path.Combine(b, "to-a"), a);
      var listing = Disk.List(a, CancellationToken.None).Result;
      Assert.AreEqual(1, listing.Folders.Count);
      Assert.IsTrue(listing.Folders[0].IsLink);

      var locked = test.Folder("locked");
      test.Lock(locked, true);
      try {
        Assert.AreEqual(Trouble.Denied, TestFolder.Fails(Disk.List(locked, CancellationToken.None)));
      } finally {
        test.Lock(locked, false);
      }
    }

    // --- Stage-4 Mandatory Safety Cases ---

    [Test]
    public void Mandatory_01_Race_target_appears_never_overwrites() {
      using var test = new TestFolder("m01-race");
      var src = test.File("src.txt", "new");
      var dst = test.File("dst.txt", "existing");
      Assert.Catch<Fail>(() => Linux.Move(src, dst));
      Assert.AreEqual("existing", File.ReadAllText(dst));
      Assert.AreEqual("new", File.ReadAllText(src));
    }

    [Test]
    public void Mandatory_02_Cross_device_move_keeps_original_if_changed() {
      using var test = new TestFolder("m02-xdev");
      var src = test.File("orig.txt", "hello");
      var targetDir = test.Folder("dst");
      var tree = Transfer.Collect(src, new Quiet());
      var temp = Transfer.TempPath(targetDir, "000000111111");
      Transfer.CopyTree(tree, temp, Path.Combine(targetDir, "orig.txt"), new Transfer.Copying { Flow = new Quiet(), Strict = true });
      File.WriteAllText(src, "CHANGED!");
      var (left, changed) = Transfer.RemoveOriginals(tree, new Quiet());
      Assert.AreEqual(1, left);
      Assert.IsTrue(changed);
      Assert.AreEqual("CHANGED!", File.ReadAllText(src));
    }

    [Test]
    public void Mandatory_03_Full_disk_mid_copy_leaves_original_intact_and_no_leftover() {
      using var test = new TestFolder("m03-full");
      var src = test.File("big.bin", new string('x', 8192));
      var dst = Path.Combine(test.Path, "big-copy.bin");
      Linux.TestFullAfterBytes = 1024;
      try {
        Assert.Catch<Fail>(() => Linux.CopyFile(src, dst, _ => true));
      } finally {
        Linux.TestFullAfterBytes = null;
      }
      Assert.IsTrue(File.Exists(src));
      Assert.IsFalse(File.Exists(dst));
    }

    [Test]
    public void Mandatory_04_Deleting_or_moving_symlink_keeps_target_untouched() {
      using var test = new TestFolder("m04-sym");
      var real = test.File("target.txt", "precious");
      var link = Path.Combine(test.Path, "link.txt");
      Linux.CreateSymlink(link, real);
      var moved = Path.Combine(test.Path, "link-moved.txt");
      Linux.Move(link, moved);
      Assert.IsTrue(Linux.Delete(moved, f => f.IsLink));
      Assert.IsTrue(File.Exists(real));
      Assert.AreEqual("precious", File.ReadAllText(real));
    }

    [Test]
    public void Mandatory_05_Folder_replaced_by_symlink_during_delete_does_not_escape() {
      using var test = new TestFolder("m05-sym-dir");
      var outside = test.Folder("outside");
      var victim = Path.Combine(outside, "keep.txt");
      File.WriteAllText(victim, "safe");
      var fake = Path.Combine(test.Path, "fake-dir");
      Linux.CreateSymlink(fake, outside);
      Assert.IsFalse(Linux.Delete(fake, f => f.IsFolder && !f.IsLink));
      Assert.IsTrue(File.Exists(victim));
      Assert.AreEqual("safe", File.ReadAllText(victim));
    }

    [Test]
    public void Mandatory_06_Case_sensitive_copy_delete_and_undo() {
      using var test = new TestFolder("m06-case");
      var srcA = test.File("A.txt", "UPPER");
      var srca = test.File("a.txt", "lower");
      var dst = test.Folder("dst");
      using var jobs = new Jobs(new JobTools { Home = Path.Combine(test.Path, ".notes"), Bin = LinuxTrash.Real });
      var copy = jobs.Copy(new[] { srcA, srca }, dst);
      TestFolder.Until(() => copy.Finished, "copy finished");
      Assert.AreEqual(JobState.Done, copy.State, copy.Message);
      Assert.AreEqual("UPPER", File.ReadAllText(Path.Combine(dst, "A.txt")));
      Assert.AreEqual("lower", File.ReadAllText(Path.Combine(dst, "a.txt")));

      var trash = jobs.Trash(new[] { Path.Combine(dst, "A.txt") });
      TestFolder.Until(() => trash.Finished, "trash finished");
      Assert.AreEqual(JobState.Done, trash.State, trash.Message);
      Assert.IsFalse(File.Exists(Path.Combine(dst, "A.txt")));
      Assert.IsTrue(File.Exists(Path.Combine(dst, "a.txt")));

      var undo = jobs.Undo();
      TestFolder.Until(() => undo.Finished, "undo finished");
      Assert.AreEqual(JobState.Done, undo.State, undo.Message);
      Assert.AreEqual("UPPER", File.ReadAllText(Path.Combine(dst, "A.txt")));
    }

    [Test]
    public void Mandatory_07_Folder_into_itself_via_symlink_is_refused() {
      using var test = new TestFolder("m07-self");
      var dir = test.Folder("dir");
      var sub = test.Folder("dir", "sub");
      var linkToSub = Path.Combine(test.Path, "link-to-sub");
      Linux.CreateSymlink(linkToSub, sub);
      Assert.Catch<Fail>(() => Guard.Source(dir, Linux.RealPath(linkToSub)));
      Assert.Catch<Fail>(() => Guard.Source(dir, Linux.RealPath(sub)));
    }

    [Test]
    public void Mandatory_08_Delete_without_trash_leaves_file_in_place() {
      using var test = new TestFolder("m08-nobin");
      var file = test.File("keep.txt", "stay");
      LinuxTrash.TestDisableTrash = _ => true;
      try {
        using var jobs = new Jobs(new JobTools { Home = Path.Combine(test.Path, ".notes"), Bin = LinuxTrash.Real });
        var job = jobs.Trash(new[] { file });
        TestFolder.Until(() => job.Finished, "trash job finished");
        Assert.IsTrue(File.Exists(file));
        Assert.AreEqual("stay", File.ReadAllText(file));
      } finally {
        LinuxTrash.TestDisableTrash = null;
      }
    }

    [Test]
    public void Mandatory_09_Folder_with_mountpoint_inside_cannot_be_moved_or_deleted() {
      using var test = new TestFolder("m09-mount");
      var parent = test.Folder("parent");
      var inner = test.Folder("parent", "mounted");
      Linux.TestMounts = () => new List<MountEntry> {
        new MountEntry { MountPoint = "/", FsType = "btrfs", Source = "/dev/sda1", DevText = "0:25" },
        new MountEntry { MountPoint = inner, FsType = "ext4", Source = "/dev/sdb1", DevText = "8:17" },
      };
      try {
        Assert.Catch<Fail>(() => Guard.Touchable(parent));
        Assert.Catch<Fail>(() => Linux.Move(parent, Path.Combine(test.Path, "moved")));
        Assert.Catch<Fail>(() => Linux.Delete(parent, _ => true));
      } finally {
        Linux.TestMounts = null;
      }
    }

    [Test]
    public void Mandatory_10_Crash_between_delete_rename_and_unlink_recovers_original() {
      using var test = new TestFolder("m10-recover");
      var notesHome = test.Folder(".notes");
      var file = test.File("victim.txt", "intact");
      var temp = Path.Combine(test.Path, ".neurogrid-del-dead00112233.rm");
      File.Move(file, temp);
      var delNote = Path.Combine(notesHome, "deleting-dead00-abc123.txt");
      File.WriteAllText(delNote, file + "\t" + temp + "\n");

      TempNotes.RecoverPendingDeletes(notesHome);
      Assert.IsTrue(File.Exists(file));
      Assert.IsFalse(File.Exists(temp));
      Assert.AreEqual("intact", File.ReadAllText(file));
    }

    [Test]
    public void Mandatory_11_Fallback_when_rename_noreplace_unsupported() {
      using var test = new TestFolder("m11-fallback");
      var f1 = test.File("f1.txt", "one");
      var f2 = Path.Combine(test.Path, "f2.txt");
      var d1 = test.Folder("d1");
      var d2 = Path.Combine(test.Path, "d2");
      var dExisting = test.Folder("dExisting");
      File.WriteAllText(Path.Combine(dExisting, "inside.txt"), "keep");
      Linux.TestNoRenameNoReplace = true;
      try {
        Linux.Move(f1, f2);
        Assert.AreEqual("one", File.ReadAllText(f2));
        Assert.IsFalse(File.Exists(f1));

        Linux.Move(d1, d2);
        Assert.IsTrue(Directory.Exists(d2));
        Assert.IsFalse(Directory.Exists(d1));

        Assert.Catch<Fail>(() => Linux.Move(d2, dExisting));
        Assert.IsTrue(Directory.Exists(d2));
        Assert.AreEqual("keep", File.ReadAllText(Path.Combine(dExisting, "inside.txt")));
      } finally {
        Linux.TestNoRenameNoReplace = false;
      }
    }

    [Test]
    public void Mandatory_12_Unfinished_copy_note_is_found_after_crash() {
      using var test = new TestFolder("m12-leftover");
      var notesHome = test.Folder(".notes");
      var target = test.Folder("target");
      var tmpName = ".neurogrid-dead00112233.tmp";
      var tmpPath = Path.Combine(target, tmpName);
      File.WriteAllText(tmpPath, "partial");
      File.WriteAllText(Path.Combine(notesHome, "unfinished-dead00-12345678.txt"), target);

      var leftovers = TempNotes.Find(notesHome);
      Assert.AreEqual(1, leftovers.Count);
      Assert.AreEqual(tmpPath, leftovers[0].Path);
    }

    [Test]
    public void Real_two_process_flock_detects_live_program() {
      using var test = new TestFolder("flock-2proc");
      var notesHome = test.Folder(".notes");
      using var notes = new TempNotes(notesHome);
      var lockFile = Path.Combine(notesHome, "unfinished-ab12cd-999999.txt");
      var readyFile = Path.Combine(test.Path, "ready");
      var info = Linux.CleanStartInfo(Linux.FindTool("python3"), "-c",
        "import fcntl, sys, time\n" +
        "f = open(sys.argv[1], 'w')\n" +
        "fcntl.flock(f, fcntl.LOCK_EX)\n" +
        "open(sys.argv[2], 'w').write('ok')\n" +
        "time.sleep(10)\n",
        lockFile, readyFile);
      using var proc = System.Diagnostics.Process.Start(info);
      try {
        TestFolder.Until(() => File.Exists(readyFile), "child locked file");
        Assert.IsTrue(TempNotes.IsBeingMade(".neurogrid-ab12cd112233.tmp".AsSpan()));
      } finally {
        try { proc.Kill(); proc.WaitForExit(3000); } catch { }
      }
      Assert.IsFalse(TempNotes.IsBeingMade(".neurogrid-ab12cd112233.tmp".AsSpan()));
    }

    [Test]
    public void Real_sigkill_during_pending_delete_recovers() {
      using var test = new TestFolder("sigkill-del");
      var notesHome = test.Folder(".notes");
      var victim = test.File("victim.txt", "precious-bytes");
      var temp = Path.Combine(test.Path, ".neurogrid-del-beef00112233.rm");
      var delNote = Path.Combine(notesHome, "deleting-beef00-112233.txt");
      var readyFile = Path.Combine(test.Path, "ready");
      var info = Linux.CleanStartInfo(Linux.FindTool("python3"), "-c",
        "import os, sys, time\n" +
        "orig, tmp, note, ready = sys.argv[1:5]\n" +
        "open(note, 'w').write(orig + '\\t' + tmp + '\\n')\n" +
        "os.rename(orig, tmp)\n" +
        "open(ready, 'w').write('renamed')\n" +
        "time.sleep(30)\n",
        victim, temp, delNote, readyFile);
      using var proc = System.Diagnostics.Process.Start(info);
      TestFolder.Until(() => File.Exists(readyFile), "child renamed before kill");
      proc.Kill(); // sends SIGKILL on Linux
      proc.WaitForExit(3000);
      Assert.IsFalse(File.Exists(victim));
      Assert.IsTrue(File.Exists(temp));

      TempNotes.RecoverPendingDeletes(notesHome);
      Assert.IsTrue(File.Exists(victim));
      Assert.IsFalse(File.Exists(temp));
      Assert.AreEqual("precious-bytes", File.ReadAllText(victim));
    }

    [Test]
    public void Real_sigkill_during_copy_leaves_leftover_and_keeps_original() {
      using var test = new TestFolder("sigkill-copy");
      var notesHome = test.Folder(".notes");
      var target = test.Folder("target");
      var original = test.File("orig.bin", "original-data");
      var tmpPath = Path.Combine(target, ".neurogrid-cafe00112233.tmp");
      var noteFile = Path.Combine(notesHome, "unfinished-cafe00-112233.txt");
      var readyFile = Path.Combine(test.Path, "ready");
      var info = Linux.CleanStartInfo(Linux.FindTool("python3"), "-c",
        "import fcntl, sys, time\n" +
        "target, tmp, note, ready = sys.argv[1:5]\n" +
        "f = open(note, 'w'); f.write(target + '\\n'); f.flush()\n" +
        "fcntl.flock(f, fcntl.LOCK_EX)\n" +
        "open(tmp, 'wb').write(b'partial')\n" +
        "open(ready, 'w').write('copying')\n" +
        "time.sleep(30)\n",
        target, tmpPath, noteFile, readyFile);
      using var proc = System.Diagnostics.Process.Start(info);
      TestFolder.Until(() => File.Exists(readyFile), "child started partial copy");
      proc.Kill(); // sends SIGKILL on Linux
      proc.WaitForExit(3000);

      var leftovers = TempNotes.Find(notesHome);
      Assert.AreEqual(1, leftovers.Count);
      Assert.AreEqual(tmpPath, leftovers[0].Path);
      Assert.AreEqual("original-data", File.ReadAllText(original));
    }

    [Test]
    public void Cross_device_move_between_cache_and_tmp_keeps_integrity() {
      using var test = new TestFolder("xdev-real");
      var tmpRoot = "/tmp/neurogrid-xdev-" + Guid.NewGuid().ToString("N").Substring(0, 8);
      if (Linux.Look(test.Path).Dev == Linux.Look("/tmp").Dev) {
        Assert.Ignore("/tmp liegt auf demselben Gerät wie ~/.cache");
        return;
      }
      var prevWriteRoot = Linux.TestWriteRoot;
      var prevEnabled = Linux.WritesEnabled;
      Directory.CreateDirectory(tmpRoot);
      try {
        Linux.WritesEnabled = true; // allow both test.Path and tmpRoot strictly inside this test
        var src = test.File("move-me.txt", "across-devices-ok");
        using var jobs = new Jobs(new JobTools { Home = Path.Combine(test.Path, ".notes"), Bin = LinuxTrash.Real });
        var job = jobs.Move(new[] { src }, tmpRoot);
        TestFolder.Until(() => job.Finished, "xdev move finished");
        Assert.AreEqual(JobState.Done, job.State, job.Message);
        Assert.IsFalse(File.Exists(src));
        Assert.AreEqual("across-devices-ok", File.ReadAllText(Path.Combine(tmpRoot, "move-me.txt")));
      } finally {
        Linux.WritesEnabled = prevEnabled;
        Linux.TestWriteRoot = prevWriteRoot;
        try { Directory.Delete(tmpRoot, true); } catch { }
      }
    }
  }
}
#endif
