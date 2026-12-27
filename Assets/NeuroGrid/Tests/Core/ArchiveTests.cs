using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NeuroGrid.Core;
using NUnit.Framework;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using Win32 = NeuroGrid.Core.Linux;
#endif

namespace NeuroGrid.Tests {
  public class ArchiveTests : JobCase {
    /// <summary>Puts an archive together. A name with "/" at the end is a folder.</summary>
    void Pack(string name, params (string Name, string Text)[] entries) {
      using var file = new FileStream(At(name), FileMode.Create);
      using var archive = new ZipArchive(file, ZipArchiveMode.Create);
      foreach (var (path, text) in entries) {
        var entry = archive.CreateEntry(path);
        entry.LastWriteTime = new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);
        if (path.EndsWith("/")) continue;
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
      }
    }

    /// <summary>Changes bytes in the table of contents. `at` counts from the start of the entry.</summary>
    void Patch(string name, int index, int offset, params byte[] values) {
      var bytes = File.ReadAllBytes(At(name));
      var at = -1;
      for (var i = 0; i <= index; i++) do at++; while (BitConverter.ToUInt32(bytes, at) != 0x02014b50);
      values.CopyTo(bytes, at + offset);
      File.WriteAllBytes(At(name), bytes);
    }

    static Trouble Refuses(string path) => TestFolder.Fails(Archives.Read(path));

    [Test] public void Packs_and_unpacks() {
      at.Folder("q", "leer");
      Put("q\\ä 日本.txt", new string('x', 100_000));
      Put("q\\nichts", "");
      at.Folder("andere", "q");
      Put("andere\\q\\zwei.txt");
      at.Junction(At("q", "verweis"), At("andere"));
      var time = new DateTime(2010, 5, 6, 7, 8, 10, DateTimeKind.Utc);
      File.SetLastWriteTimeUtc(At("q", "ä 日本.txt"), time);
      Directory.SetLastWriteTimeUtc(At("q", "leer"), time);
      var jobs = MakeWithBin(1 << 20);
      var job = Bad(jobs.Zip(new[] { At("q"), At("andere", "q") }, Target, "alles"), JobState.Partly);
      StringAssert.Contains("verweis", job.Problems.Single());
      Assert.AreEqual((At("ziel", "alles.zip"), 100_017L, 100_017L, 7), (job.Results.Single(), job.TotalBytes, job.DoneBytes, job.DoneItems));
      Assert.Less(new FileInfo(At("ziel", "alles.zip")).Length, 3000);

      var list = Archives.Read(At("ziel", "alles.zip")).Result;
      Assert.AreEqual((3, 100_017L, ""), (list.Files, list.Bytes, list.Problem));
      Assert.AreEqual("q q (2) q (2)/zwei.txt q/leer q/nichts q/ä 日本.txt", string.Join(" ", list.Entries.Select(entry => entry.Path).OrderBy(path => path, StringComparer.Ordinal)));
      var one = list.Entries.Single(entry => entry.Name == "ä 日本.txt");
      Assert.AreEqual((time, 100_000L, false), (one.Modified, one.Size, one.IsFolder));

      Attach(At("ziel", "alles.zip"), Win32.ZoneStream, "netz");
      Assert.AreEqual(At("alles"), Good(jobs.Unzip(At("ziel", "alles.zip"), at.Path)).Results.Single());
      Assert.AreEqual(("leer nichts ä 日本.txt", "zwei.txt"), (List("alles", "q"), List("alles", "q (2)")));
      Assert.AreEqual((100_000, time, "netz"), (Read("alles", "q", "ä 日本.txt").Length, File.GetLastWriteTimeUtc(At("alles", "q", "ä 日本.txt")), Attached(At("alles", "q", "ä 日本.txt"), Win32.ZoneStream)));
      Assert.AreEqual(time, Directory.GetLastWriteTimeUtc(At("alles", "q", "leer")));
      // Again, next to it, and undone into the bin.
      Assert.AreEqual(At("alles (2)"), Good(jobs.Unzip(At("ziel", "alles.zip"), at.Path)).Results.Single());
      Good(jobs.Undo());
      Good(jobs.Undo());
      // The note about the internet has changed the archive.
      Good(jobs.Undo(jobs.UndoStep, true));
      Assert.AreEqual(("andere bin q ziel", ""), (List(), List("ziel")));
    }

    [Test] public void Never_leaves_the_new_folder() {
      foreach (var bad in new[] {
        "../raus.txt", "a/../../raus.txt", "..\\raus.txt", "/raus.txt", "\\raus.txt", "//server/share/raus.txt", "a/..", "../",
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        "C:/raus.txt", "C:raus.txt",
#endif
      }) {
        Pack("falle.zip", ("gut.txt", "gut"), (bad, "böse"));
        var jobs = Make();
        StringAssert.Contains("anderen Ort", Bad(jobs.Unzip(At("falle.zip"), Target)).Message, bad);
        Assert.IsNotEmpty(Archives.Read(At("falle.zip")).Result.Problem);
        Assert.AreEqual(("falle.zip ziel", "", ""), (List(), List("ziel"), jobs.UndoLabel), bad);
      }
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      // There are no drives with letters here, so these are names like any other and stay inside.
      Pack("falle.zip", ("C:/raus.txt", "1"), ("C:raus.txt", "2"));
      Good(Make().Unzip(At("falle.zip"), Target));
      Assert.AreEqual(("falle.zip ziel", "falle", "C: C:raus.txt", "raus.txt"), (List(), List("ziel"), List("ziel", "falle"), List("ziel", "falle", "C:")));
#endif
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [Test] public void Leaves_out_what_Windows_cannot_have_and_says_so() {
      Pack("bunt.zip", ("con.txt", "1"), ("ab:strom", "2"), ("punkt.", "3"), ("gut/a.txt", "4"), ("GUT/A.TXT", "5"), ("gut", "6"), ("b.txt", "7"), ("b.txt/c.txt", "8"), ("./d//e.txt", "9"), ("link", "gut/a.txt"), ("geheim", "?"));
      Patch("bunt.zip", 9, 5, 3);
      Patch("bunt.zip", 9, 41, 0xA1);
      Patch("bunt.zip", 10, 8, 1);
      var job = Bad(Make().Unzip(At("bunt.zip"), Target), JobState.Partly);
      Assert.AreEqual((8, "b.txt d gut", "4", "e.txt"), (job.Problems.Count, List("ziel", "bunt"), Read("ziel", "bunt", "gut", "a.txt"), List("ziel", "bunt", "d")), string.Join("\n", job.Problems));
      StringAssert.Contains("Kennwort", job.Problems.Last());
      StringAssert.Contains("Verknüpfungen", job.Problems[job.Problems.Count - 2]);
      Assert.IsTrue(Archives.Read(At("bunt.zip")).Result.Entries.Last().Encrypted);

      Pack("zu.zip", ("geheim", "?"));
      Patch("zu.zip", 0, 8, 1);
      StringAssert.Contains("Kennwort", Bad(Make().Unzip(At("zu.zip"), Target)).Message);
      Assert.AreEqual("bunt", List("ziel"));
    }
#else
    [Test] public void Leaves_out_what_Linux_cannot_have_and_says_so() {
      var tooLong = new string('ä', 128);
      Pack("bunt.zip", ("con.txt", "1"), ("ab:strom", "2"), ("punkt.", "3"), ("gut/a.txt", "4"), ("GUT/A.TXT", "5"), ("gut", "6"), ("b.txt", "7"), ("b.txt/c.txt", "8"), ("./d//e.txt", "9"), ("link", "gut/a.txt"), ("geheim", "?"),
        ("gut/a.txt", "10"), (tooLong, "11"), ("nul\0.txt", "12"));
      Patch("bunt.zip", 9, 5, 3);
      Patch("bunt.zip", 9, 41, 0xA1);
      Patch("bunt.zip", 10, 8, 1);
      var job = Bad(Make().Unzip(At("bunt.zip"), Target), JobState.Partly);
      // What Windows could not have is all there, also two names that differ only in upper and lower case.
      Assert.AreEqual((7, "GUT ab:strom b.txt con.txt d gut punkt.", "4", "5", "e.txt"), (job.Problems.Count, List("ziel", "bunt"), Read("ziel", "bunt", "gut", "a.txt"), Read("ziel", "bunt", "GUT", "A.TXT"), List("ziel", "bunt", "d")), string.Join("\n", job.Problems));
      foreach (var (n, about) in new[] { (0, "„gut“"), (1, "„b.txt/c.txt“"), (2, "Verknüpfungen"), (3, "Kennwort"), (4, "doppelt"), (5, "zu lang"), (6, "Nullzeichen") }) StringAssert.Contains(about, job.Problems[n]);
      Assert.IsTrue(Archives.Read(At("bunt.zip")).Result.Entries[10].Encrypted);

      Pack("zu.zip", ("geheim", "?"));
      Patch("zu.zip", 0, 8, 1);
      StringAssert.Contains("Kennwort", Bad(Make().Unzip(At("zu.zip"), Target)).Message);
      Assert.AreEqual("bunt", List("ziel"));
    }

    [Test] public void Keeps_a_colon_in_a_name() {
      Put("a:b.txt", "eins");
      Put("ok.txt", "zwei");
      Good(Make().Zip(new[] { At("a:b.txt"), At("ok.txt") }, Target, "x"));
      Good(Make().Unzip(At("ziel", "x.zip"), Target));
      Assert.AreEqual(("a:b.txt ok.txt", "eins"), (List("ziel", "x"), Read("ziel", "x", "a:b.txt")));
    }

    [Test] public void Keeps_a_backslash_in_a_name() {
      at.Folder("q");
      File.WriteAllText(At("q", "a\\b.txt"), "eins");
      var jobs = Make();
      Good(jobs.Zip(One(At("q")), Target, "x"));
      Good(jobs.Unzip(At("ziel", "x.zip"), Target));
      Assert.AreEqual(("a\\b.txt", "eins"), (List("ziel", "x", "q"), Read("ziel", "x", "q", "a\\b.txt")));
    }
#endif

    [Test] public void Refuses_bombs() {
      using (var file = new FileStream(At("bombe.zip"), FileMode.Create))
      using (var archive = new ZipArchive(file, ZipArchiveMode.Create)) using (var stream = archive.CreateEntry("nullen").Open()) stream.Write(new byte[8 << 20], 0, 8 << 20);
      Good(Make().Unzip(At("bombe.zip"), at.Path));
      // It claims to become almost four gigabytes.
      Patch("bombe.zip", 0, 24, 0, 0, 0, 0xF0);
      StringAssert.Contains("Falle", Bad(Make().Unzip(At("bombe.zip"), Target)).Message);
      // It claims to be small, but is not.
      Patch("bombe.zip", 0, 24, 100, 0, 0, 0);
      StringAssert.Contains("beschädigt", Bad(Make().Unzip(At("bombe.zip"), Target)).Message);

      Pack("doppelt.zip", ("a", new string('a', 50)), ("b", new string('a', 50)));
      Patch("doppelt.zip", 1, 42, 0, 0, 0, 0);
      StringAssert.Contains("Falle", Bad(Make().Unzip(At("doppelt.zip"), Target)).Message);

      Pack("voll.zip", ("a", "a"));
      StringAssert.Contains("Platz", Bad(Make(new JobTools { Free = _ => 1000 }).Unzip(At("voll.zip"), Target)).Message);
      Assert.AreEqual("", List("ziel"));
    }

    [Test] public void Notices_damage() {
      Pack("kaputt.zip", ("a.txt", "gut"), ("b.txt", "der Inhalt von b"));
      Patch("kaputt.zip", 1, 16, 1, 2, 3, 4);
      StringAssert.Contains("beschädigt", Bad(Make().Unzip(At("kaputt.zip"), Target), JobState.Partly).Message);
      Assert.AreEqual("a.txt", List("ziel", "kaputt"));

      Put("text.zip", "das ist kein Archiv, sondern ein Text");
      Put("leer.zip", "");
      Assert.AreEqual((Trouble.Invalid, Trouble.Invalid, Trouble.NotFound), (Refuses(At("text.zip")), Refuses(At("leer.zip")), Refuses(At("fehlt.zip"))));
      Bad(Make().Unzip(At("text.zip"), Target));
      var whole = File.ReadAllBytes(At("kaputt.zip"));
      for (var length = 0; length < whole.Length; length += 7) {
        File.WriteAllBytes(At("halb.zip"), whole.Take(length).ToArray());
        Refuses(At("halb.zip"));
      }
      // Random changes may be noticed or not, but never do harm.
      var random = new Random(5);
      for (var i = 0; i < 60; i++) {
        var bytes = (byte[])whole.Clone();
        for (var n = 0; n < 3; n++) bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
        File.WriteAllBytes(At("wirr.zip"), bytes);
        var job = End(Make().Unzip(At("wirr.zip"), Target));
        foreach (var problem in job.Problems) StringAssert.DoesNotContain("unerwartet", problem);
      }
      Assert.IsFalse(Directory.GetFileSystemEntries(Target).Any(path => Jobs.IsTemporary(Path.GetFileName(path))));
      Assert.IsFalse(Directory.GetFileSystemEntries(at.Path).Except(new[] { "halb", "kaputt", "leer", "text", "wirr" }.Select(name => At(name + ".zip"))).Any(path => path != Target && path != At("bin")));
    }

    [Test] public void Reads_names_in_old_character_sets() {
      Pack("alt.zip", ("aeiou.txt", "x"), ("straße.txt", "y"));
      // Without the mark for UTF-8: "é" as DOS wrote it.
      Patch("alt.zip", 0, 46, 0x82);
      Patch("alt.zip", 1, 8, 0, 0);
      var entries = Archives.Read(At("alt.zip")).Result.Entries;
      Assert.AreEqual(("eiou.txt", "straße.txt"), (entries[0].Name.Substring(1), entries[1].Name));
      Assert.AreNotEqual('\ufffd', entries[0].Name[0]);
    }

    [Test] public void Leaves_nothing_half_finished_when_stopped() {
      File.WriteAllBytes(At("gross.bin"), Noise(120 << 20));
      var jobs = Make();
      var job = jobs.Zip(One(At("gross.bin")), Target, "gross.zip");
      TestFolder.Until(() => job.DoneBytes > 0 || job.Finished, "started");
      job.Cancel();
      Bad(job, JobState.Cancelled);
      Assert.AreEqual("", List("ziel"));
      using (var file = new FileStream(At("g.zip"), FileMode.Create))
      using (var archive = new ZipArchive(file, ZipArchiveMode.Create)) archive.CreateEntry("ordner/");
      using (var file = new FileStream(At("g.zip"), FileMode.Create))
      using (var archive = new ZipArchive(file, ZipArchiveMode.Create)) using (var stream = archive.CreateEntry("ordner/gross.bin", CompressionLevel.NoCompression).Open()) stream.Write(File.ReadAllBytes(At("gross.bin")), 0, 120 << 20);
      job = jobs.Unzip(At("g.zip"), Target);
      TestFolder.Until(() => job.DoneBytes > 0 || job.Finished, "started");
      job.Cancel();
      Bad(job, JobState.Cancelled);
      Assert.AreEqual(("", ""), (List("ziel"), jobs.UndoLabel));
    }

    static byte[] Noise(int size) {
      var bytes = new byte[size];
      new Random(3).NextBytes(bytes);
      return bytes;
    }

    [Test] public void Says_what_could_not_be_packed() {
      Put("a.txt");
      Put("zu.txt");
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      using var held = new FileStream(At("zu.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
#else
      // Nobody can keep others from reading here, but rights can.
      at.Lock(At("zu.txt"), true);
#endif
      var job = Bad(Make().Zip(new[] { At("a.txt"), At("zu.txt"), At("fehlt") }, Target, "x.ZIP"), JobState.Partly);
      Assert.AreEqual((2, "a.txt"), (job.Problems.Count, Archives.Read(At("ziel", "x.ZIP")).Result.Entries.Single().Path));
      Bad(Make().Zip(new[] { At("zu.txt") }, Target, "y"));
      Assert.AreEqual("x.ZIP", List("ziel"));
      Assert.Throws<FileTrouble>(() => Make().Zip(One(At("a.txt")), Target, "a/b"));
    }
  }
}
