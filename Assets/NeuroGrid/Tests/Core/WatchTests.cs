using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class WatchTests {
    TestFolder at;
    FolderWatch watch;
    readonly List<string> changed = new List<string>(), replaced = new List<string>();

    [SetUp]
    public void Before() {
      at = new TestFolder("watch");
      changed.Clear();
      replaced.Clear();
      watch = new FolderWatch();
      watch.Changed += path => { lock (changed) changed.Add(path); };
      watch.Replaced += path => { lock (changed) replaced.Add(path); };
    }
    [TearDown]
    public void After() {
      watch.Dispose();
      at.Dispose();
    }

    void Show(params string[] folders) => Assert.IsTrue(watch.Show(folders).Wait(5000));
    bool Told(string path) { lock (changed) return changed.Contains(path); }
    void Expect(string path, bool anew = false) {
      TestFolder.Until(() => { lock (changed) return (anew ? replaced : changed).Contains(path); }, path + " wurde nicht gemeldet");
      lock (changed) {
        changed.Clear();
        replaced.Clear();
      }
    }
    /// <summary>Waits until nothing from before can arrive any more.</summary>
    void Calm() {
      Thread.Sleep(700);
      lock (changed) {
        changed.Clear();
        replaced.Clear();
      }
    }

    [Test]
    public void ChangesArriveAndFoldersCanStillBeRenamed() {
      var deep = at.Folder("Alt", "Tief");
      at.File("Rechnung.pdf");
      Calm();
      Show(at.Path, deep);
      File.AppendAllText(at.At("Rechnung.pdf"), "2");
      Expect(at.Path);
      at.File(TestFolder.Under("Alt", "Tief", "neu.txt"));
      Expect(deep);
      Directory.Move(at.At("Alt"), at.At("Neu"));
      TestFolder.Until(() => Told(at.Path) && Told(deep), "Umbenennen nicht gemeldet");
      lock (changed) Assert.AreEqual(new[] { deep }, replaced);
    }

    [Test]
    public void EverythingIsToldTogetherAndLessOftenIfItNeverRests() {
      Calm();
      Show(at.Path);
      for (var i = 0; i < 200; i++) at.File($"{i}");
      Expect(at.Path);
      Calm();
      for (var i = 0; i < 100; i++) {
        at.File("rastlos", $"{i}");
        Thread.Sleep(30);
      }
      lock (changed) Assert.That(changed.Count, Is.InRange(1, 5));
    }

    [Test]
    public void WhatHappensInSubfoldersDoesNotCount() {
      at.Folder("a", "b");
      Calm();
      Show(at.Path);
      at.File(TestFolder.Under("a", "x"));
      at.File(TestFolder.Under("a", "b", "x"));
      Thread.Sleep(600);
      lock (changed) Assert.IsEmpty(changed);
      at.Folder("neu");
      Expect(at.Path);
    }

    [Test]
    public void OnlyWhatBelongsToAFolderOnShowIsReported() {
      // Nobody owns this drive, so nothing but this test reports anything.
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      const string root = @"Q:\", again = @"\A\datei.txt";
#else
      const string root = "/", again = "/a/datei.txt";
#endif
      string Q(params string[] names) => root + TestFolder.Under(names);
      var drive = new FolderWatch.Drive(null, root);
      void Show(params string[] folders) => drive.Show(folders.ToList(), new List<Task>());
      Show(Q("a"), Q("a", "b"));
      drive.Report(3, again);
      Assert.AreEqual((Q("a"), ""), drive.Take());
      Assert.AreEqual(("", ""), drive.Take());
      drive.Report(1, TestFolder.Under("a", "b", "c", "tief.txt"));
      drive.Report(1, TestFolder.Under("x", "datei.txt"));
      drive.Report(1, "datei.txt");
      drive.Report(3, "a");
      Assert.AreEqual(("", ""), drive.Take());
      drive.Report(5, TestFolder.Under("a", "b"));
      Assert.AreEqual((Q("a") + " " + Q("a", "b"), Q("a", "b")), drive.Take());
      drive.Report(2, "a");
      Assert.AreEqual((Q("a") + " " + Q("a", "b"), Q("a") + " " + Q("a", "b")), drive.Take());
      Show(root, Q("neu"));
      drive.Report(1, TestFolder.Under("a", "b", "datei.txt"));
      drive.Report(1, TestFolder.Under("neu", "datei.txt"));
      Assert.AreEqual((Q("neu"), ""), drive.Take());
      drive.Report(1, "datei.txt");
      Assert.AreEqual((root, ""), drive.Take());
    }

    [Test]
    public void FindsChangesEvenIfWindowsLosesTrackOfThem() {
      var full = at.Folder("voll");
      var quiet = at.Folder("ruhig");
      Calm();
      Show(quiet, full);
      Parallel.For(0, 5000, i => at.File(TestFolder.Under("voll", $"{i}")));
      Expect(full);
      Calm();
      // As when there was too much: the first folders are read again in any case, the others if their date is another one.
      var drive = new FolderWatch.Drive(null, Paths.RootOf(at.Path));
      drive.Show(Enumerable.Range(0, 12).Select(i => at.Folder($"f{i}")).ToList(), new List<Task>());
      drive.Overflow();
      Assert.AreEqual(10, drive.Take().Changed.Split(' ').Length);
      drive.Overflow();
      drive.Take();
      at.File(TestFolder.Under("f11", "neu"));
      drive.Overflow();
      StringAssert.EndsWith("f11", drive.Take().Changed);
    }

    [Test]
    public void AFolderThatTakesThePlaceOfAnotherIsReplaced() {
      var now = at.Folder("jetzt");
      var next = at.Folder("bald");
      Calm();
      Show(now);
      Directory.Move(now, now + " alt");
      Directory.Move(next, now);
      Expect(now, true);
      Calm();
      Directory.Delete(now);
      Expect(now, true);
    }

    [Test]
    public void AFolderThatIsMadeAnewIsWatchedAgain() {
      var room = at.Folder("oben", "Raum");
      Calm();
      Show(room);
      Directory.Delete(room);
      Directory.CreateDirectory(room);
      Expect(room, true);
      Calm();
      at.File(TestFolder.Under("oben", "Raum", "a"));
      Expect(room);
      // The same if it was one further up.
      Directory.Move(at.At("oben"), at.At("weg"));
      Expect(room, true);
      at.Folder("oben", "Raum");
      Expect(room, true);
      Calm();
      at.File(TestFolder.Under("oben", "Raum", "b"));
      Expect(room);
    }

    [Test]
    public void SeesWhatHappensBehindALink() {
      at.Folder("echt", "innen");
      at.Junction(at.At("link"), at.At("echt"));
      Calm();
      Show(at.At("link"), at.At("link", "innen"));
      at.File(TestFolder.Under("echt", "innen", "a"));
      Expect(at.At("link", "innen"));
      at.File(TestFolder.Under("echt", "a"));
      Expect(at.At("link"));
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [Test]
    public void LooksAtNetworkSharesByItself() {
      var near = at.Folder("nah");
      var shared = at.Shared();
      Show(near, shared, shared + @"\nah");
      at.File(@"nah\a");
      Expect(shared + @"\nah");
    }
#else
    [Test]
    public void LooksAtNetworkFoldersByItself() {
      var near = at.Folder("nah");
      var shared = at.Folder("server");
      var inside = at.Folder("server", "innen");
      Linux.TestMounts = () => new List<MountEntry> {
        new MountEntry { MountPoint = "/", FsType = "ext4", Source = "/dev/sda1", DevText = "8:1" },
        new MountEntry { MountPoint = shared, FsType = "nfs4", Source = "server:/daten", DevText = "0:99" },
      };
      try {
        Linux.ReadMounts(true);
        Assert.AreEqual(shared, Paths.RootOf(inside));
        Calm();
        Show(near, shared, inside);
        at.File(TestFolder.Under("server", "innen", "a"));
        // Servers do not report, so it takes until the next look instead of a moment.
        Thread.Sleep(800);
        lock (changed) Assert.IsEmpty(changed);
        Expect(inside);
      } finally {
        Linux.TestMounts = null;
        Linux.ReadMounts(true);
      }
    }

    [Test]
    public void ALinkThatLeadsElsewhereIsReplaced() {
      at.Folder("eins");
      at.Folder("zwei");
      at.Junction(at.At("link"), at.At("eins"));
      Calm();
      Show(at.At("link"));
      File.Delete(at.At("link"));
      at.Junction(at.At("link"), at.At("zwei"));
      Expect(at.At("link"), true);
      Calm();
      at.File(TestFolder.Under("eins", "a"));
      Thread.Sleep(600);
      lock (changed) Assert.IsEmpty(changed);
      at.File(TestFolder.Under("zwei", "a"));
      Expect(at.At("link"));
    }

    [Test]
    public void NothingIsMissedWhileOtherFoldersAreShown() {
      var stays = at.Folder("bleibt");
      var file = at.File(TestFolder.Under("bleibt", "a"));
      var other = at.Folder("anders");
      // Changes in place do not alter the date of the folder, so only a watch without a gap can see them.
      for (var i = 0; i < 6; i++) {
        using var own = new FolderWatch();
        var told = false;
        own.Changed += path => told |= path == stays;
        Assert.IsTrue(own.Show(new[] { stays }).Wait(5000));
        for (var n = 0; n < 40; n++) own.Show(n % 2 == 0 ? new[] { stays, other } : new[] { stays });
        File.AppendAllText(file, "x");
        for (var n = 0; n < 40; n++) own.Show(n % 2 == 0 ? new[] { stays, other } : new[] { stays });
        TestFolder.Until(() => Volatile.Read(ref told), $"Runde {i} nicht gemeldet", 3000);
      }
    }
#endif

    [Test]
    public void FoldersNoLongerOnShowAreSilentAndMissingOnesAreFine() {
      var old = at.Folder("alt");
      Calm();
      Show(old, at.At("fehlt"), "", at.At("auch nicht", "da"));
      Show(at.At("fehlt"));
      at.File(TestFolder.Under("alt", "x"));
      Thread.Sleep(600);
      lock (changed) Assert.IsEmpty(changed);
      at.Folder("fehlt");
      Expect(at.At("fehlt"), true);
      watch.Dispose();
      at.File(TestFolder.Under("fehlt", "x"));
      Thread.Sleep(500);
      lock (changed) Assert.IsEmpty(changed);
      Assert.IsTrue(watch.Show(new[] { old }).IsCompleted);
    }
  }
}
