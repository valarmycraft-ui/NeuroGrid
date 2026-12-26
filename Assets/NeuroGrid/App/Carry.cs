using System;
using System.Collections.Generic;
using System.Linq;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// What hands carry: a few golden cards that fly from where they were taken into the hand and stay there until the grip is let go. They are only
  /// pictures of the files. A carried thing goes on through teleports and into other rooms, as long as the grip is held.
  /// </summary>
  public sealed class Carry : ICarry, IDisposable {
    const int MostCards = 5;
    const float FlySeconds = 0.28f, FadeSeconds = 0.22f, CardWidth = 0.085f, CardHeight = 0.108f, DesktopAway = 0.62f;

    sealed class Load {
      public Hand Hand;
      public IReadOnlyList<Entry> Entries;
      /// <summary>Not null if they come out of the DataBag. Then it is known already what for.</summary>
      public IReadOnlyList<BagItem> Items;
      public string Folder;
      public Transform At;
      public Boxes Cards;
      public Tag Tag;
      public Vector3 From;
      public Quaternion FromTurn;
      public float Flown, Gone;
      public bool Ended;
      /// <summary>What it is over, whether that takes it or not, so that this is only decided once.</summary>
      public IDropTarget Met;
      public string MetFolder;
      public bool Fits;
      public IDropTarget Over;
      public string OverFolder;
      public Intent OverIntent;
    }

    readonly List<Load> loads = new List<Load>();

    public Carry() {
      Simulation.On("carry", line => Transfers.Read(line, entries => Begin((string)line["hand"] == "left" ? Ng.Rig.Left : Ng.Rig.Main, entries)));
      Simulation.Report("carry", () => new Newtonsoft.Json.Linq.JArray(loads.Where(load => !load.Ended).Select(load => new Newtonsoft.Json.Linq.JObject { ["count"] = load.Entries.Count, ["over"] = load.OverFolder })));
    }

    public void Begin(Hand hand, IReadOnlyList<Entry> entries) => Begin(hand, entries, null);

    /// <summary>`items` are the same entries as they lie in the DataBag. `from` is where they are seen to come from.</summary>
    internal void Begin(Hand hand, IReadOnlyList<Entry> entries, IReadOnlyList<BagItem> items, Pose? from = null) {
      if (entries == null || entries.Count == 0 || Carries(hand)) return;
      var load = new Load { Hand = hand, Entries = entries, Items = items, At = new GameObject("Getragenes").transform };
      load.Folder = Paths.Parent(entries[0].Path);
      if (entries.Any(entry => !Paths.Same(Paths.Parent(entry.Path) ?? "", load.Folder ?? ""))) load.Folder = null;
      load.Cards = new Boxes(Make.Card, MostCards, load.At);
      var shown = Mathf.Min(MostCards, entries.Count);
      for (var i = 0; i < shown; i++) {
        // A fan, the first one in front.
        var turn = Quaternion.Euler(0, 0, (shown - 1) * 4 - i * 8);
        var box = Box.Card(turn * new Vector3(0, -CardHeight * 0.5f, 0) + new Vector3(0, 0, i * 0.006f), turn, new Vector3(CardWidth, CardHeight, 0.004f), Icons.For(entries[i]));
        if (items != null) box.Marks = items[i].Intent == Intent.Copy ? Mark.Copy : Mark.Move;
        load.Cards.Add(box);
      }
      load.From = from?.position ?? (hand.Touching != null ? hand.TouchPoint : hand.Anchor.position);
      load.FromTurn = from?.rotation ?? Facing(load.From);
      var name = entries.Count == 1 ? FlowText.Name(entries[0].Name) : null;
      load.Tag = new Tag(() => name ?? FlowText.Items(entries.Count), load.From) { Size = 0.02f, MaxWidth = 0.34f, NoteWords = () => Fate(load), Over = true, Weight = 9 };
      load.At.SetPositionAndRotation(load.From, load.FromTurn);
      loads.Add(load);
      Ng.Sound?.Play(Cue.Grab, load.From);
    }

    public bool Carries(Hand hand) => Of(hand) != null;
    /// <summary>Whether something is carried at the moment that does not come out of the bag, so that the bag has to be there for it.</summary>
    internal bool BringsSomething => loads.Exists(load => !load.Ended && load.Items == null);
    internal bool Any => loads.Exists(load => !load.Ended);
    internal bool FromBag(Hand hand) => Of(hand)?.Items != null;
    Load Of(Hand hand) => loads.Find(load => load.Hand == hand && !load.Ended);

    /// <summary>What would happen if it was let go now.</summary>
    static string Fate(Load load) {
      if (load.OverFolder == null) return load.Items == null ? L.T("In die DataBag oder auf einen Ordner", "Into the DataBag or onto a folder") : L.T("Loslassen: aus der DataBag nehmen", "Let go: take out of the DataBag");
      if (load.OverFolder == "") {
        if (load.Items != null && load.Items.All(item => item.Intent == load.OverIntent)) return L.T("Zurück in die DataBag", "Back into the DataBag");
        return load.OverIntent == Intent.Copy ? L.T("In die DataBag: kopieren", "Into the DataBag: copy") : L.T("In die DataBag: verschieben", "Into the DataBag: move");
      }
      return L.T("Ablegen in ", "Put down in ") + FlowText.Place(load.OverFolder);
    }

    /// <summary>Where a hand would drop something: the DataBag it is in, or what it touches or points at.</summary>
    static IDropTarget Target(Hand hand) {
      if (Ng.BagView is BagView bag && (bag.Holds(hand) || bag.Catches(hand))) return bag.Target;
      if (!Ng.Rig.Desktop && hand.Present) {
        IDropTarget near = null;
        var best = Pointing.Reach;
        var all = Ng.Pointing.All;
        for (var i = 0; i < all.Count; i++) {
          if (!all[i].Enabled || all[i] == hand.Held || !(all[i] is IDropTarget target)) continue;
          var away = all[i].Distance(hand.Grip.position);
          if (away < best && !string.IsNullOrEmpty(target.DropFolder)) (near, best) = (target, away);
        }
        if (near != null) return near;
      }
      return hand.Touching as IDropTarget;
    }

    public void Update(float dt) {
      for (var i = loads.Count - 1; i >= 0; i--) {
        var load = loads[i];
        if (load.Ended) {
          Fade(load, dt);
          if (load.Gone < 1) continue;
          load.Tag.Dispose();
          load.Cards.Dispose();
          UnityEngine.Object.Destroy(load.At.gameObject);
          loads.RemoveAt(i);
          continue;
        }
        Follow(load, dt);
        Aim(load);
        // Only the grip counts. During a teleport nothing is held for Pointing, but the user has not let go.
        if (!load.Hand.Squeeze) Drop(load);
      }
    }

    static Quaternion Facing(Vector3 at) {
      var way = at - Ng.Rig.Head.position;
      return way.sqrMagnitude < 0.0001f ? Quaternion.identity : Quaternion.LookRotation(way, Vector3.up);
    }

    static Pose HandPose(Hand hand) {
      if (Ng.Rig.Desktop) {
        // A little below the pointer, so that what it points at can still be seen.
        var ray = hand.Ray;
        var at = ray.GetPoint(DesktopAway) - Ng.Rig.Head.up * 0.075f + Ng.Rig.Head.right * 0.06f;
        return new Pose(at, Facing(at));
      }
      // Between thumb and fingers, leaning a little towards the user.
      var hold = hand.Aim.position + hand.Aim.forward * 0.07f + hand.Aim.up * 0.05f;
      return new Pose(hold, Quaternion.Slerp(Facing(hold), Quaternion.LookRotation(hand.Aim.forward, hand.Aim.up), 0.35f));
    }

    static void Follow(Load load, float dt) {
      var pose = HandPose(load.Hand);
      load.Flown = Look.Reduced ? 1 : Mathf.Min(1, load.Flown + dt / FlySeconds);
      var way = 1 - (1 - load.Flown) * (1 - load.Flown);
      // From wherever it was, it always ends exactly in the hand.
      load.At.SetPositionAndRotation(Vector3.Lerp(load.From, pose.position, way), Quaternion.Slerp(load.FromTurn, pose.rotation, way));
      load.Tag.At = load.At.position + Vector3.up * (CardHeight * 0.5f + 0.045f);
      load.Cards.Shown = load.Tag.Shown = load.Hand.Present;
    }

    /// <summary>Where things come from is no goal, and a folder does not fit into itself.</summary>
    static bool Fits(Load load, string folder) {
      if (load.Items == null && load.Folder != null && Paths.Same(folder, load.Folder)) return false;
      return !load.Entries.Any(entry => entry.IsFolder && (Paths.Same(entry.Path, folder) || Paths.IsInside(folder, entry.Path)));
    }

    void Aim(Load load) {
      var target = load.Hand.Present && !Ng.Rig.Fading ? Target(load.Hand) : null;
      var folder = target?.DropFolder;
      if (target != load.Met || folder != load.MetFolder) {
        (load.Met, load.MetFolder) = (target, folder);
        load.Fits = folder == "" || folder != null && Fits(load, folder);
      }
      if (!load.Fits) (target, folder) = (null, null);
      var intent = folder == "" && Ng.BagView is BagView bag ? bag.IntentAt(load.Hand) : Intent.Copy;
      if (target == load.Over && folder == load.OverFolder && intent == load.OverIntent) return;
      if (target != load.Over) {
        load.Over?.DropHint(false);
        target?.DropHint(true);
      }
      if (target != null) load.Hand.Buzz(0.3f, 0.03f);
      (load.Over, load.OverFolder, load.OverIntent) = (target, folder, intent);
      load.Tag.NoteWords = () => Fate(load);
      load.Tag.Color = folder == null ? Look.White : folder == "" && intent == Intent.Move ? Look.MoveColor : folder == "" ? Look.CopyColor : Look.Gold;
    }

    void Drop(Load load) {
      load.Ended = true;
      load.Over?.DropHint(false);
      var hand = load.Hand;
      // Whoever let go while the hand was out of sight did not see what would happen.
      if (!hand.Present) return;
      if (load.OverFolder == "") {
        load.Gone = 1;
        hand.Buzz(0.7f, 0.05f);
        (Ng.BagView as BagView)?.Expect(load.Entries, new Pose(load.At.position, load.At.rotation));
        if (load.Items == null) (Ng.Transfers as Transfers)?.Collect(load.Entries, load.OverIntent, true);
        else if (load.Items.Any(item => item.Intent != load.OverIntent)) Ng.Bag.Put(load.Items.Select(item => item.Entry), load.OverIntent);
        Ng.Sound?.Play(Cue.Bag, load.At.position);
      } else if (load.OverFolder != null) {
        hand.Buzz(0.7f, 0.05f);
        Ng.Sound?.Play(Cue.Drop, load.At.position);
        if (load.Items != null) Ng.Transfers?.Place(load.OverFolder, load.Items);
        else (Ng.Transfers as Transfers)?.Drop(load.OverFolder, load.Entries);
      } else if (load.Items != null) {
        Ng.Bag.Remove(load.Items.Select(item => item.Entry.Path));
        Ng.Sound?.Play(Cue.Unbag, load.At.position);
        var what = load.Items.Count == 1 ? FlowText.Name(load.Items[0].Entry.Name) : FlowText.Items(load.Items.Count);
        Ng.Dialogs?.Notice(L.T($"{what} aus der DataBag genommen. An den Dateien ändert das nichts.", $"{what} taken out of the DataBag. This does not change the files."));
      } else Ng.Sound?.Play(Cue.Deselect, load.At.position);
      load.From = load.At.position;
    }

    /// <summary>Let go without a goal, the picture dissolves where it is.</summary>
    static void Fade(Load load, float dt) {
      load.Gone = Look.Reduced ? 1 : Mathf.Min(1, load.Gone + dt / FadeSeconds);
      load.Tag.Shown = false;
      load.At.localScale = Vector3.one * Mathf.Max(0.001f, 1 - load.Gone * load.Gone);
      load.At.position = load.From + Vector3.down * (0.05f * load.Gone);
    }

    public void Dispose() {
      foreach (var load in loads) {
        load.Tag.Dispose();
        load.Cards.Dispose();
        if (load.At) UnityEngine.Object.Destroy(load.At.gameObject);
      }
      loads.Clear();
    }
  }
}
