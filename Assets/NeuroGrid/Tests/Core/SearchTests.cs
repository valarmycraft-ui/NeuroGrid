using System;
using System.IO;
using System.Linq;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class SearchTests {
    TestFolder at;
    Searcher searcher;

    [OneTimeSetUp]
    public void Before() {
      at = new TestFolder("such");
      at.Folder("Alt", "Tief", "Tiefer");
      at.File("Rechnung.pdf", "1");
      File.WriteAllText(at.At("Alt", "Tief", "Tiefer", "alte RECHNUNG März.PDF"), "12345");
      File.WriteAllText(at.At("Alt", "notiz.txt"), "123");
      at.Folder("geheim", "innen");
      File.WriteAllText(at.At("geheim", "innen", "Rechnung.txt"), "");
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      File.SetAttributes(at.At("geheim"), FileAttributes.Hidden | FileAttributes.Directory);
#else
      Directory.Move(at.At("geheim"), at.At(".geheim"));
#endif
      at.Junction(at.At("Alt", "Rechnungen im Kreis"), at.Path);
      File.SetLastWriteTimeUtc(at.At("Alt", "notiz.txt"), new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
    }
    [OneTimeTearDown] public void After() => at.Dispose();
    [SetUp] public void Open() => searcher = new Searcher();
    [TearDown] public void Close() => searcher.Dispose();

    Search Finish(SearchQuery query) {
      if (query.Roots.Count == 0) query.Roots = new[] { at.Path };
      var search = searcher.Start(query);
      TestFolder.Until(() => search.Done, "Suche endet nicht");
      return search;
    }
    string[] Names(SearchQuery query) => Finish(query).Hits().Select(hit => hit.Name + (hit.IsFolder ? "/" : "")).ToArray();

    [Test]
    public void FindsFilesAndFoldersNearOnesFirst() {
      Assert.AreEqual(new[] { "Rechnung.pdf", "Rechnungen im Kreis/", "alte RECHNUNG März.PDF" }, Names(new SearchQuery { Text = "rechnung" }));
      Assert.AreEqual(new[] { "Tief/", "Tiefer/" }, Names(new SearchQuery { Text = "tief" }));
      Assert.AreEqual(new[] { "notiz.txt" }, Names(new SearchQuery { Text = "*.txt" }));
      var hit = Finish(new SearchQuery { Text = "märz" }).Hits().Single();
      Assert.AreEqual((at.At("Alt", "Tief", "Tiefer", "alte RECHNUNG März.PDF"), 5L), (hit.Path, hit.Size));
      Assert.IsTrue(Finish(new SearchQuery { Text = "kreis" }).Hits().Single().IsLink);
    }

    [Test]
    public void What_is_found_in_one_folder_comes_in_the_order_of_the_shelves() {
      using var own = new TestFolder("zahlen");
      foreach (var i in new[] { 10, 2, 1, 12, 3 }) own.File($"Datei {i}.txt");
      own.Folder("Datei 11");
      Assert.AreEqual(new[] { "Datei 1.txt", "Datei 2.txt", "Datei 3.txt", "Datei 10.txt", "Datei 11/", "Datei 12.txt" }, Names(new SearchQuery { Text = "datei", Roots = new[] { own.Path } }));
      var few = Finish(new SearchQuery { Text = "datei", Roots = new[] { own.Path }, Limit = 2 });
      Assert.AreEqual((2, true), (few.Count, few.Limited));
    }

    [Test]
    public void Filters() {
      Assert.AreEqual(new[] { "Rechnung.pdf", "Rechnung.txt" }, Names(new SearchQuery { Text = "rechnung", Hidden = true, Folders = false, MaxSize = 1 }).OrderBy(name => name));
      Assert.AreEqual(new[] { "alte RECHNUNG März.PDF" }, Names(new SearchQuery { MinSize = 4 }));
      Assert.AreEqual(new[] { "notiz.txt" }, Names(new SearchQuery { To = new DateTime(2002, 1, 1, 0, 0, 0, DateTimeKind.Utc) }));
      Assert.AreEqual(new[] { "Rechnung.pdf" }, Names(new SearchQuery { From = DateTime.UtcNow.AddDays(-1), MaxSize = 2 }));
      Assert.AreEqual(new[] { "Alt/", "Tief/", "Tiefer/", "Rechnungen im Kreis/" }.OrderBy(name => name), Names(new SearchQuery { Files = false, Where = entry => true }).OrderBy(name => name));
    }

    [Test]
    public void AnEmptyQueryFindsNothing() {
      var search = Finish(new SearchQuery { Text = "  " });
      Assert.AreEqual((0, 0L, true, false, false), (search.Count, search.Scanned, search.Done, search.Limited, search.Cancelled));
      Assert.AreEqual(Trouble.Invalid, Assert.Throws<FileTrouble>(() => searcher.Start(new SearchQuery { Text = "a", Roots = new[] { "x" } })).Kind);
    }

    [Test]
    public void SeveralRootsFindNothingTwiceAndTellWhatCouldNotBeRead() {
      var search = Finish(new SearchQuery { Text = "rechnung", Folders = false, Roots = new[] { at.At("Alt"), at.Path + Paths.SepText, at.At("Alt", "Tief"), at.At("fehlt nicht") } });
      Assert.AreEqual((2, 0), (search.Count, search.Unread));
      search = Finish(new SearchQuery { Text = "rechnung", Folders = false, Roots = new[] { at.At("Alt", "Tief"), at.At("..", "neurogrid-fehlt") } });
      Assert.AreEqual((1, 1), (search.Count, search.Unread));
    }

    [Test]
    public void TellsNewHitsAndTheEndOnce() {
      var ends = 0;
      var last = 0;
      var search = searcher.Start(new SearchQuery { Text = "rechnung", Roots = new[] { at.Path } }, s => {
        last = s.Count;
        if (s.Done) Interlocked.Increment(ref ends);
      });
      TestFolder.Until(() => Volatile.Read(ref ends) > 0, "Ende nicht gemeldet");
      Thread.Sleep(300);
      Assert.AreEqual((1, 3), (ends, last));
      Assert.AreEqual(1, search.Hits(2).Count);
      Assert.AreEqual(0, search.Hits(3).Count);
    }

    [Test]
    public void EndsAtTheLimitAndWhenCancelled() {
      for (var i = 0; i < 300; i++) File.WriteAllText(at.At("Alt", "Tief", $"massenhaft {i}"), "");
      try {
        var search = Finish(new SearchQuery { Text = "massenhaft", Limit = 50 });
        Assert.AreEqual((50, true, false), (search.Count, search.Limited, search.Cancelled));
        Assert.AreEqual((300, false), (Finish(new SearchQuery { Text = "massenhaft" }).Count, search.Cancelled));

        var called = 0;
        using var going = new ManualResetEvent(false);
        using var go = new ManualResetEvent(false);
        search = searcher.Start(new SearchQuery { Text = "massenhaft", Roots = new[] { at.Path }, Where = _ => { going.Set(); go.WaitOne(); return true; } }, _ => Interlocked.Increment(ref called));
        going.WaitOne();
        // A new search ends the old one, at once and without a word.
        Assert.AreEqual(3, Finish(new SearchQuery { Text = "rechnung" }).Count);
        Assert.AreEqual((true, true, 0), (search.Done, search.Cancelled, search.Count));
        go.Set();
        Thread.Sleep(250);
        Assert.AreEqual((0, 0), (search.Count, Volatile.Read(ref called)));
      } finally {
        for (var i = 0; i < 300; i++) File.Delete(at.At("Alt", "Tief", $"massenhaft {i}"));
      }
    }
  }
}
