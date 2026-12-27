using System.Collections.Generic;
using System.Linq;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class BagTests {
    private static Entry File(string path, long size = 1) => new Entry { Path = path, Name = Paths.Name(path), Size = size };
    private static Entry Folder(string path) => new Entry { Path = path, Name = Paths.Name(path), IsFolder = true };
    private static string Shown(Bag bag) => string.Join(" ", bag.Items.Select(item => (item.Intent == Intent.Move ? "→" : "") + item.Entry.Path));

    private Bag bag;
    private int changes;

    [SetUp] public void Start() {
      bag = new Bag();
      changes = 0;
      bag.Changed += () => changes++;
    }

    [Test] public void Mixes_intents_and_changes_them() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Assert.IsEmpty(bag.Put(new[] { File("C:\\1", 5), File("C:\\2", -1), Folder("C:\\f") }, Intent.Copy));
      var before = bag.Items;
      bag.Put(new[] { File("c:\\1", 5), File("D:\\3", 2) }, Intent.Move);
      Assert.AreEqual("→c:\\1 C:\\2 C:\\f →D:\\3", Shown(bag));
      Assert.AreEqual((4, 7L, 2, 2), (bag.Count, bag.Bytes, bag.Unmeasured, changes));
      Assert.AreEqual(3, before.Count, "whoever looks through the old list is not disturbed");
      Assert.AreEqual(2, bag.With(Intent.Move).Count);
      Assert.AreEqual(Intent.Move, bag.Find("C:\\1").Intent);
      Assert.IsNull(bag.Find("C:\\9"));
      Assert.IsNull(bag.Find(null));
#else
      Assert.IsEmpty(bag.Put(new[] { File("/a/1", 5), File("/a/2", -1), Folder("/a/f") }, Intent.Copy));
      var before = bag.Items;
      bag.Put(new[] { File("/a/1", 5), File("/b/3", 2) }, Intent.Move);
      Assert.AreEqual("→/a/1 /a/2 /a/f →/b/3", Shown(bag));
      Assert.AreEqual((4, 7L, 2, 2), (bag.Count, bag.Bytes, bag.Unmeasured, changes));
      Assert.AreEqual(3, before.Count, "whoever looks through the old list is not disturbed");
      Assert.AreEqual(2, bag.With(Intent.Move).Count);
      Assert.AreEqual(Intent.Move, bag.Find("/a/1").Intent);
      Assert.IsNull(bag.Find("/a/9"));
      Assert.IsNull(bag.Find(null));
#endif
    }

    [Test] public void A_folder_brings_along_what_is_in_it() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      bag.Put(new[] { File("C:\\f\\1"), File("C:\\f\\tief\\2"), File("C:\\fx") }, Intent.Move);
      Assert.IsEmpty(bag.Put(new[] { Folder("C:\\f") }, Intent.Copy));
      Assert.AreEqual("→C:\\fx C:\\f", Shown(bag));
      Assert.AreEqual("C:\\f\\1", bag.Put(new[] { File("C:\\f\\1") }, Intent.Move).Single().Path);
      Assert.AreEqual("→C:\\fx C:\\f", Shown(bag));
      bag.Clear();
      Assert.AreEqual("C:\\f\\1", bag.Put(new[] { File("C:\\f\\1"), Folder("C:\\f") }, Intent.Copy).Single().Path);
      Assert.AreEqual("C:\\f", Shown(bag));
      // A link is copied as a link.
      bag.Clear();
      var link = Folder("C:\\link");
      link.IsLink = true;
      bag.Put(new[] { link, File("C:\\link\\1") }, Intent.Copy);
      Assert.AreEqual(2, bag.Count);
#else
      bag.Put(new[] { File("/f/1"), File("/f/tief/2"), File("/fx") }, Intent.Move);
      Assert.IsEmpty(bag.Put(new[] { Folder("/f") }, Intent.Copy));
      Assert.AreEqual("→/fx /f", Shown(bag));
      Assert.AreEqual("/f/1", bag.Put(new[] { File("/f/1") }, Intent.Move).Single().Path);
      Assert.AreEqual("→/fx /f", Shown(bag));
      bag.Clear();
      Assert.AreEqual("/f/1", bag.Put(new[] { File("/f/1"), Folder("/f") }, Intent.Copy).Single().Path);
      Assert.AreEqual("/f", Shown(bag));
      bag.Clear();
      var link = Folder("/link");
      link.IsLink = true;
      bag.Put(new[] { link, File("/link/1") }, Intent.Copy);
      Assert.AreEqual(2, bag.Count);
#endif
    }

    [Test] public void Does_not_take_hosts() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Assert.AreEqual(2, bag.Put(new[] { Folder("C:\\"), Folder("\\\\server\\share") }, Intent.Copy).Count);
#else
      Assert.AreEqual(1, bag.Put(new[] { Folder("/") }, Intent.Copy).Count);
#endif
      Assert.AreEqual((0, 0), (bag.Count, changes));
    }

    [Test] public void Removes_and_follows() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      bag.Put(new[] { File("C:\\1"), File("C:\\f\\2"), File("C:\\f\\3") }, Intent.Move);
      var added = bag.Items[1].Added;
      bag.Moved("C:\\F", "D:\\g");
      Assert.AreEqual("→C:\\1 →D:\\g\\2 →D:\\g\\3", Shown(bag));
      Assert.AreEqual(added, bag.Items[1].Added);
      Assert.IsNotNull(bag.Find("D:\\g\\2"));
      Assert.IsNull(bag.Find("C:\\f\\2"));
      bag.Moved("C:\\nichts", "C:\\da");
      bag.Remove("C:\\nichts");
      Assert.AreEqual(2, changes);
      bag.Remove("D:\\G\\3");
      bag.Gone(new[] { "D:\\g" });
      Assert.AreEqual("→C:\\1", Shown(bag));
      bag.Clear();
      bag.Clear();
      Assert.AreEqual((0, 5), (bag.Count, changes));
#else
      bag.Put(new[] { File("/a/1"), File("/a/f/2"), File("/a/f/3") }, Intent.Move);
      var added = bag.Items[1].Added;
      bag.Moved("/a/f", "/b/g");
      Assert.AreEqual("→/a/1 →/b/g/2 →/b/g/3", Shown(bag));
      Assert.AreEqual(added, bag.Items[1].Added);
      Assert.IsNotNull(bag.Find("/b/g/2"));
      Assert.IsNull(bag.Find("/a/f/2"));
      bag.Moved("/a/nichts", "/a/da");
      bag.Remove("/a/nichts");
      Assert.AreEqual(2, changes);
      bag.Remove("/b/g/3");
      bag.Gone(new[] { "/b/g" });
      Assert.AreEqual("→/a/1", Shown(bag));
      bag.Clear();
      bag.Clear();
      Assert.AreEqual((0, 5), (bag.Count, changes));
#endif
    }

    [Test] public void Copes_with_very_many_things() {
      var files = Enumerable.Range(0, 20000).Select(i => File("C:\\viele\\" + i)).ToArray();
      var watch = System.Diagnostics.Stopwatch.StartNew();
      bag.Put(files, Intent.Move);
      bag.Moved(files.Select(file => (file.Path, "D:" + file.Path.Substring(2))));
      bag.Gone(bag.Items.Take(10000).Select(item => item.Entry.Path).ToArray());
      Assert.AreEqual(10000, bag.Count);
      Assert.Less(watch.ElapsedMilliseconds, 2000);
    }
  }
}
