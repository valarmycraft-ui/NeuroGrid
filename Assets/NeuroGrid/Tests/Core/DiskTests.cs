using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class DiskTests {
    TestFolder at;

    [SetUp] public void Before() => at = new TestFolder("disk");
    [TearDown] public void After() => at.Dispose();

    static Listing List(string path) => Disk.List(path, CancellationToken.None).Result;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [Test]
    public void ListsFoldersInNaturalOrderFilesAndJunctions() {
      at.Folder("Ordner 10");
      at.Folder("Ordner 2");
      at.File("ä & b.txt", "hallo");
      at.File("tool.exe");
      at.Junction(at.At("Verweis"), at.At("Ordner 2"));
      File.SetAttributes(at.At("tool.exe"), FileAttributes.Hidden);
      var time = new DateTime(2020, 2, 3, 4, 5, 6, DateTimeKind.Utc);
      File.SetLastWriteTimeUtc(at.At("ä & b.txt"), time);

      var list = List(at.Path + "\\");
      Assert.AreEqual(at.Path, list.Path);
      Assert.AreEqual(new[] { ("Ordner 2", false), ("Ordner 10", false), ("Verweis", true) }, list.Folders.Select(f => (f.Name, f.IsLink)));
      Assert.AreEqual(new[] { ("ä & b.txt", 5L, false), ("tool.exe", 0L, true) }, list.Files.Select(f => (f.Name, f.Size, f.Hidden)));
      Assert.AreEqual(time, list.Files[0].Modified);
      Assert.Less(Math.Abs((DateTime.UtcNow - list.Files[0].Created).TotalMinutes), 5);
      Assert.AreEqual(at.At("ä & b.txt"), list.Files[0].Path);
      Assert.IsTrue(list.Folders.All(f => f.IsFolder && f.Size == -1 && !f.OnlineOnly));
      Assert.AreEqual((at.Path, true), (list.Self.Path, list.Self.IsFolder));
    }

    [Test]
    public void FollowsALinkOnlyWhenEntered() {
      at.Folder("echt", "innen");
      at.File(@"echt\a.txt", "abc");
      at.Junction(at.At("link"), at.At("echt"));
      var inside = List(at.At("link"));
      Assert.AreEqual(at.At("link", "innen"), inside.Folders.Single().Path);
      Assert.AreEqual((at.At("link"), true), (inside.Self.Path, inside.Self.IsLink));
      Directory.Delete(at.At("echt"), true);
      Assert.AreEqual(Trouble.NotFound, TestFolder.Fails(Disk.List(at.At("link"), CancellationToken.None)));
      Assert.AreEqual((true, true), (List(at.Path).Folders.Single().IsLink, Disk.Stat(at.At("link")).Result.IsLink));
    }

    [Test]
    public void KnowsSymbolicLinks() {
      at.Folder("echt");
      at.File("datei.txt", "abc");
      try {
        TestFolder.Run("cmd.exe", $"/d /c mklink /D \"{at.At("ordnerlink")}\" \"{at.At("echt")}\"");
        TestFolder.Run("cmd.exe", $"/d /c mklink \"{at.At("dateilink")}\" \"{at.At("datei.txt")}\"");
      } catch (AssertionException) {
        Assert.Ignore("Dazu braucht es den Entwicklermodus");
      }
      var list = List(at.Path);
      Assert.AreEqual(new[] { ("echt", false), ("ordnerlink", true) }, list.Folders.Select(f => (f.Name, f.IsLink)));
      Assert.AreEqual(new[] { ("dateilink", true, -1L), ("datei.txt", false, 3L) }, list.Files.Select(f => (f.Name, f.IsLink, f.Size)));
      Assert.AreEqual((true, -1L), (Disk.Stat(at.At("dateilink")).Result.IsLink, Disk.Stat(at.At("dateilink")).Result.Size));
      Assert.AreEqual(3, Disk.Glimpse(at.Path, CancellationToken.None).Result.Bytes);
    }

    [Test]
    public void TellsWhatIsWrong() {
      at.File("datei");
      Assert.AreEqual(Trouble.NotFound, TestFolder.Fails(Disk.List(at.At("fehlt"), CancellationToken.None)));
      Assert.AreEqual(Trouble.NotFound, TestFolder.Fails(Disk.List(at.At("fehlt", "auch"), CancellationToken.None)));
      Assert.AreEqual(Trouble.Invalid, TestFolder.Fails(Disk.List(at.At("datei"), CancellationToken.None)));
      Assert.AreEqual(Trouble.Invalid, TestFolder.Fails(Disk.List("relativ", CancellationToken.None)));
      Assert.AreEqual(Trouble.NotFound, TestFolder.Fails(Disk.Stat(at.At("fehlt"))));
      Assert.AreEqual(Trouble.NotFound, TestFolder.Fails(Disk.Glimpse(at.At("fehlt"), CancellationToken.None)));
      Assert.AreEqual(Trouble.Invalid, TestFolder.Fails(Disk.Glimpse("*", CancellationToken.None)));
      Assert.AreEqual(0, List(at.Folder("leer")).Folders.Count);
      Assert.AreEqual(Trouble.Invalid, TestFolder.Fails(Disk.List(at.At("leer") + "?", CancellationToken.None)));
    }

    [Test]
    public void SaysSoWhenAccessIsDenied() {
      var locked = at.Folder("zu");
      at.Lock(locked, true);
      try {
        Assert.AreEqual(Trouble.Denied, TestFolder.Fails(Disk.List(locked, CancellationToken.None)));
        Assert.AreEqual(Trouble.Denied, TestFolder.Fails(Disk.Glimpse(locked, CancellationToken.None)));
        Assert.AreEqual("zu", List(at.Path).Folders.Single().Name);
        Assert.IsTrue(Disk.Stat(locked).Result.IsFolder);
      } finally {
        at.Lock(locked, false);
      }
    }

    [Test]
    public void ReadsNetworkShares() {
      at.Folder("Ordner", "innen");
      at.File("a.txt", "abc");
      var shared = at.Shared();
      var list = List(shared);
      Assert.AreEqual((shared, shared + @"\Ordner", shared + @"\a.txt", 3L), (list.Path, list.Folders.Single().Path, list.Files.Single().Path, list.Files[0].Size));
      Assert.AreEqual((shared, true), (list.Self.Path, list.Self.IsFolder));
      Assert.AreEqual((1, 1), (Disk.Glimpse(shared, CancellationToken.None).Result.Folders, Disk.Glimpse(shared + @"\Ordner", CancellationToken.None).Result.Folders));
      var root = Paths.RootOf(shared);
      Assert.IsNull(List(root).Self);
      Assert.AreEqual((root, true), (Disk.Stat(root).Result.Path, Disk.Stat(root).Result.IsFolder));
      var host = Disk.Hosts(new[] { root, root.ToUpperInvariant() + "\\" }, CancellationToken.None).Result.Single(h => h.Kind == HostKind.Share);
      Assert.AreEqual((root, true, $"{root[12]}$ (localhost)"), (host.Path, host.Ready, Disk.Title(host)));
      Assert.Greater(host.Total, 0);
      Assert.AreEqual(Trouble.NotFound, TestFolder.Fails(Disk.List(shared + @"\fehlt", CancellationToken.None)));
      Assert.That(TestFolder.Fails(Disk.List(@"\\localhost\gibtsnicht$\x", CancellationToken.None)), Is.EqualTo(Trouble.Unreachable).Or.EqualTo(Trouble.NotFound));
    }

    [Test]
    public void ReadsLongPaths() {
      var name = new string('l', 200);
      var deep = at.Folder(name, name, name);
      at.File(string.Join("\\", name, name, name, "ende.txt"), "1234");
      Assert.Greater(deep.Length, 600);
      Assert.AreEqual(deep + "\\ende.txt", List(deep).Files.Single().Path);
      Assert.AreEqual(4, Disk.Stat(deep + "\\ende.txt").Result.Size);
      Assert.AreEqual(1, Disk.Glimpse(deep, CancellationToken.None).Result.Files);
    }

    [Test]
    public void TakesStrangeNamesLiterally() {
      at.File("foo", "x");
      at.File("foo.", "xy");
      at.File("nul", "xyz");
      at.Folder("ordner ");
      at.File(@"ordner \innen", "xyza");
      Assert.AreEqual(new[] { 1L, 2L, 3L }, new[] { "foo", "foo.", "nul" }.Select(name => Disk.Stat(at.At(name)).Result.Size));
      Assert.AreEqual("innen", List(at.At("ordner ")).Files.Single().Name);
    }

    [Test]
    public void StatKnowsTheRealNameAndTheRealSize() {
      at.File("Gross.TXT", "1");
      var entry = Disk.Stat(at.At("gross.txt")).Result;
      Assert.AreEqual(("Gross.TXT", at.At("Gross.TXT"), 1L, false), (entry.Name, entry.Path, entry.Size, entry.IsFolder));
      // The folder learns the size of a file that is open only later.
      using (var file = new FileStream(at.At("Gross.TXT"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) {
        file.Write(new byte[9999], 0, 9999);
        file.Flush();
        Assert.AreEqual(10_000, Disk.Stat(at.At("Gross.TXT")).Result.Size);
      }
      var root = Disk.Stat(@"c:\").Result;
      Assert.AreEqual((@"C:\", "C:", true, false), (root.Path, root.Name, root.IsFolder, root.Hidden));
    }

    [Test]
    public void ReadsSpecialFoldersOfWindows() {
      var users = List(@"C:\Users");
      Assert.IsNotEmpty(users.Folders);
      // Junctions that nobody may look into since Windows Vista.
      foreach (var old in List(@"C:\").Folders.Concat(users.Folders).Where(f => f.Name == "Documents and Settings" || f.Name == "Default User" || f.Name == "All Users")) Assert.IsTrue(old.IsLink, old.Path);
      Assert.IsNull(List(@"C:\").Self);
      var cloud = Environment.GetEnvironmentVariable("OneDrive");
      if (string.IsNullOrEmpty(cloud) || !Directory.Exists(cloud)) return;
      Assert.IsFalse(Disk.Stat(cloud).Result.IsLink, "OneDrive is an ordinary folder");
      Assert.IsTrue(List(cloud).Folders.All(f => !f.IsLink || File.GetAttributes(f.Path).HasFlag(FileAttributes.ReparsePoint)));
    }

    [TestCase(0x410u, 0x9000001au, false, false)] // OneDrive folder
    [TestCase(0x410u, 0x9000701au, false, false)]
    [TestCase(0x401600u, 0x9000601au, false, true)] // OneDrive file that is only online
    [TestCase(0x1020u, 0u, false, true)] // Offline
    [TestCase(0x410u, 0xa0000003u, true, false)] // Junction
    [TestCase(0x410u, 0xa000000cu, true, false)] // Symbolic link
    [TestCase(0x400u, 0xa000001du, true, false)] // Link of Linux
    [TestCase(0x420u, 0x80000013u, false, false)] // Deduplicated file
    [TestCase(0x20u, 0xa0000003u, false, false)] // No reparse point at all
    public void TellsLinksFromPlaceholders(uint attributes, uint tag, bool link, bool online) =>
      Assert.AreEqual((link, online), (Win32.IsLink(attributes, tag), Win32.IsOnlineOnly(attributes)));

    [Test]
    public void ReadsVeryManyEntriesAndCanBeStopped() {
      var many = at.Folder("viele");
      for (var i = 0; i < 10_000; i++) at.File($@"viele\Datei {i}.txt");
      var clock = Stopwatch.StartNew();
      var list = List(many);
      TestContext.WriteLine($"10.000 Einträge in {clock.ElapsedMilliseconds} ms");
      Assert.AreEqual(10_000, list.Files.Count);
      Assert.AreEqual("Datei 9999.txt", list.Files[9_999].Name);
      Assert.AreEqual("Datei 2.txt", list.Files[2].Name);
      Assert.Less(clock.ElapsedMilliseconds, 5000);

      // Too many are refused, not quietly left out.
      StringAssert.Contains("9999", Assert.Throws<FileTrouble>(() => Disk.Read(many, CancellationToken.None, 9_999)).Message);
      Assert.AreEqual(10_000, Disk.Read(many, CancellationToken.None, 10_000).Files.Count);

      using var stop = new CancellationTokenSource();
      var task = Disk.List(many, stop.Token);
      stop.Cancel();
      Assert.AreEqual(Trouble.Cancelled, TestFolder.Fails(task));
      Assert.AreEqual(Trouble.Cancelled, TestFolder.Fails(Disk.List(many, stop.Token)));
      Assert.AreEqual(Trouble.Cancelled, TestFolder.Fails(Disk.Glimpse(many, stop.Token)));
      Assert.AreEqual(Trouble.Cancelled, TestFolder.Fails(Disk.Hosts(stop.Token)));
    }

    [Test]
    public void SurvivesChangesWhileReading() {
      var busy = at.Folder("unruhig");
      for (var i = 0; i < 300; i++) at.File($@"unruhig\bleibt {i}");
      var over = false;
      var writer = Task.Run(() => {
        for (var i = 0; !Volatile.Read(ref over); i++) {
          at.File($@"unruhig\kommt {i}");
          File.Delete(at.At("unruhig", $"kommt {i - 5}"));
        }
      });
      try {
        for (var i = 0; i < 100; i++) {
          var list = List(busy);
          Assert.AreEqual(300, list.Files.Count(f => f.Name.StartsWith("bleibt")));
          Assert.AreEqual(list.Files.Count, list.Files.Select(f => f.Name).Distinct().Count());
        }
      } finally {
        Volatile.Write(ref over, true);
        writer.Wait();
      }
      // A folder that vanishes is either whole or an error, but never something in between.
      for (var round = 0; round < 20; round++) {
        var gone = at.Folder($"weg{round}");
        for (var i = 0; i < 50; i++) at.File($@"weg{round}\{i}");
        var reading = Disk.List(gone, CancellationToken.None);
        Directory.Delete(gone, true);
        try {
          Assert.LessOrEqual(reading.Result.Files.Count, 50);
        } catch (AggregateException error) {
          Assert.IsInstanceOf<FileTrouble>(error.InnerException);
        }
      }
    }

    [Test]
    public void GlimpsesOnlyAtWhatIsDirectlyInside() {
      for (var i = 0; i < 30; i++) at.Folder($"Ordner {i}", "tief");
      at.File(@"Ordner 1\gross.bin", new string('x', 1000));
      foreach (var name in new[] { "Apfel", "ärger", "Birne", "7up", "geheim" }) at.File(name, "12");
      File.SetAttributes(at.At("geheim"), FileAttributes.Hidden);
      at.Junction(at.At("Verweis"), at.At("Ordner 1"));
      var glimpse = Disk.Glimpse(at.Path, CancellationToken.None).Result;
      Assert.AreEqual((31, 4, 8L), (glimpse.Folders, glimpse.Files, glimpse.Bytes));
      Assert.AreEqual(Enumerable.Range(0, 24).Select(i => $"Ordner {i}"), glimpse.FolderNames);
      Assert.AreEqual(4, glimpse.Letters.Sum(pair => pair.Count));
      Assert.AreEqual(2, glimpse.Letters.Single(pair => pair.Key == "A").Count);
      Assert.AreEqual(5, Disk.Glimpse(at.Path, CancellationToken.None, true).Result.Files);
    }

    [Test]
    public void GlimpsesAtManyFoldersWithoutAsManyThreads() {
      for (var i = 0; i < 300; i++) at.Folder($"o{i}");
      var tasks = Enumerable.Range(0, 300).Select(i => Disk.Glimpse(at.At($"o{i}"), CancellationToken.None)).ToArray();
      Assert.Less(Process.GetCurrentProcess().Threads.Count, 250);
      Assert.IsTrue(Task.WaitAll(tasks, 10_000));
    }

    [Test]
    public void KnowsTheDrives() {
      var clock = Stopwatch.StartNew();
      var hosts = Disk.Hosts(new[] { @"\\gibt-es-nicht.invalid\x", "Unsinn" }, CancellationToken.None).Result;
      Assert.Less(clock.ElapsedMilliseconds, 2500);
      foreach (var host in hosts) TestContext.WriteLine($"{host.Path} {Disk.Title(host)} {host.Kind} {host.Ready} {host.Free}/{host.Total}");
      var c = hosts.Single(host => host.Path == @"C:\");
      Assert.AreEqual((HostKind.Fixed, true), (c.Kind, c.Ready));
      Assert.Greater(c.Free, 0);
      Assert.Greater(c.Total, c.Free);
      StringAssert.EndsWith("(C:)", Disk.Title(c));
      var share = hosts.Single(host => host.Kind == HostKind.Share);
      Assert.AreEqual((false, "x (gibt-es-nicht.invalid)", -1L), (share.Ready, share.Label, share.Total));
      Assert.AreEqual(hosts.Count - 1, Disk.Hosts(CancellationToken.None).Result.Count);
    }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    [Test]
    public void ListsFoldersInNaturalOrderFilesAndSymlinks() {
      at.Folder("Ordner 10");
      at.Folder("Ordner 2");
      at.File("ä & b.txt", "hallo");
      at.File(".hidden");
      at.Junction(at.At("Verweis"), at.At("Ordner 2"));

      var list = List(at.Path + "/");
      Assert.AreEqual(at.Path, list.Path);
      Assert.AreEqual(new[] { ("Ordner 2", false), ("Ordner 10", false), ("Verweis", true) }, list.Folders.Select(f => (f.Name, f.IsLink)));
      Assert.AreEqual(new[] { (".hidden", 0L, true), ("ä & b.txt", 5L, false) }, list.Files.Select(f => (f.Name, f.Size, f.Hidden)));
      Assert.IsTrue(list.Folders.All(f => f.IsFolder && f.Size == -1 && !f.OnlineOnly));
      Assert.AreEqual((at.Path, true), (list.Self.Path, list.Self.IsFolder));
    }

    [Test]
    public void TellsWhatIsWrong() {
      at.File("datei");
      Assert.AreEqual(Trouble.NotFound, TestFolder.Fails(Disk.List(at.At("fehlt"), CancellationToken.None)));
      Assert.AreEqual(Trouble.NotFound, TestFolder.Fails(Disk.List(at.At("fehlt", "auch"), CancellationToken.None)));
      Assert.AreEqual(Trouble.Invalid, TestFolder.Fails(Disk.List(at.At("datei"), CancellationToken.None)));
      Assert.AreEqual(Trouble.Invalid, TestFolder.Fails(Disk.List("relativ", CancellationToken.None)));
      Assert.AreEqual(Trouble.NotFound, TestFolder.Fails(Disk.Stat(at.At("fehlt"))));
      Assert.AreEqual(Trouble.NotFound, TestFolder.Fails(Disk.Glimpse(at.At("fehlt"), CancellationToken.None)));
      Assert.AreEqual(0, List(at.Folder("leer")).Folders.Count);
    }

    [Test]
    public void ReadsLongPaths() {
      var name = new string('l', 200);
      var deep = at.Folder(name, name, name);
      var filePath = Path.Combine(deep, "ende.txt");
      File.WriteAllText(filePath, "1234");
      Assert.Greater(deep.Length, 600);
      Assert.AreEqual(filePath, List(deep).Files.Single().Path);
      Assert.AreEqual(4, Disk.Stat(filePath).Result.Size);
      Assert.AreEqual(1, Disk.Glimpse(deep, CancellationToken.None).Result.Files);
    }

    [Test]
    public void GlimpsesOnlyAtWhatIsDirectlyInside() {
      for (var i = 0; i < 30; i++) at.Folder($"Ordner {i}", "tief");
      File.WriteAllText(at.At("Ordner 1", "gross.bin"), new string('x', 1000));
      foreach (var name in new[] { "Apfel", "ärger", "Birne", "7up", ".geheim" }) at.File(name, "12");
      at.Junction(at.At("Verweis"), at.At("Ordner 1"));
      var glimpse = Disk.Glimpse(at.Path, CancellationToken.None).Result;
      Assert.AreEqual((31, 4, 8L), (glimpse.Folders, glimpse.Files, glimpse.Bytes));
      Assert.AreEqual(Enumerable.Range(0, 24).Select(i => $"Ordner {i}"), glimpse.FolderNames);
      Assert.AreEqual(4, glimpse.Letters.Sum(pair => pair.Count));
      Assert.AreEqual(2, glimpse.Letters.Single(pair => pair.Key == "A").Count);
      Assert.AreEqual(5, Disk.Glimpse(at.Path, CancellationToken.None, true).Result.Files);
    }

    [Test]
    public void GlimpsesAtManyFoldersWithoutAsManyThreads() {
      for (var i = 0; i < 300; i++) at.Folder($"o{i}");
      var tasks = Enumerable.Range(0, 300).Select(i => Disk.Glimpse(at.At($"o{i}"), CancellationToken.None)).ToArray();
      Assert.Less(Process.GetCurrentProcess().Threads.Count, 250);
      Assert.IsTrue(Task.WaitAll(tasks, 10_000));
    }

    [Test]
    public void KnowsRootGate() {
      var hosts = Disk.Hosts(CancellationToken.None).Result;
      Assert.IsTrue(hosts.Any(h => h.Path == "/" && h.Ready));
    }
#endif
  }
}
