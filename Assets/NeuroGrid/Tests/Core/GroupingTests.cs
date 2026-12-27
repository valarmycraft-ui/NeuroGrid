using System;
using System.Collections.Generic;
using System.Linq;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class GroupingTests {
    [TearDown] public void German() => L.English = false;

    private static Entry File(string name, long size = 1, DateTime modified = default) => new Entry { Path = "C:\\x\\" + name, Name = name, Size = size, Modified = modified };
    private static string Order(View view, params Entry[] entries) {
      var list = entries.ToList();
      Sorting.Sort(list, view);
      return string.Join(" ", list.Select(entry => entry.Name));
    }

    [TestCase("anna.txt", "A"), TestCase("Zug", "Z"), TestCase("Ärger", "A"), TestCase("ärger", "A"), TestCase("Öl", "O"), TestCase("über", "U"), TestCase("Éclair", "E"), TestCase("ñandú", "N")]
    [TestCase("ß.txt", "S"), TestCase("ẞ", "S"), TestCase("Æsir", "A"), TestCase("œuvre", "O"), TestCase("Øre", "O"), TestCase("Łódź", "L"), TestCase("đ", "D"), TestCase("ısı", "I"), TestCase("İzmir", "I"), TestCase("Þór", "T"), TestCase("ệ", "E"), TestCase("ǻ", "A")]
    [TestCase("ﬁn", "F"), TestCase("Ａ", "A"), TestCase("ª", "A")]
    [TestCase("7 Zwerge", Grouping.Digits), TestCase("0", Grouping.Digits), TestCase("²", Grouping.Digits), TestCase("①", Grouping.Digits), TestCase("３", Grouping.Digits), TestCase("٣", Grouping.Digits)]
    [TestCase(".gitignore", "#"), TestCase("_x", "#"), TestCase("(1)", "#"), TestCase(" a", "#"), TestCase("€", "#"), TestCase("„Zitat“", "#"), TestCase("´", "#"), TestCase("", "#"), TestCase("😀.png", "#"), TestCase("️x", "#")]
    [TestCase("ёлка", "Е"), TestCase("Жук", "Ж"), TestCase("άλφα", "Α"), TestCase("ωμέγα", "Ω"), TestCase("שלום", "ש"), TestCase("가나", "ㄱ"), TestCase("하늘", "ㅎ"), TestCase("がく", "か")]
    [TestCase("漢字", Grouping.Ideographs), TestCase("一", Grouping.Ideographs), TestCase("𠀀", Grouping.Ideographs)]
    public void Files_letters(string name, string letter) => Assert.AreEqual(letter, Grouping.Letter(name));

    [Test] public void Copes_with_every_character() {
      for (var c = 1; c < 65536; c++) {
        var key = Grouping.Letter(((char)c).ToString());
        Assert.That(key, Is.Not.Null.And.Not.Empty, $"U+{c:X4}");
        Assert.AreEqual(key, Grouping.Letter((char)c + "x"), $"U+{c:X4}");
      }
      Assert.AreEqual("#", Grouping.Letter("\ud83d"));
      Assert.AreEqual("#", Grouping.Letter("\ude00\ud83d"));
    }

    [Test] public void Composed_and_decomposed_names_stand_together() => Assert.AreEqual(Grouping.Letter("\u00c4"), Grouping.Letter("A\u0308"));

    [Test] public void Orders_the_shelves() {
      var keys = new List<string> { Grouping.Ideographs, "Ω", "#", "Z", Grouping.Digits, "A", "Ж", "B" };
      keys.Sort(Grouping.CompareKeys);
      Assert.AreEqual(new[] { "A", "B", "Z", Grouping.Digits, "#", "Ω", "Ж", Grouping.Ideographs }, keys);
      Assert.Less(Grouping.Compare(GroupBy.Age, "Today", "Older"), 0);
      Assert.Less(Grouping.Compare(GroupBy.Type, "Picture", "Archive"), 0);
    }

    [Test] public void Groups_by_age_with_days_that_begin_at_midnight() {
      var now = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Local);
      AgeGroup Age(DateTime local) => Grouping.AgeOf(DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime(), now.ToUniversalTime());
      Assert.AreEqual(AgeGroup.Today, Age(now.Date));
      Assert.AreEqual(AgeGroup.Week, Age(now.Date.AddMinutes(-1)));
      Assert.AreEqual(AgeGroup.Week, Age(now.Date.AddDays(-6)));
      Assert.AreEqual(AgeGroup.Month, Age(now.Date.AddDays(-7)));
      Assert.AreEqual(AgeGroup.Year, Age(now.Date.AddDays(-31)));
      Assert.AreEqual(AgeGroup.Older, Age(now.Date.AddDays(-365)));
      Assert.AreEqual(AgeGroup.Today, Age(now.AddDays(3)), "a clock that is ahead");
      Assert.AreEqual(AgeGroup.Older, Grouping.AgeOf(default, now));
    }

    [Test] public void Tells_kinds_of_files_by_name() {
      Assert.AreEqual(FileKind.Picture, Kinds.Of("Bild.JPG"));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Assert.AreEqual(FileKind.Program, Kinds.Of("setup.exe. ."));
#else
      Assert.AreEqual(FileKind.Program, Kinds.Of("setup.exe"));
      Assert.AreEqual(FileKind.Other, Kinds.Of("setup.exe. ."));
#endif
      Assert.AreEqual(FileKind.Archive, Kinds.Of("a.b.zip"));
      Assert.AreEqual(FileKind.Other, Kinds.Of("LIESMICH"));
      Assert.AreEqual(FileKind.Other, Kinds.Of("zip"));
      Assert.AreEqual(FileKind.Folder, Kinds.Of(new Entry { Name = "a.zip", IsFolder = true }));
      Assert.AreEqual("", Kinds.Extension("..."));
    }

    [Test] public void Titles_follow_the_language() {
      Assert.AreEqual("Bilder", Grouping.Title(GroupBy.Type, "Picture"));
      Assert.AreEqual("Heute", Grouping.Title(GroupBy.Age, "Today"));
      L.English = true;
      Assert.AreEqual("Pictures", Grouping.Title(GroupBy.Type, "Picture"));
      Assert.AreEqual("Today", Grouping.Title(GroupBy.Age, "Today"));
      Assert.AreEqual("S", Grouping.Title(GroupBy.Letter, "S"));
    }

    [Test] public void Sorts_and_leaves_the_unknown_at_the_end() {
      DateTime early = new DateTime(2020, 1, 1), late = new DateTime(2025, 1, 1);
      var files = new[] { File("b10.txt", 5, late), File("b2.zip", -1), File("Ä.txt", 5, early), File("a.zip", 900, late) };
      Assert.AreEqual("Ä.txt a.zip b2.zip b10.txt", Order(new View(), files));
      Assert.AreEqual("b10.txt b2.zip a.zip Ä.txt", Order(new View(descending: true), files));
      Assert.AreEqual("Ä.txt b10.txt a.zip b2.zip", Order(new View(sort: SortBy.Size), files));
      Assert.AreEqual("a.zip Ä.txt b10.txt b2.zip", Order(new View(sort: SortBy.Size, descending: true), files));
      Assert.AreEqual("Ä.txt a.zip b10.txt b2.zip", Order(new View(sort: SortBy.Date), files));
      Assert.AreEqual("a.zip b10.txt Ä.txt b2.zip", Order(new View(sort: SortBy.Date, descending: true), files));
      Assert.AreEqual("Ä.txt b10.txt a.zip b2.zip", Order(new View(sort: SortBy.Type), files));
    }

    [Test] public void Formats_numbers_and_dates() {
      Assert.AreEqual("0\u00a0B", Format.Size(0));
      Assert.AreEqual("1.023\u00a0B", Format.Size(1023));
      Assert.AreEqual("1\u00a0KB", Format.Size(1024));
      Assert.AreEqual("1,5\u00a0MB", Format.Size(3 << 19));
      Assert.AreEqual("1\u00a0MB", Format.Size((1 << 20) - 1));
      Assert.AreEqual("100\u00a0KB", Format.Size(1024 * 100 - 1));
      Assert.AreEqual("8.192\u00a0PB", Format.Size(long.MaxValue));
      Assert.AreEqual("unbekannt", Format.Size(-1));
      Assert.AreEqual("1:02:03", Format.Duration(new TimeSpan(1, 2, 3)));
      Assert.AreEqual("0:07", Format.Duration(TimeSpan.FromSeconds(7.9)));
      var date = new DateTime(2026, 3, 4, 18, 5, 0, DateTimeKind.Local).ToUniversalTime();
      Assert.AreEqual("04.03.2026, 18:05", Format.Date(date));
      Assert.AreEqual("unbekannt", Format.Date(default));
      L.English = true;
      Assert.AreEqual("1.5\u00a0MB", Format.Size(3 << 19));
      Assert.AreEqual("1,234", Format.Number(1234));
      Assert.AreEqual("4 Mar 2026, 18:05", Format.Date(date));
    }
  }
}
