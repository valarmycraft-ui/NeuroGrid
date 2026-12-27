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
  /// <summary>Drives that do not answer. The table of mounts says that some folders of the test are such drives, and the answers of these are held back.</summary>
  public class ReachTests {
    TestFolder at;
    readonly List<MountEntry> mounts = new List<MountEntry>();
    /// <summary>Another one for each test, so that nothing known from the one before counts.</summary>
    static int number = 1000;
    volatile bool silent;

    [SetUp]
    public void Before() {
      at = new TestFolder("reach");
      mounts.Clear();
      mounts.Add(new MountEntry { MountPoint = "/", FsType = "btrfs", Source = "/dev/sda1", DevText = "0:25" });
      silent = true;
      Reach.TestSilent = _ => silent;
      Linux.TestMounts = () => mounts.ToList();
    }
    [TearDown]
    public void After() {
      Reach.TestSilent = null;
      Linux.TestMounts = null;
      Linux.ReadMounts(true);
      DiskThreads.Stay();
      at.Dispose();
    }

    string Mount(string type, params string[] names) {
      var path = at.Folder(names);
      mounts.Add(new MountEntry { MountId = ++number, MountPoint = path, FsType = type, Source = "nas:/x", DevText = "0:99" });
      Linux.ReadMounts(true);
      return path;
    }

    /// <summary>Looks for each way there whether it leads to the drive, which does not answer.</summary>
    [Test]
    public void KnowsEveryWayThatLeadsThere() {
      Mount("nfs4", "mnt", "nas");
      at.Folder("a", "b");
      Linux.CreateSymlink(at.At("a", "rauf"), "..");
      Linux.CreateSymlink(at.At("a", "b", "hin"), "../rauf/./mnt/../mnt/nas/tief");
      Linux.CreateSymlink(at.At("a", "b", "über"), at.At("a", "b", "hin"));
      Linux.CreateSymlink(at.At("a", "b", "kreis"), "kreis");
      bool To(string path, bool follow = true) => Reach.To(path, follow, Reach.Glance);
      foreach (var path in new[] { at.At("mnt", "nas"), at.At("mnt", "nas", "x"), at.At("a", "b", "hin"), at.At("a", "b", "über"), at.At("a", "rauf", "mnt", "nas") }) Assert.IsFalse(To(path), path);
      foreach (var path in new[] { "/", at.At("mnt"), at.At("mnt", "nas2"), at.At("a", "rauf"), at.At("a", "b", "kreis"), at.At("fehlt", "x"), "", null }) Assert.IsTrue(To(path), path);
      Assert.IsTrue(To(at.At("a", "b", "hin"), false), "the link itself");
      Assert.IsFalse(To(at.At("a", "b", "hin", "x"), false));
    }

    static Listing List(string path) => Disk.List(path, CancellationToken.None).Result;
    static long Took(Action what) {
      var clock = Stopwatch.StartNew();
      what();
      return clock.ElapsedMilliseconds;
    }

    [Test]
    public void ADriveThatDoesNotAnswerHoldsUpNothingButItself() {
      var nas = Mount("nfs4", "mnt", "nas");
      at.File(TestFolder.Under("mnt", "nas", "dort.txt"));
      at.Folder("mnt", "nas", "tief");
      at.Folder("mnt", "nah");
      at.Folder("links");
      Linux.CreateSymlink(at.At("links", "NAS"), nas);
      Linux.CreateSymlink(at.At("links", "tief"), "../mnt/nas/tief");
      Linux.CreateSymlink(at.At("links", "umweg"), "NAS/tief");
      Linux.CreateSymlink(at.At("links", "nah"), "../mnt/nah");
      var slowest = Took(() => {
        Assert.AreEqual(new[] { "nah", "nas" }, List(at.At("mnt")).Folders.Select(folder => folder.Name));
        var links = List(at.At("links"));
        // A drive is a folder. What is inside it nobody can tell now.
        Assert.AreEqual(("nah NAS", "tief umweg"), (string.Join(" ", links.Folders.Select(folder => folder.Name)), string.Join(" ", links.Files.Select(file => file.Name))));
        Assert.IsTrue(links.Folders.Concat(links.Files).All(link => link.IsLink));
        Assert.AreEqual(Trouble.Unreachable, TestFolder.Fails(Disk.List(nas, CancellationToken.None)));
      });
      Assert.That(slowest, Is.InRange(Reach.Glance - 50, Reach.Patience + 2000));
      // From now on it is known.
      Assert.Less(Took(() => {
        Assert.AreEqual(Trouble.Unreachable, TestFolder.Fails(Disk.List(nas, CancellationToken.None)));
        Assert.AreEqual(Trouble.Unreachable, TestFolder.Fails(Disk.List(at.At("links", "umweg"), CancellationToken.None)));
        Assert.AreEqual(Trouble.Unreachable, TestFolder.Fails(Disk.Stat(at.At("mnt", "nas", "dort.txt"))));
        Assert.AreEqual(Trouble.Unreachable, TestFolder.Fails(Disk.Glimpse(nas, CancellationToken.None)));
        Assert.AreEqual(2, Disk.Glimpse(at.At("mnt"), CancellationToken.None).Result.Folders);
        Assert.IsTrue(Previews.IsRiskyAsync(at.At("mnt", "nas", "dort.txt")).Result, "better ask");
      }), 1000);
      // Jobs wait longer, because a server may only be busy.
      var job = System.Threading.Tasks.Task.Run(() => Linux.Look(nas));
      Assert.IsFalse(job.Wait(300));
      silent = false;
      Assert.IsTrue(job.Result.IsFolder);
      Assert.AreEqual(("dort.txt", "tief"), (List(nas).Files.Single().Name, List(nas).Folders.Single().Name));
      Assert.AreEqual(4, List(at.At("links")).Folders.Count);
      Assert.IsFalse(Previews.IsRiskyAsync(at.At("mnt", "nas", "dort.txt")).Result);
    }

    [Test]
    public void SearchingAndMeasuringGoOnWithoutIt() {
      var nas = Mount("nfs4", "mnt", "nas");
      at.File(TestFolder.Under("mnt", "Suche.txt"), "12345");
      Linux.CreateSymlink(at.At("mnt", "link"), nas);
      using var searcher = new Searcher();
      var search = searcher.Start(new SearchQuery { Text = "suche", Roots = new[] { at.Path } });
      TestFolder.Until(() => search.Done, "die Suche hängt", 5000);
      Assert.AreEqual((1, 0), (search.Count, search.Unread));
      using var sizes = new Sizes();
      sizes.Ask(new[] { at.Path });
      TestFolder.Until(() => sizes.Get(at.Path).Done, "das Messen hängt", 5000);
      Assert.AreEqual((5L, false), (sizes.Get(at.Path).Bytes, sizes.Get(at.Path).Incomplete));
    }

    [Test]
    public void AHostThatDoesNotAnswerIsNotReadyUntilItDoes() {
      var nas = Mount("nfs4", "nas");
      Host Nas() => Disk.Hosts(CancellationToken.None).Result.Single(host => host.Path == nas);
      Assert.Less(Took(() => Assert.IsFalse(Nas().Ready)), 2500);
      TestFolder.Until(() => Took(() => Nas()) < 500, "die Frage bleibt offen");
      Assert.AreEqual((false, HostKind.Network), (Nas().Ready, Nas().Kind));
      silent = false;
      TestFolder.Until(() => Nas().Ready, "kommt nicht wieder");
    }

    [Test]
    public void ADriveThatIsMountedOnDemandIsNotMountedByLooking() {
      var lazy = Mount("autofs", "mnt", "bald");
      Linux.CreateSymlink(at.At("link"), lazy);
      var asked = false;
      Reach.TestSilent = _ => asked = true;
      Assert.Less(Took(() => {
        Assert.AreEqual("bald", List(at.At("mnt")).Folders.Single().Name);
        Assert.IsTrue(List(at.Path).Folders.Single(folder => folder.Name == "link").IsLink);
        Assert.IsTrue(Disk.Stat(lazy).Result.IsFolder);
      }), 1000);
      Assert.IsFalse(asked);
      // Going there does.
      Assert.AreEqual(Trouble.Unreachable, TestFolder.Fails(Disk.List(lazy, CancellationToken.None)));
      Assert.IsTrue(asked);
      Assert.AreEqual(Trouble.Unreachable, TestFolder.Fails(Disk.Stat(lazy)));
    }

    [Test]
    public void NothingIsCheckedWithAPathThatCouldNotBeResolved() {
      var nas = Mount("nfs4", "nas");
      Linux.CreateSymlink(at.At("link"), nas);
      Disk.LetGo();
      Assert.AreEqual(Trouble.Unreachable, Assert.Throws<Fail>(() => Linux.RealPath(at.At("link"))).Kind);
      var before = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
      try {
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", at.At("link"));
        Assert.IsTrue(Guard.BuildProtected(out var isWhole).Contains(at.At("link")));
        Assert.IsFalse(isWhole);
        silent = false;
        Assert.IsTrue(Guard.BuildProtected(out isWhole).Contains(nas), "the place it leads to");
        Assert.IsTrue(isWhole);
      } finally {
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", before);
      }
    }

    [Test]
    public void ATargetIsMountedBeforeItIsLookedAt() {
      silent = false;
      var lazy = Mount("autofs", "bald");
      var asked = false;
      Reach.TestSilent = _ => {
        asked = true;
        return false;
      };
      Assert.AreEqual(lazy, Guard.Target(lazy));
      Assert.IsTrue(asked);
    }

    [Test]
    public void TheTrashOfOtherDrivesIsStillShown() {
      var nas = Mount("nfs4", "nas");
      var other = Mount("ext4", "platte");
      void Bin(string trash, string name) {
        Directory.CreateDirectory(Paths.Join(trash, "files"));
        Directory.CreateDirectory(Paths.Join(trash, "info"));
        File.WriteAllText(Paths.Join(Paths.Join(trash, "files"), name), "x");
        File.WriteAllText(Paths.Join(Paths.Join(trash, "info"), name + ".trashinfo"), $"[Trash Info]\nPath={(trash == LinuxTrash.TestHomeTrash ? "/weg/" : "")}{name}\nDeletionDate=2026-01-02T03:04:05\n");
      }
      Bin(LinuxTrash.TestHomeTrash, "daheim");
      foreach (var top in new[] { nas, other }) Bin(Paths.Join(top, ".Trash-" + Linux.AccountIdNum), Paths.Name(top));
      string Names() => string.Join(" ", RecycleBin.List().Result.Select(item => item.Name).OrderBy(name => name));
      Assert.Less(Took(() => Assert.AreEqual("daheim platte", Names())), 3000);
      Assert.AreEqual(new[] { nas }, RecycleBin.Silent);
      silent = false;
      TestFolder.Until(() => Names() == "daheim nas platte", "kommt nicht wieder");
      Assert.IsEmpty(RecycleBin.Silent);
    }

    [Test]
    public void AtTheEndOfTheProgramNobodyWaitsForLong() {
      var nas = Mount("nfs4", "nas");
      Disk.LetGo();
      Assert.Less(Took(() => Assert.AreEqual(Trouble.Unreachable, TestFolder.Fails(Disk.List(nas, CancellationToken.None)))), 1000);
    }

    [Test]
    public void AskingTakesNoTimeWorthMentioning() {
      silent = false;
      var nas = Mount("nfs4", "nas");
      for (var i = 0; i < 2000; i++) at.File(TestFolder.Under("nas", $"{i}"));
      List(nas);
      var entry = mounts.Last();
      var clock = Stopwatch.StartNew();
      Assert.IsTrue(Reach.Answers(entry, Reach.Glance));
      TestContext.WriteLine($"gefragt in {clock.Elapsed.TotalMilliseconds:0.00} ms, 2000 Einträge in {Took(() => List(nas))} ms");
    }
  }
}
#endif
