using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class SizesTests {
    TestFolder at;
    readonly List<Sizes> open = new List<Sizes>();

    [OneTimeSetUp]
    public void Before() {
      at = new TestFolder("size");
      // wide: 100 folders with 3 subfolders each, 10 bytes per folder = 1 + 100 + 300 folders.
      for (var i = 0; i < 300; i++) {
        at.Folder("wide", $"a{i % 100}", $"b{i % 3}{i}");
        File.WriteAllText(at.At("wide", $"a{i % 100}", $"b{i % 3}{i}", "f"), "0123456789");
      }
      for (var i = 0; i < 100; i++) File.WriteAllText(at.At("wide", $"a{i}", "f"), "0123456789");
      at.Folder("small", "x", "y");
      File.WriteAllText(at.At("small", "x", "y", "f"), "abc");
      at.Folder("empty");
      at.Junction(at.At("small", "loop"), at.Path);
    }
    [OneTimeTearDown] public void After() => at.Dispose();
    [TearDown]
    public void Close() {
      foreach (var sizes in open) sizes.Dispose();
      open.Clear();
    }

    Sizes New(Func<string, List<Sizes.Visited>> visit = null) {
      var sizes = new Sizes(visit);
      open.Add(sizes);
      return sizes;
    }

    static Measured[] Measure(Sizes sizes, params string[] paths) {
      sizes.Ask(paths);
      TestFolder.Until(() => paths.All(path => sizes.Get(path).Done), "measuring did not finish");
      return paths.Select(sizes.Get).ToArray();
    }
    static long[] Bytes(params Measured[] sizes) => sizes.Select(size => size.Bytes).ToArray();
    static List<Sizes.Visited> One(string path, long bytes, params string[] folders) => new List<Sizes.Visited> { new Sizes.Visited { Path = path, Bytes = bytes, Folders = folders.ToList(), Complete = true } };

    [Test]
    public void AddsUpSubfoldersAndIgnoresLinks() {
      var sizes = New();
      Assert.AreEqual(-1, sizes.Get(at.Path).Bytes);
      Assert.AreEqual(new[] { 4003L, 4000, 3, 0 }, Bytes(Measure(sizes, at.Path, at.At("wide"), at.At("small"), at.At("empty"))));
      Assert.IsFalse(sizes.Get(at.Path).Incomplete);
      Assert.IsFalse(sizes.Busy);
    }

    [Test]
    public void OverlappingRequestsInAnyOrderNeverCountTwice() {
      for (var round = 0; round < 10; round++) {
        var sizes = New();
        var inner = Enumerable.Range(0, 20).Select(i => at.At("wide", $"a{i}")).ToArray();
        // Children first and possibly still running when the parent is asked for.
        if (round % 2 == 1) Measure(sizes, inner);
        else sizes.Ask(inner);
        Assert.AreEqual(new[] { 4003L }.Concat(inner.Select(_ => 40L)), Bytes(Measure(sizes, new[] { at.Path }.Concat(inner).ToArray())));
        // Folders whose details were dropped are measured again.
        Assert.AreEqual(new[] { 10L, 3 }, Bytes(Measure(sizes, at.At("wide", "a7", "b17"), at.At("small", "x", "y"))));
        Assert.AreEqual(4003, Measure(sizes, at.Path)[0].Bytes);
      }
    }

    [Test]
    public void KeepsSmallFoldersThatWereAskedForTogetherWithTheirParent() {
      var sizes = New();
      Measure(sizes, at.At("small"), at.At("small", "x"), at.At("small", "x", "y"));
      Thread.Sleep(100);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Assert.AreEqual(new[] { 3L, 3, 3 }, Bytes(sizes.Get(at.At("small")), sizes.Get(at.At("small", "x")), sizes.Get(at.At("SMALL", "x", "y"))));
#else
      Assert.AreEqual(new[] { 3L, 3, 3 }, Bytes(sizes.Get(at.At("small")), sizes.Get(at.At("small", "x")), sizes.Get(at.At("small", "x", "y"))));
#endif
    }

    [Test]
    public void ProgressOnlyGrowsAndIsTold() {
      var sizes = New();
      var told = 0;
      sizes.Changed += () => Interlocked.Increment(ref told);
      sizes.Ask(new[] { at.Path });
      long last = 0;
      TestFolder.Until(() => {
        var size = sizes.Get(at.Path);
        Assert.IsTrue(size.Bytes >= last && size.Bytes <= 4003);
        last = size.Bytes;
        return size.Done;
      }, "does not end");
      TestFolder.Until(() => Volatile.Read(ref told) > 0, "not told");
      Thread.Sleep(600);
      var after = Volatile.Read(ref told);
      Thread.Sleep(600);
      Assert.AreEqual(after, Volatile.Read(ref told), "silent when there is nothing new");
    }

    [Test]
    public void MissingFoldersFinishAsIncomplete() {
      var size = Measure(New(), at.At("fehlt"))[0];
      Assert.AreEqual((0L, true, true), (size.Bytes, size.Done, size.Incomplete));
    }

    [Test]
    public void ForgettingUpdatesAFolderAndEverythingAbove() {
      var sizes = New();
      var paths = new[] { at.Path, at.At("small"), at.At("small", "x"), at.At("wide") };
      Assert.AreEqual(new[] { 4003L, 3, 3, 4000 }, Bytes(Measure(sizes, paths)));
      File.WriteAllText(at.At("small", "x", "neu"), "12345");
      try {
        Assert.AreEqual(new[] { 4003L, 3, 3, 4000 }, Bytes(Measure(sizes, paths)));
        sizes.Forget(new[] { at.At("small", "x") });
        // Without being asked again.
        TestFolder.Until(() => paths.All(path => sizes.Get(path).Done), "not measured again");
        Assert.AreEqual(new[] { 4008L, 8, 8, 4000 }, Bytes(paths.Select(sizes.Get).ToArray()));
      } finally {
        File.Delete(at.At("small", "x", "neu"));
      }
      sizes.Reset();
      Assert.AreEqual(new[] { 4003L, 3, 3, 4000 }, Bytes(Measure(sizes, paths)));
    }

    [Test]
    public void ForgettingWhileMeasuringNeitherHangsNorMiscounts() {
      var sizes = New();
      for (var i = 0; i < 40; i++) {
        sizes.Ask(new[] { at.Path, at.At("wide", "a5") });
        if (i % 4 == 0) sizes.Reset();
        else sizes.Forget(new[] { at.At("wide", "a5") });
        Thread.Sleep(i % 7);
      }
      Assert.AreEqual(new[] { 4003L, 40 }, Bytes(Measure(sizes, at.Path, at.At("wide", "a5"))));
    }

    [Test]
    public void ALockedSubfolderMakesEverythingAboveIncomplete() {
      var locked = at.Folder("locked", "a", "b");
      File.WriteAllText(at.At("locked", "f"), "1234567");
      at.Lock(locked, true);
      try {
        var sizes = New();
        Measure(sizes, locked);
        var both = Measure(sizes, at.At("locked"), at.At("locked", "a"));
        Assert.AreEqual(new[] { (7L, true, true), (0L, true, true) }, both.Select(size => (size.Bytes, size.Done, size.Incomplete)));
      } finally {
        at.Lock(locked, false);
        Directory.Delete(at.At("locked"), true);
      }
    }

    [Test]
    public void ADriveThatDoesNotAnswerLeavesOthersAloneAndHasOneThread() {
      using var never = new ManualResetEvent(false);
      var asked = new ConcurrentBag<string>();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var sizes = New(path => {
        asked.Add(path);
        if (path[0] == 'N') never.WaitOne();
        return One(path, 1);
      });
      var stuck = new[] { @"N:\a", @"N:\b", @"N:\c" };
      sizes.Ask(stuck);
      sizes.Ask(stuck.Append(@"C:\x"));
      TestFolder.Until(() => sizes.Get(@"C:\x").Done, "held up");
      Assert.AreEqual(1, asked.Count(path => path[0] == 'N'));
      Assert.IsTrue(sizes.Busy);
      never.Set();
      TestFolder.Until(() => stuck.All(path => sizes.Get(path).Done), "does not go on");
#else
      Linux.TestMounts = () => new List<MountEntry> {
        new MountEntry { MountPoint = "/", FsType = "btrfs", Source = "/dev/sda1", DevText = "0:25" },
        new MountEntry { MountPoint = "/mnt/slow", FsType = "nfs4", Source = "server:/share", DevText = "0:99" },
      };
      try {
        Linux.ReadMounts(true);
        var sizes = New(path => {
          asked.Add(path);
          if (path.StartsWith("/mnt/slow/")) never.WaitOne();
          return One(path, 1);
        });
        var stuck = new[] { "/mnt/slow/a", "/mnt/slow/b", "/mnt/slow/c" };
        sizes.Ask(stuck);
        sizes.Ask(stuck.Append("/home/x"));
        TestFolder.Until(() => sizes.Get("/home/x").Done, "held up");
        Assert.AreEqual(1, asked.Count(path => path.StartsWith("/mnt/slow/")));
        Assert.IsTrue(sizes.Busy);
        never.Set();
        TestFolder.Until(() => stuck.All(path => sizes.Get(path).Done), "does not go on");
      } finally {
        Linux.TestMounts = null;
        Linux.InvalidateMountCache();
      }
#endif
    }

    [Test]
    public void StopsWhenNobodyAsksAnyMore() {
      var count = 0;
      var sep = Paths.SepText;
      var root = Path.DirectorySeparatorChar == '\\' ? @"C:\endlos" : "/endlos";
      var sizes = New(path => {
        Interlocked.Increment(ref count);
        Thread.Sleep(1);
        return One(path, 1, path + sep + "a", path + sep + "b");
      });
      sizes.Ask(new[] { root });
      TestFolder.Until(() => Volatile.Read(ref count) > 5, "does not start");
      sizes.Ask(Array.Empty<string>());
      Thread.Sleep(50);
      var then = Volatile.Read(ref count);
      Thread.Sleep(100);
      Assert.AreEqual(then, Volatile.Read(ref count));
    }

    [Test]
    public void LateResultsOfAForgottenFolderDoNotDisturbTheNewMeasurement() {
      using var asked = new ManualResetEvent(false);
      using var go = new ManualResetEvent(false);
      var first = true;
      var sep = Paths.SepText;
      var root = Path.DirectorySeparatorChar == '\\' ? @"C:\f" : "/f";
      var sizes = New(path => {
        if (path == root) return One(path, 0, root + sep + "1", root + sep + "2");
        if (path == root + sep + "1") {
          if (first) {
            first = false;
            asked.Set();
            go.WaitOne();
            return One(path, 100, root + sep + "1" + sep + "alt");
          }
          return One(path, 0, root + sep + "1" + sep + "i", root + sep + "1" + sep + "n");
        }
        if (path == root + sep + "1" + sep + "i") return One(path, 7);
        if (path == root + sep + "1" + sep + "n") return One(path, 1);
        if (path == root + sep + "2") return One(path, 5);
        throw new InvalidOperationException(path);
      });
      sizes.Ask(new[] { root + sep + "1", root });
      asked.WaitOne();
      sizes.Forget(new[] { root + sep + "1" });
      go.Set();
      Assert.AreEqual(13, Measure(sizes, root)[0].Bytes);
    }

    [Test]
    public void AReplacedFolderIsMeasuredAnewWithEverythingBelow() {
      var sizes = New();
      at.Folder("tausch", "B", "innen");
      for (var i = 0; i < 70; i++) at.Folder("tausch", $"x{i}");
      File.WriteAllText(at.At("tausch", "B", "innen", "f"), "0123456789");
      var paths = new[] { at.At("tausch"), at.At("tausch", "B"), at.At("tausch", "B", "innen") };
      Assert.AreEqual(new[] { 10L, 10, 10 }, Bytes(Measure(sizes, paths)));
      File.WriteAllText(at.At("tausch", "B", "innen", "f"), "01");
      sizes.Forget(Array.Empty<string>(), new[] { at.At("tausch", "B") });
      Assert.AreEqual(new[] { 2L, 2, 2 }, Bytes(Measure(sizes, paths)));
      Directory.Delete(at.At("tausch"), true);
    }

    [Test]
    public void AbsurdlyDeepFoldersEndAsIncompleteInsteadOfCrashing() {
      var sep = Paths.SepText;
      var root = Path.DirectorySeparatorChar == '\\' ? @"C:\t" : "/t";
      var sizes = New(path => {
        var found = new List<Sizes.Visited>();
        for (var i = 0; i < 2000; i++, path += sep + "d") found.AddRange(One(path, 1, path + sep + "d"));
        return found;
      });
      var size = Measure(sizes, root)[0];
      Assert.AreEqual((1001L, true, true), (size.Bytes, size.Done, size.Incomplete));
    }

    [Test]
    public void TakesTurnsBetweenAHugeAndASmallFolder() {
      var sep = Paths.SepText;
      var big = Path.DirectorySeparatorChar == '\\' ? @"C:\riesig" : "/riesig";
      var small = Path.DirectorySeparatorChar == '\\' ? @"C:\klein" : "/klein";
      var sizes = New(path => {
        Thread.Sleep(1);
        return path.StartsWith(big) ? One(path, 1, path + sep + "a", path + sep + "b") : One(path, 3);
      });
      sizes.Ask(new[] { big, small });
      TestFolder.Until(() => sizes.Get(small).Done, "held up", 2000);
      Assert.IsFalse(sizes.Get(big).Done);
    }
  }
}
