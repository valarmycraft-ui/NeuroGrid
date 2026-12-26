using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// The way from one room to the next. The next one is prepared in the background while the present one stays as it is and can be used. Only
  /// the latest wish counts, and nobody is taken anywhere before everything is ready there.
  /// </summary>
  sealed class RoomWay : IDisposable {
    /// <summary>A wish that takes longer than this gets a board that tells about it.</summary>
    const float PatientSeconds = 0.6f;
    /// <summary>A warp that never lets the user arrive must not keep them for ever.</summary>
    const float LongestWarp = 12;

    enum Kind { Visit, Back, Forward, Instead }

    sealed class Wish {
      public string Path, Focus;
      public Kind Kind;
      public Listing Listing;
      public Gallery Gallery;
      public View View;
      /// <summary>What to tell on arrival.</summary>
      public string Note;
      public float Waited;
      public readonly CancellationTokenSource Stop = new CancellationTokenSource();
    }

    /// <summary>For tests: every folder takes so many seconds longer.</summary>
    public static float Slow;

    readonly Rooms rooms;
    readonly FolderWatch watch;
    readonly Board board;
    readonly Progress progress;
    public readonly History History = new History();
    Wish wish, ready;
    Action arriving;
    float moving;

    public bool Busy => wish != null;
    public string Goal => wish?.Path;
    public bool CanBack => History.Previous != null;
    public bool CanForward => History.Next != null;

    public RoomWay(Rooms rooms, FolderWatch watch) {
      (this.rooms, this.watch) = (rooms, watch);
      board = new Board(() => L.T("Wird geöffnet …", "Opening …"), 0.46f, 0, false) { Icon = Icon.FolderOpen };
      var name = board.Body.Text(() => wish == null ? "" : RoomText.NameOf(wish.Path), Ui.Big);
      name.Lines = 2;
      progress = board.Body.Progress();
      progress.Value = -1;
      board.Body.Text(() => L.T("Du kannst hier solange weitermachen.", "You can go on here meanwhile."), Ui.Small, Look.Quiet);
      board.Body.Button(Icon.Cross, () => L.T("Abbrechen", "Cancel"), Cancel);
    }

    public void Dispose() {
      wish?.Stop.Cancel();
      board.Dispose();
    }

    // --- Wishes ---

    public void Enter(string folder, string focus) {
      try {
        folder = Paths.Normalize(folder);
      } catch (FileTrouble error) {
        Tell($"„{folder}“: {error.Message}", $"“{folder}”: {error.Message}");
        return;
      }
      if (focus != null) focus = Rooms.Plain(focus);
      if (Paths.Same(folder, rooms.Path)) {
        Cancel();
        if (focus != null) rooms.PointOut(focus);
        return;
      }
      if (wish != null && wish.Kind == Kind.Visit && Paths.Same(wish.Path, folder)) {
        wish.Focus = focus ?? wish.Focus;
        return;
      }
      Go(folder, focus, Kind.Visit);
    }

    public void Up() {
      var from = rooms.Path;
      if (from != "") Go(Paths.Parent(from) ?? "", from, Kind.Visit);
    }

    public void Back() {
      if (History.Previous is { } stop) Go(stop.Path, null, Kind.Back);
    }
    public void Forward() {
      if (History.Next is { } stop) Go(stop.Path, null, Kind.Forward);
    }
    public void Hub() {
      if (rooms.Path == "" && History.Current != null) Cancel();
      else Go("", null, Kind.Visit);
    }

    /// <summary>The folder the user is in is gone. They end up in the nearest one above that is still there.</summary>
    public void Lost(FileTrouble error) {
      var name = RoomText.NameOf(rooms.Path);
      Go(Paths.Parent(rooms.Path) ?? "", null, Kind.Instead, L.T($"„{name}“ gibt es nicht mehr.", $"“{name}” no longer exists."));
    }

    public void Cancel() {
      if (wish == null) return;
      // Whoever has to leave cannot stay.
      if (wish.Kind == Kind.Instead) return;
      Forget();
      Watch();
      Ng.Sound?.Play(Cue.Deselect);
      rooms.Tell();
      // It may have changed or vanished while the user was about to leave.
      rooms.Refresh();
    }

    void Forget() {
      wish?.Stop.Cancel();
      (wish, ready) = (null, null);
      board.Show(false);
    }

    void Go(string path, string focus, Kind kind, string note = null) {
      Forget();
      wish = new Wish { Path = path, Focus = focus, Kind = kind, Note = note };
      if (path == "") ready = wish;
      else Prepare(wish);
      rooms.Tell();
    }

    async void Prepare(Wish mine) {
      try {
        // First watch, then read, so that nothing that happens in between is missed.
        await watch.Show(rooms.Seen().Prepend(mine.Path));
        if (Slow > 0) await Task.Delay((int)(Slow * 1000));
        var listing = await Disk.List(mine.Path, mine.Stop.Token);
        if (mine != wish) return;
        mine.View = Ng.Store.ViewOf(listing.Path);
        mine.Listing = listing;
        mine.Gallery = await Rooms.Order(listing, mine.View, Ng.Settings.ShowHidden);
        if (mine == wish) ready = mine;
      } catch (FileTrouble error) {
        if (mine == wish) Failed(mine, error);
      } catch (Exception error) {
        Debug.LogException(error);
        if (mine == wish) Failed(mine, new FileTrouble(Trouble.Other, error.Message, error));
      }
    }

    void Failed(Wish mine, FileTrouble error) {
      if (Main.Ending) return;
      if (mine.Kind == Kind.Instead) {
        // One further up. At the end there is always the hub.
        Go(Paths.Parent(mine.Path) ?? "", null, Kind.Instead, mine.Note);
        return;
      }
      Forget();
      Watch();
      if (error.Kind == Trouble.NotFound) History.Gone(new[] { mine.Path });
      if (error.Kind != Trouble.Cancelled) {
        Ng.Sound?.Play(Cue.Error);
        var name = RoomText.NameOf(mine.Path);
        Tell($"„{name}“ lässt sich nicht betreten: {error.Message}", $"“{name}” cannot be entered: {error.Message}");
      }
      rooms.Tell();
      rooms.Refresh();
    }

    static void Tell(string german, string english) {
      if (Ng.Dialogs != null) Ng.Dialogs.Notice(L.T(german, english), NoticeKind.Bad);
      else Debug.Log("Hinweis: " + L.T(german, english));
    }

    /// <summary>Watches what can be seen here, and where the user is about to go.</summary>
    public void Watch() => _ = watch.Show(wish == null || wish.Path == "" ? rooms.Seen() : rooms.Seen().Prepend(wish.Path));

    // --- Arriving ---

    public void Update(float dt) {
      if (arriving != null) {
        moving += dt;
        if (moving > LongestWarp) arriving();
      }
      if (wish != null && ready == null && arriving == null) {
        wish.Waited += dt;
        // From the hub there is no way back but this one, and it is the same board.
        if (wish.Waited > PatientSeconds && !board.Shown) board.Show(Spot.Front);
      }
      if (ready == null || arriving != null || Ng.Hub is { Warping: true }) return;
      var next = ready;
      ready = null;
      Depart(next);
    }

    void Depart(Wish next) {
      board.Show(false);
      var from = rooms.Path;
      moving = 0;
      var done = false;
      void Arrive() {
        if (done) return;
        done = true;
        arriving = null;
        Land(next);
      }
      arriving = Arrive;
      // At the start of the program there is nothing to leave.
      if (History.Current == null) {
        Arrive();
        return;
      }
      var stays = from != "" && next.Path != "" && Paths.Same(Paths.RootOf(from), Paths.RootOf(next.Path));
      if (stays) {
        Ng.Sound?.Play(Paths.IsInside(from, next.Path) ? Cue.Leave : Cue.Enter);
        Ng.Rig.Fade(Arrive);
      } else if (Ng.Hub == null) Ng.Rig.Fade(Arrive);
      else {
        try {
          Ng.Hub.Warp(from, next.Path, Arrive);
        } catch (Exception error) {
          Debug.LogException(error);
          Ng.Rig.Fade(Arrive);
        }
      }
    }

    void Land(Wish next) {
      if (History.Current is { } left) {
        var feet = Ng.Rig.Feet;
        left.Stood = rooms.Path == "" ? (Placement?)null : new Placement(feet.x, 0, feet.z, Ng.Rig.Yaw);
      }
      var path = next.Listing?.Path ?? "";
      var stop = next.Kind == Kind.Back ? History.Previous : next.Kind == Kind.Forward ? History.Next : null;
      // Folders may have been renamed on the way.
      if (stop != null && Paths.Same(stop.Path, path)) {
        if (next.Kind == Kind.Back) History.Back();
        else History.Forward();
      } else History.Visit(path, next.Kind == Kind.Instead);
      if (wish == next) wish = null;
      rooms.Arrive(path, next.Listing, next.Gallery, next.View, next.Focus, stop?.Stood);
      Watch();
      if (next.Note != null) {
        var place = path == "" ? "Matrix Hub" : RoomText.NameOf(path);
        Tell($"{next.Note} Du bist jetzt in „{place}“.", $"{next.Note} You are in “{place}” now.");
      }
    }
  }
}
