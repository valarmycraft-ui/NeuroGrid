using System;
using System.Collections.Generic;
using System.Linq;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// What the commands are about. Whoever points at something that is not marked means that, also while other things are marked. The marks stay, and
  /// UseMarked leads back to them. What cannot be seen any more is never meant.
  /// </summary>
  public sealed partial class Commands {
    /// <summary>Pointed out since anything was marked, and not marked itself. Null if the marks count.</summary>
    Entry aside;
    Entry[] asideList;
    string pointed, pointedIn = "";
    int marked, markedFrame = -1;

    /// <summary>The marked things are meant, and not one beside them.</summary>
    public bool MeansMarked => aside == null && Ng.Selection.Count > 0;

    /// <summary>All commands are about the marked things again.</summary>
    public void UseMarked() {
      Take(null);
      Look();
    }

    void Take(Entry entry) {
      if (ReferenceEquals(entry, aside)) return;
      (aside, asideList) = (entry, entry == null ? null : new[] { entry });
      Touch();
    }

    /// <summary>
    /// Means what the hand points at, like the right mouse button in Windows does, so that the wheel is about it. Never opens or marks anything.
    /// </summary>
    internal void Mean(Hand hand) {
      if (hand?.Touching is not { } thing) return;
      if (!InRoom) {
        if (thing is not INamed || thing is not IDropTarget { DropFolder: { } folder } || Ng.Hub == null || Paths.Same(Ng.Hub.Meant?.Path, folder)) return;
        thing.Release(hand, true);
      } else {
        if (Ng.Rooms is not Rooms rooms || rooms.Under(hand) is not { } entry) return;
        if (Ng.Selection.Has(entry.Path)) Take(null);
        else {
          // Pointing out marks while selecting, and a second time shortly after the first opens.
          if (!rooms.SelectMode && !rooms.IsPointed(entry.Path)) rooms.Point(entry, null);
          if (rooms.SelectMode || Ng.Selection.Count > 0) Take(entry);
        }
      }
      Look();
    }

    // --- What others changed ---

    void RoomChanged() {
      LeaveHidden();
      FindPointed();
      WatchWish();
      Touch();
    }

    void SelectionChanged() {
      var count = Ng.Selection.Count;
      // Marking means the marked. What only lost marks in the meantime, as after copying, does not change what the user means.
      if (aside != null && (count > marked || Ng.Selection.Has(aside.Path) || Ng.Rooms is { SelectMode: true } || !Paths.Same(Paths.Parent(aside.Path), Ng.Selection.Here))) Take(null);
      (marked, markedFrame) = (count, Time.frameCount);
      Touch();
    }

    void StoreChanged() {
      LeaveHidden();
      Touch();
    }

    void FindPointed() {
      if (Ng.Rooms is not Rooms rooms || rooms.Path == "" || rooms.Listing is not { } listing || rooms.Gallery is not { } gallery) {
        Take(null);
        (pointed, pointedIn) = (null, "");
        return;
      }
      Entry Now(string path) => path != null && gallery.Find(path, out var sector, out var slot) ? sector.Items[slot] : null;
      var (from, came) = (pointedIn, !Paths.Same(pointedIn, rooms.Path));
      var changed = came || !(pointed != null && rooms.IsPointed(pointed));
      if (changed) {
        var now = listing.Folders.Concat(listing.Files).FirstOrDefault(entry => rooms.IsPointed(entry.Path))?.Path;
        changed = came || now != pointed;
        (pointed, pointedIn) = (now, rooms.Path);
      } else if (markedFrame != Time.frameCount) {
        // The same once more: the ring did not change, but the user means it again.
        foreach (var hand in new[] { Ng.Rig.Left, Ng.Rig.Right }) changed |= (hand.Down(HandButton.Trigger) || hand.Up(HandButton.Trigger)) && rooms.Under(hand) is { } entry && rooms.IsPointed(entry.Path);
      }
      if (!changed) {
        if (aside != null) Take(Now(aside.Path));
        return;
      }
      // The crate the user just came out of shines, but what they marked here before is still what they had in mind.
      var left = came && pointed != null && (Paths.Same(from, pointed) || Paths.IsInside(from, pointed));
      Take(left || Ng.Selection.Count == 0 || Ng.Selection.Has(pointed) ? null : Now(pointed));
    }

    /// <summary>What was marked and is hidden now must not be copied or deleted along with the rest.</summary>
    static void LeaveHidden() {
      if (Ng.Settings.ShowHidden || Ng.Selection.Count == 0) return;
      var hidden = Ng.Selection.Items.Where(entry => entry.Hidden).Select(entry => entry.Path).ToArray();
      if (hidden.Length == 0) return;
      Ng.Selection.RemoveRange(hidden);
      Ng.Dialogs?.Notice(hidden.Length == 1 ? L.T("1 versteckter Eintrag ist nicht mehr markiert.", "1 hidden entry is no longer marked.")
        : L.T($"{Format.Number(hidden.Length)} versteckte Einträge sind nicht mehr markiert.", $"{Format.Number(hidden.Length)} hidden entries are no longer marked."));
    }

    // --- What jobs did ---

    readonly HashSet<int> heard = new HashSet<int>();
    readonly List<(Job Job, string Room, IReadOnlyList<Entry> Meant)> making = new List<(Job, string, IReadOnlyList<Entry>)>();
    (string Room, IReadOnlyList<Entry> Meant) packing;

    void JobsChanged() => Main.Post(() => {
      if (Main.Ending) return;
      stale = undoStale = true;
      foreach (var job in Ng.Jobs.Recent) {
        if (!job.Finished || !heard.Add(job.Id)) continue;
        // Done with them. Otherwise they would be meant again on the way back, or where they went, as marks follow what is moved.
        if (job.Kind == JobKind.Move) Ng.Selection.RemoveRange(job.Moved.SelectMany(move => new[] { move.From, move.To }));
        if (job.State != JobState.Done) continue;
        if (job.Kind == JobKind.Copy || job.Kind == JobKind.Move) Ng.Selection.RemoveRange(job.Sources);
        if (job.Results.Count == 0) continue;
        var made = making.Find(one => one.Job == job);
        if (made.Job != null) Made(job, made.Room, made.Meant);
        else if (job.Kind == JobKind.Zip && packing.Room != null && Paths.Same(Paths.Parent(job.Results[0]), packing.Room)) Made(job, packing.Room, packing.Meant);
      }
      making.RemoveAll(one => one.Job.Finished);
    });

    /// <summary>Shows what a job made, if the user is still there. It is meant then, unless they turned to something else in the meantime.</summary>
    void Made(Job job, string room, IReadOnlyList<Entry> before) {
      var path = job.Results[0];
      if (Ng.Rooms == null || !Paths.Same(Ng.Rooms.Path, room)) return;
      Look();
      if (Alike(Meant, before) || job.Kind == JobKind.Rename) Ng.Rooms.PointOut(path);
      hud.ShowWay(path);
    }

    void MakeOut(Job job, string room) => making.Add((job, room, Meant));
  }
}
