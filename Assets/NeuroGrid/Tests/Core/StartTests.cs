#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  /// <summary>Starting on Linux: only one program at a time, what it was given, and the folders the desktop names. Two locks in one process are as far apart as in two.</summary>
  public class StartTests {
    TestFolder at;
    readonly List<SingleStart> starts = new List<SingleStart>();
    int asked;

    [SetUp] public void Begin() => (at, asked) = (new TestFolder("start"), 0);

    [TearDown] public void End() {
      foreach (var start in starts) start.LetGo();
      starts.Clear();
      at.Dispose();
    }

    SingleStart Make(bool answers = true) {
      var start = new SingleStart(at.Path, "eins", answer => {
        Interlocked.Increment(ref asked);
        if (answers) answer();
      });
      starts.Add(start);
      return start;
    }

    [Test] public void Another_start_shows_the_first() {
      var (first, second) = (Make(), Make());
      Assert.AreEqual((true, false), (first.Take(), second.Take()));
      Assert.AreEqual((true, 1), (second.ShowOther(2000), asked));
      // The one that was shown can be asked again, and the other one took nothing with it.
      second.LetGo();
      Assert.AreEqual((true, 2), (Make().ShowOther(2000), asked));
    }

    [Test] public void One_that_does_not_answer_keeps_nobody_from_starting() {
      Assert.IsTrue(Make(false).Take());
      var time = Stopwatch.StartNew();
      Assert.IsFalse(Make().ShowOther(600));
      Assert.That(time.ElapsedMilliseconds, Is.InRange(500, 3000));
      Assert.Greater(asked, 0);
    }

    [Test] public void Takes_the_place_of_one_that_is_ending() {
      var (first, second) = (Make(false), Make());
      Assert.IsTrue(first.Take());
      new Thread(() => {
        Thread.Sleep(400);
        first.LetGo();
      }) { IsBackground = true }.Start();
      Assert.IsFalse(second.ShowOther(10_000));
      asked = 0;
      Assert.AreEqual((true, 1), (Make().ShowOther(2000), asked), "the next start finds the second one");
    }

    [Test] public void One_that_went_on_beside_another_is_found_after_that_has_ended() {
      var (first, beside) = (Make(), Make());
      Assert.IsTrue(first.Take());
      beside.TakeLater();
      first.LetGo();
      TestFolder.Until(beside.Take, "takes the lock later");
      Assert.IsTrue(Make().ShowOther(2000));
    }

    [Test] public void A_socket_left_after_a_crash_does_no_harm() {
      using (var dead = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified)) dead.Bind(new UnixDomainSocketEndPoint(at.At("eins.sock")));
      Assert.IsTrue(File.Exists(at.At("eins.sock")));
      Assert.IsTrue(Make().Take());
      Assert.IsTrue(Make().ShowOther(2000));
    }

    [Test] public void A_program_killed_by_the_system_leaves_the_place_free() {
      var info = Linux.CleanStartInfo(Linux.FindTool("python3"), "-c",
        "import fcntl, sys, time\nf = open(sys.argv[1], 'w')\nfcntl.flock(f, fcntl.LOCK_EX)\nopen(sys.argv[2], 'w').write('ok')\ntime.sleep(20)\n", at.At("eins.lock"), at.At("bereit"));
      using var other = Process.Start(info);
      try {
        TestFolder.Until(() => File.Exists(at.At("bereit")), "locked by another process");
        Assert.IsFalse(Make().Take());
      } finally {
        other.Kill();
        other.WaitForExit(3000);
      }
      Assert.IsTrue(Make().Take());
    }

    [Test] public void Finds_the_folder_among_the_arguments() {
      string Folder(params string[] arguments) => StartArguments.Folder(arguments.Prepend("/opt/NeuroGrid").ToList());
      Assert.IsNull(Folder());
      Assert.AreEqual("/a", Folder("/a", "-force-glcore"));
      Assert.AreEqual("/a", Folder("-force-glcore", "/a"));
      Assert.AreEqual("/a", Folder("-logFile", "/tmp/log", "--desktop", "/a"));
      Assert.AreEqual("/a", Folder("-SCREEN-width", "800", "/a", "/b"));
      Assert.IsNull(Folder("-logfile", "/tmp/log"));
      Assert.IsNull(Folder("relativ"));
    }

    [Test] public void Folders_of_the_user_that_are_switched_off_are_left_out() {
      var home = Environment.GetEnvironmentVariable("HOME");
      File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"), "user-dirs.dirs"),
        "# XDG_VIDEOS_DIR=\"$HOME/nicht\"\nXDG_DESKTOP_DIR=\"$HOME/\"\nXDG_MUSIC_DIR=\"$HOME\"\nXDG_DOCUMENTS_DIR=\"$HOME/Meine Dokumente/\"\nXDG_DOWNLOAD_DIR=\"/mnt/daten/Neues\"\n");
      var folders = new UserFolders();
      Assert.AreEqual(home, folders.Home);
      Assert.IsNull(folders.Find("XDG_DESKTOP_DIR", "Desktop"));
      Assert.IsNull(folders.Find("XDG_MUSIC_DIR", "Music"));
      Assert.AreEqual(home + "/Meine Dokumente", folders.Find("XDG_DOCUMENTS_DIR", "Documents"));
      Assert.AreEqual("/mnt/daten/Neues", folders.Find("XDG_DOWNLOAD_DIR", "Downloads"));
      Assert.AreEqual(home + "/Videos", folders.Find("XDG_VIDEOS_DIR", "Videos"));
    }

    [Test] public void A_typed_path_keeps_every_character_of_the_name() {
      var home = Environment.GetEnvironmentVariable("HOME");
      Assert.AreEqual("/a/Fotos ", Paths.Typed("/a/Fotos "));
      Assert.AreEqual("/a/\"Alt\"", Paths.Typed("/a/\"Alt\""));
      Assert.AreEqual("/a/b ", Paths.Typed(" \"/a/b \" "));
      Assert.AreEqual(home, Paths.Normalize(Paths.Typed("~")));
      Assert.AreEqual(home + "/Bilder", Paths.Typed(" ~/Bilder"));
      Assert.IsNull(Paths.Typed("~fremd/x"));
      Assert.IsNull(Paths.Typed("Bilder"));
      Assert.IsNull(Paths.Typed(" "));
    }

    [Test] public void Knows_what_lies_in_the_bins_of_the_user() {
      var uid = Linux.AccountIdNum.ToString();
      var home = LinuxTrash.TestHomeTrash;
      LinuxTrash.TestTopDir = _ => "/mnt/usb";
      try {
        Assert.IsTrue(RecycleBin.Holds(home + "/files/a.txt"));
        Assert.IsTrue(RecycleBin.Holds("/mnt/usb/.Trash-" + uid + "/files/a/b"));
        Assert.IsTrue(RecycleBin.Holds("/mnt/usb/.Trash/" + uid + "/files/a"));
        foreach (var other in new[] { home + "/files", home + "/info/a.trashinfo", "/mnt/usb/.Trash-alt/a", "/mnt/usb/.Trash-" + uid + "/info/a", "/mnt/usb/x/.Trash-" + uid + "/files/a", "/mnt/usb/.Trash/a" })
          Assert.IsFalse(RecycleBin.Holds(other), other);
        // Without the switch of the tests: where $XDG_DATA_HOME says.
        LinuxTrash.TestHomeTrash = null;
        Assert.IsTrue(RecycleBin.Holds(Environment.GetEnvironmentVariable("XDG_DATA_HOME") + "/Trash/files/a.txt"));
      } finally {
        LinuxTrash.TestTopDir = null;
        LinuxTrash.TestHomeTrash = home;
      }
    }
  }
}
#endif
