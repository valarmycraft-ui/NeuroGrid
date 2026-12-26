using System;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>How long, high and deep crates are for a given width.</summary>
  public static class CrateShape {
    public const float High = 0.76f, Depth = 0.82f;
    public static Vector3 Closed(float width) => new Vector3(width, width * High, width * Depth);
    public static Vector3 Open(float width) => new Vector3(width, width * Miniature.Height, width * Miniature.Depth);

    /// <summary>From here on there is a world to be seen instead of a crate.</summary>
    const float Unfolds = 0.3f;
    /// <summary>How far that world has risen.</summary>
    public static float World(float open) => Mathf.InverseLerp(Unfolds, 1, open);

    /// <summary>A crate that is open from 0 to 1: its lid turns up and folds away while its walls sink around what rises in it.</summary>
    public static Box Draw(Pose at, float width, float open, float fill, Icon icon) {
      var size = Vector3.Lerp(Closed(width), Open(width), Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.12f, 0.9f, open)));
      var box = Box.Crate(at.position, at.rotation, size, open > Unfolds ? -1 : fill);
      box.Open = open < 0.55f ? Mathf.SmoothStep(0, 1, open / 0.55f) : 1 + Mathf.SmoothStep(0, 1, (open - 0.55f) / 0.4f);
      box.Icon = icon;
      return box;
    }
  }

  /// <summary>
  /// One folder in the room. It stands where the room wants it or where the user put it, follows the hands that hold it, and is either closed
  /// or open as a miniature. Which of these it becomes is decided by Stretch, everything else about the room by Crates.
  /// </summary>
  sealed class Crate : Pointable, IDropTarget, INamed {
    const float OpenSeconds = 0.5f, Settling = 9, FarFollow = 20, WideOpen = 1.2f;
    /// <summary>Who only lifted it a little puts it back to exactly where it was.</summary>
    const float Moved = 0.03f, Turned = 6;
    const float LeastWidth = 0.55f, MostWidth = 1.15f, Lowest = 0.05f, Highest = 1.75f, Farthest = 30;

    public Entry Entry { get; private set; }
    public readonly string Folder;
    public int Slot;
    /// <summary>Where the room wants it, and where it stands when nobody holds it.</summary>
    public Pose Home, Rest;
    /// <summary>Where it stood before it became a miniature.</summary>
    public Pose Before;
    public float Size;
    public readonly Stretch Stretch = new Stretch();
    public readonly Tag Name;
    public Miniature Miniature;
    public Tag Title;
    public MiniatureCross Cross;
    public CrateInsight Insight;
    /// <summary>The way in was asked for and is being prepared.</summary>
    public bool Entering;
    /// <summary>Stands with the user until they have arrived, relative to the floor under them.</summary>
    public Pose? Arriving;
    public float Shine;
    /// <summary>Noted by Crates: hands that would take it, how far away the user is, and what is written below its name.</summary>
    public bool NearLeft, NearRight;
    public float Away;
    public string Noted;
    int NoteLines => string.IsNullOrEmpty(Noted) ? 0 : Noted.IndexOf('\n') < 0 ? 1 : 2;
    /// <summary>A larger sign tells everything about it at the moment.</summary>
    public bool Told;
    const float NameSize = 0.11f, NoteSize = 0.9f;
    static readonly Quaternion NameLean = Quaternion.Euler(16, 0, 0);

    readonly Crates room;
    public Pose At { get; private set; }
    public float Width { get; private set; }
    /// <summary>0 closed, 1 a miniature.</summary>
    public float Open { get; private set; }
    public bool Settled { get; private set; }
    public bool IsOpen => Stretch.IsOpen;
    /// <summary>Not where the room would put it.</summary>
    public bool Placed => Rest != Home;

    // Hands. Where it is relative to them is noted in units of its width, so that it stays in them while it grows.
    Hand one, two;
    bool nearOne, nearTwo;
    Vector3 heldAt;
    Quaternion heldTurn;
    Pose lastFrame;
    Vector3 upOne, upTwo;
    float heldWidth, wide = 1;
    Pose taken;
    /// <summary>Since it was taken both hands have held it, and the hand that holds it has been away from the DataBag.</summary>
    bool pulled, away;
    /// <summary>Hands that point at it, and the one that drops something on it.</summary>
    int pointed;
    bool wanted;
    float openGoal;

    public bool Held => one != null;
    public bool HeldByTwo => two != null;
    /// <summary>One hand has brought it here closed, so it may go into the DataBag. Pulling it open, or moving it about beside the hips, means something else.</summary>
    public bool Brought => away && !pulled && !IsOpen && !Entering;
    /// <summary>Became what it is while both hands hold it.</summary>
    public bool Fresh => Stretch.Fresh;
    public Hand Hand => one;
    public bool Hovered => (pointed & 3) != 0;
    public bool Hinted => wanted;

    public Crate(Crates room, in CrateSpot spot, int slot) {
      (this.room, Slot, Folder) = (room, slot, spot.Entry.Path);
      Name = new Tag("", default) { Facing = false, Weight = 1.5f, Range = 16, NoteSize = NoteSize };
      Take(spot);
      (At, Width) = (Home, Look.Reduced ? Size : Size * 0.4f);
    }

    public override string ToString() => (IsOpen ? "Miniatur: " : "Kiste: ") + Entry.Name;

    /// <summary>What the room knows about it now. It keeps its state.</summary>
    public void Take(in CrateSpot spot) {
      var stayed = !Placed;
      (Entry, Home, Size) = (spot.Entry, spot.Home, spot.Size);
      if (stayed) Rest = Home;
      Name.Text = Entry.Name;
      Name.Size = Size * NameSize;
      Name.MaxWidth = Size * 1.02f;
      Wake();
    }

    /// <summary>It has somewhere to go, or something about it looks different.</summary>
    public void Wake() => Settled = false;

    // --- Where it is and what meets it ---

    /// <summary>The space it takes up, with what stands in it.</summary>
    Vector3 Space => Vector3.Lerp(CrateShape.Closed(Width), new Vector3(Width, Width * Miniature.Top, Width * Miniature.Depth), Open);

    public Vector3 Top => At.position + At.up * Space.y;
    public Vector3 Middle => At.position + At.up * (Space.y * 0.45f);

    public override bool Meets(Ray ray, out float distance) {
      var back = Quaternion.Inverse(At.rotation);
      var size = Space;
      var (from, way) = (back * (ray.origin - At.position) - new Vector3(0, size.y / 2, 0), back * ray.direction);
      distance = 0;
      var far = float.PositiveInfinity;
      for (var i = 0; i < 3; i++) {
        var half = size[i] / 2;
        if (Mathf.Abs(way[i]) < 1e-7f) {
          if (Mathf.Abs(from[i]) > half) return false;
          continue;
        }
        var (a, b) = ((-half - from[i]) / way[i], (half - from[i]) / way[i]);
        distance = Mathf.Max(distance, Mathf.Min(a, b));
        far = Mathf.Min(far, Mathf.Max(a, b));
      }
      return distance <= far;
    }

    public override float Distance(Vector3 hand) {
      var size = Space;
      var at = Quaternion.Inverse(At.rotation) * (hand - At.position) - new Vector3(0, size.y / 2, 0);
      var out_ = new Vector3(Mathf.Max(0, Mathf.Abs(at.x) - size.x / 2), Mathf.Max(0, Mathf.Abs(at.y) - size.y / 2), Mathf.Max(0, Mathf.Abs(at.z) - size.z / 2));
      return out_.magnitude;
    }

    public void Names(Action<string, Vector3> tell) => tell(Entry.Name, Middle);

    // --- Pointing ---

    static int Bit(Hand hand) => hand.Left ? 1 : 2;

    public override void Hover(Hand hand, Vector3 at) {
      if ((pointed & Bit(hand)) != 0) return;
      pointed |= Bit(hand);
      Ng.Sound?.Play(Cue.Hover, at);
      room.Noticed(this);
    }

    public override void Leave(Hand hand) {
      pointed &= ~Bit(hand);
      room.Noticed(this);
    }

    public override void Press(Hand hand, Vector3 at) => room.Press(this, hand);

    // --- Something is dropped on it ---

    public string DropFolder => Held || Entering || Insight?.Trouble != null ? null : Folder;
    public void DropHint(bool over) {
      if (wanted == over) return;
      wanted = over;
      room.Noticed(this);
    }

    // --- Holding ---

    public override bool Grab(Hand hand, bool near) {
      if (two != null || hand == one) return false;
      if (one == null) {
        (one, nearOne) = (hand, near);
        (taken, pulled, away) = (At, false, false);
      } else {
        (two, nearTwo, pulled) = (hand, near, true);
        Stretch.Begin(Apart);
        wide = 1;
      }
      Arriving = null;
      Rebase();
      Wake();
      room.Taken(this);
      return true;
    }

    public override void Drop(Hand hand) {
      var both = two != null;
      if (hand == two) two = null;
      else if (hand == one) (one, nearOne, two) = (two, nearTwo, null);
      else return;
      if (both) {
        Stretch.End();
        heldWidth = Width;
      }
      if (one != null) Rebase();
      else Settle(hand);
      room.Dropped(this);
    }

    float Apart => Vector3.Distance(one.Grip.position, two.Grip.position);

    /// <summary>From now on it is where it is relative to the hands as they are now.</summary>
    void Rebase() {
      (heldWidth, come) = (Width, default);
      if (two != null) {
        var up = At.up;
        (upOne, upTwo) = (Quaternion.Inverse(one.Anchor.rotation) * up, Quaternion.Inverse(two.Anchor.rotation) * up);
        // A frame that cannot be told from the hands begins with the way the crate looks.
        lastFrame = new Pose(default, At.rotation);
      }
      var frame = lastFrame = Frame();
      var back = Quaternion.Inverse(frame.rotation);
      heldAt = back * (At.position - frame.position) / Width;
      heldTurn = back * At.rotation;
    }

    /// <summary>Where the hands are, as one place and direction. Hands at the crate itself may tilt it, but rays only turn it.</summary>
    Pose Frame() {
      if (two == null) {
        var turn = one.Anchor.rotation;
        return new Pose(one.Anchor.position, nearOne ? turn : Level(turn * Vector3.forward, lastFrame.rotation));
      }
      var (a, b) = (one.Anchor.position, two.Anchor.position);
      var middle = (a + b) / 2;
      var across = one.Left ? b - a : a - b;
      if (nearOne && nearTwo) {
        var up = one.Anchor.rotation * upOne + two.Anchor.rotation * upTwo;
        up -= Vector3.Project(up, across);
        if (across.magnitude < 0.03f || up.magnitude < 0.2f) return new Pose(middle, lastFrame.rotation);
        return new Pose(middle, Quaternion.LookRotation(Vector3.Cross(across, up), up));
      }
      across.y = 0;
      return new Pose(middle, across.magnitude < 0.06f ? lastFrame.rotation : Quaternion.LookRotation(Vector3.Cross(across, Vector3.up), Vector3.up));
    }

    /// <summary>The way towards the user and how much of it is done.</summary>
    Vector3 come;
    float comes;
    const float ComeSeconds = 0.6f;

    static Quaternion Level(Vector3 forward, Quaternion otherwise) {
      forward.y = 0;
      return forward.magnitude < 0.1f ? otherwise : Quaternion.LookRotation(forward, Vector3.up);
    }

    void Follow(float dt) {
      var width = Width;
      away |= Ng.BagView is not BagView bag || bag.IsAwayFrom(one);
      if (two != null) {
        switch (Stretch.Move(Apart, dt)) {
          case StretchGoal.Open:
            // Pulled open with rays, it comes close, as a small world far away tells nothing. The rays move it from there.
            if (!(nearOne && nearTwo) && room.Closer(this) is { } close) (come, comes) = (close - At.position, 0);
            room.Opened(this, true);
            break;
          case StretchGoal.Close: room.Closed(this, true); break;
          case StretchGoal.Enter: room.Enter(this); break;
        }
        // Once open it unfolds a little further than the hands are apart, as there is a whole world in it.
        wide = Mathf.Lerp(wide, IsOpen && heldWidth < LeastWidth * WideOpen ? WideOpen : 1, 1 - Mathf.Exp(-dt * 7));
        width = Mathf.Clamp(heldWidth * Stretch.Scale * wide, Size * 0.6f, 2);
      } else if (!IsOpen) width = Approach(Width, Size, dt);
      var frame = lastFrame = Frame();
      var to = new Pose(frame.position + frame.rotation * (heldAt * width), frame.rotation * heldTurn);
      comes = Look.Reduced ? 1 : Mathf.MoveTowards(comes, 1, dt / ComeSeconds);
      to.position += come * Mathf.SmoothStep(0, 1, comes);
      to.position.y = Mathf.Max(to.position.y, Lowest);
      if (!nearOne || two != null && !nearTwo) {
        // At the end of a long ray every tremble of the hand is large.
        var share = 1 - Mathf.Exp(-dt * FarFollow);
        to = new Pose(Vector3.Lerp(At.position, to.position, share), Quaternion.Slerp(At.rotation, to.rotation, share));
        width = Mathf.Lerp(Width, width, share);
      }
      (At, Width) = (to, width);
    }

    static float Approach(float from, float to, float dt) => Look.Reduced || Mathf.Abs(to - from) < 0.0005f ? to : Mathf.Lerp(from, to, 1 - Mathf.Exp(-dt * Settling));

    /// <summary>Both hands are gone. It stays where it was let go, upright.</summary>
    void Settle(Hand hand) {
      Wake();
      if (IsOpen) openWidth = Mathf.Clamp(Width, LeastWidth, MostWidth);
      if (room.Collect(this, hand)) return;
      if (Vector3.Distance(taken.position, At.position) < Moved && Quaternion.Angle(taken.rotation, At.rotation) < Turned) return;
      var at = At.position;
      var flat = Vector3.ClampMagnitude(new Vector3(at.x, 0, at.z), Farthest);
      Rest = new Pose(new Vector3(flat.x, Mathf.Clamp(at.y, Lowest, Highest), flat.z), Level(At.forward, Rest.rotation));
      room.Remember(this);
    }

    /// <summary>For ways without hands: opens it at a place, or closes it.</summary>
    public void Set(bool open, Pose rest) {
      Stretch.Set(open);
      Rest = rest;
      openWidth = 0;
      Wake();
    }

    /// <summary>At once, for what is remembered from an earlier visit.</summary>
    public void Jump(bool open, Pose rest) {
      Set(open, rest);
      (At, Width, Open) = (Rest, open ? OpenWidth : Width, open ? 1 : 0);
    }

    float openWidth, arrived;
    const float ArrivedSeconds = 0.9f;
    /// <summary>What the user made of it, within what is comfortable.</summary>
    float OpenWidth => openWidth > 0 ? openWidth : room.MiniatureWidth;

    // --- One frame ---

    /// <summary>Returns whether anything about it changed.</summary>
    public bool Update(float dt) {
      if (Settled) return false;
      if (Held) Follow(dt);
      else {
        if (Arriving is { } arriving) {
          var floor = Ng.Rig.Room;
          At = new Pose(floor.TransformPoint(arriving.position), floor.rotation * arriving.rotation);
          // Once it was seen there, it returns to its place.
          arrived = Ng.Rig.Fading ? 0 : arrived + dt;
          if (arrived < ArrivedSeconds) return true;
          Arriving = null;
        }
        var share = Look.Reduced ? 1 : 1 - Mathf.Exp(-dt * Settling);
        At = new Pose(Vector3.Lerp(At.position, Rest.position, share), Quaternion.Slerp(At.rotation, Rest.rotation, share));
        if (Vector3.Distance(At.position, Rest.position) < 0.0008f && Quaternion.Angle(At.rotation, Rest.rotation) < 0.05f) At = Rest;
        Width = Approach(Width, IsOpen ? OpenWidth : Size, dt);
      }
      // While it is pulled or pressed it already shows what will become of it.
      var peek = Stretch.Goal == StretchGoal.Open ? Stretch.Progress * 0.22f : 0;
      openGoal = !IsOpen ? peek : Stretch.Goal == StretchGoal.Close ? 1 - Stretch.Progress * 0.4f : 1;
      Open = Look.Reduced ? openGoal : Mathf.MoveTowards(Open, openGoal, dt / OpenSeconds);
      Shine = Mathf.Max(0, Shine - dt / 2.2f);
      Settled = !Held && Arriving == null && At == Rest && Open == openGoal && Shine == 0 && Width == (IsOpen ? OpenWidth : Size);
      return true;
    }

    public Box Draw(Mark marks, float fill, Icon icon) {
      var box = CrateShape.Draw(At, Width, Open, fill, icon);
      box.Marks = marks;
      box.Glow = Mathf.Max(Mathf.SmoothStep(0, 1, Shine) * 1.6f, wanted ? 1 : 0) + (Held ? 0.35f : 0);
      return box;
    }

    /// <summary>Puts letters and miniature where the crate is now.</summary>
    public void Dress() {
      var closed = CrateShape.Closed(Width);
      // A small sign that leans back a little on the front edge of the lid. On the front itself the crates before it would cover it, and farther
      // back the edge would hide its lower line from eyes that are hardly higher than the crate.
      Name.Shown = Open < 0.04f && !Told;
      Name.Turn = At.rotation * NameLean;
      Name.At = At.position + At.rotation * (new Vector3(0, closed.y + 0.014f, -closed.z / 2 - 0.02f) + NameLean * new Vector3(0, Size * NameSize * (0.725f + 0.61f * NoteSize * NoteLines), 0));
      if (Miniature == null) return;
      Miniature.Place(At, Width, CrateShape.World(Open), !HeldByTwo && Open == openGoal);
      Miniature.Call = Entering ? 1 : Stretch.Goal == StretchGoal.Enter ? Stretch.Progress : 0;
      Title.At = Top + Vector3.up * 0.09f;
      Cross.Put(IsOpen && Open == openGoal && !Held, At.position + At.rotation * new Vector3(Width * 0.5f - 0.04f, Width * Miniature.Height + 0.03f, -Width * Miniature.Depth * 0.5f));
    }

    public void Dispose() {
      Ng.Pointing?.Remove(this);
      Name.Dispose();
      Title?.Dispose();
      Cross?.Dispose();
      Miniature?.Dispose();
    }
  }
}
