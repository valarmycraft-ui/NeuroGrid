using System;
using System.Collections.Generic;
using System.Linq;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class GalleryTests {
    [TearDown] public void German() => L.English = false;

    private static Entry Make(string name, bool folder) => new Entry { Path = "C:\\x\\" + name, Name = name, IsFolder = folder, Size = folder ? -1 : 1 };
    private static Listing Folder(IEnumerable<string> folders, IEnumerable<string> files) =>
      new Listing { Path = "C:\\x", Folders = folders.Select(name => Make(name, true)).ToArray(), Files = files.Select(name => Make(name, false)).ToArray() };
    private static IEnumerable<string> Names(string start, int count) => Enumerable.Range(1, count).Select(i => start + i);

    [Test] public void Every_letter_begins_a_module_and_large_ones_are_split() {
      var gallery = Gallery.Build(Folder(new string[0], Names("s", 65).Concat(new[] { "Ärger", "apfel", "7", ".x", "ω" })), new View());
      Assert.AreEqual(new[] { "A", "S 1/3", "S 2/3", "S 3/3", "0–9", "#", "Ω" }, gallery.Shelves.Select(shelf => shelf.Title));
      Assert.AreEqual(new[] { 2, 30, 30, 5, 1, 1, 1 }, gallery.Shelves.Select(shelf => shelf.Items.Count));
      Assert.AreEqual("s31", gallery.Shelves[2].Items[0].Name);
      Assert.AreEqual(65, gallery.Shelves[2].GroupCount);
      Assert.AreEqual(65, gallery.GroupOf(gallery.Shelves[2]).Count());
      Assert.AreEqual(1, gallery.Sections.Count);
      Assert.AreEqual("A – Ω", gallery.Sections[0].Title);
      Assert.AreEqual(0, gallery.Crates.Count);

      var compact = Gallery.Build(gallery.Listing, gallery.View.With(compact: true));
      Assert.AreEqual(new[] { 2, 48, 17, 1, 1, 1 }, compact.Shelves.Select(shelf => shelf.Items.Count));
      Assert.AreEqual(gallery.All, compact.All);
    }

    [Test] public void Sets_of_crates() {
      var gallery = Gallery.Build(Folder(Names("a", 20).Concat(Names("b", 10)).Concat(Names("c", 20)), new string[0]), new View());
      Assert.AreEqual(new[] { 24, 24, 2 }, gallery.Crates.Select(crates => crates.Items.Count));
      Assert.AreEqual(new[] { "Ordner A–B", "Ordner B–C", "Ordner C" }, gallery.Crates.Select(crates => crates.Title));
      Assert.AreEqual(new[] { 0, 1, 2 }, gallery.Crates.Select(crates => crates.Section));
      Assert.AreEqual("Ordner 2/3", Gallery.Build(gallery.Listing, new View(sort: SortBy.Date)).Crates[1].Title);
      Assert.AreEqual("Ordner", Gallery.Build(Folder(new[] { "a" }, new string[0]), new View()).Crates[0].Title);
      Assert.AreEqual("c20", Gallery.Build(gallery.Listing, new View(descending: true)).Crates[0].Items[0].Name);
    }

    [Test] public void Finds_everything_whatever_the_view() {
      var listing = Folder(Names("d", 50), Names("s", 500).Concat(Names("ü", 100)).Concat(Names("9", 40)));
      foreach (GroupBy group in Enum.GetValues(typeof(GroupBy)))
        foreach (SortBy sort in Enum.GetValues(typeof(SortBy)))
          foreach (var compact in new[] { false, true }) {
            var gallery = Gallery.Build(listing, new View(group, sort, true, compact));
            Assert.AreEqual(690, gallery.All.Select(entry => entry.Path).Distinct().Count());
            Assert.AreEqual((50, 640), (gallery.Folders, gallery.Files));
            foreach (var entry in listing.Folders.Concat(listing.Files)) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
              Assert.IsTrue(gallery.Find(entry.Path.ToUpperInvariant(), out var sector, out var slot));
#else
              Assert.IsTrue(gallery.Find(entry.Path, out var sector, out var slot));
#endif
              Assert.AreSame(entry, sector.Items[slot]);
              Assert.AreEqual(entry.IsFolder ? SectorKind.Crates : SectorKind.Shelf, sector.Kind);
              Assert.AreSame(sector, gallery.ById(sector.Id));
              if (!entry.IsFolder) CollectionAssert.Contains(gallery.Sections[sector.Section].Modules, sector);
            }
            Assert.IsTrue(gallery.Sections.All(section => section.Modules.Count <= Gallery.ShelvesPerSection));
          }
      Assert.IsFalse(Gallery.Build(listing, new View()).Find("C:\\x\\fehlt", out _, out _));
      Assert.IsFalse(Gallery.Build(listing, new View()).Find(null, out _, out _));
    }

    [Test] public void Sections_and_where_the_user_was() {
      var listing = Folder(Names("d", 60), Names("s", 30 * 20));
      var gallery = Gallery.Build(listing, new View());
      Assert.AreEqual(new[] { "S 1–12/20", "S 13–20/20" }, gallery.Sections.Select(section => section.Title));
      Assert.AreEqual((0, 0), (gallery.CrateStart, gallery.SectionStart));
      var memory = new FolderMemory { CrateSector = gallery.Crates[2].Id, ShelfSector = gallery.Shelves[15].Id };
      var again = Gallery.Build(listing, new View(), memory);
      Assert.AreEqual((2, 1), (again.CrateStart, again.SectionStart));
      // The folder has become smaller, or is grouped in another way.
      var fewer = Gallery.Build(Folder(Names("d", 30), Names("s", 30 * 13)), new View(), memory);
      Assert.AreEqual((1, 1), (fewer.CrateStart, fewer.SectionStart));
      Assert.AreEqual(0, Gallery.Build(listing, new View(GroupBy.Type), memory).SectionStart);
      foreach (var bad in new[] { null, "", ":", "Letter:S", "Letter:S:x", "Letter::1", "crates:x:0" }) Assert.IsNull(gallery.ById(bad), bad);
    }

    [Test] public void Leaves_out_what_is_hidden_unless_asked() {
      var listing = Folder(new[] { "a", "b" }, new[] { "desktop.ini", "x" });
      listing.Folders[0].Hidden = listing.Files[0].Hidden = true;
      var gallery = Gallery.Build(listing, new View());
      Assert.AreEqual((1, 1, 2), (gallery.Folders, gallery.Files, gallery.Hidden));
      Assert.IsFalse(gallery.Find("C:\\x\\a", out _, out _));
      gallery = Gallery.Build(listing, new View(), null, true);
      Assert.AreEqual((2, 2, 0), (gallery.Folders, gallery.Files, gallery.Hidden));
    }

    [Test] public void An_empty_folder_and_a_huge_one() {
      var empty = Gallery.Build(new Listing { Path = "C:\\x" }, new View());
      Assert.AreEqual((0, 0, 0), (empty.Crates.Count, empty.Shelves.Count, empty.Sections.Count));
      var watch = System.Diagnostics.Stopwatch.StartNew();
      var huge = Gallery.Build(Folder(new string[0], Enumerable.Range(0, 100000).Select(i => (char)('a' + i * 7 % 26) + "datei " + i * 7919 % 100000)), new View());
      Assert.AreEqual(100000, huge.Files);
      Assert.Less(watch.Elapsed.TotalSeconds, 10);
      TestContext.WriteLine($"100.000: {watch.ElapsedMilliseconds} ms");
    }
  }
}
