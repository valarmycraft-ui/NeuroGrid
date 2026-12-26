using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// The action wheel. The primary button opens it before the hand. Push the stick or point at a segment, then let the button go or pull the trigger.
  /// A short press leaves it open, letting go in the middle after a long one closes it. Nothing is ever chosen before the user did something, and what is grave asks again.
  /// </summary>
  public sealed class Wheel : IDisposable {
    public const int Most = 8;
    const float Far = 0.62f, FarDesktop = 0.95f, FromGaze = 16, TapSeconds = 0.3f, HoldSeconds = 0.6f, Push = 0.55f, AimDegrees = 1.2f, LostSeconds = 0.8f, AsideDegrees = 65, TopDegrees = 10, LowerDegrees = 5.5f;

    readonly Commands commands;
    readonly Board board = new Board((string)null, WheelDial.Size, 0, false, true) { Level = 15, Movable = false };
    readonly WheelDial dial;
    readonly Shield shield;
    readonly List<WheelItem> items = new List<WheelItem>();
    Hand hand;
    /// <summary>The button that opened it is still down, and letting it go chooses.</summary>
    bool holding, aimed;
    Func<bool> held;
    float since, lost;
    Vector3 firstAim;
    string room;
    /// <summary>What it was opened for. If that changes under the hand, nothing must be chosen before the user has seen it.</summary>
    IReadOnlyList<Entry> meant;
    int felt = -1;

    public bool Shown => board.Shown;

    public Wheel(Commands commands) {
      this.commands = commands;
      dial = board.Body.Add(new WheelDial(Pick));
      shield = new Shield(this);
      Simulation.Report("wheel", () => !Shown ? null : new Newtonsoft.Json.Linq.JObject { ["about"] = dial.Subject, ["chosen"] = dial.Chosen < 0 ? null : items[dial.Chosen].Text, ["holding"] = holding });
    }

    public void Dispose() {
      Close();
      board.Dispose();
    }

    // --- What is on it ---

    WheelItem Do(string id) => new WheelItem { Command = commands[id] };
    void Turn(string title, string titleEnglish, Icon icon, Action page) => items.Add(new WheelItem { Words = () => L.T(title, titleEnglish), Icon = icon, Turn = page });
    void Put(params string[] ids) {
      foreach (var id in ids) items.Add(Do(id));
    }

    void Back(string title, string titleEnglish, Action page) => Turn(title, titleEnglish, Icon.Left, page);

    /// <summary>What there is most use for at the moment. The same things always stand in the same direction, and "delete" below left, where the thumb goes the least.</summary>
    void First() {
      items.Clear();
      meant = commands.Meant;
      var one = commands.One;
      if (commands.Path.Length == 0) {
        Put("open", "favorite", "search", "recycler", "settings", "quit", "goto", "menu");
        dial.Set(items, one != null ? one.Name : "Matrix Hub");
      } else if (one != null) {
        Put("open", "copy", "move", one.IsFolder ? "miniature" : "windows", one.IsFolder && Ng.Bag.Count > 0 ? "placeInto" : "inspect", "trash");
        if (Beside) {
          var count = Format.Number(Ng.Selection.Count);
          Turn($"{count} markiert …", $"{count} marked …", Icon.Select, () => {
            commands.UseMarked();
            First();
          });
        } else Put("rename");
        Turn("Mehr …", "More …", Icon.More, More);
        dial.Set(items, one.Name);
      } else if (commands.Meant.Count > 0) {
        Put("copy", "move", "pack", "selectMode", "selectNone", "trash");
        Turn("Raum …", "Room …", Icon.Home, Room);
        Put("menu");
        dial.Set(items, HudBoard.Counted(commands.Folders, commands.Files) + L.T(" markiert", " marked"));
      } else Room();
    }

    /// <summary>Something else is marked than what the wheel is about.</summary>
    bool Beside => Ng.Selection.Count > 0 && !commands.MeansMarked;

    void More() {
      if (commands.One is not { } one) {
        First();
        return;
      }
      items.Clear();
      Put("mark", "favorite", "pack");
      if (one.IsFolder) Turn("Ansicht …", "View …", Icon.Sort, () => Arrange("crate"));
      else Put("unpack");
      Put(one.IsFolder && Ng.Bag.Count > 0 ? "inspect" : "selectMode", Beside ? "rename" : "menu");
      Turn("Raum …", "Room …", Icon.Home, Room);
      Back("Aktionen", "Actions", First);
      dial.Set(items, one.Name);
    }

    static string Here(string path) => path.Length > 0 ? L.T("Raum: ", "Room: ") + Paths.Name(path) : "Matrix Hub";

    void Room() {
      items.Clear();
      Put("up", "back", "search", "place", "newFolder", "selectMode");
      Turn("Ansicht …", "View …", Icon.Sort, () => Arrange(""));
      Put("menu");
      dial.Set(items, Here(commands.Path));
    }

    /// <summary>How the room looks inside, or with "crate" the crate that is meant.</summary>
    void Arrange(string what) {
      var crate = what.Length > 0;
      items.Clear();
      Turn("Sortieren …", "Sort …", Icon.Sort, () => Order(what, "sort", Enum.GetNames(typeof(SortBy))));
      Turn("Gruppieren …", "Group …", Icon.Group, () => Order(what, "group", Enum.GetNames(typeof(GroupBy))));
      Put(what + "descending", what + "compact");
      if (crate) Put("resetCrate");
      else Put("overview", "atlas", "resetRoom");
      if (crate) Back("Mehr", "More", More);
      else Back("Raum", "Room", Room);
      dial.Set(items, L.T("Ansicht: ", "View: ") + (crate ? commands.One?.Name : Paths.Name(commands.Path)));
    }

    void Order(string what, string how, string[] choices) {
      items.Clear();
      foreach (var choice in choices) Put(what + how + choice);
      Back("Ansicht", "View", () => Arrange(what));
      dial.Set(items, (how == "sort" ? L.T("Sortieren: ", "Sort: ") : L.T("Gruppieren: ", "Group: ")) + (what.Length > 0 ? commands.One?.Name : Paths.Name(commands.Path)));
    }

    // --- Open and close ---

    /// <summary>`held` tells whether what opened it is still down. Null if it was not a button.</summary>
    public void Open(Hand hand, Func<bool> held = null) {
      if (Shown) Close();
      if (hand == null || Look.Eye == null) return;
      commands.Mean(hand);
      commands.Look();
      (this.hand, this.held, holding, aimed, since, lost, felt) = (hand, held, held != null, false, 0, 0, -1);
      firstAim = hand.Aim.forward;
      room = commands.Path;
      First();
      Place();
      board.Show(true);
      Ng.Pointing.Add(shield);
      hand.Buzz(0.3f, 0.02f);
      Ng.Sound?.Play(Cue.Ask, board.At.position);
    }

    public void Close() {
      if (!Shown) return;
      board.Show(false);
      Ng.Pointing?.Remove(shield);
      hand = null;
    }

    /// <summary>Before the hand, but never far from where the user looks.</summary>
    void Place() {
      var eye = Look.Eye;
      var desktop = Ng.Rig.Desktop;
      var far = desktop ? FarDesktop : Far;
      var goal = hand.Present ? hand.Aim.position + hand.Aim.forward * far : eye.position + eye.forward * far;
      var way = (goal - eye.position).normalized;
      var most = FromGaze;
      if (desktop) {
        // The whole wheel stays in the picture.
        var half = Mathf.Atan(WheelDial.Size / 2 / far) * Mathf.Rad2Deg;
        most = Mathf.Max(4, Ng.Rig.Camera.fieldOfView / 2 - half - 4);
      }
      way = Vector3.RotateTowards(eye.forward, way, most * Mathf.Deg2Rad, 0);
      board.At.SetParent(Ng.Rig.Room, true);
      board.Fit();
      if (!desktop) {
        // Its heading stays below the sign of the room, as far as the ray still starts in the middle of the wheel.
        var top = (Mathf.Asin(way.y) + Mathf.Atan((board.Height - WheelDial.Size / 2) / far)) * Mathf.Rad2Deg;
        way = Quaternion.AngleAxis(Mathf.Clamp(top - TopDegrees, 0, LowerDegrees), Vector3.Cross(Vector3.up, way)) * way;
      }
      var turn = Quaternion.LookRotation(way, desktop ? eye.up : Vector3.up);
      // The middle of the wheel, not of the board with its heading, is where the hand points.
      board.At.SetPositionAndRotation(eye.position + way * far + turn * Vector3.up * ((board.Height - WheelDial.Size) / 2), turn);
    }

    // --- Choosing ---

    public void Update(float dt) {
      if (!Shown) return;
      since += dt;
      lost = hand.Present ? 0 : lost + dt;
      var eye = Look.Eye;
      if (lost > LostSeconds || Ng.Rig.Fading || Ng.Dialogs is { Open: true } || !Paths.Same(room, commands.Path) || Vector3.Angle(eye.forward, board.At.position - eye.position) > AsideDegrees) {
        Close();
        return;
      }
      hand.StickTaken = true;
      if (Turned()) Refuse(-1);
      if (!aimed && Vector3.Angle(firstAim, hand.Aim.forward) > AimDegrees) aimed = true;
      var chosen = hand.Stick.magnitude > Push ? dial.Toward(hand.Stick) : aimed ? dial.Over : -1;
      if (chosen != felt) {
        felt = chosen;
        if (chosen >= 0) {
          hand.Buzz(0.15f, 0.012f);
          Ng.Sound?.Play(Cue.Hover, board.At.position);
        }
      }
      dial.Chosen = chosen;
      if (!holding || held()) return;
      holding = false;
      if (chosen >= 0) Pick(chosen);
      // A short press leaves it open for choosing in peace. Holding it and letting go in the middle means "never mind".
      else if (since > (aimed ? TapSeconds : HoldSeconds)) Close();
    }

    /// <summary>What is meant changed by itself, for example because a job ended. Then it begins anew and says what it is about now.</summary>
    bool Turned() {
      var now = commands.Meant;
      if (ReferenceEquals(meant, now)) return false;
      var same = meant.Count == now.Count;
      for (var i = 0; same && i < now.Count; i++) same = Paths.Same(meant[i].Path, now[i].Path);
      if (same) {
        // Only read again.
        meant = now;
        return false;
      }
      (firstAim, aimed, holding) = (hand.Aim.forward, false, false);
      First();
      return true;
    }

    void Refuse(int index) {
      dial.Chosen = index;
      dial.Refuse();
      hand.Buzz(0.5f, 0.08f);
      Ng.Sound?.Play(Cue.Error, board.At.position);
    }

    /// <summary>The button that opened it went down once more.</summary>
    public void Confirm() {
      if (dial.Chosen >= 0) Pick(dial.Chosen);
      else Close();
    }

    void Pick(int index) {
      if (!Shown) return;
      if (index < 0 || index >= items.Count) {
        Close();
        return;
      }
      commands.Look();
      if (Turned()) {
        Refuse(-1);
        return;
      }
      var item = items[index];
      if (item.Turn != null) {
        Ng.Sound?.Play(Cue.Key, board.At.position);
        (firstAim, aimed, holding) = (hand.Aim.forward, false, false);
        item.Turn();
        return;
      }
      if (!item.Possible) {
        Refuse(index);
        return;
      }
      hand.Buzz(0.45f, 0.03f);
      Ng.Sound?.Play(Cue.Key, board.At.position);
      Close();
      commands.Run(item.Command);
    }

    /// <summary>Lies behind the wheel and takes the trigger, so that choosing with the stick does not also press something in the world.</summary>
    sealed class Shield : Pointable {
      readonly Wheel wheel;
      public Shield(Wheel wheel) => this.wheel = wheel;
      public override int Layer => 14;

      public override bool Meets(Ray ray, out float distance) {
        distance = 3;
        return wheel.hand != null && (ray.origin - wheel.hand.Aim.position).sqrMagnitude < 0.0001f;
      }
      public override void Press(Hand hand, Vector3 at) => wheel.Confirm();
      public override bool Scroll(Hand hand, float amount) => true;
    }
  }
}
