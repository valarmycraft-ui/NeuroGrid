using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Which room the user is in, what is in it and what they mean. The way from one room to the next is in RoomWay, what can be seen of a room
  /// in RoomView. While a room is shown, it follows the disk.
  /// </summary>
  public sealed class Rooms : IRooms, IDisposable {
    const float AgainSeconds = 0.6f, CrateNear = 2.8f, InView = 30;
    /// <summary>So many things are only marked after a question.</summary>
    const int Many = 200;
    /// <summary>For how long something that was just made is waited for, until the folder has been read again.</summary>
    const float ExpectSeconds = 4;

    readonly RoomView view;
    readonly RoomWay way;
    readonly SelectSweep sweep;
    readonly FolderWatch watch = new FolderWatch();
    readonly HashSet<int> followed = new HashSet<int>();
    readonly Entry[] one = new Entry[1];

    public string Path { get; private set; } = "";
    public Listing Listing { get; private set; }
    public Gallery Gallery { get; private set; }
    public View View { get; private set; } = new View();
    public event Action Changed;
    /// <summary>Why the folder cannot be read at the moment, "" if it can. The room stays as it was last seen.</summary>
    internal string Trouble => trouble?.Message ?? "";
    FileTrouble trouble;

    Entry pointed;
    float pointedAt = -10;
    string expected;
    float expectedUntil;
    IReadOnlyList<Entry> meant;
    Entry meantInHub;
    bool selectMode;
    /// <summary>What has to be done for the room on show: read the disk, put things in order, or only place them again.</summary>
    bool read, order, place, working;
    (bool Hidden, bool Seated, bool LeftHanded, View View) settings;
    /// <summary>Ends when the user leaves the room, together with everything that is still going on for it.</summary>
    CancellationTokenSource visit = new CancellationTokenSource();

    /// <summary>What was reset in this session, the latest last. `Room` null: all of them.</summary>
    readonly List<(string Room, LayoutState Before)> resets = new List<(string, LayoutState)>();
    const int MaxResets = 20;

    public Rooms() {
      view = new RoomView(this);
      way = new RoomWay(this, watch);
      sweep = new SelectSweep(view.Meet);
      settings = Settings();
      watch.Changed += Touched;
      watch.Replaced += Replaced;
      Ng.Jobs.Changed += JobsChanged;
      Ng.Selection.Changed += Marked;
      Ng.Bag.Changed += Bagged;
      Ng.Store.Changed += SettingsChanged;
      if (Ng.Crates != null) {
        Ng.Crates.Pointed += CratePointed;
        Ng.Crates.Wanted += CrateWanted;
      }
      Hooks();
    }

    public void Dispose() {
      visit.Cancel();
      way.Dispose();
      watch.Dispose();
      Ng.Jobs.Changed -= JobsChanged;
      Ng.Selection.Changed -= Marked;
      Ng.Bag.Changed -= Bagged;
      Ng.Store.Changed -= SettingsChanged;
      if (Ng.Crates != null) {
        Ng.Crates.Pointed -= CratePointed;
        Ng.Crates.Wanted -= CrateWanted;
      }
      view.Dispose();
    }

    internal void Tell() {
      meant = null;
      view.ChangeOverview();
      Changed?.Invoke();
    }

    bool InRoom => Path != "" && Gallery != null;
    internal int CrateSet => view.CrateSet;
    /// <summary>Whether these shelves or crates stand in the room at the moment.</summary>
    internal bool Shows(Sector sector) => view.Shows(sector);

    // --- Ways ---

    public bool Busy => way.Busy;
    public void Enter(string folder, string focus = null) => way.Enter(folder, focus);
    public void Up() => way.Up();
    public void Back() => way.Back();
    public void Forward() => way.Forward();
    public bool CanBack => way.CanBack;
    public bool CanForward => way.CanForward;
    public void Cancel() => way.Cancel();
    public void EnterHub() => way.Hub();

    public void Refresh() {
      if (Path == "") return;
      read = true;
      Work();
    }

    /// <summary>The user is in another place now. Called while nobody can see it.</summary>
    internal void Arrive(string path, Listing listing, Gallery gallery, View chosen, string focus, Placement? stood) {
      sweep.End();
      visit.Cancel();
      visit = new CancellationTokenSource();
      (read, order, place, working) = (false, false, false, false);
      (Path, Listing, Gallery, trouble, expected) = (path, listing, gallery, null, null);
      if (chosen != null) View = chosen;
      pointed = null;
      Ng.Selection.Here = path;
      var rig = Ng.Rig;
      if (path == "") {
        SelectMode = false;
        view.Clear();
        rig.Walkable = null;
        rig.PlaceUser(Vector3.zero, 0);
        Ng.Hub?.Show(true);
        Tell();
        return;
      }
      Ng.Selection.Prune(listing);
      Ng.Hub?.Show(false);
      var found = gallery.Find(focus, out var sector, out var slot);
      view.Show(gallery, found && sector.Kind == SectorKind.Crates ? sector.Section : gallery.CrateStart, found && sector.Kind == SectorKind.Shelf ? sector.Section : gallery.SectionStart, false);
      rig.Walkable = view.Plan.Free;
      var (at, yaw) = (Vector3.zero, 0f);
      if (found) (at, yaw) = Before(sector, sector.Items[slot]);
      else if (stood is { } place_ && view.Plan.Free(new Vector3(place_.X, 0, place_.Z))) (at, yaw) = (new Vector3(place_.X, 0, place_.Z), place_.Yaw);
      rig.PlaceUser(at, yaw);
      if (found) Shine(sector.Items[slot]);
      else if (!string.IsNullOrEmpty(focus)) Expect(focus);
      Remember();
      Tell();
    }

    (Vector3 At, float Yaw) Before(Sector sector, Entry entry) {
      if (sector.Kind == SectorKind.Shelf) return view.Plan.BeforeShelf(PlaceOf(sector));
      if (entry == null) return (Vector3.zero, 0);
      return view.Plan.BeforeCrate(Ng.Crates?.PlaceOf(entry.Path) ?? view.Spots.FirstOrDefault(spot => spot.Entry == entry).Home.position);
    }

    int PlaceOf(Sector shelf) {
      var modules = view.Modules;
      for (var i = 0; i < modules.Count; i++) if (modules[i] == shelf) return i;
      return 0;
    }

    // --- The room follows the disk ---

    void Touched(string path) => Main.Post(() => {
      if (InRoom && Paths.Same(path, Path)) {
        Refresh();
        return;
      }
      Ng.Crates?.Changed(path);
      // Whoever shows the size of a crate has to measure it again.
      if (Ng.Settings.FoldersMeasured) Task.Run(() => Ng.Sizes.Forget(new[] { path }));
    });

    void Replaced(string path) {
      if (Ng.Settings.FoldersMeasured) Ng.Sizes.Forget(new[] { path }, new[] { path });
    }

    void JobsChanged() => Main.Post(() => {
      // The oldest first, because several can end within one frame.
      foreach (var job in Ng.Jobs.Recent.Reverse()) {
        if (!followed.Add(job.Id)) continue;
        var moved = job.Moved;
        if (moved.Count > 0) {
          way.History.Moved(moved);
          foreach (var (from, to) in moved) {
            if (pointed != null && Paths.Same(pointed.Path, from)) Expect(to);
            if (Path != "" && (Paths.Same(Path, from) || Paths.IsInside(Path, from))) Follow(to + Path.Substring(from.Length));
          }
        }
        if (Path == "") continue;
        foreach (var folder in job.Folders) if (Paths.Same(folder, Path)) read = true;
      }
      if (read) Work();
    });

    /// <summary>The folder the user is in, or one above it, has another name now. They stay where they are.</summary>
    void Follow(string path) {
      Path = path;
      Ng.Selection.Here = path;
      way.Watch();
      read = true;
      Tell();
    }

    void SettingsChanged() {
      var now = Settings();
      if (now.Equals(settings)) return;
      order |= now.Hidden != settings.Hidden || now.View != settings.View;
      place |= now.Seated != settings.Seated || now.LeftHanded != settings.LeftHanded;
      settings = now;
      if (!InRoom) return;
      View = Ng.Store.ViewOf(Path);
      Work();
    }
    static (bool Hidden, bool Seated, bool LeftHanded, View View) Settings() => (Ng.Settings.ShowHidden, Ng.Settings.Seated, Ng.Settings.LeftHanded, Ng.Settings.DefaultView);

    /// <summary>
    /// Reads and orders in the background as long as there is something to do, one thing after the other. What was asked for last is what comes
    /// out. Belongs to one visit: once the user has left, nothing of it counts any more, and the next room does not wait for it.
    /// </summary>
    async void Work() {
      if (working || !InRoom) return;
      working = true;
      var here = visit.Token;
      try {
        while ((read || order || place) && !Main.Ending) {
          var (path, present, listing) = (Path, Listing, Listing);
          if (read) {
            read = false;
            bool same;
            try {
              listing = await Disk.List(path, here);
              same = await Task.Run(() => Same(listing, present));
            } catch (FileTrouble error) {
              if (here.IsCancellationRequested) return;
              // The folder has another name since then.
              if (path != Path) continue;
              Failed(error);
              return;
            }
            if (here.IsCancellationRequested) return;
            if (path != Path) continue;
            if (trouble != null) {
              trouble = null;
              view.Reread();
            }
            if (!order && !place && same) {
              Listing = listing;
              continue;
            }
          }
          (order, place) = (false, false);
          var chosen = View;
          var gallery = await Order(listing, chosen, Ng.Settings.ShowHidden);
          if (here.IsCancellationRequested) return;
          if (path != Path) {
            read = true;
            continue;
          }
          // Somebody wants it otherwise by now.
          if (chosen != View) {
            (Listing, order) = (listing, true);
            continue;
          }
          Apply(listing, gallery);
        }
      } catch (Exception error) {
        Debug.LogException(error);
      } finally {
        if (!here.IsCancellationRequested) working = false;
      }
    }

    internal static Task<Gallery> Order(Listing listing, View view, bool hidden) {
      var memory = Ng.Store.Memory.Of(listing.Path);
      return Task.Run(() => Gallery.Build(listing, view, memory, hidden));
    }

    static bool Same(Listing a, Listing b) => b != null && Paths.Same(a.Path, b.Path) && Same(a.Folders, b.Folders) && Same(a.Files, b.Files);
    static bool Same(IReadOnlyList<Entry> a, IReadOnlyList<Entry> b) {
      if (a.Count != b.Count) return false;
      for (var i = 0; i < a.Count; i++) {
        Entry x = a[i], y = b[i];
        if (x.Path != y.Path || x.Size != y.Size || x.Modified != y.Modified || x.IsLink != y.IsLink || x.OnlineOnly != y.OnlineOnly || x.Hidden != y.Hidden) return false;
      }
      return true;
    }

    /// <summary>Shows the present room as it is now. Shelves the user stands at stay as far as they still exist.</summary>
    void Apply(Listing listing, Gallery gallery) {
      var before = Gallery;
      (Listing, Gallery) = (listing, gallery);
      Ng.Selection.Prune(listing);
      var section = before.Sections.Count > 0 ? gallery.ById(before.Sections[view.Section].Modules[0].Id)?.Section ?? 0 : 0;
      var set = before.Crates.Count > 0 ? Mathf.Min(view.CrateSet, gallery.Crates.Count - 1) : 0;
      if (pointed != null) {
        // The same thing with its new size and date, or nothing.
        pointed = gallery.Find(pointed.Path, out var where, out var slot) ? where.Items[slot] : null;
        // Where the user looked at something in another order, they want to find it again.
        if (pointed != null && before.View != gallery.View && where.Kind == SectorKind.Shelf) section = where.Section;
      }
      view.Show(gallery, set, section, true);
      Ng.Rig.Walkable = view.Plan.Free;
      if (expected != null && gallery.Find(expected, out _, out _)) {
        var path = expected;
        expected = null;
        PointOut(path);
      }
      Tell();
    }

    void Failed(FileTrouble error) {
      if (error.Kind == Core.Trouble.NotFound) {
        // If they are on their way anyway, that decides. Should they not get there, it is looked at again.
        if (!way.Busy) way.Lost(error);
        return;
      }
      if (trouble == null) Ng.Dialogs?.Notice(L.T($"„{RoomText.NameOf(Path)}“ kann gerade nicht gelesen werden: {error.Message}", $"“{RoomText.NameOf(Path)}” cannot be read at the moment: {error.Message}"), NoticeKind.Bad);
      trouble = error;
      view.Reread();
    }

    // --- View and places ---

    public void SetView(View chosen) {
      if (chosen == null || chosen == View || !InRoom) return;
      View = chosen;
      Ng.Store.Memory.Change(Path, memory => memory.View = chosen);
      Tell();
      order = true;
      Work();
    }

    public void GoTo(Sector sector) {
      if (!InRoom || sector == null) return;
      Go(sector, null);
    }

    /// <summary>Shows other crates without moving the user.</summary>
    internal void ShowCrates(Sector set) {
      if (!InRoom || !((set = Gallery.ById(set.Id)) is { Kind: SectorKind.Crates }) || set.Section == view.CrateSet) return;
      view.Show(Gallery, set.Section, view.Section, true);
      Remember();
      Tell();
    }

    void Go(Sector sector, Entry entry) {
      // The overview may still know the sectors of before.
      sector = Gallery.ById(sector.Id);
      if (sector == null) return;
      if (sector.Kind == SectorKind.Crates) ShowCrates(sector);
      var there = view.Shows(sector);
      var gallery = Gallery;
      if (there && Near(sector, entry)) {
        Arrived();
        return;
      }
      Ng.Rig.Fade(() => {
        // In the meantime they may have left, or something has changed here.
        if (!InRoom || !Paths.Same(Gallery.Listing.Path, gallery.Listing.Path)) return;
        if (gallery != Gallery) sector = Gallery.ById(sector.Id);
        if (sector == null) return;
        if (!view.Shows(sector)) view.Show(Gallery, view.CrateSet, sector.Section, true);
        var (at, yaw) = Before(sector, entry);
        Ng.Rig.Put(at, yaw);
        Arrived();
      });

      void Arrived() {
        if (entry != null) Shine(entry);
        Remember();
        Tell();
      }
    }

    /// <summary>Whether the user sees it well from where they stand and look, so that taking them there would only confuse them.</summary>
    bool Near(Sector sector, Entry entry) {
      if (sector.Kind == SectorKind.Crates && entry == null) return view.Plan.InCrates(Ng.Rig.Feet);
      Vector3 at;
      float far;
      if (sector.Kind == SectorKind.Shelf) {
        var shelf = PlaceOf(sector);
        (at, far) = (view.Plan.Shelf(shelf).position, view.Plan.Grid(shelf).ReadableFrom);
        // Not from the side or from behind.
        if (Vector3.Angle(at - Ng.Rig.Feet, view.Plan.Shelf(shelf).forward) > 50) return false;
      } else (at, far) = (Ng.Crates?.PlaceOf(entry.Path) ?? Vector3.one * 100, CrateNear);
      var to = at - Ng.Rig.Feet;
      to.y = 0;
      return to.magnitude < far && Mathf.Abs(Mathf.DeltaAngle(Ng.Rig.Yaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg)) < InView;
    }

    /// <summary>Notes which shelves and crates are on show, for the next visit.</summary>
    void Remember() {
      var set = Gallery.Crates.Count > 1 ? Gallery.Crates[view.CrateSet].Id : null;
      var shelf = Gallery.Sections.Count > 1 ? Gallery.Sections[view.Section].Modules[0].Id : null;
      var known = Ng.Store.Memory.Of(Path);
      if (known.CrateSector != set || known.ShelfSector != shelf) Ng.Store.Memory.Change(Path, memory => (memory.CrateSector, memory.ShelfSector) = (set, shelf));
      way.Watch();
    }

    /// <summary>The folders that can be seen here, the room itself first.</summary>
    internal IEnumerable<string> Seen() {
      yield return Path;
      if (Path != "") foreach (var spot in view.Spots) if (!spot.Entry.IsLink) yield return spot.Entry.Path;
    }

    // --- What the user means ---

    public IReadOnlyList<Entry> Meant {
      get {
        if (Path == "") {
          // The hub only knows it for itself, so this has to be looked at every time.
          var there = Ng.Hub?.Meant;
          if (meant != null && there == meantInHub) return meant;
          meantInHub = there;
          return meant = there == null ? Array.Empty<Entry>() : new[] { there };
        }
        if (meant != null) return meant;
        return meant = Ng.Selection.Count > 0 ? Ng.Selection.Items.ToArray() : pointed != null ? new[] { pointed } : Array.Empty<Entry>();
      }
    }

    internal bool IsPointed(string path) => pointed != null && Paths.Precise.Equals(pointed.Path, path);
    /// <summary>What a hand takes when it reaches for this: everything selected if this is part of it.</summary>
    internal IReadOnlyList<Entry> Taken(Entry entry) => Ng.Selection.Has(entry.Path) ? Ng.Selection.Items.ToArray() : new[] { entry };

    /// <summary>The trigger went down on something. Once more shortly after opens it, which for files means looking at it.</summary>
    internal void Point(Entry entry, Hand hand, Vector3? at = null) {
      if (SelectMode) {
        if (hand == null || !hand.Trigger) {
          // The click is over already, so there is nothing to sweep.
          if (Ng.Selection.Toggle(entry)) Ng.Sound?.Play(Cue.Select, at);
          else Ng.Sound?.Play(Cue.Deselect, at);
        } else sweep.Begin(hand, entry);
        return;
      }
      var again = IsPointed(entry.Path) && Time.unscaledTime - pointedAt < AgainSeconds;
      pointed = entry;
      pointedAt = again ? -10 : Time.unscaledTime;
      view.RefreshMarks();
      Tell();
      if (again && !entry.IsFolder) {
        Ng.Sound?.Play(Cue.Open, at);
        Ng.Inspect?.Inspect(entry);
      } else Ng.Sound?.Play(Cue.Select, at);
    }

    /// <summary>A pull into the empty space of a shelf: nothing is meant any more.</summary>
    internal void PointNothing(Hand hand) {
      if (SelectMode) {
        sweep.Begin(hand, null);
        return;
      }
      if (pointed == null) return;
      pointed = null;
      view.RefreshMarks();
      Tell();
    }

    public void PointOut(string path) {
      if (!InRoom || string.IsNullOrEmpty(path)) return;
      path = Plain(path);
      if (!Gallery.Find(path, out var sector, out var slot)) {
        // It may have been made a moment ago.
        Expect(path);
        Refresh();
        return;
      }
      var entry = sector.Items[slot];
      Go(sector, entry);
    }

    public Entry Under(Hand hand) => !InRoom || hand == null || !hand.Present ? null
      : (hand.Near as Crate ?? hand.Touching as Crate)?.Entry ?? view.Shelves.Under(hand);

    /// <summary>As the listing writes it. What is no path stays as it is and is not found then.</summary>
    internal static string Plain(string path) {
      try {
        return Paths.Normalize(path);
      } catch (FileTrouble) {
        return path;
      }
    }

    void Expect(string path) => (expected, expectedUntil) = (path, Time.unscaledTime + ExpectSeconds);

    void Shine(Entry entry) {
      pointed = entry;
      pointedAt = -10;
      view.RefreshMarks();
      if (entry.IsFolder) Ng.Crates?.Flash(entry.Path);
      else view.Shelves.Flash(entry.Path);
      Tell();
    }

    void CratePointed(Entry entry) {
      Hand by = null;
      foreach (var hand in new[] { Ng.Rig.Main, Ng.Rig.Off }) if (by == null && hand.Trigger) by = hand;
      Point(entry, by);
    }

    void CrateWanted(Entry entry) {
      // While selecting, two quick pulls are two marks. Pulling a crate open with both hands still leads into it.
      if (SelectMode && !(Ng.Rig.Left.Squeeze && Ng.Rig.Right.Squeeze)) Point(entry, null);
      else Enter(entry.Path);
    }

    internal void DropHint(bool over) => view.DropHint(over);

    // --- DataSelect ---

    public bool SelectMode {
      get => selectMode;
      set {
        if (value == selectMode || value && !InRoom) return;
        selectMode = value;
        sweep.End();
        Tell();
      }
    }

    void Marked() {
      view.RefreshMarks();
      Tell();
    }
    void Bagged() => view.RefreshMarks();

    /// <summary>Whether everything of a shelf or set of crates is marked, or everything of its whole group.</summary>
    internal bool HasAll(Sector sector) => sector.Items.Count > 0 && Ng.Selection.Count >= sector.Items.Count && sector.Items.All(entry => Ng.Selection.Has(entry.Path));
    internal bool HasGroup(Sector sector) => Gallery != null && Ng.Selection.Count >= sector.GroupCount && Gallery.GroupOf(sector).All(entry => Ng.Selection.Has(entry.Path));

    public void SelectGroup(Sector sector, bool whole, bool on) {
      if (!InRoom || sector == null) return;
      var entries = whole ? Gallery.GroupOf(sector).ToList() : sector.Items;
      var name = whole ? sector.Name : sector.Title;
      if (on && entries.Count >= Many && Ng.Dialogs != null) {
        var path = Path;
        var bytes = entries.Sum(entry => Math.Max(0, entry.Size));
        var size = sector.Kind == SectorKind.Shelf ? L.T($", zusammen {Format.Size(bytes)}", $", {Format.Size(bytes)} together") : "";
        Ng.Dialogs.Ask(L.T("Alles markieren?", "Select all of it?"),
          L.T($"„{name}“ in „{RoomText.NameOf(path)}“: {RoomText.Things(entries.Count)}{size}. Auch was gerade nicht zu sehen ist, wird markiert. An den Dateien ändert sich nichts.", $"“{name}” in “{RoomText.NameOf(path)}”: {RoomText.Things(entries.Count)}{size}. What you cannot see right now is selected too. Nothing happens to the files."),
          new Answer(L.T($"{Format.Number(entries.Count)} markieren", $"Select {Format.Number(entries.Count)}"), () => {
            if (Paths.Same(path, Path)) Do();
          }), new Answer(L.T("Abbrechen", "Cancel")));
        return;
      }
      Do();

      void Do() {
        if (on) Ng.Selection.AddRange(entries);
        else Ng.Selection.RemoveRange(entries.Select(entry => entry.Path));
        Ng.Sound?.Play(on ? Cue.Select : Cue.Deselect);
      }
    }

    // --- Spatial Reset ---

    public bool CanUndoReset => resets.Count > 0;

    /// <summary>The latest one that can be seen from here, or else the latest one at all.</summary>
    int NextUndo => resets.FindLastIndex(reset => reset.Room == null || Paths.Same(reset.Room, Path)) is var seen && seen >= 0 ? seen : resets.Count - 1;
    public string UndoResetElsewhere => resets.Count > 0 && resets[NextUndo].Room is { } room && !Paths.Same(room, Path) ? RoomText.NameOf(room) : null;

    void Note(string room) {
      if (resets.Count == MaxResets) resets.RemoveAt(0);
      resets.Add((room, Ng.Store.Memory.Export(room)));
    }

    /// <summary>Nothing was out of place, so there is nothing to undo later either.</summary>
    static void NothingToReset(bool anywhere = false) => Ng.Dialogs?.Notice(anywhere ? L.T("In allen Räumen steht schon alles an seinem Platz.", "Everything is in its place in all rooms already.") : L.T("Hier steht schon alles an seinem Platz.", "Everything is in its place here already."));

    public void ResetCrate(string folder) {
      if (!InRoom || string.IsNullOrEmpty(folder)) return;
      var name = Paths.Name(folder);
      var known = Ng.Store.Memory.Of(Path);
      if (!known.Crates.ContainsKey(name) && !known.Open.Contains(name)) {
        NothingToReset();
        return;
      }
      Note(Path);
      Ng.Store.Memory.Change(Path, memory => {
        memory.Crates.Remove(name);
        memory.Open.Remove(name);
      });
      Ng.Crates?.Reset(folder);
      AfterReset();
    }

    public void ResetRoom() {
      if (!InRoom) return;
      if (!Ng.Store.Memory.Of(Path).HasLayout) {
        NothingToReset();
        return;
      }
      Note(Path);
      Ng.Store.Memory.Forget(Path);
      Ng.Crates?.ResetAll();
      AfterReset();
    }

    public void ResetAll() {
      if (!Ng.Store.Memory.HasLayouts) {
        NothingToReset(true);
        return;
      }
      Note(null);
      Ng.Store.Memory.ForgetAll();
      if (InRoom) Ng.Crates?.ResetAll();
      AfterReset();
    }

    public void UndoReset() {
      if (resets.Count == 0) return;
      var (room, before) = resets[NextUndo];
      var elsewhere = UndoResetElsewhere;
      resets.RemoveAt(NextUndo);
      Ng.Store.Memory.Restore(before);
      if (elsewhere != null) Ng.Dialogs?.Notice(L.T($"„{elsewhere}“ ist wieder so angeordnet wie vor dem Zurücksetzen.", $"“{elsewhere}” is arranged again as it was before the reset."), NoticeKind.Good);
      else if (room == null && !InRoom) Ng.Dialogs?.Notice(L.T("Alle Räume sind wieder so angeordnet wie vor dem Zurücksetzen.", "All rooms are arranged again as they were before the reset."), NoticeKind.Good);
      if (elsewhere == null && InRoom && Ng.Crates != null) {
        // Only a new beginning looks into the memory again.
        Ng.Crates.Clear();
        Ng.Crates.Show(Path, view.Spots);
      }
      AfterReset();
    }

    void AfterReset() {
      Ng.Sound?.Play(Cue.Reset);
      Tell();
    }

    // --- One frame ---

    public void Update(float dt) {
      way.Update(dt);
      sweep.Update();
      view.Update(dt);
      if (expected != null && Time.unscaledTime > expectedUntil) expected = null;
    }

    void Hooks() {
      Simulation.On("up", _ => Up());
      Simulation.On("back", _ => Back());
      Simulation.On("forward", _ => Forward());
      Simulation.On("cancel", _ => Cancel());
      Simulation.On("refresh", _ => Refresh());
      Simulation.On("hub", _ => EnterHub());
      Simulation.On("pointOut", line => PointOut((string)line["path"]));
      Simulation.On("selectMode", line => SelectMode = (bool?)line["on"] ?? !SelectMode);
      Simulation.On("goTo", line => GoTo(Gallery?.ById((string)line["sector"])));
      Simulation.On("selectGroup", line => SelectGroup(Gallery?.ById((string)line["sector"]), (bool?)line["whole"] ?? false, (bool?)line["on"] ?? true));
      Simulation.On("view", line => {
        T Read<T>(string name, T now) where T : struct => line[name] is { } value ? (T)Enum.Parse(typeof(T), (string)value, true) : now;
        SetView(new View(Read("group", View.Group), Read("sort", View.Sort), (bool?)line["descending"] ?? View.Descending, (bool?)line["compact"] ?? View.Compact));
      });
      Simulation.On("reset", line => {
        if (line["crate"] is { } crate) ResetCrate((string)crate);
        else if ((bool?)line["all"] == true) ResetAll();
        else ResetRoom();
      });
      Simulation.On("undoReset", _ => UndoReset());
      Simulation.On("overview", line => Ng.Overview?.Show((bool?)line["on"] ?? !Ng.Overview.Shown));
      Simulation.On("slow", line => RoomWay.Slow = (float)line["seconds"]);
      Simulation.Report("room", () => new JObject {
        ["folders"] = Gallery?.Folders, ["files"] = Gallery?.Files, ["crateSets"] = Gallery?.Crates.Count, ["crateSet"] = view.CrateSet, ["sections"] = Gallery?.Sections.Count, ["section"] = view.Section,
        ["shelves"] = new JArray(view.Modules.Select(module => module.Id)), ["cards"] = view.Plan?.Size.ToString(),
        ["view"] = $"{View.Group} {View.Sort}{(View.Descending ? " descending" : "")}{(View.Compact ? " compact" : "")}", ["selectMode"] = SelectMode, ["trouble"] = Trouble, ["way"] = way.Goal,
        ["history"] = new JArray(way.History.Stops.Select(stop => stop.Path)), ["canUndoReset"] = CanUndoReset,
        ["heap"] = GC.GetTotalMemory(false), ["collections"] = GC.CollectionCount(0), ["frame"] = Time.frameCount,
      });
    }
  }
}
