using System.Linq;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class HistoryTests {
    private static string Shown(History history) => string.Join(" ", history.Stops.Select(stop => (stop == history.Current ? "*" : "") + (stop.Path == "" ? "hub" : stop.Path)));

    private static History Visited(params string[] paths) {
      var history = new History();
      foreach (var path in paths) history.Visit(path);
      return history;
    }

    [Test] public void Goes_back_and_forward() {
      var history = new History();
      Assert.IsNull(history.Current ?? history.Previous ?? history.Next);
      history.Back();
      history.Forward();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      history = Visited("", "C:\\", "C:\\a", "c:\\A", "C:\\a\\b");
      Assert.AreEqual("hub C:\\ C:\\a *C:\\a\\b", Shown(history));
      history.Current.Stood = new Placement(1, 0, 2, 90);
      Assert.AreEqual("C:\\a", history.Previous.Path);
      history.Back();
      history.Back();
      Assert.AreEqual("hub *C:\\ C:\\a C:\\a\\b", Shown(history));
      history.Forward();
      history.Forward();
      history.Forward();
      Assert.AreEqual(90, history.Current.Stood.Value.Yaw);
      history.Back();
      history.Visit("D:\\");
      Assert.AreEqual("hub C:\\ C:\\a *D:\\", Shown(history));
      Assert.IsNull(history.Next);
#else
      history = Visited("", "/", "/a", "/a", "/a/b");
      Assert.AreEqual("hub / /a */a/b", Shown(history));
      history.Current.Stood = new Placement(1, 0, 2, 90);
      Assert.AreEqual("/a", history.Previous.Path);
      history.Back();
      history.Back();
      Assert.AreEqual("hub */ /a /a/b", Shown(history));
      history.Forward();
      history.Forward();
      history.Forward();
      Assert.AreEqual(90, history.Current.Stood.Value.Yaw);
      history.Back();
      history.Visit("/b");
      Assert.AreEqual("hub / /a */b", Shown(history));
      Assert.IsNull(history.Next);
#endif
    }

    [Test] public void Never_leads_to_the_same_place_twice() {
      var history = Visited("C:\\a", "C:\\a\\b", "C:\\a");
      history.Back();
      history.Visit("C:\\a", true);
      Assert.AreEqual("*C:\\a", Shown(history));
      history = Visited("C:\\", "C:\\a", "C:\\a\\b");
      history.Visit("C:\\a", true);
      Assert.AreEqual("C:\\ *C:\\a", Shown(history));
      history = Visited("C:\\", "C:\\a", "D:\\", "C:\\a", "E:\\");
      history.Back();
      history.Gone(new[] { "D:\\" });
      Assert.AreEqual("C:\\ *C:\\a E:\\", Shown(history));
    }

    [Test] public void Follows_renamed_folders_and_forgets_deleted_ones() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var history = Visited("", "C:\\a", "C:\\a\\b", "C:\\ab", "C:\\a\\b\\c");
      history.Moved("C:\\a", "C:\\x");
      Assert.AreEqual("hub C:\\x C:\\x\\b C:\\ab *C:\\x\\b\\c", Shown(history));
      history.Gone(new[] { "C:\\x\\b" });
      Assert.AreEqual("hub C:\\x C:\\ab *C:\\x\\b\\c", Shown(history), "the user is still there");
      history.Visit("C:\\x", true);
      Assert.AreEqual("hub C:\\x C:\\ab *C:\\x", Shown(history));
#else
      var history = Visited("", "/a", "/a/b", "/ab", "/a/b/c");
      history.Moved("/a", "/x");
      Assert.AreEqual("hub /x /x/b /ab */x/b/c", Shown(history));
      history.Gone(new[] { "/x/b" });
      Assert.AreEqual("hub /x /ab */x/b/c", Shown(history), "the user is still there");
      history.Visit("/x", true);
      Assert.AreEqual("hub /x /ab */x", Shown(history));
#endif
    }

    [Test] public void Has_an_end() {
      var history = new History();
      for (var i = 0; i < 250; i++) history.Visit("C:\\" + i);
      Assert.AreEqual((100, "C:\\249"), (history.Stops.Count, history.Current.Path));
    }
  }
}
