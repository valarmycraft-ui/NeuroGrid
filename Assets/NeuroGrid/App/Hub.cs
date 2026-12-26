using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  /// <summary>
  /// The Matrix Hub: a round hall whose gates are the drives and shares, with the folders of the user and their favourites on a desk in the
  /// middle. Stands at the origin of the world, seen from there along +z. Pulling the trigger means something, once more enters it.
  /// Also plays the Matrix Warp from one host to another.
  /// </summary>
  public sealed class Hub : IHub, IDisposable {
    internal const float GateRadius = 5.4f;
    const int PerPage = 9;
    const float GateAngle = 22, WidestAngle = 99, WalkRadius = 4.4f, ButtonScale = 4.2f;
    /// <summary>A drive that sleeps or a server that is slow is asked again after this many seconds, then no more.</summary>
    static readonly float[] later = { 2.5f, 6, 15 };

    readonly Warp warp = new Warp();
    readonly FolderWatch watch = new FolderWatch();
    readonly CancellationTokenSource stop = new CancellationTokenSource();
    /// <summary>By their place in the hall, null where one has gone. Those of other pages are not here.</summary>
    readonly List<HubGate> gates = new List<HubGate>();
    readonly List<Host> invented = new List<Host>();
    List<Host> hosts = new List<Host>();
    Transform root, buttonAt;
    HubHall hall;
    HubDesk desk;
    HubGate exit;
    Board button;
    bool shown, busy, loading, again, loaded, byUser, asking, jobsDone, pointed;
    float firstAngle, askAgain;
    int tries, count;
    /// <summary>The jobs that had ended when the user said that NeuroGrid is to leave after the others. Null if they did not.</summary>
    HashSet<int> before;
    string left, wish;

    public bool Warping => warp.Running;
    internal bool Leaving => warp.Running;
    internal HubThing Chosen { get; private set; }
    public Entry Meant => shown ? Chosen?.Entry : null;

    public Hub() {
      watch.Changed += _ => Main.Post(() => Refresh(false));
      Ng.Store.Changed += SettingsChanged;
      Ng.Jobs.Changed += JobsChanged;
      // Known before the user gets here, also the kinds of the drives for the first warp.
      Refresh(false);
      Task.Run(() => {
        var places = HubPlaces.Find();
        Main.Post(() => {
          found = places;
          desk?.Set(places);
        });
      });

      // {"do":"warp","to":"D:\\","from":""} only plays it. {"do":"hosts","add":[{"Path":"X:\\","Label":"Name","Kind":"Share","Ready":true,"Total":1,"Free":1}]} for more drives than there are.
      Simulation.On("warp", line => Warp((string)line["from"] ?? Ng.Rooms?.Path ?? "", (string)line["to"] ?? "", () => { }));
      Simulation.On("hosts", line => {
        invented.Clear();
        if (line["add"] is JArray more) foreach (var each in more) invented.Add(each.ToObject<Host>());
        Refresh(false);
      });
      Simulation.Report("hub", () => new JObject {
        ["shown"] = shown, ["meant"] = Chosen?.Title, ["about"] = Chosen?.About ?? Summary, ["page"] = Page, ["pages"] = Pages, ["warp"] = warp.Running,
        ["gates"] = new JArray(gates.Where(gate => gate != null).Select(gate => new JObject { ["title"] = gate.Title, ["about"] = gate.About, ["ready"] = gate.Ready, ["yaw"] = Math.Round(gate.At.localEulerAngles.y) })),
      });
    }

    List<HubPlaces.Place> found;

    /// <summary>Someone who sits is lower, and so is what they look at.</summary>
    internal static float Lowered(float height, float by) => Ng.Settings.Seated ? height - by : height;

    // --- Shown or not ---

    public void Show(bool show) {
      if (show == shown) return;
      shown = show;
      if (show) {
        if (root == null) Build();
        root.gameObject.SetActive(true);
        Ng.Rig.Walkable = Walkable;
        desk.ReadFavorites();
        desk.Show(true);
        desk.ShowBoard(!warp.Running);
        exit.Hide(false);
        Ng.Pointing.Add(exit);
        Arrange(true);
        _ = watch.Show(new[] { "" });
        tries = 0;
        Refresh(false);
        // Whoever comes back sees where they were.
        if (left != null && GateOf(left) is { } from) Mean(from, false);
      } else {
        Mean(null, false);
        desk.Show(false);
        exit.Hide(true);
        Ng.Pointing.Remove(exit);
        foreach (var gate in gates) if (gate != null) Leave(gate);
        root.gameObject.SetActive(false);
        _ = watch.Show(Array.Empty<string>());
      }
    }

    void Build() {
      root = new GameObject("Matrix Hub").transform;
      hall = new HubHall(root);
      desk = new HubDesk(this, root);
      if (found != null) desk.Set(found);
      exit = new HubGate(this, null, root, true);
      exit.Place(180);
      buttonAt = new GameObject("Knopf").transform;
      buttonAt.SetParent(root, false);
      buttonAt.localScale = Vector3.one * ButtonScale;
      button = new Board((Func<string>)null, 0.36f, 0, false, true) { Movable = false, Level = 5 };
      button.At.SetParent(buttonAt, false);
      var enter = button.Body.Button(Icon.None, () => EnterWords, Enter);
      (enter.Height, enter.Size, enter.OnIf, enter.Cue) = (0.052f, 0.026f, () => true, Cue.Select);
    }

    void Leave(HubGate gate) {
      Ng.Pointing.Remove(gate);
      gate.Hide(true);
    }

    static bool Walkable(Vector3 at) {
      var away = new Vector2(at.x, at.z).magnitude;
      if (away > WalkRadius) return false;
      at.z -= HubDesk.Ahead;
      away = new Vector2(at.x, at.z).magnitude;
      return away < HubDesk.Inner || away > HubDesk.Outer || Mathf.Abs(Mathf.Atan2(at.x, at.z) * Mathf.Rad2Deg) > HubDesk.HalfAngle;
    }

    // --- The drives ---

    internal void Refresh(bool wanted) {
      if (stop.IsCancellationRequested) return;
      if (wanted) (byUser, tries) = (true, 0);
      if (loading) {
        again = true;
        return;
      }
      loading = true;
      desk?.Say();
      Load(Ng.Settings.Shares.ToArray());
    }

    async void Load(string[] shares) {
      List<Host> now = null;
      try {
        now = await Disk.Hosts(shares, stop.Token);
      } catch (FileTrouble) {
        // Only when the program ends.
      }
      Main.Post(() => {
        loading = false;
        if (now == null || stop.IsCancellationRequested) return;
        now.AddRange(invented.Where(host => !now.Exists(other => Paths.Same(other.Path, host.Path))));
        Take(now);
        if (!again) return;
        again = false;
        Refresh(false);
      });
    }

    /// <summary>What is in the computer or plugged into it stands in the middle, the network to both sides, each from left to right by letter.</summary>
    static List<Host> InOrder(List<Host> all) {
      static bool Far(Host host) => host.Kind == HostKind.Network || host.Kind == HostKind.Share;
      var far = all.Where(Far).ToList();
      var near = all.Where(host => !Far(host));
      return far.Take(far.Count / 2).Concat(near).Concat(far.Skip(far.Count / 2)).ToList();
    }

    void Take(List<Host> now) {
      var before = hosts;
      // On several pages the near ones come first.
      hosts = now.Count <= PerPage ? InOrder(now) : now;
      if (loaded && shown) {
        // Shares only come and go when the user wants it.
        var come = now.FindAll(host => host.Kind != HostKind.Share && !before.Exists(other => Paths.Same(other.Path, host.Path)));
        var gone = before.FindAll(host => host.Kind != HostKind.Share && !now.Exists(other => Paths.Same(other.Path, host.Path)));
        if (come.Count == 1) Tell(L.T($"{Disk.Title(come[0])} ist jetzt da.", $"{Disk.Title(come[0])} is here now."), Cue.Open);
        else if (come.Count > 1) Tell(L.T($"{come.Count} weitere Laufwerke sind jetzt da.", $"{come.Count} more drives are here now."), Cue.Open);
        if (gone.Count == 1) Tell(L.T($"{Disk.Title(gone[0])} ist nicht mehr da.", $"{Disk.Title(gone[0])} is gone."), Cue.Leave);
        else if (gone.Count > 1) Tell(L.T($"{gone.Count} Laufwerke sind nicht mehr da.", $"{gone.Count} drives are gone."), Cue.Leave);
      }
      askAgain = now.Exists(host => !host.Ready && (host.Kind == HostKind.Network || host.Kind == HostKind.Share || host.Kind == HostKind.Fixed)) && tries < later.Length ? later[tries++] : 0;
      var first = !loaded;
      loaded = true;
      if (shown) Arrange(first || byUser);
      byUser = false;
      if (shown && wish != null && GateOf(wish) is { } gate) {
        wish = null;
        Mean(gate, false);
      }
      desk?.Say();
    }

    static void Tell(string text, Cue cue) {
      Ng.Sound?.Play(cue);
      Ng.Dialogs?.Notice(text);
    }

    internal int Page { get; private set; }
    internal int Pages => Mathf.Max(1, (hosts.Count + PerPage - 1) / PerPage);
    internal void TurnPage() {
      Page = (Page + 1) % Pages;
      Mean(null, false);
      Arrange(true);
    }

    /// <summary>
    /// Puts a gate into the hall for every drive of this page. `anew` spreads them evenly around the middle. Otherwise those that are there keep
    /// their places, because people remember where something is, and new ones come beside them.
    /// </summary>
    void Arrange(bool anew) {
      Page = Mathf.Min(Page, Pages - 1);
      var page = hosts.Skip(Page * PerPage).Take(PerPage).ToList();
      var there = new Dictionary<string, HubGate>(Paths.Comparer);
      foreach (var gate in gates) if (gate != null) there[gate.Host.Path] = gate;
      foreach (var pair in there.ToArray()) {
        if (page.Exists(host => Paths.Same(host.Path, pair.Key))) continue;
        Remove(pair.Value);
        gates[gates.IndexOf(pair.Value)] = null;
        there.Remove(pair.Key);
      }
      if (anew || gates.Count == 0) {
        gates.Clear();
        firstAngle = -(page.Count - 1) / 2f * GateAngle;
      }
      foreach (var host in page) {
        if (there.TryGetValue(host.Path, out var gate)) gate.Set(host);
        else gate = new HubGate(this, host, root, anew);
        if (gates.Contains(gate)) continue;
        var gap = gates.IndexOf(null);
        if (gap >= 0) gates[gap] = gate;
        else gates.Add(gate);
      }
      if (!anew && firstAngle + (gates.Count - 1) * GateAngle > WidestAngle) {
        Arrange(true);
        return;
      }
      for (var i = 0; i < gates.Count; i++) {
        if (gates[i] == null) continue;
        gates[i].Place(firstAngle + i * GateAngle);
        gates[i].Hide(false);
        Ng.Pointing.Add(gates[i]);
      }
      PlaceButton();
    }

    void Remove(HubGate gate) {
      Ng.Pointing.Remove(gate);
      Forget(gate);
      gate.Dispose();
    }

    HubGate GateOf(string path) {
      if (string.IsNullOrEmpty(path)) return null;
      var host = Paths.RootOf(path);
      return gates.Find(gate => gate != null && Paths.Same(gate.Host.Path, host));
    }

    string NameOf(string path) {
      if (string.IsNullOrEmpty(path)) return "Matrix Hub";
      var host = Paths.RootOf(path);
      return hosts.Find(each => Paths.Same(each.Path, host)) is { } found ? Disk.Title(found) : Paths.Name(host);
    }

    // --- What is meant ---

    /// <summary>The second press may take its time. What was meant by itself, such as where the user came from, still needs two.</summary>
    internal void Point(HubThing thing, Hand hand) {
      if (Chosen == thing && pointed) {
        hand.Buzz(0.5f, 0.04f);
        Enter();
        return;
      }
      Mean(thing, true);
      pointed = true;
    }

    void Mean(HubThing thing, bool heard) {
      if (heard) Ng.Sound?.Play(Cue.Select);
      if (Chosen == thing) return;
      (Chosen, pointed) = (thing, false);
      PlaceButton();
      desk?.Say();
      if (thing is { Ready: true, Entry: { IsFolder: true } entry }) Count(thing, entry.Path);
    }

    /// <summary>For things that go away.</summary>
    internal void Forget(HubThing thing) {
      if (Chosen == thing) Mean(null, false);
    }

    async void Count(HubThing thing, string path) {
      var round = ++count;
      Glimpse glimpse;
      try {
        glimpse = await Disk.Glimpse(path, stop.Token, Ng.Settings.ShowHidden);
      } catch (FileTrouble) {
        // Whoever enters will be told what is wrong.
        return;
      }
      Main.Post(() => {
        if (round != count || Chosen != thing) return;
        if (thing is HubGate gate) gate.Count(glimpse);
        else if (thing is HubCrate crate) crate.Count(glimpse);
        desk?.Say();
      });
    }

    void PlaceButton() {
      if (button == null) return;
      var gate = shown && !warp.Running ? Chosen as HubGate : null;
      button.Show(gate != null);
      if (gate == null) return;
      buttonAt.SetPositionAndRotation(gate.ButtonAt, gate.At.rotation);
      button.Reread();
    }

    internal string Summary {
      get {
        if (!loaded || loading && byUser) return L.T("Suche Laufwerke …", "Looking for drives …");
        var ready = hosts.Count(host => host.Ready);
        return L.T($"{ready} {(ready == 1 ? "Laufwerk" : "Laufwerke")} bereit.", $"{ready} {(ready == 1 ? "drive" : "drives")} ready.") + "\n" + (Ng.Rig.Desktop
          ? L.T("Klick auf ein Tor. Noch ein Klick, und du bist drin.", "Click on a gate. One more click and you are in.")
          : L.T("Drück zweimal den Trigger auf ein Tor, und du bist drin.", "Pull the trigger twice at a gate, and you are in."));
      }
    }

    internal string EnterWords => Chosen is HubGate { IsExit: true } ? "Jack Out" : Chosen is { Ready: false } ? L.T("Erneut prüfen", "Check again") : Chosen is HubGate ? L.T("Einklinken", "Jack in")
      : Chosen?.Entry is { IsFolder: false } ? L.T("Dorthin", "Go there") : Chosen == null ? L.T("Einklinken", "Jack in") : L.T("Betreten", "Enter");

    public void Enter() {
      if (!shown || warp.Running) return;
      switch (Chosen) {
        case null: return;
        case HubGate { IsExit: true }: JackOut(); return;
        case HubGate { Ready: false }: Refresh(true); return;
        case HubCrate { Ready: false } crate: desk.Again(crate); return;
      }
      var entry = Chosen.Entry;
      if (entry.IsFolder) Ng.Rooms?.Enter(entry.Path);
      else Ng.Rooms?.Enter(Paths.Parent(entry.Path), entry.Path);
    }

    bool IsShare => Chosen is HubGate { IsExit: false } gate && Ng.Settings.Shares.Exists(share => Paths.Same(share, gate.Host.Path));

    internal string SecondWords => IsShare ? L.T("Netzwerkordner entfernen", "Remove network folder") : Chosen is HubCrate { Favorite: true } ? L.T("Kein Favorit mehr", "Not a favourite") : null;

    /// <summary>Only takes it off the list, nothing happens to what is in there.</summary>
    internal void Second() {
      if (IsShare) {
        var path = ((HubGate)Chosen).Host.Path;
        Ng.Settings.Shares.RemoveAll(share => Paths.Same(share, path));
        Ng.Store.Save();
        Refresh(false);
      } else if (Chosen is HubCrate { Favorite: true } crate) {
        Ng.Settings.Favorites.RemoveAll(path => Paths.Same(path, crate.FavoritePath));
        Ng.Store.Save();
      }
    }

    internal void AskShare() => Ng.Dialogs?.Type(L.T(@"Netzwerkordner hinzufügen, zum Beispiel \\server\bilder", @"Add a network folder, such as \\server\pictures"), "", CheckShare, text => {
      var share = ShareOf(text);
      Ng.Settings.Shares.Add(share);
      Ng.Store.Save();
      wish = share;
      Refresh(true);
    });

    /// <summary>The share something belongs to. The two backslashes in front may be missing, they are hard to find on a virtual keyboard.</summary>
    static string ShareOf(string text) => Paths.RootOf(Paths.Normalize(@"\\" + text.Trim().Replace('/', '\\').TrimStart('\\')));

    static string CheckShare(string text) {
      text = text.Trim();
      if (text == "") return " ";
      if (text.IndexOf(':') >= 0 || text.TrimStart('\\', '/').IndexOfAny(new[] { '\\', '/' }) < 1) return L.T(@"Ein Netzwerkordner besteht aus Server und Name, zum Beispiel \\server\bilder.", @"A network folder is a server and a name, such as \\server\pictures.");
      try {
        var share = ShareOf(text);
        return Ng.Settings.Shares.Exists(other => Paths.Same(other, share)) ? L.T("Diesen Netzwerkordner gibt es hier schon.", "This network folder is here already.") : "";
      } catch (FileTrouble trouble) {
        return trouble.Message;
      }
    }

    // --- Out ---

    /// <summary>Whoever closes the window means that, whatever else was asked. Doing it again changes nothing while this question is open.</summary>
    public void JackOut() {
      if (asking) return;
      // The last answer to a question changes nothing. Others may have waited behind it.
      for (var i = 0; i < 20 && Ng.Dialogs is Dialogs { Open: true } dialogs && dialogs.Back(); i++) { }
      if (Ng.Dialogs == null) {
        if (!Ng.Jobs.Busy) Main.Quit();
        return;
      }
      var running = Ng.Jobs.Queue.Count;
      if (running == 0) {
        AskToLeave(L.T("Jack Out: NeuroGrid beenden?", "Jack Out: end NeuroGrid?"), L.T("Die Anordnung deiner Räume bleibt gespeichert.", "The layout of your rooms is kept."), new Answer("Jack Out", () => Main.Quit()), new Answer(L.T("Bleiben", "Stay")));
        return;
      }
      var ended = new HashSet<int>(Ng.Jobs.Recent.Select(job => job.Id));
      AskToLeave(L.T("Es wird noch gearbeitet", "Still at work"),
        L.T(running == 1 ? "Ein Auftrag läuft noch. Brichst du ihn ab, bleibt, was schon fertig ist, und Originale gehen nicht verloren." : $"{running} Aufträge laufen noch. Brichst du sie ab, bleibt, was schon fertig ist, und Originale gehen nicht verloren.",
          running == 1 ? "A job is still running. If you stop it, what is finished stays, and no originals are lost." : $"{running} jobs are still running. If you stop them, what is finished stays, and no originals are lost."),
        new Answer(L.T("Fertig werden lassen, dann beenden", "Let it finish, then leave"), () => {
          before ??= ended;
          jobsDone = true;
          Ng.Dialogs.Notice(L.T("NeuroGrid beendet sich, sobald alles fertig ist.", "NeuroGrid ends as soon as everything is done."));
        }),
        new Answer(L.T("Abbrechen und beenden", "Stop and leave"), () => Main.Quit(), true),
        new Answer(L.T("Bleiben", "Stay"), () => before = null));
    }

    void AskToLeave(string title, string text, params Answer[] answers) {
      asking = true;
      Ng.Dialogs.Ask(title, text, Array.ConvertAll(answers, answer => new Answer(answer.Text, () => {
        asking = false;
        answer.Run?.Invoke();
      }, answer.Grave)));
    }

    /// <summary>All jobs have ended after the user wanted to leave. If something went wrong they have to hear of it, and nobody would tell them at the next start.</summary>
    void LeaveIfWell() {
      var bad = Ng.Jobs.Recent.Where(job => !before.Contains(job.Id) && job.State != JobState.Done).ToList();
      before = null;
      if (bad.Count == 0) {
        Main.Quit();
        return;
      }
      const int most = 3;
      var lines = bad.Take(most).Select(job => job.Message).ToList();
      if (bad.Count > most) lines.Add(L.T($"Und {bad.Count - most} weitere, siehe DataFlow.", $"And {bad.Count - most} more, see DataFlow."));
      if (asking) return;
      AskToLeave(L.T("Nicht alles ist fertig geworden", "Not everything was finished"), string.Join("\n", lines), new Answer(L.T("Trotzdem beenden", "Leave anyway"), () => Main.Quit(), true), new Answer(L.T("Bleiben", "Stay")));
    }

    // --- Warp ---

    public void Warp(string from, string to, Action arrive) {
      var rig = Ng.Rig;
      var way = new Warp.Way { Yaw = rig.Yaw, Away = 4, Width = HubGate.Width, Height = HubGate.Height, Tint = string.IsNullOrEmpty(to) ? Look.Cyan : Look.ToneOf(Paths.RootOf(to)) };
      if (shown) {
        // The warp takes away only what is out of reach.
        desk.ShowBoard(false);
        // The gate itself is the portal, if the user stands well before it.
        if (GateOf(to) is { } gate) {
          var ahead = gate.At.position - rig.Feet;
          ahead.y = 0;
          way.Yaw = Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg;
          if (ahead.magnitude > 2 && Vector3.Angle(ahead, gate.At.forward) < 20) (way.Away, way.Stands) = (ahead.magnitude, true);
        }
      }
      if (!string.IsNullOrEmpty(from)) left = Paths.RootOf(from);
      var (start, goal) = (NameOf(from), NameOf(to));
      warp.Begin(way, () => goal, () => L.T("Matrix Warp von ", "Matrix Warp from ") + start, arrive);
      busy = true;
      if (shown) PlaceButton();
    }

    // --- One frame ---

    void SettingsChanged() {
      if (!shown) return;
      desk.ReadFavorites();
      foreach (var gate in gates) gate?.Hide(false);
      exit.Hide(false);
      PlaceButton();
      if (!Ng.Settings.Shares.TrueForAll(share => hosts.Exists(host => Paths.Same(host.Path, share)))) Refresh(false);
      desk.Say();
    }

    void JobsChanged() => Main.Post(() => jobsDone = true);

    public void Update(float dt) {
      warp.Update(dt);
      if (busy && !warp.Running) {
        busy = false;
        if (shown) desk.ShowBoard(true);
        PlaceButton();
      }
      if (jobsDone && !Ng.Jobs.Busy) {
        jobsDone = false;
        if (before != null) LeaveIfWell();
        // There is more or less space than before.
        else if (shown) Refresh(false);
      }
      if (!shown) return;
      if (askAgain > 0 && (askAgain -= dt) <= 0) Refresh(false);
      foreach (var gate in gates) gate?.Update(dt);
      exit.Update(dt);
      desk.Update(dt);
    }

    public void Dispose() {
      stop.Cancel();
      Ng.Store.Changed -= SettingsChanged;
      Ng.Jobs.Changed -= JobsChanged;
      watch.Dispose();
      warp.Dispose();
      if (root == null) return;
      button.Dispose();
      desk.Dispose();
      Remove(exit);
      foreach (var gate in gates) if (gate != null) Remove(gate);
      hall.Dispose();
      Object.Destroy(root.gameObject);
    }
  }
}
