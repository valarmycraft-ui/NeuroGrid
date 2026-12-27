using System.Collections.Generic;
using System.Linq;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class SelectionTests {
    private static Entry File(string path, long size = 1) => new Entry { Path = path, Name = Paths.Name(path), Size = size };
    private static Entry Folder(string path) => new Entry { Path = path, Name = Paths.Name(path), IsFolder = true };
    private static string Shown(IEnumerable<Entry> entries) => string.Join(" ", entries.Select(entry => entry.Path).OrderBy(path => path, System.StringComparer.Ordinal));

    private Selection selection;
    private int changes;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [SetUp] public void Start() {
      selection = new Selection { Here = "C:\\a" };
      changes = 0;
      selection.Changed += () => changes++;
    }

    [Test] public void Keeps_marks_per_folder() {
      selection.AddRange(new[] { File("C:\\a\\1", 5), Folder("C:\\a\\sub"), File("C:\\a\\2", -1) });
      Assert.AreEqual((3, 1, 2, 5L, 1), (selection.Count, selection.Folders, selection.Files, selection.Bytes, changes));
      selection.Here = "C:\\b";
      Assert.AreEqual((0, 3, 2), (selection.Count, selection.Total, changes));
      selection.Clear();
      Assert.AreEqual(2, changes, "nothing to clear here");
      selection.Here = "c:\\A";
      Assert.AreEqual(3, selection.Count, "upper and lower case mean the same folder");
      Assert.IsTrue(selection.Has("C:\\A\\sub"));
      selection.Clear();
      Assert.AreEqual((0, 0), (selection.Count, selection.Total));
    }

    [Test] public void Toggles_and_leaves_hosts_alone() {
      Assert.IsTrue(selection.Toggle(File("C:\\a\\Ä")));
      Assert.IsTrue(selection.Toggle(File("C:\\a\\ä")), "in a folder made for Linux, these are two");
      Assert.AreEqual(2, selection.Total);
      Assert.IsFalse(selection.Toggle(File("C:\\a\\Ä")) || selection.Toggle(File("C:\\a\\ä")));
      Assert.IsFalse(selection.Toggle(Folder("C:\\")));
      Assert.IsFalse(selection.Toggle(Folder("\\\\server\\share")));
      Assert.AreEqual(0, selection.Total);
      Assert.IsFalse(selection.Has(null) || selection.Has(""));
      selection.Here = null;
      Assert.AreEqual(0, selection.Items.Count);
    }

    [Test] public void Forgets_what_is_gone_from_a_folder() {
      selection.AddRange(new[] { File("C:\\a\\1", 5), File("C:\\a\\2"), File("C:\\a\\3") });
      var listing = new Listing { Path = "C:\\a", Files = new[] { File("C:\\a\\1", 7), File("C:\\a\\2") }, Folders = new[] { Folder("C:\\a\\3") } };
      Assert.IsTrue(selection.Prune(listing));
      Assert.AreEqual("C:\\a\\1 C:\\a\\2", Shown(selection.Items));
      Assert.AreEqual(8, selection.Bytes, "sizes are taken over");
      Assert.IsFalse(selection.Prune(listing));
      Assert.IsFalse(selection.Prune(new Listing { Path = "C:\\b" }));
      Assert.IsTrue(selection.Prune(new Listing { Path = "C:\\a" }));
      Assert.AreEqual(0, selection.Total);
    }

    [Test] public void Follows_renamed_and_moved_things() {
      selection.AddRange(new[] { Folder("C:\\a\\sub"), File("C:\\a\\sub\\x"), File("C:\\a\\subway"), File("C:\\a\\sub\\tief\\y") });
      changes = 0;
      selection.Moved("C:\\A\\sub", "C:\\a\\Neu");
      Assert.AreEqual("C:\\a\\Neu C:\\a\\subway", Shown(selection.Items));
      Assert.AreEqual("C:\\a\\Neu\\x", Shown(selection.Of("C:\\a\\Neu")));
      Assert.AreEqual("C:\\a\\Neu\\tief\\y", Shown(selection.Of("C:\\a\\Neu\\tief")));
      Assert.AreEqual(1, changes);
      selection.Moved("C:\\a\\Neu", "D:\\Neu");
      Assert.AreEqual("D:\\Neu", Shown(selection.Of("D:\\")));
      Assert.AreEqual("y", selection.Of("D:\\Neu\\tief").Single().Name);
      selection.Moved("C:\\b", "C:\\c");
      Assert.AreEqual(2, changes);
      // Two that swap their names in one go.
      selection.ClearAll();
      selection.Add(File("C:\\a\\1", 10));
      selection.Moved(new[] { ("C:\\a\\1", "C:\\a\\2"), ("C:\\a\\2", "C:\\a\\1") });
      Assert.AreEqual("C:\\a\\2", Shown(selection.Items));
    }

    [Test] public void Forgets_what_was_deleted_with_everything_in_it() {
      selection.AddRange(new[] { Folder("C:\\a\\sub"), File("C:\\a\\sub\\x"), File("C:\\a\\subway") });
      selection.Gone(new[] { "C:\\a\\sub" });
      Assert.AreEqual((1, 1), (selection.Total, selection.Count));
    }
#else
    [SetUp] public void Start() {
      selection = new Selection { Here = "/a" };
      changes = 0;
      selection.Changed += () => changes++;
    }

    [Test] public void Keeps_marks_per_folder() {
      selection.AddRange(new[] { File("/a/1", 5), Folder("/a/sub"), File("/a/2", -1) });
      Assert.AreEqual((3, 1, 2, 5L, 1), (selection.Count, selection.Folders, selection.Files, selection.Bytes, changes));
      selection.Here = "/b";
      Assert.AreEqual((0, 3, 2), (selection.Count, selection.Total, changes));
      selection.Clear();
      Assert.AreEqual(2, changes, "nothing to clear here");
      selection.Here = "/a";
      Assert.AreEqual(3, selection.Count);
      Assert.IsTrue(selection.Has("/a/sub"));
      Assert.IsFalse(selection.Has("/A/sub"), "Linux is case-sensitive");
      selection.Clear();
      Assert.AreEqual((0, 0), (selection.Count, selection.Total));
    }

    [Test] public void Toggles_and_leaves_hosts_alone() {
      Assert.IsTrue(selection.Toggle(File("/a/Ä")));
      Assert.IsTrue(selection.Toggle(File("/a/ä")));
      Assert.AreEqual(2, selection.Total);
      Assert.IsFalse(selection.Toggle(File("/a/Ä")) || selection.Toggle(File("/a/ä")));
      Assert.IsFalse(selection.Toggle(Folder("/")));
      Assert.AreEqual(0, selection.Total);
      Assert.IsFalse(selection.Has(null) || selection.Has(""));
      selection.Here = null;
      Assert.AreEqual(0, selection.Items.Count);
    }

    [Test] public void Forgets_what_is_gone_from_a_folder() {
      selection.AddRange(new[] { File("/a/1", 5), File("/a/2"), File("/a/3") });
      var listing = new Listing { Path = "/a", Files = new[] { File("/a/1", 7), File("/a/2") }, Folders = new[] { Folder("/a/3") } };
      Assert.IsTrue(selection.Prune(listing));
      Assert.AreEqual("/a/1 /a/2", Shown(selection.Items));
      Assert.AreEqual(8, selection.Bytes, "sizes are taken over");
      Assert.IsFalse(selection.Prune(listing));
      Assert.IsFalse(selection.Prune(new Listing { Path = "/b" }));
      Assert.IsTrue(selection.Prune(new Listing { Path = "/a" }));
      Assert.AreEqual(0, selection.Total);
    }

    [Test] public void Follows_renamed_and_moved_things() {
      selection.AddRange(new[] { Folder("/a/sub"), File("/a/sub/x"), File("/a/subway"), File("/a/sub/tief/y") });
      changes = 0;
      selection.Moved("/a/sub", "/a/Neu");
      Assert.AreEqual("/a/Neu /a/subway", Shown(selection.Items));
      Assert.AreEqual("/a/Neu/x", Shown(selection.Of("/a/Neu")));
      Assert.AreEqual("/a/Neu/tief/y", Shown(selection.Of("/a/Neu/tief")));
      Assert.AreEqual(1, changes);
      selection.Moved("/a/Neu", "/b/Neu");
      Assert.AreEqual("/b/Neu", Shown(selection.Of("/b")));
      Assert.AreEqual("y", selection.Of("/b/Neu/tief").Single().Name);
      selection.Moved("/b", "/c");
      Assert.AreEqual(3, changes);
      selection.ClearAll();
      selection.Add(File("/a/1", 10));
      selection.Moved(new[] { ("/a/1", "/a/2"), ("/a/2", "/a/1") });
      Assert.AreEqual("/a/2", Shown(selection.Items));
    }

    [Test] public void Forgets_what_was_deleted_with_everything_in_it() {
      selection.AddRange(new[] { Folder("/a/sub"), File("/a/sub/x"), File("/a/subway") });
      selection.Gone(new[] { "/a/sub" });
      Assert.AreEqual((1, 1), (selection.Total, selection.Count));
    }
#endif
  }
}
