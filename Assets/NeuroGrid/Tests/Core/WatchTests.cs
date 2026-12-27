#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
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
      at.File(@"Alt\Tief\neu.txt");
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
      at.File(@"a\x");
      at.File(@"a\b\x");
      Thread.Sleep(600);
      lock (changed) Assert.IsEmpty(changed);
      at.Folder("neu");
      Expect(at.Path);
    }

    [Test]
    public void OnlyWhatBelongsToAFolderOnShowIsReported() {
      // There is no such drive, so nothing but this test reports anything.
      var drive = new FolderWatch.Drive(null, @"Q:\");
      void Show(params string[] folders) => drive.Show(folders.ToList(), new List<Task>());
      Show(@"Q:\a", @"Q:\a\b");
      drive.Report(3, @"\A\datei.txt");
      Assert.AreEqual((@"Q:\a", ""), drive.Take());
      Assert.AreEqual(("", ""), drive.Take());
      drive.Report(1, @"a\b\c\tief.txt");
      drive.Report(1, @"x\datei.txt");
      drive.Report(1, @"datei.txt");
      drive.Report(3, @"a");
      Assert.AreEqual(("", ""), drive.Take());
      drive.Report(5, @"a\b");
      Assert.AreEqual((@"Q:\a Q:\a\b", @"Q:\a\b"), drive.Take());
      drive.Report(2, @"a");
      Assert.AreEqual((@"Q:\a Q:\a\b", @"Q:\a Q:\a\b"), drive.Take());
      Show(@"Q:\", @"Q:\neu");
      drive.Report(1, @"a\b\datei.txt");
      drive.Report(1, @"neu\datei.txt");
      Assert.AreEqual((@"Q:\neu", ""), drive.Take());
      drive.Report(1, @"datei.txt");
      Assert.AreEqual((@"Q:\", ""), drive.Take());
    }

    [Test]
    public void FindsChangesEvenIfWindowsLosesTrackOfThem() {
      var full = at.Folder("voll");
      var quiet = at.Folder("ruhig");
      Calm();
      Show(quiet, full);
      Parallel.For(0, 5000, i => at.File($@"voll\{i}"));
      Expect(full);
      Calm();
      // As when there was too much: the first folders are read again in any case, the others if their date is another one.
      var drive = new FolderWatch.Drive(null, @"C:\");
      drive.Show(Enumerable.Range(0, 12).Select(i => at.Folder($"f{i}")).ToList(), new List<Task>());
      drive.Overflow();
      Assert.AreEqual(10, drive.Take().Changed.Split(' ').Length);
      drive.Overflow();
      drive.Take();
      at.File(@"f11\neu");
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
    public void SeesWhatHappensBehindALink() {
      at.Folder("echt", "innen");
      at.Junction(at.At("link"), at.At("echt"));
      Calm();
      Show(at.At("link"), at.At("link", "innen"));
      at.File(@"echt\innen\a");
      Expect(at.At("link", "innen"));
      at.File(@"echt\a");
      Expect(at.At("link"));
    }

    [Test]
    public void LooksAtNetworkSharesByItself() {
      var near = at.Folder("nah");
      var shared = at.Shared();
      Show(near, shared, shared + @"\nah");
      at.File(@"nah\a");
      Expect(shared + @"\nah");
    }

    [Test]
    public void FoldersNoLongerOnShowAreSilentAndMissingOnesAreFine() {
      var old = at.Folder("alt");
      Calm();
      Show(old, at.At("fehlt"), "", at.At("auch nicht", "da"));
      Show(at.At("fehlt"));
      at.File(@"alt\x");
      Thread.Sleep(600);
      lock (changed) Assert.IsEmpty(changed);
      at.Folder("fehlt");
      Expect(at.At("fehlt"), true);
      watch.Dispose();
      at.File(@"fehlt\x");
      Thread.Sleep(500);
      lock (changed) Assert.IsEmpty(changed);
      Assert.IsTrue(watch.Show(new[] { old }).IsCompleted);
    }
  }
}
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System.Collections.Generic;
using System.IO;
using System.Threading;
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
    void Expect(string path, bool anew = false) {
      TestFolder.Until(() => { lock (changed) return (anew ? replaced : changed).Contains(path); }, path + " wurde nicht gemeldet");
      lock (changed) {
        changed.Clear();
        replaced.Clear();
      }
    }
    void Calm() {
      Thread.Sleep(500);
      lock (changed) {
        changed.Clear();
        replaced.Clear();
      }
    }

    [Test]
    public void ChangesArriveViaInotify() {
      var deep = at.Folder("Alt", "Tief");
      var file = at.File("Rechnung.pdf");
      Calm();
      Show(at.Path, deep);
      File.AppendAllText(file, "2");
      Expect(at.Path);
      File.WriteAllText(Path.Combine(deep, "neu.txt"), "hi");
      Expect(deep);
    }

    [Test]
    public void FoldersNoLongerOnShowAreSilent() {
      var old = at.Folder("alt");
      Calm();
      Show(old);
      Show(at.Path);
      File.WriteAllText(Path.Combine(old, "x"), "1");
      Thread.Sleep(500);
      lock (changed) Assert.IsFalse(changed.Contains(old));
      watch.Dispose();
    }
  }
}
#endif
