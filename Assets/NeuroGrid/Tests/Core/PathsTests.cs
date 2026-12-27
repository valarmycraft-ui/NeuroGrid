using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class PathsTests {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [TestCase("C:/a/../b/", @"C:\b")]
    [TestCase("c:/", @"C:\")]
    [TestCase(@"C:\..\..\x", @"C:\x")]
    [TestCase(@"C:\a\\b\.\c", @"C:\a\b\c")]
    [TestCase(@"C:\a.\b ", @"C:\a.\b ")]
    [TestCase(@"\\server\share", @"\\server\share")]
    [TestCase(@"\\server\share\", @"\\server\share")]
    [TestCase("//server/share/a/../../b", @"\\server\share\b")]
    [TestCase(@"\\wsl.localhost\Ubuntu\home", @"\\wsl.localhost\Ubuntu\home")]
    public void MakesPathsNormal(string path, string normal) => Assert.AreEqual(normal, Paths.Normalize(path));

    [Test]
    public void RefusesRelativeAndDevicePaths() {
      foreach (var bad in new[] { null, "", "x", @"..\x", "C:x", "C:", @"\x", @"\\server", @"\\server\", @"\\\share\x", @"\\?\C:\x", "//?/C:/x", @"\\.\C:", @"\\.\PhysicalDrive0", @"\??\C:\x", @"\\..\share", "C:\\a\0b", @"C:\a:stream", @"C:\*", @"C:\a?\b", "https://example.com" }) {
        Assert.AreEqual(Trouble.Invalid, Assert.Throws<FileTrouble>(() => Paths.Normalize(bad), bad).Kind);
      }
    }

    [Test]
    public void TakesPathsApart() {
      Assert.AreEqual(new[] { @"C:\a", @"C:\", null, @"\\s\t", null }, new[] { @"C:\a\b", @"C:\a", @"C:\", @"\\s\t\a", @"\\s\t" }.Select(Paths.Parent));
      Assert.AreEqual(new[] { "b.txt", "C:", "a", @"\\s\t" }, new[] { @"C:\a\b.txt", @"C:\", @"\\s\t\a", @"\\s\t" }.Select(Paths.Name));
      Assert.AreEqual(new[] { @"C:\", @"C:\", @"\\s\t", @"\\s\t" }, new[] { @"C:\a\b", @"C:\", @"\\s\t\a\b", @"\\s\t" }.Select(Paths.RootOf));
      Assert.AreEqual(new[] { true, false, true, false }, new[] { @"C:\", @"C:\a", @"\\s\t", @"\\s\t\a" }.Select(Paths.IsRoot));
      Assert.AreEqual(new[] { @"C:\a", @"C:\a\b", @"\\s\t\a" }, new[] { Paths.Join(@"C:\", "a"), Paths.Join(@"C:\a", "b"), Paths.Join(@"\\s\t", "a") });
      Assert.AreEqual(new[] { @"\\?\C:\", @"\\?\C:\a", @"\\?\UNC\s\t\", @"\\?\UNC\s\t\a" }, new[] { @"C:\", @"C:\a", @"\\s\t", @"\\s\t\a" }.Select(Paths.Raw));
    }

    [TestCase(@"C:\a\b", @"C:\A", true)]
    [TestCase(@"C:\a", @"C:\", true)]
    [TestCase(@"C:\ab", @"C:\a", false)]
    [TestCase(@"C:\a", @"C:\a", false)]
    [TestCase(@"C:\", @"C:\", false)]
    [TestCase(@"\\s\t\a", @"\\s\t", true)]
    [TestCase(@"\\s\tt\a", @"\\s\t", false)]
    [TestCase(@"D:\a", @"C:\", false)]
    public void KnowsWhatIsInside(string path, string folder, bool inside) => Assert.AreEqual(inside, Paths.IsInside(path, folder));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    [TestCase("/a/../b/", "/b")]
    [TestCase("/", "/")]
    [TestCase("/../../x", "/x")]
    [TestCase("/a//b/./c", "/a/b/c")]
    [TestCase("/a./b ", "/a./b ")]
    [TestCase("/a\\b:c", "/a\\b:c")]
    [TestCase("/a/b\nc", "/a/b\nc")]
    public void MakesPathsNormal(string path, string normal) => Assert.AreEqual(normal, Paths.Normalize(path));

    [Test]
    public void RefusesRelativeAndNulPaths() {
      foreach (var bad in new[] { null, "", "x", "../x", "./x", "~", "~/x", @"\x", @"\\server\share", "a\0b", "C:\\x", "/a\0b", "https://example.com" }) {
        Assert.AreEqual(Trouble.Invalid, Assert.Throws<FileTrouble>(() => Paths.Normalize(bad), bad).Kind);
      }
    }

    [Test]
    public void TakesPathsApart() {
      Assert.AreEqual(new[] { "/a", "/", null }, new[] { "/a/b", "/a", "/" }.Select(Paths.Parent).ToArray());
      Assert.AreEqual(new[] { "b.txt", "/", "a" }, new[] { "/a/b.txt", "/", "/a" }.Select(Paths.Name).ToArray());
      Assert.AreEqual(new[] { "/", "/" }, new[] { "/a/b", "/" }.Select(Paths.RootOf).ToArray());
      Assert.AreEqual(new[] { true, false }, new[] { "/", "/a" }.Select(Paths.IsRoot).ToArray());
      Assert.AreEqual(new[] { "/a", "/a/b" }, new[] { Paths.Join("/", "a"), Paths.Join("/a", "b") });
      Assert.AreEqual(new[] { "/", "/a" }, new[] { "/", "/a" }.Select(Paths.Raw).ToArray());
    }

    /// <summary>What a share is on Windows: a root of its own, from which up leads to the hub.</summary>
    [Test]
    public void TakesPathsOnOtherDrivesApart() {
      Linux.TestMounts = () => new List<MountEntry> {
        new MountEntry { MountPoint = "/", FsType = "ext4", Source = "/dev/sda1", DevText = "8:1" },
        new MountEntry { MountPoint = "/mnt/s", FsType = "nfs4", Source = "s:/t", DevText = "0:99" },
        new MountEntry { MountPoint = "/mnt/s/t", FsType = "ext4", Source = "/dev/sdb1", DevText = "8:17" },
      };
      try {
        Linux.ReadMounts(true);
        Assert.AreEqual(new[] { "/mnt/s", null, "/mnt/s/t", null, "/mnt" }, new[] { "/mnt/s/a", "/mnt/s", "/mnt/s/t/a", "/mnt/s/t", "/mnt/st" }.Select(Paths.Parent));
        Assert.AreEqual(new[] { "a", "s" }, new[] { "/mnt/s/a", "/mnt/s" }.Select(Paths.Name));
        Assert.AreEqual(new[] { "/mnt/s", "/mnt/s", "/mnt/s/t", "/", "/" }, new[] { "/mnt/s/a/b", "/mnt/s", "/mnt/s/t/a", "/mnt/st/a", "/mnt" }.Select(Paths.RootOf));
        Assert.AreEqual(new[] { true, true, false, false }, new[] { "/mnt/s", "/mnt/s/t", "/mnt/s/a", "/mnt" }.Select(Paths.IsRoot));
      } finally {
        Linux.TestMounts = null;
        Linux.ReadMounts(true);
      }
    }

    static List<MountEntry> Table(params (string At, string Type, string Source, string Device)[] mounts) =>
      mounts.Select((mount, i) => new MountEntry { MountId = i + 1, MountPoint = mount.At, FsType = mount.Type, Source = mount.Source, DevText = mount.Device }).ToList();

    void With(List<MountEntry> mounts, System.Action test) {
      Linux.TestMounts = () => mounts;
      try {
        Linux.ReadMounts(true);
        test();
      } finally {
        Linux.TestMounts = null;
        Linux.ReadMounts(true);
      }
    }

    [Test]
    public void FoldersOfTheSameServerAreGatesOfTheirOwn() =>
      With(Table(("/", "btrfs", "/dev/sda1", "0:25"), ("/home", "btrfs", "/dev/sda1", "0:26"), ("/mnt/a", "nfs4", "nas:/a", "0:55"), ("/mnt/b", "nfs4", "nas:/b", "0:55"), ("/mnt/d", "ext4", "/dev/sdb1", "8:17"),
        ("/srv/d", "ext4", "/dev/sdb1", "8:17")), () => {
        Assert.AreEqual(new[] { "/", "/mnt/a", "/mnt/b", "/mnt/d" }, Linux.ComputeGates(Linux.ReadMounts()));
        Assert.AreEqual("/mnt/b", Paths.RootOf("/mnt/b/x"));
      });

    [Test]
    public void OfSeveralMountsAtOnePlaceTheLastOneCounts() =>
      With(Table(("/", "rootfs", "none", "0:1"), ("/", "btrfs", "/dev/sda1", "0:25"), ("/mnt/c", "autofs", "systemd-1", "0:50"), ("/mnt/c", "nfs4", "nas:/c", "0:55"), ("/data", "autofs", "systemd-1", "0:51"),
        ("/data", "btrfs", "/dev/sda1", "0:27"), ("/mnt/e", "ext4", "/dev/sdb1", "8:17"), ("/mnt/e", "tmpfs", "tmpfs", "0:60")), () => {
        Assert.AreEqual((true, "nfs4", "btrfs"), (Linux.IsNetwork("/mnt/c/x"), Linux.FileSystem("/mnt/c"), Linux.FileSystem("/")));
        Assert.AreEqual(new[] { "/", "/mnt/c" }, Linux.ComputeGates(Linux.ReadMounts()));
        Assert.AreEqual((true, false, true), (Linux.ShouldSkipInWalk("/mnt/c", "/mnt"), Linux.ShouldSkipInWalk("/data", "/"), Linux.ShouldSkipInWalk("/mnt/e", "/mnt")));
      });

    [TestCase("nfs4", true)]
    [TestCase("fuse", true)]
    [TestCase("fuse.sshfs", true)]
    [TestCase("fuse.glusterfs", true)]
    [TestCase("fuse.s3fs", true)]
    [TestCase("virtiofs", true)]
    [TestCase("vboxsf", true)]
    [TestCase("fuseblk", false)]
    [TestCase("fuse.gocryptfs", false)]
    [TestCase("ext4", false)]
    public void KnowsWhereOthersMayChangeSomething(string type, bool network) =>
      With(Table(("/", "btrfs", "/dev/sda1", "0:25"), ("/mnt/x", type, "x", "0:55")), () => Assert.AreEqual(network, Linux.IsNetwork("/mnt/x/a")));

    [Test]
    public void TheAppImageOfThisProgramIsNoGate() =>
      With(Table(("/", "btrfs", "/dev/sda1", "0:25"), ("/tmp/.mount_NeuroGabc", "fuse.NeuroGrid-x86_64.AppImage", "NeuroGrid-x86_64.AppImage", "0:70")), () => {
        Assert.AreEqual(new[] { "/" }, Linux.ComputeGates(Linux.ReadMounts()));
        Assert.IsFalse(Reach.Any);
      });

    [Test]
    public void AServerThatIsGoneCannotBeReached() {
      foreach (var error in new[] { Linux.ENOTCONN, Linux.ESHUTDOWN, Linux.ESTALE, Linux.ETIMEDOUT, Linux.EIO }) Assert.AreEqual(Trouble.Unreachable, Linux.Kind(error));
    }

    [TestCase("/a/b", "/a", true)]
    [TestCase("/a/b", "/A", false)]
    [TestCase("/a", "/", true)]
    [TestCase("/ab", "/a", false)]
    [TestCase("/a", "/a", false)]
    [TestCase("/", "/", false)]
    [TestCase("/run/media/u/stick/a", "/run/media/u/stick", true)]
    [TestCase("/run/media/u/stick2/a", "/run/media/u/stick", false)]
    [TestCase("/a\\b", "/a", false)]
    public void KnowsWhatIsInside(string path, string folder, bool inside) => Assert.AreEqual(inside, Paths.IsInside(path, folder));
#endif

    [Test]
    public void SortsLikeTheExplorer() {
      var names = new List<string> { "Zebra", "Ordner 10", "ordner 2", "Österreich", "Oslo", "Otto", "_neu", "Bild (10)", "Bild (9)", "bild", "10", "9", "a-b", "ab", "Straße", "Strasse 2" };
      names.Sort(Paths.Compare);
      Assert.AreEqual("_neu|9|10|a-b|ab|bild|Bild (9)|Bild (10)|ordner 2|Ordner 10|Oslo|Österreich|Otto|Straße|Strasse 2|Zebra", string.Join("|", names));
      Assert.AreNotEqual(0, Paths.Compare("a", "A"));
      Assert.AreNotEqual(0, Paths.Compare("a1", "a01"));
      Assert.Less(Paths.Compare("", "a"), 0);
      Assert.AreEqual(0, Paths.Compare("ab", new string("ab".ToCharArray())));
    }

    [Test]
    public void SortsManyNamesQuickly() {
      var random = new Random(1);
      var names = Enumerable.Range(0, 100_000).Select(_ => $"IMG_{random.Next(1_000_000)}.jpg").ToList();
      var clock = Stopwatch.StartNew();
      names.Sort(Paths.Compare);
      TestContext.WriteLine($"100.000 Namen in {clock.ElapsedMilliseconds} ms");
      Assert.Less(clock.ElapsedMilliseconds, 5000);
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern int CompareStringOrdinal(string a, int aLength, string b, int bLength, bool ignoreCase);

    [Test]
    public void TellsNamesApartLikeWindows() {
      foreach (var (one, two) in new[] { ("\u212b", "\u00e5"), ("\u212a", "k"), ("\u2126", "\u03c9"), ("ß", "ss"), ("a\u0308", "ä") }) Assert.IsFalse(Paths.Same(one, two), one);
      Assert.IsTrue(Paths.Same("ÄÖÜ É Σ Я", "äöü é σ я"));
      // Every Latin, Greek and Cyrillic letter against the other case of it. For the micro sign and the final sigma, .NET goes further than Windows.
      foreach (var c in Enumerable.Range(' ', 0x514 - ' ').Select(c => (char)c).Where(c => c != '\u00b5' && c != '\u03c2' && (c < 0x180 || c >= 0x386 && c < 0x3d0 || c >= 0x400))) {
        foreach (var other in new[] { char.ToUpperInvariant(c), char.ToLowerInvariant(c) }) {
          Assert.AreEqual(CompareStringOrdinal(c.ToString(), 1, other.ToString(), 1, true) == 2, Paths.Same(c.ToString(), other.ToString()), $"{(int)c:x4} {(int)other:x4}");
        }
      }
    }

    [Test]
    public void KnowsWhichNamesWindowsAccepts() {
      foreach (var good in new[] { "a", "ä b.txt", ".gitignore", "console.txt", "com10", "a.b.c" }) Assert.AreEqual("", Names.Problem(good), good);
      foreach (var bad in new[] { null, "", " ", "a.", "a ", "a/b", "a:b", "x?", "con", "NUL.txt", "Com1", "lpt9.a.b", "com¹", "nul .txt", "..", "\t", new string('a', 256) }) Assert.AreNotEqual("", Names.Problem(bad), bad);
      Assert.AreEqual(("a.tar", ".gz"), Names.Split("a.tar.gz", false));
      Assert.AreEqual((".gitignore", ""), Names.Split(".gitignore", false));
      Assert.AreEqual("v1.2 (2)", Names.Numbered("v1.2", 2, true));
      Assert.AreEqual("a (3).txt", Names.Numbered("a.txt", 3, false));
      Assert.AreEqual("a.txt", Names.Numbered("a.txt", 1, false));
    }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    [Test]
    public void TellsNamesApartCaseSensitively() {
      foreach (var (one, two) in new[] { ("\u212b", "\u00e5"), ("\u212a", "k"), ("\u2126", "\u03c9"), ("ß", "ss"), ("a\u0308", "ä") }) Assert.IsFalse(Paths.Same(one, two), one);
      Assert.IsFalse(Paths.Same("ÄÖÜ É Σ Я", "äöü é σ я"));
      Assert.IsFalse(Paths.Same("/a/Bild.jpg", "/a/bild.jpg"));
      Assert.IsFalse(Paths.Same("/a/Ä", "/a/ä"));
      Assert.IsTrue(Paths.Same("/a/Bild.jpg", "/a/Bild.jpg"));
    }

    [Test]
    public void KnowsWhichNamesLinuxAccepts() {
      foreach (var good in new[] { "a", "ä b.txt", ".gitignore", "a.", "a ", "a:b", "a\\b", "a\nb", "con", "NUL.txt", "x?", new string('a', 255) }) Assert.AreEqual("", Names.Problem(good), good);
      foreach (var bad in new[] { null, "", ".", "..", "a/b", "a\0b", new string('a', 256), new string('ä', 128) }) Assert.AreNotEqual("", Names.Problem(bad), bad);
      Assert.AreEqual(("a.tar", ".gz"), Names.Split("a.tar.gz", false));
      Assert.AreEqual((".gitignore", ""), Names.Split(".gitignore", false));
      Assert.AreEqual("v1.2 (2)", Names.Numbered("v1.2", 2, true));
      Assert.AreEqual("a (3).txt", Names.Numbered("a.txt", 3, false));
      Assert.AreEqual("a.txt", Names.Numbered("a.txt", 1, false));
    }
#endif

    [TestCase("rechnung", "Alte Rechnung.pdf", true)]
    [TestCase("märz rech", "Rechnung MÄRZ.pdf", true)]
    [TestCase("märz", "Rechnung.pdf", false)]
    [TestCase("ma\u0308rz", "März", true)]
    [TestCase("märz", "Ma\u0308rz", true)]
    [TestCase("*.pdf", "a.PDF", true)]
    [TestCase("*.pdf", "a.pdf.txt", false)]
    [TestCase("a?c", "abc", true)]
    [TestCase("a.c", "abc", false)]
    [TestCase("*.pdf alt", "uralt.pdf", true)]
    [TestCase("(1)", "Kopie (1).txt", true)]
    [TestCase("ab*", "a", false)]
    [TestCase("", "egal", true)]
    [TestCase("x", "\ud800x", true)]
    public void MatchesNames(string query, string name, bool fits) => Assert.AreEqual(fits, Match.Matcher(query)(name));

    [Test]
    public void SeveralStarsDoNotTakeForever() {
      var name = string.Concat(Enumerable.Repeat("ab", 120)) + ".txt";
      var clock = Stopwatch.StartNew();
      Assert.IsFalse(Match.Matcher("*?*?*?*?*?*?*?*z")(name));
      Assert.IsTrue(Match.Matcher("*a*b*a*b*a*b*a*b*a*b*.txt")(name));
      Assert.IsTrue(Match.Matcher("*.txt")(new string('ä', 250) + ".txt"));
      Assert.Less(clock.ElapsedMilliseconds, 200);
    }
  }
}
