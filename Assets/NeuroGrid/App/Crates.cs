using System;
using System.Collections.Generic;
using System.Linq;
using NeuroGrid.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// The folders of a room as crates. The trigger means one, and enters it when it is pulled again right after. One hand moves a crate, two hands
  /// that hold the same one pull it open: first to a miniature that stays, and when they take hold again and pull on, into the room itself.
  /// Moving, opening and closing only change how things look and never touch a file.
  /// </summary>
  public sealed class Crates : ICrates, IDisposable {
    /// <summary>A second pull of the trigger within this time enters.</summary>
    const float TwiceSeconds = 0.6f;
    /// <summary>Crates nearer than this tell what is in them.</summary>
    const float Near = 5.5f;
    /// <summary>`AboutWidth` in heights of its letters: no wider than about 22 degrees, so that the crates beside it can still be seen.</summary>
    const float LookSeconds = 0.2f, HoverSeconds = 0.3f, AboutRange = 6, AboutWidth = 17, AboutNote = 0.68f;
    /// <summary>For so long the crate that is meant tells about itself when nobody points at it any more.</summary>
    const float MeantSeconds = 6;
    /// <summary>So many miniatures show letters and numbers, those farther away only shapes.</summary>
    const int Detailed = 6;

    static readonly int Tint = Shader.PropertyToID("_Tint"), Plate = Shader.PropertyToID("_Plate"), Now = Shader.PropertyToID("_Now"), ProgressId = Shader.PropertyToID("_Progress"), Wait = Shader.PropertyToID("_Wait"), Fade = Shader.PropertyToID("_Fade");

    readonly List<Crate> crates = new List<Crate>();
    readonly Dictionary<string, Crate> byFolder = new Dictionary<string, Crate>(Paths.Precise);
    readonly Boxes boxes = new Boxes(Make.Crate, 32);
    readonly CrateInsights insights = new CrateInsights();
    readonly MeshRenderer frame;
    readonly Material frameLook;
    readonly Tag about;
    readonly Collapse collapse;
    readonly List<Crate> open = new List<Crate>();
    readonly Comparison<Crate> nearFirst = (a, b) => a.Away.CompareTo(b.Away);

    string folder = "";
    string meant;
    Crate pressed, looked, told, entering, framed;
    float pressedAt = -10, lookedAt, wait, enteringFor, frameFade;
    bool marksStale, sizesStale, aboutStale, english, measured, hidden, wasBusy;
    volatile bool sizesChanged;
    (string Folder, Pose At)? expected;

    public event Action<Entry> Pointed, Wanted;

    public Crates() {
      frameLook = Look.Material("MiniFrame");
      frame = Shapes.Show("Rahmen", Shapes.Plate(), frameLook);
      frame.enabled = false;
      about = new Tag("", default) { Over = true, Weight = 6, MaxWidth = 1.3f, NoteSize = AboutNote, Shown = false };
      collapse = new Collapse(this);
      insights.Changed += Learned;
      (english, measured, hidden) = (L.English, Ng.Settings.FoldersMeasured, Ng.Settings.ShowHidden);
      Ng.Selection.Changed += Stale;
      Ng.Bag.Changed += Stale;
      Ng.Sizes.Changed += SizesChanged;
      Ng.Jobs.Changed += JobsChanged;
      Ng.Store.Changed += SettingsChanged;
      Simulation.On("miniature", line => {
        if ((bool?)line["open"] ?? true) OpenMiniature((string)line["path"]);
        else CloseMiniature((string)line["path"]);
      });
      Simulation.On("resetCrates", _ => ResetAll());
      Simulation.Report("crates", Report);
    }

    void Stale() => marksStale = true;
    void SizesChanged() => sizesChanged = true;
    void JobsChanged() => Main.Post(() => {
      // What a job changed inside of crates has to be looked at again.
      foreach (var job in Ng.Jobs.Recent) if (job.Finished && seen.Add(job.Id)) foreach (var changed in job.Folders) Changed(changed);
    });
    readonly HashSet<int> seen = new HashSet<int>();

    void SettingsChanged() {
      if (english != L.English) {
        english = L.English;
        foreach (var crate in crates) Fill(crate);
      }
      if (hidden != Ng.Settings.ShowHidden) {
        hidden = Ng.Settings.ShowHidden;
        insights.SpoilAll();
      }
      measured = Ng.Settings.FoldersMeasured;
      sizesStale = aboutStale = true;
    }

    // --- What the room says ---

    public void Show(string folder, IReadOnlyList<CrateSpot> spots) {
      if (!Paths.Same(this.folder, folder)) {
        Clear();
        this.folder = folder;
      }
      var memory = Ng.Store.Memory.Of(folder);
      var wanted = new HashSet<string>(Paths.Precise);
      foreach (var spot in spots) wanted.Add(spot.Entry.Path);
      for (var i = crates.Count - 1; i >= 0; i--) if (!wanted.Contains(crates[i].Folder)) Remove(crates[i]);
      foreach (var spot in spots) {
        var isNew = !byFolder.TryGetValue(spot.Entry.Path, out var crate);
        if (isNew) {
          crates.Add(byFolder[spot.Entry.Path] = crate = new Crate(this, spot, FreeSlot()));
          crate.Insight = insights.Of(crate.Folder);
          Ng.Pointing?.Add(crate);
        } else {
          if (crate.Entry.Modified != spot.Entry.Modified) insights.Spoil(crate.Folder);
          crate.Take(spot);
        }
        var name = spot.Entry.Name;
        var placed = memory.Crates.TryGetValue(name, out var place);
        var rest = placed ? new Pose(new Vector3(place.X, place.Y, place.Z), Quaternion.Euler(0, place.Yaw, 0)) : crate.Home;
        var isOpen = memory.Open.Contains(name);
        if (isNew) crate.Before = crate.Home;
        // What hands hold right now is left to them.
        if (!crate.Held && (isNew || crate.IsOpen != isOpen || !Close(crate.Rest, rest))) {
          if (isNew) {
            if (isOpen || placed) crate.Jump(isOpen, rest);
          } else crate.Set(isOpen, rest);
        }
        if (isOpen) Unfold(crate);
        Note(crate);
        if (expected is { } one && Paths.Same(one.Folder, crate.Folder)) {
          crate.Arriving = one.At;
          crate.Shine = 1;
        }
      }
      // Whoever does not come out where they wanted to has nothing between the hands.
      expected = null;
      marksStale = true;
      wait = 0;
    }

    static bool Close(Pose a, Pose b) => Vector3.Distance(a.position, b.position) < 0.002f && Quaternion.Angle(a.rotation, b.rotation) < 0.5f;

    int FreeSlot() {
      for (var i = 0; i < boxes.Count; i++) if (crates.All(crate => crate.Slot != i)) return i;
      boxes.Count++;
      return boxes.Count - 1;
    }

    void Remove(Crate crate) {
      boxes[crate.Slot] = default;
      crates.Remove(crate);
      byFolder.Remove(crate.Folder);
      open.Remove(crate);
      if (looked == crate) looked = null;
      if (pressed == crate) pressed = null;
      if (entering == crate) entering = null;
      if (framed == crate) (framed, frameFade) = (null, 0);
      if (told == crate) told = null;
      crate.Dispose();
    }

    public void Clear() {
      insights.Cancel();
      while (crates.Count > 0) Remove(crates[crates.Count - 1]);
      boxes.Clear();
      (folder, meant) = ("", null);
      collapse.Stop();
    }

    /// <summary>In a folder made for Linux two names may differ only in upper and lower case. Otherwise it does not matter how somebody writes it.</summary>
    bool Find(string folder, out Crate crate) {
      crate = null;
      return folder != null && (byFolder.TryGetValue(folder, out crate) || (crate = crates.Find(one => Paths.Same(one.Folder, folder))) != null);
    }

    public bool HasMiniature(string folder) => Find(folder, out var crate) && crate.IsOpen;
    public Vector3? PlaceOf(string folder) => Find(folder, out var crate) ? crate.At.position : (Vector3?)null;

    /// <summary>Something inside of a folder is not as it was. Its crate looks again when it is near.</summary>
    public void Changed(string folder) {
      insights.Spoil(folder);
      wait = 0;
    }

    public void Flash(string folder) {
      if (!Find(folder, out var crate)) return;
      crate.Shine = 1;
      crate.Wake();
      (meant, meantAt) = (crate.Folder, Time.unscaledTime);
      marksStale = true;
    }

    /// <summary>The crate the user is about to come out of stays in front of them, as if they had it in their hands. Relative to the floor below them.</summary>
    internal void Expect(string folder, Pose at) {
      expected = (folder, at);
      // What has just been folded is a crate, even if it was entered through its miniature.
      if (Paths.Parent(folder) is { } parent) Ng.Store.Memory.Change(parent, memory => memory.Open.Remove(Paths.Name(folder)));
    }
    internal void Forget() => expected = null;

    // --- Miniatures ---

    public void OpenMiniature(string folder) {
      if (!Find(folder, out var crate) || crate.IsOpen) return;
      // In the hands it stays there, and where the user put it as well. Otherwise it would have no room between the others.
      var rest = crate.Held ? crate.Rest : crate.Placed && Free(crate.Rest.position, crate) ? crate.Rest : InFront(crate);
      crate.Before = crate.Rest;
      crate.Set(true, rest);
      Opened(crate, false);
      Remember(crate);
    }

    public void CloseMiniature(string folder) {
      if (!Find(folder, out var crate) || !crate.IsOpen) return;
      crate.Set(false, crate.Held ? crate.Rest : crate.Before);
      Closed(crate, false);
      Remember(crate);
    }

    /// <summary>For the stick: whichever of both it is not.</summary>
    void Toggle(Crate crate) {
      if (crate.IsOpen) CloseMiniature(crate.Folder);
      else OpenMiniature(crate.Folder);
    }

    /// <summary>Opened by the hands or the menu.</summary>
    internal void Opened(Crate crate, bool byHands) {
      if (byHands) {
        crate.Before = crate.Rest;
        Remember(crate);
      }
      Unfold(crate);
      Tell(crate, 0.7f, 0.07f, Cue.Open);
    }

    internal void Closed(Crate crate, bool byHands) {
      open.Remove(crate);
      if (byHands) Remember(crate);
      Tell(crate, 0.4f, 0.04f, Cue.Leave);
    }

    void Tell(Crate crate, float strength, float seconds, Cue cue) {
      crate.Hand?.Buzz(strength, seconds);
      if (crate.HeldByTwo) Ng.Rig.Other(crate.Hand).Buzz(strength, seconds);
      Ng.Sound?.Play(cue, crate.At.position);
      aboutStale = true;
      wait = 0;
      crate.Wake();
    }

    /// <summary>Gives it its small world. It is only made when it is needed.</summary>
    void Unfold(Crate crate) {
      if (!open.Contains(crate)) open.Add(crate);
      if (crate.Miniature != null) return;
      crate.Miniature = new Miniature();
      crate.Title = new Tag("", default) { Size = 0.032f, MaxWidth = 0.62f, Weight = 4, Range = 9 };
      crate.Cross = new MiniatureCross(crate.Entry.Name, () => CloseMiniature(crate.Folder));
      Fill(crate);
    }

    void Fill(Crate crate) {
      Note(crate);
      if (crate.Miniature == null) return;
      crate.Miniature.Fill(crate.Insight.Known ? MiniatureContent.Of(crate.Insight.Glimpse) : null);
      crate.Wake();
    }

    internal float MiniatureWidth => 0.78f;

    /// <summary>In front of the user, at a height where one looks down into it, beside miniatures that are there already.</summary>
    Pose InFront(Crate crate) {
      var rig = Ng.Rig;
      var eye = rig.Head.position;
      var away = rig.Desktop ? 1.35f : 1.05f;
      var height = Mathf.Clamp(eye.y - rig.Room.position.y - 0.64f, 0.5f, 1.1f) + rig.Room.position.y;
      var best = new Vector3(eye.x, height, eye.z);
      for (var step = 0; step < 13; step++) {
        var angle = rig.Yaw + (step % 2 == 0 ? 1 : -1) * ((step + 1) / 2) * 27;
        var at = new Vector3(eye.x, height, eye.z) + Quaternion.Euler(0, angle, 0) * Vector3.forward * away;
        if (step == 0) best = at;
        if (!Free(at, crate)) continue;
        best = at;
        break;
      }
      var way = best - eye;
      way.y = 0;
      return new Pose(best, Quaternion.LookRotation(way.sqrMagnitude > 0.01f ? way : Vector3.forward));
    }

    /// <summary>Where a crate that is far away can be looked into, null if it is near enough.</summary>
    internal Vector3? Closer(Crate crate) {
      var way = crate.At.position - Ng.Rig.Head.position;
      way.y = 0;
      return way.magnitude < 1.5f ? (Vector3?)null : InFront(crate).position;
    }

    /// <summary>Whether an open miniature stands around here, for boards that would stand in it.</summary>
    internal bool HasMiniatureAt(Vector3 at, float around) {
      foreach (var crate in open) {
        var way = crate.At.position - at;
        way.y = 0;
        if (way.magnitude < around) return true;
      }
      return false;
    }

    bool Free(Vector3 at, Crate except) {
      foreach (var crate in crates) {
        if (crate == except) continue;
        var way = crate.Rest.position - at;
        var least = (crate.IsOpen ? MiniatureWidth : crate.Size) * 0.5f + MiniatureWidth * 0.62f;
        // A crate that lies lower than its floor or higher than its walls is not in the way.
        var high = (crate.IsOpen ? MiniatureWidth * Miniature.Height : CrateShape.Closed(crate.Size).y) + 0.06f;
        if (way.y > -high && way.y < MiniatureWidth * Miniature.Height + 0.06f && new Vector2(way.x, way.z).magnitude < least) return false;
      }
      return true;
    }

    // --- Spatial Memory ---

    internal void Remember(Crate crate) {
      var (name, rest, placed, isOpen) = (crate.Entry.Name, crate.Rest, crate.Placed, crate.IsOpen);
      Ng.Store.Memory.Change(folder, memory => {
        if (placed) memory.Crates[name] = new Placement(rest.position.x, rest.position.y, rest.position.z, rest.rotation.eulerAngles.y);
        else memory.Crates.Remove(name);
        if (isOpen) memory.Open.Add(name);
        else memory.Open.Remove(name);
      });
    }

    public void Reset(string folder) {
      if (Find(folder, out var crate)) Reset(crate);
    }

    public void ResetAll() {
      foreach (var crate in crates) Reset(crate);
    }

    void Reset(Crate crate) {
      if (!crate.IsOpen && !crate.Placed) return;
      open.Remove(crate);
      crate.Before = crate.Home;
      crate.Set(false, crate.Home);
      Remember(crate);
    }

    // --- Hands ---

    /// <summary>Somebody points at it, or does not any more.</summary>
    internal void Noticed(Crate crate) {
      if (crate.Hovered || crate.Hinted) {
        if (looked != crate) (looked, lookedAt) = (crate, Time.unscaledTime);
      } else if (looked == crate) {
        looked = null;
        foreach (var other in crates) if (other.Hovered) looked = other;
      }
      marksStale = aboutStale = true;
      crate.Wake();
    }

    internal void Press(Crate crate, Hand hand) {
      var again = pressed == crate && Time.unscaledTime - pressedAt < TwiceSeconds && Ng.Rooms is not { SelectMode: true };
      (pressed, pressedAt) = (again ? null : crate, Time.unscaledTime);
      if (again) {
        Enter(crate);
        return;
      }
      (meant, meantAt) = (crate.Folder, Time.unscaledTime);
      marksStale = aboutStale = true;
      Ng.Sound?.Play(Cue.Select, hand.TouchPoint);
      Pointed?.Invoke(crate.Entry);
    }

    /// <summary>Asks for the way in. The room decides whether and when.</summary>
    internal void Enter(Crate crate) {
      if (entering != null) entering.Entering = false;
      (entering, enteringFor, wasBusy) = (crate, 0, false);
      crate.Entering = true;
      crate.Shine = 1;
      Tell(crate, 0.9f, 0.12f, Cue.Enter);
      Wanted?.Invoke(crate.Entry);
    }

    internal void Taken(Crate crate) {
      Ng.Sound?.Play(Cue.Grab, crate.At.position);
      marksStale = aboutStale = true;
    }

    internal void Dropped(Crate crate) {
      if (!crate.Held) Ng.Sound?.Play(Cue.Drop, crate.At.position);
      marksStale = aboutStale = true;
    }

    /// <summary>A crate that is let go over the DataBag is noted there and returns to its place. If it is selected, everything selected goes with it.</summary>
    internal bool Collect(Crate crate, Hand hand) {
      if (Ng.Transfers == null || !OverBag(crate, hand)) return false;
      Ng.Transfers.Collect(Ng.Selection.Has(crate.Folder) ? Ng.Selection.Of(folder).ToArray() : new[] { crate.Entry }, Ng.BagView is BagView bag ? bag.IntentAt(hand) : Intent.Copy);
      return true;
    }

    /// <summary>Letting go now would note it in the DataBag.</summary>
    static bool OverBag(Crate crate, Hand hand) => crate.Brought && Ng.BagView is BagView bag && bag.Takes(hand);

    // --- One frame ---

    public void Update(float dt) {
      if (crates.Count == 0) {
        collapse.Update(dt);
        ShowFrame(dt);
        about.Shown = false;
        return;
      }
      Buttons();
      collapse.Update(dt);
      foreach (var crate in crates) if (Ng.Rig.Left.Near == crate != crate.NearLeft || Ng.Rig.Right.Near == crate != crate.NearRight) {
        (crate.NearLeft, crate.NearRight) = (Ng.Rig.Left.Near == crate, Ng.Rig.Right.Near == crate);
        marksStale = true;
      }
      if (sizesChanged) (sizesChanged, sizesStale) = (false, true);
      if (sizesStale) {
        sizesStale = false;
        foreach (var crate in crates) Note(crate);
        aboutStale = true;
      }
      wait -= dt;
      if (wait <= 0) {
        wait = LookSeconds;
        Choose();
      }
      Follow(dt);
      foreach (var crate in crates) {
        if (!crate.Update(dt)) continue;
        boxes[crate.Slot] = crate.Draw(MarksOf(crate), FillOf(crate), IconOf(crate));
        crate.Dress();
        if (crate.Miniature != null && !crate.IsOpen && crate.Open == 0) Fold(crate);
      }
      if (marksStale) {
        marksStale = false;
        foreach (var crate in crates) boxes.SetMarks(crate.Slot, MarksOf(crate));
      }
      ShowAbout();
      ShowFrame(dt);
    }

    /// <summary>It is closed again, so its world is not needed any more.</summary>
    static void Fold(Crate crate) {
      crate.Miniature.Dispose();
      crate.Title.Dispose();
      crate.Cross.Dispose();
      (crate.Miniature, crate.Title, crate.Cross) = (null, null, null);
    }

    /// <summary>Pressing the stick opens and closes the miniature of the crate that a hand holds or points at, for those who use one hand.</summary>
    void Buttons() {
      Click(Ng.Rig.Left);
      Click(Ng.Rig.Right);
      void Click(Hand hand) {
        if (hand.StickPressed && (hand.Held ?? hand.Touching) is Crate { HeldByTwo: false } crate) Toggle(crate);
      }
    }

    /// <summary>Follows what becomes of the wish to enter.</summary>
    void Follow(float dt) {
      if (entering == null) return;
      enteringFor += dt;
      var busy = Ng.Rooms is { Busy: true };
      wasBusy |= busy;
      if (busy || enteringFor < (wasBusy ? 0.1f : 1)) return;
      // Still here: it did not work or was called off. The miniature stays as it was.
      entering.Entering = false;
      entering.Wake();
      entering = null;
      aboutStale = true;
    }

    /// <summary>Which crates are looked into next, and which miniatures show details. Not in every frame.</summary>
    void Choose() {
      if (Look.Eye is not { } eye) return;
      foreach (var crate in crates) crate.Away = Vector3.Distance(crate.At.position, eye.position);
      open.Sort(nearFirst);
      for (var i = 0; i < open.Count; i++) if (open[i].Miniature is { } miniature) miniature.Detailed = i < Detailed;
      while (insights.Free) {
        Crate next = null;
        var best = float.PositiveInfinity;
        foreach (var crate in crates) {
          if (!crate.Insight.Stale || crate.Insight.Asked) continue;
          var chosen = crate.IsOpen || crate.Held || crate == looked || crate.Folder == meant;
          // Nobody follows a link just because it is near.
          if (!chosen && (crate.Away > Near || crate.Entry.IsLink) || crate.Entry.IsLink && !crate.IsOpen) continue;
          var rank = crate.Away - (chosen ? 100 : 0);
          if (rank < best) (next, best) = (crate, rank);
        }
        if (next == null) break;
        insights.Ask(next.Folder);
        Note(next);
      }
    }

    void Learned(string folder) {
      if (!byFolder.TryGetValue(folder, out var crate)) return;
      Fill(crate);
      crate.Wake();
      marksStale = aboutStale = true;
      wait = 0;
    }

    // --- How they look ---

    static Icon IconOf(Crate crate) => crate.Entry.IsLink ? Icon.Link : crate.Insight.Trouble?.Kind == Trouble.Denied ? Icon.Lock : Icon.Folder;

    Mark MarksOf(Crate crate) {
      var marks = Mark.None;
      if (crate.Hovered || crate.NearLeft || crate.NearRight || crate.Hinted) marks |= Mark.Hot;
      if (Ng.Selection.Has(crate.Folder)) marks |= Mark.Chosen;
      if (crate.Folder == meant) marks |= Mark.Meant;
      if (crate.Insight.Trouble != null) marks |= Mark.Trouble;
      else if (Ng.Bag.Find(crate.Folder) is { } item) marks |= item.Intent == Intent.Move ? Mark.Move : Mark.Copy;
      if (crate.Entry.Hidden) marks |= Mark.Dim;
      return marks;
    }

    /// <summary>How high the gold stands: by the number of things in it, or by their size once the user lets folders be measured. Unknown and empty ones have none.</summary>
    float FillOf(Crate crate) {
      if (measured && !crate.Entry.IsLink) {
        var bytes = Ng.Sizes.Get(crate.Folder).Bytes;
        // From 100 KB to 1 TB.
        return bytes < 0 ? -1 : bytes == 0 ? -1 : Mathf.Clamp01((Mathf.Log10(bytes) - 5) / 7);
      }
      if (!crate.Insight.Known) return -1;
      var count = crate.Insight.Glimpse.Folders + crate.Insight.Glimpse.Files;
      return count == 0 ? -1 : Mathf.Clamp01(Mathf.Log10(count) / 3.7f);
    }

    /// <summary>The small lines below the name.</summary>
    void Note(Crate crate) {
      var note = CrateText.Inside(crate.Entry, crate.Insight);
      if (measured && !crate.Entry.IsLink) {
        var weight = CrateText.Weight(Ng.Sizes.Get(crate.Folder));
        if (weight != "") note = note == "" ? weight : note + "\n" + weight;
      }
      if (crate.Noted != note) {
        crate.Noted = note;
        crate.Name.Note = note == "" ? null : note;
      }
      if (crate.Title != null) (crate.Title.Text, crate.Title.Note) = (crate.Entry.Name, note == "" ? null : note.Replace("\n", "  ·  "));
      crate.Wake();
    }

    /// <summary>One sign with everything about the crate that is held, pointed at or meant.</summary>
    void ShowAbout() {
      var eye = Look.Eye;
      var held = Ng.Rig.Left.Held as Crate ?? Ng.Rig.Right.Held as Crate;
      var crate = held ?? entering ?? looked;
      var quick = held != null || entering != null || crate is { Hinted: true };
      if (!quick && Time.unscaledTime - lookedAt < HoverSeconds && crate != told) crate = null;
      if (looked != null && looked.Folder == meant) meantAt = Time.unscaledTime;
      if (crate == null && Time.unscaledTime - meantAt < MeantSeconds && meant != null && byFolder.TryGetValue(meant, out var one) && Vector3.Distance(one.At.position, eye.position) < AboutRange * 0.6f) crate = one;
      if (crate != null && !quick && Vector3.Distance(crate.At.position, eye.position) > AboutRange) crate = null;
      // Whoever reads the map or a board does not want to look through a sign, and in the warp nothing is left of the room.
      if (crate is { Arriving: { } } || Ng.Hub is { Warping: true } || !quick && (Ng.Atlas is { Shown: true } || Ng.Rig.Left.Touching is Board || Ng.Rig.Right.Touching is Board)) crate = null;
      if (crate != told) {
        if (told?.Title != null) told.Title.Shown = true;
        Tell(told, false);
        Tell(told = crate, true);
        aboutStale = true;
      }
      if (crate == null) {
        about.Shown = false;
        return;
      }
      var hint = HintFor(crate);
      var away = Mathf.Clamp(Vector3.Distance(crate.Top, eye.position), 0.6f, AboutRange);
      if (aboutStale || hint != hinted || Mathf.Abs(away / aboutFrom - 1) > 0.2f) {
        (aboutStale, hinted, aboutFrom) = (false, hint, away);
        var parts = crate.Held || crate.Entering ? new List<string> { CrateText.Inside(crate.Entry, crate.Insight) } : CrateText.About(crate.Entry, crate.Insight, measured);
        if (parts[0] == "") parts.Clear();
        const float room = AboutWidth / AboutNote;
        var lines = CrateText.Pack(parts, room);
        if (hint != "") lines.Add(Look.Fit(hint, room, 1));
        aboutSize = (quick ? 0.026f : 0.023f) * away;
        about.Size = aboutSize;
        about.MaxWidth = aboutSize * AboutWidth;
        about.Text = crate.Entry.Name;
        about.Note = string.Join("\n", lines);
        var wide = Mathf.Min(AboutWidth, Look.Width(crate.Entry.Name));
        foreach (var line in lines) wide = Mathf.Max(wide, Look.Width(line) * AboutNote);
        aboutHalf = aboutSize * new Vector2(wide + 0.95f, 1.45f + lines.Count * AboutNote * 1.22f) / 2;
        about.Shown = true;
        if (crate.Title != null) crate.Title.Shown = false;
      }
      about.At = InPicture(crate.Top + Vector3.up * (0.05f + aboutHalf.y), crate.Middle);
    }

    /// <summary>On a screen nobody turns their head to read the rest of a sign, so it moves into the picture as long as its crate is in there.</summary>
    Vector3 InPicture(Vector3 at, Vector3 crate) {
      if (!Ng.Rig.Desktop) return at;
      var camera = Ng.Rig.Camera;
      var (to, of) = (camera.transform.InverseTransformPoint(at), camera.transform.InverseTransformPoint(crate));
      var high = Mathf.Tan(camera.fieldOfView / 2 * Mathf.Deg2Rad);
      var edge = new Vector2(high * camera.aspect, high);
      if (of.z < 0.1f || to.z < 0.1f || Mathf.Abs(of.x) > edge.x * of.z || Mathf.Abs(of.y) > edge.y * of.z) return at;
      // It is turned to the user, so it is the angles that count.
      float Most(float edge, float half) => Mathf.Tan(Mathf.Max(0, Mathf.Atan(edge) - Mathf.Atan(half * 1.1f / to.magnitude))) * to.z;
      var (x, y) = (Most(edge.x, aboutHalf.x), Most(edge.y, aboutHalf.y));
      return camera.transform.TransformPoint(new Vector3(Mathf.Clamp(to.x, -x, x), Mathf.Clamp(to.y, -y, y), to.z));
    }
    static void Tell(Crate crate, bool told) {
      if (crate == null) return;
      crate.Told = told;
      crate.Wake();
    }
    string hinted;
    float aboutSize, aboutFrom = 1, meantAt = -10;
    Vector2 aboutHalf;

    /// <summary>What the hands can do now. Told where they do it, and only while they do.</summary>
    string HintFor(Crate crate) {
      if (crate.Entering) return L.T("Raum wird vorbereitet …", "Preparing the room …");
      if (crate.Hinted) return L.T("Loslassen: hier hinein", "Let go: put it in here");
      if (crate.HeldByTwo) {
        var stretch = crate.Stretch;
        if (!crate.IsOpen) return L.T("◂ Aufziehen: hineinsehen ▸", "◂ Pull apart: look inside ▸");
        if (stretch.Goal == StretchGoal.Close) return L.T("▸ Weiter zusammen: schließen ◂", "▸ Press on: close ◂");
        return crate.Fresh ? L.T("Loslassen: bleibt offen stehen", "Let go: it stays open") : L.T("◂ Weiter aufziehen: betreten ▸", "◂ Pull on: enter ▸");
      }
      if (crate.Held) {
        if (OverBag(crate, crate.Hand)) return L.T("Loslassen: in der DataBag merken", "Let go: note it in the DataBag");
        if (Ng.Rig.Desktop) return "";
        return crate.IsOpen ? L.T("Zweite Hand dazu: betreten oder schließen", "Add the other hand: enter or close") : L.T("Zweite Hand dazu: aufziehen", "Add the other hand: pull it open");
      }
      if (Ng.Rooms is { SelectMode: true }) return Ng.Rig.Desktop ? L.T("Klick: markieren", "Click: mark") : L.T("Auslösen: markieren", "Trigger: mark");
      var enter = Ng.Rig.Desktop ? L.T("Doppelklick: betreten", "Double-click: enter") : L.T("2× auslösen: betreten", "Trigger twice: enter");
      if (!crate.IsOpen) return crate.Insight is { Known: true, Glimpse: { Files: > 0 } } ? enter + L.T("  ·  Aktionsrad, „Mehr“: Ansicht", "  ·  Action wheel, “More”: view") : enter;
      return enter + "  ·  " + (Ng.Rig.Desktop ? "F6" : L.T("Stick drücken", "Press the stick")) + L.T(": schließen", ": close");
    }

    /// <summary>Shows on the ground how far the hands have to go.</summary>
    void ShowFrame(float dt) {
      Crate now = null;
      foreach (var crate in crates) if (crate.Entering || crate.HeldByTwo && (!crate.Fresh || crate.Stretch.Goal != StretchGoal.None)) now = crate;
      if (now != null) framed = now;
      frameFade = Mathf.MoveTowards(frameFade, now != null ? 1 : 0, dt * 6);
      frame.enabled = framed != null && frameFade > 0;
      if (!frame.enabled) return;
      var c = framed;
      var stretch = c.Stretch;
      var goal = c.Entering ? StretchGoal.None : stretch.Goal != StretchGoal.None ? stretch.Goal : c.IsOpen ? StretchGoal.Enter : StretchGoal.Open;
      var width = c.Width;
      if (c.HeldByTwo && goal != StretchGoal.None && stretch.Active) width = c.Width * stretch.Reach(goal) / Mathf.Max(0.05f, stretch.Reach(StretchGoal.None) * stretch.Scale);
      var size = new Vector2(width, width * CrateShape.Depth) + Vector2.one * 0.05f;
      var plate = size + Vector2.one * 0.24f;
      frame.transform.SetPositionAndRotation(c.At.position - c.At.up * 0.012f, c.At.rotation);
      frame.transform.localScale = new Vector3(plate.x, 1, plate.y);
      frameLook.SetVector(Plate, new Vector4(plate.x, plate.y, size.x, size.y));
      frameLook.SetVector(Now, new Vector4(c.Width + 0.05f, c.Width * CrateShape.Depth, 0, 0));
      frameLook.SetFloat(ProgressId, stretch.Goal == goal ? stretch.Progress : 0);
      frameLook.SetFloat(Wait, c.Entering ? 1 : 0);
      frameLook.SetFloat(Fade, frameFade);
      frameLook.SetColor(Tint, c.Entering || goal == StretchGoal.Enter ? Look.Gold : goal == StretchGoal.Close ? Look.Violet : Look.Cyan);
      // Something like the teeth of a wheel can be felt on the way.
      var tooth = (int)(stretch.Progress * 8);
      if (tooth != teeth && c.HeldByTwo && stretch.Progress > 0 && stretch.Progress < 1) {
        Ng.Rig.Left.Buzz(0.1f + 0.25f * stretch.Progress, 0.012f);
        Ng.Rig.Right.Buzz(0.1f + 0.25f * stretch.Progress, 0.012f);
      }
      teeth = tooth;
    }
    int teeth;

    // --- For tests ---

    JToken Report() => new JArray(crates.Select(crate => new JObject {
      ["name"] = crate.Entry.Name, ["open"] = crate.IsOpen, ["opened"] = Math.Round(crate.Open, 2), ["width"] = Math.Round(crate.Width, 3), ["placed"] = crate.Placed,
      ["at"] = new JArray(Math.Round(crate.At.position.x, 3), Math.Round(crate.At.position.y, 3), Math.Round(crate.At.position.z, 3), Math.Round(crate.At.rotation.eulerAngles.y, 1)),
      ["hands"] = crate.HeldByTwo ? 2 : crate.Held ? 1 : 0, ["goal"] = crate.Stretch.Goal.ToString(), ["progress"] = Math.Round(crate.Stretch.Progress, 2),
      ["entering"] = crate.Entering, ["settled"] = crate.Settled, ["note"] = crate.Noted, ["trouble"] = crate.Insight.Trouble?.Kind.ToString(),
    }));

    public void Dispose() {
      Ng.Selection.Changed -= Stale;
      Ng.Bag.Changed -= Stale;
      Ng.Sizes.Changed -= SizesChanged;
      Ng.Jobs.Changed -= JobsChanged;
      Ng.Store.Changed -= SettingsChanged;
      Clear();
      insights.Dispose();
      collapse.Dispose();
      about.Dispose();
      boxes.Dispose();
      if (frame) UnityEngine.Object.Destroy(frame.gameObject);
      UnityEngine.Object.Destroy(frameLook);
    }
  }
}
