using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  /// <summary>A folder in the test cache that exists only during a test (never /tmp on Linux).</summary>
  internal sealed class OwnFolder : IDisposable {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    public readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "neurogrid-test-" + Guid.NewGuid().ToString("N"));
#else
    public readonly string Path = System.IO.Path.Combine(
      Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
      ".cache", "neurogrid-test-store-" + Guid.NewGuid().ToString("N"));
#endif
    public OwnFolder() => Directory.CreateDirectory(Path);
    public string this[string name] => System.IO.Path.Combine(Path, name);
    public void Dispose() => Directory.Delete(Path, true);
  }

  public class StoreTests {
    private OwnFolder folder;
    private string SettingsFile => folder["settings.json"];
    private string MemoryFile => folder["memory.json"];

    [SetUp] public void Start() => folder = new OwnFolder();
    [TearDown] public void End() {
      L.English = false;
      folder.Dispose();
    }

    [Test] public void Begins_with_defaults_and_writes_nothing_by_itself() {
      using (var store = new Store(folder.Path)) {
        var settings = store.Settings;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Assert.AreEqual(!Win32.SpeaksGerman, settings.English);
#else
        Assert.AreEqual(!Linux.SpeaksGerman, settings.English);
#endif
        Assert.IsTrue(store.Fresh);
        Assert.IsFalse(settings.LeftHanded || settings.Seated || settings.SmoothMove || settings.SmoothTurn || settings.ReducedEffects || settings.Ambience || settings.ShowHidden || settings.FoldersMeasured || settings.TutorialDone);
        Assert.IsTrue(settings.Vignette && settings.Sounds);
        Assert.AreEqual((30f, WarpLevel.Comfort, 0f, 0.5f), (settings.TurnStep, settings.Warp, settings.HeightOffset, settings.Volume));
        Assert.AreEqual(new View(), settings.DefaultView);
        Assert.IsNull(store.Failure);
      }
      Assert.IsEmpty(Directory.GetFileSystemEntries(folder.Path));
    }

    [Test] public void Keeps_settings() {
      var changes = 0;
      using (var store = new Store(folder.Path)) {
        store.Changed += () => changes++;
        var settings = store.Settings;
        settings.English = settings.LeftHanded = settings.ShowHidden = settings.TutorialDone = true;
        settings.Vignette = false;
        settings.HeightOffset = -0.15f;
        settings.TurnStep = 45;
        settings.Warp = WarpLevel.Intense;
        settings.Volume = 0;
        settings.DefaultView = new View(GroupBy.Age, SortBy.Size, true, true);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        settings.Shares.Add("\\\\server\\Größe 😀");
        Assert.IsTrue(settings.ToggleFavorite("C:\\Ärzte"));
        Assert.IsTrue(settings.IsFavorite("c:\\ärzte"));
        Assert.IsTrue(settings.ToggleFavorite("D:\\"));
        Assert.IsFalse(settings.ToggleFavorite("d:\\"));
        store.Save();
        Assert.IsTrue(L.English);
      }
      L.English = false;
      Assert.AreEqual(1, changes);
      Assert.AreEqual(new[] { "settings.json" }, Directory.GetFiles(folder.Path).Select(Path.GetFileName));
      using (var store = new Store(folder.Path)) {
        var settings = store.Settings;
        Assert.IsFalse(store.Fresh);
        Assert.IsTrue(L.English && settings.English && settings.LeftHanded && settings.ShowHidden && settings.TutorialDone && !settings.Vignette && !settings.Seated);
        Assert.AreEqual((-0.15f, 45f, WarpLevel.Intense, 0f), (settings.HeightOffset, settings.TurnStep, settings.Warp, settings.Volume));
        Assert.AreEqual(new View(GroupBy.Age, SortBy.Size, true, true), settings.DefaultView);
        Assert.AreEqual(new[] { "\\\\server\\Größe 😀" }, settings.Shares);
        Assert.AreEqual(new[] { "C:\\Ärzte" }, settings.Favorites);
        store.ResetSettings();
        Assert.IsTrue(store.Settings.English && store.Settings.TutorialDone && !store.Settings.LeftHanded);
        Assert.AreEqual(1, store.Settings.Favorites.Count);
      }
#else
        settings.Shares.Add("/mnt/Größe 😀");
        Assert.IsTrue(settings.ToggleFavorite("/home/Ärzte"));
        Assert.IsTrue(settings.IsFavorite("/home/Ärzte"));
        Assert.IsFalse(settings.IsFavorite("/home/ärzte"));
        Assert.IsTrue(settings.ToggleFavorite("/mnt/data"));
        Assert.IsFalse(settings.ToggleFavorite("/mnt/data"));
        store.Save();
        Assert.IsTrue(L.English);
      }
      L.English = false;
      Assert.AreEqual(1, changes);
      Assert.AreEqual(new[] { "settings.json" }, Directory.GetFiles(folder.Path).Select(Path.GetFileName));
      using (var store = new Store(folder.Path)) {
        var settings = store.Settings;
        Assert.IsFalse(store.Fresh);
        Assert.IsTrue(L.English && settings.English && settings.LeftHanded && settings.ShowHidden && settings.TutorialDone && !settings.Vignette && !settings.Seated);
        Assert.AreEqual((-0.15f, 45f, WarpLevel.Intense, 0f), (settings.HeightOffset, settings.TurnStep, settings.Warp, settings.Volume));
        Assert.AreEqual(new View(GroupBy.Age, SortBy.Size, true, true), settings.DefaultView);
        Assert.AreEqual(new[] { "/mnt/Größe 😀" }, settings.Shares);
        Assert.AreEqual(new[] { "/home/Ärzte" }, settings.Favorites);
        store.ResetSettings();
        Assert.IsTrue(store.Settings.English && store.Settings.TutorialDone && !store.Settings.LeftHanded);
        Assert.AreEqual(1, store.Settings.Favorites.Count);
      }
#endif
    }

    [Test] public void Leaves_out_what_is_not_valid() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      File.WriteAllText(SettingsFile, "{\"english\":1,\"seated\":true,\"volume\":7,\"turnStep\":\"45\",\"heightOffset\":1e300,\"warp\":\"2\",\"sounds\":null,\"unbekannt\":{},\"favorites\":[\"C:\\\\a\",3,\"\",\"c:\\\\A\",null,\"2020-01-01T00:00:00Z\"],\"shares\":7,\"defaultView\":{\"group\":\"Quatsch\",\"sort\":\"Date\"}}");
      using (var store = new Store(folder.Path)) {
        var settings = store.Settings;
        Assert.IsTrue(settings.Seated && settings.Sounds && !settings.English);
        Assert.AreEqual((0.5f, 30f, 0f, WarpLevel.Comfort), (settings.Volume, settings.TurnStep, settings.HeightOffset, settings.Warp));
        Assert.AreEqual(new[] { "C:\\a", "2020-01-01T00:00:00Z" }, settings.Favorites);
        Assert.IsEmpty(settings.Shares);
        Assert.AreEqual(new View(sort: SortBy.Date), settings.DefaultView);
      }
#else
      File.WriteAllText(SettingsFile, "{\"english\":1,\"seated\":true,\"volume\":7,\"turnStep\":\"45\",\"heightOffset\":1e300,\"warp\":\"2\",\"sounds\":null,\"unbekannt\":{},\"favorites\":[\"/a\",3,\"\",\"/a\",null,\"2020-01-01T00:00:00Z\"],\"shares\":7,\"defaultView\":{\"group\":\"Quatsch\",\"sort\":\"Date\"}}");
      using (var store = new Store(folder.Path)) {
        var settings = store.Settings;
        Assert.IsTrue(settings.Seated && settings.Sounds && !settings.English);
        Assert.AreEqual((0.5f, 30f, 0f, WarpLevel.Comfort), (settings.Volume, settings.TurnStep, settings.HeightOffset, settings.Warp));
        Assert.AreEqual(new[] { "/a", "2020-01-01T00:00:00Z" }, settings.Favorites);
        Assert.IsEmpty(settings.Shares);
        Assert.AreEqual(new View(sort: SortBy.Date), settings.DefaultView);
      }
#endif
    }

    [TestCase(""), TestCase("{\"seated\":tr"), TestCase("[1]"), TestCase("\0\0\0\0")]
    public void A_damaged_file_does_no_harm_and_is_kept(string text) {
      File.WriteAllText(SettingsFile, text);
      File.WriteAllText(MemoryFile, text);
      using (var store = new Store(folder.Path)) {
        Assert.IsFalse(store.Settings.Seated || store.Fresh);
        Assert.IsNotNull(store.Failure);
        store.Settings.Seated = true;
        store.Save();
        store.Memory.Change("C:\\", memory => memory.Open.Add("a"));
        Assert.IsTrue(store.Flush());
        Assert.IsNull(store.Failure);
      }
      Assert.AreEqual(text, File.ReadAllText(SettingsFile + ".defekt"));
      using (var store = new Store(folder.Path)) {
        Assert.IsTrue(store.Settings.Seated);
        Assert.AreEqual(1, store.Memory.Count);
      }
    }

    [Test] public void Saves_by_itself_in_the_background() {
      using (var store = new Store(folder.Path)) {
        for (var i = 0; i < 50; i++) {
          store.Settings.Volume = i / 50f;
          store.Save();
        }
        Assert.IsFalse(File.Exists(SettingsFile), "many changes are written once");
        Assert.IsTrue(SpinWait.SpinUntil(() => File.Exists(SettingsFile), 5000));
        StringAssert.Contains("0.98", File.ReadAllText(SettingsFile));
      }
    }

    [Test] public void Waits_for_others_and_tells_when_it_cannot_save() {
      using (var store = new Store(folder.Path)) {
        store.Save();
        Assert.IsTrue(store.Flush());
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        using (new FileStream(SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read)) {
          store.Settings.Seated = true;
          store.Save();
          Assert.IsFalse(store.Flush());
          Assert.IsNotNull(store.Failure);
        }
#else
        var prevRoot = Linux.TestWriteRoot;
        Linux.TestWriteRoot = folder.Path;
        try {
          Linux.SetMode(folder.Path, 0x16D /* 0555 read-only dir */);
          store.Settings.Seated = true;
          store.Save();
          Assert.IsFalse(store.Flush());
          Assert.IsNotNull(store.Failure);
        } finally {
          Linux.SetMode(folder.Path, 0x1ED /* 0755 */);
          Linux.TestWriteRoot = prevRoot;
        }
#endif
        Assert.IsTrue(store.Flush());
        Assert.IsNull(store.Failure);
      }
      using (var store = new Store(folder.Path)) Assert.IsTrue(store.Settings.Seated);
    }

    [Test] public void Another_folder_by_environment() {
      var before = Environment.GetEnvironmentVariable("NEUROGRID_DATA");
      try {
        var nested = Path.Combine(folder.Path, "neu", "tiefer");
        Environment.SetEnvironmentVariable("NEUROGRID_DATA", nested);
        using (var store = new Store()) {
          Assert.AreEqual(nested, store.Folder);
          store.Save();
        }
        Assert.IsTrue(File.Exists(Path.Combine(nested, "settings.json")));
      } finally {
        Environment.SetEnvironmentVariable("NEUROGRID_DATA", before);
      }
    }

    [Test] public void Remembers_rooms() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      using (var store = new Store(folder.Path)) {
        Assert.IsFalse(store.Memory.Of("C:\\a").HasLayout);
        Assert.AreEqual(0, store.Memory.Count, "looking leaves no trace");
        store.Memory.Change("C:\\a", memory => {
          memory.View = new View(GroupBy.Type);
          memory.Crates["Büro"] = new Placement(1.5f, 0, -2, 370);
          memory.Open.Add("Büro");
          memory.ShelfSector = "Letter:S:1";
        });
        var copy = store.Memory.Of("C:\\a");
        copy.Open.Clear();
        Assert.IsTrue(store.Memory.Of("c:\\A").Open.Contains("BÜRO"), "copies change nothing");
        Assert.AreEqual(new View(GroupBy.Type), store.ViewOf("C:\\a"));
        Assert.AreEqual(store.Settings.DefaultView, store.ViewOf("C:\\b"));
      }
      using (var store = new Store(folder.Path)) {
        var memory = store.Memory.Of("C:\\a");
        var place = memory.Crates["büro"];
        Assert.AreEqual((1.5f, 0f, -2f, 370f), (place.X, place.Y, place.Z, place.Yaw));
        Assert.IsTrue(memory.Open.Contains("Büro"));
        Assert.AreEqual((new View(GroupBy.Type), "Letter:S:1", (string)null), (memory.View, memory.ShelfSector, memory.CrateSector));
      }
#else
      using (var store = new Store(folder.Path)) {
        Assert.IsFalse(store.Memory.Of("/a").HasLayout);
        Assert.AreEqual(0, store.Memory.Count, "looking leaves no trace");
        store.Memory.Change("/a", memory => {
          memory.View = new View(GroupBy.Type);
          memory.Crates["Büro"] = new Placement(1.5f, 0, -2, 370);
          memory.Open.Add("Büro");
          memory.ShelfSector = "Letter:S:1";
        });
        var copy = store.Memory.Of("/a");
        copy.Open.Clear();
        Assert.IsTrue(store.Memory.Of("/a").Open.Contains("Büro"), "copies change nothing");
        Assert.AreEqual(new View(GroupBy.Type), store.ViewOf("/a"));
        Assert.AreEqual(store.Settings.DefaultView, store.ViewOf("/b"));
      }
      using (var store = new Store(folder.Path)) {
        var memory = store.Memory.Of("/a");
        var place = memory.Crates["Büro"];
        Assert.AreEqual((1.5f, 0f, -2f, 370f), (place.X, place.Y, place.Z, place.Yaw));
        Assert.IsTrue(memory.Open.Contains("Büro"));
        Assert.AreEqual((new View(GroupBy.Type), "Letter:S:1", (string)null), (memory.View, memory.ShelfSector, memory.CrateSector));
      }
#endif
    }

    [Test] public void Resets_keep_the_view_and_can_be_undone() {
      using (var store = new Store(folder.Path)) {
        var memory = store.Memory;
        foreach (var path in new[] { "C:\\a", "C:\\b" }) memory.Change(path, room => {
          room.View = new View(GroupBy.Age);
          room.Open.Add("x");
          room.Crates["x"] = new Placement(1, 2, 3, 4);
        });
        memory.Change("C:\\nur offen", room => room.Open.Add("y"));

        var before = memory.Export("C:\\a");
        memory.Forget("C:\\a");
        Assert.IsFalse(memory.Of("C:\\a").HasLayout);
        Assert.IsTrue(memory.Of("C:\\b").HasLayout);
        Assert.AreEqual(new View(GroupBy.Age), memory.Of("C:\\a").View);
        memory.Change("C:\\a", room => room.View = null);
        memory.Restore(before);
        Assert.IsTrue(memory.Of("C:\\a").Open.Contains("x"));
        Assert.IsNull(memory.Of("C:\\a").View, "what was chosen after the reset stays");

        var all = memory.Export();
        Assert.IsTrue(memory.HasLayouts);
        memory.ForgetAll();
        Assert.IsFalse(memory.HasLayouts, "a view alone is no layout");
        Assert.AreEqual(1, memory.Count, "only one room still has a view");
        memory.Restore(all);
        Assert.AreEqual((3, 1), (memory.Count, memory.Of("C:\\b").Crates.Count));
        memory.Restore(all);
        memory.ForgetViews();
        Assert.IsNull(memory.Of("C:\\b").View);
        // A room without anything to forget, and back again.
        var nothing = memory.Export("C:\\leer");
        memory.Forget("C:\\leer");
        memory.Restore(nothing);
        Assert.AreEqual(3, memory.Count);
      }
    }

    [Test] public void Memory_follows_renamed_folders() {
      using (var store = new Store(folder.Path)) {
        var memory = store.Memory;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        memory.Change("C:\\a", room => {
          room.Open.Add("sub");
          room.Crates["sub"] = new Placement(1, 0, 0, 0);
        });
        memory.Change("C:\\a\\sub", room => room.Open.Add("innen"));
        memory.Change("C:\\a\\sub\\innen", room => room.Open.Add("z"));
        memory.Moved("C:\\a\\Sub", "C:\\a\\Neu");
        Assert.IsTrue(memory.Of("C:\\a").Open.Contains("Neu") && memory.Of("C:\\a").Crates.ContainsKey("Neu") && !memory.Of("C:\\a").Open.Contains("sub"));
        Assert.IsTrue(memory.Of("C:\\a\\Neu").Open.Contains("innen") && memory.Of("C:\\a\\Neu\\innen").HasLayout && !memory.Of("C:\\a\\sub").HasLayout);
        memory.Moved("C:\\a\\Neu", "D:\\Neu");
        Assert.IsFalse(memory.Of("C:\\a").HasLayout || memory.Of("D:\\").HasLayout, "its place in one room means nothing in another");
        Assert.IsTrue(memory.Of("D:\\Neu").HasLayout);
#else
        memory.Change("/a", room => {
          room.Open.Add("sub");
          room.Crates["sub"] = new Placement(1, 0, 0, 0);
        });
        memory.Change("/a/sub", room => room.Open.Add("innen"));
        memory.Change("/a/sub/innen", room => room.Open.Add("z"));
        memory.Moved("/a/sub", "/a/Neu");
        Assert.IsTrue(memory.Of("/a").Open.Contains("Neu") && memory.Of("/a").Crates.ContainsKey("Neu") && !memory.Of("/a").Open.Contains("sub"));
        Assert.IsTrue(memory.Of("/a/Neu").Open.Contains("innen") && memory.Of("/a/Neu/innen").HasLayout && !memory.Of("/a/sub").HasLayout);
        memory.Moved("/a/Neu", "/b/Neu");
        Assert.IsFalse(memory.Of("/a").HasLayout || memory.Of("/b").HasLayout, "its place in one room means nothing in another");
        Assert.IsTrue(memory.Of("/b/Neu").HasLayout);
#endif
      }
    }

    [Test] public void Forgets_the_rooms_not_used_for_longest() {
      using (var store = new Store(folder.Path)) {
        for (var i = 0; i < Memory.MaxFolders; i++) store.Memory.Change("C:\\" + i, room => room.ShelfSector = "x");
        store.Memory.Of("C:\\0");
        store.Memory.Change("C:\\neu", room => room.ShelfSector = "x");
        Assert.AreEqual(Memory.MaxFolders, store.Memory.Count);
      }
      using (var store = new Store(folder.Path)) {
        Assert.AreEqual(("x", (string)null, "x"), (store.Memory.Of("C:\\0").ShelfSector, store.Memory.Of("C:\\1").ShelfSector, store.Memory.Of("C:\\neu").ShelfSector));
      }
    }

    [Test] public void Broken_places_are_left_out() {
      File.WriteAllText(MemoryFile, "{\"folders\":[7,{\"view\":{}},{\"path\":\"C:\\\\a\",\"view\":3,\"open\":[1,\"o\"],\"crates\":[{\"name\":\"gut\",\"at\":[1,2,3,4]},{\"name\":\"fern\",\"at\":[1e9,0,0,0]},{\"name\":\"kurz\",\"at\":[1]},{\"name\":\"text\",\"at\":[\"1\",0,0,0]},{\"at\":[1,2,3,4]},null]}]}", Encoding.UTF8);
      using (var store = new Store(folder.Path)) {
        var room = store.Memory.Of("C:\\a");
        Assert.AreEqual(1, store.Memory.Count);
        Assert.IsNull(room.View);
        Assert.AreEqual(("gut", "o"), (room.Crates.Keys.Single(), room.Open.Single()));
      }
    }
  }
}
