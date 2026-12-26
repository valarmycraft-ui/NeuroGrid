using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Where everything in a room stands, in metres. The user arrives at the origin and looks along +z. What there is stands around them in a circle,
  /// all of it turned to them, and is read clockwise and from top to bottom like a page: a small room is one circle of crates and shelves. With more
  /// in it the crates form the circle and leave an aisle, behind which the shelves stand in a circle of their own, or along both walls of the hall.
  /// Immutable.
  /// </summary>
  public sealed class RoomPlan {
    /// <summary>Half the width of the aisle nothing stands in, and of what the hall leaves free for the rows beside it.</summary>
    public const float Aisle = 1.25f, Side = 3.55f;
    /// <summary>Behind the user is the way they came from.</summary>
    public const float Entrance = -2.3f;
    /// <summary>More shelves than this never stand in a room together.</summary>
    public const int MostShelves = 32;

    enum Form { Circle, Apse, Walls }

    /// <summary>What a shelf has to hold. `Title` is how wide its head has to be.</summary>
    public readonly struct Wish {
      public readonly string Id;
      public readonly int Files;
      public readonly float Title;
      public Wish(string id, int files, float title) => (Id, Files, Title) = (id, files, title);
    }

    // The circles: how far the fronts of the shelves are from the middle, and the middles of the crates in the front and upper row.
    const float ShelfFront = 2.1f, FirstMiddle = 0.35f, ShelfGap = 0.05f, GroupGap = 0.4f;
    /// <summary>A straight shelf with large cards that is wider than this is too far away at its ends to be read from the middle of a circle. Others may be half as wide again.</summary>
    const float Flat = 2.1f;
    const float WideAngle = 200, ApseAngle = 236, WallTurn = 20, LongestWall = 9.9f;
    const float LargeCrate = 0.62f, SmallCrate = 0.5f, CrateGap = 0.12f;
    /// <summary>Up to so many crates in a circle with shelves, and the angle at which crates begin beside an aisle.</summary>
    const int MostBeside = 12;
    const float AisleAngle = 32.5f;

    public readonly bool Seated;
    /// <summary>Where the shelves begin if they stand apart from the crates, otherwise 0, and where the room ends.</summary>
    public readonly float ShelvesStart, End;
    public readonly CardSize Size;
    /// <summary>For every crate that has a place here: its pose, and the size of all of them.</summary>
    readonly Pose[] crates;
    readonly float crateSize;
    /// <summary>The upper row stands behind the front one.</summary>
    readonly bool twoRows;
    readonly Vector3 crateMiddle, shelfMiddle;
    readonly float crateReach;
    readonly Form form;
    readonly Pose[] shelves;
    readonly RoomShelf[] grids;
    readonly Dictionary<string, int> columns = new Dictionary<string, int>();

    /// <summary>
    /// `crates`: how many stand here; `room`: for how many there has to be space, so that nothing moves when another set comes. `many`: the shelves are
    /// one section of several, which all look alike. `before`: what this room looked like until now. Shelves never become narrower and nothing
    /// changes its form without need while the user is in it, so that things keep their places.
    /// </summary>
    public RoomPlan(int crates, int room, IReadOnlyList<Wish> wishes, bool compact, bool many, bool seated, RoomPlan before = null) {
      Seated = seated;
      if (before != null) foreach (var pair in before.columns) columns[pair.Key] = pair.Value;
      Size = compact ? CardSize.Compact : many ? CardSize.Small : CardSize.Large;
      if (before != null && before.Size > Size) Size = before.Size;
      form = many ? Form.Walls : Form.Circle;
      if (before != null && before.form > form) form = before.form;
      room = Mathf.Max(room, crates);

      // Crates: large ones in one row, or smaller ones in two.
      float crateAngle = 0;
      int perRow = 0;
      if (room > 0) {
        var beside = wishes.Count > 0;
        if (beside && room > MostBeside && form == Form.Circle) form = Form.Apse;
        twoRows = before is { twoRows: true } || room > (beside ? 4 : 7);
        crateSize = twoRows ? SmallCrate : LargeCrate;
        perRow = twoRows ? (room + 1) / 2 : room;
      }

      // The largest cards with which everything still fits, first into one circle, then into one of their own, then along the walls.
      var last = compact ? CardSize.Compact : CardSize.Small;
      if (wishes.Count > 0 && form != Form.Walls) {
        for (; form < Form.Walls; form++) {
          var start = Size;
          var found = false;
          for (; !found && Size <= last; Size++) {
            var free = form == Form.Apse ? ApseAngle : WideAngle - (room > 0 ? CircleAngle(perRow) + Angle(GroupGap, ShelfFront) : 0);
            if (AngleOf(wishes) <= free && (Size == last || Widest(wishes) <= (Size == CardSize.Large ? Flat : 1.5f * Flat))) {
              found = true;
              break;
            }
          }
          if (found) break;
          // The apse is only for shelves behind crates.
          Size = start;
          if (form == Form.Circle && room == 0) form = Form.Apse;
        }
      }
      if (form == Form.Walls && !many) while (Size < last && LengthOf(wishes) > 2 * LongestWall * 0.8f) Size++;
      if (form == Form.Walls && !compact && Size == CardSize.Large) Size = CardSize.Medium;

      // --- Crates ---
      crateReach = form == Form.Circle || wishes.Count == 0 ? 2.45f : 2.95f;
      crateMiddle = new Vector3(0, 0, crateReach < 2.9f ? FirstMiddle : 0.9f);
      var step = Angle(crateSize + CrateGap, crateReach - crateSize * 0.4f);
      var total = 0f;
      var list = new List<Pose>();
      if (room > 0) {
        if (crateReach < 2.9f) {
          crateAngle = perRow * step;
          total = crateAngle + (wishes.Count > 0 ? Angle(GroupGap, ShelfFront) + AngleOf(wishes) : 0);
          AddArc(-total / 2, perRow, crates);
        } else {
          // The left half and then the right one, each with both rows.
          int left = (crates + 1) / 2, places = (room + 1) / 2, row = twoRows ? (places + 1) / 2 : places;
          AddArc(-AisleAngle - row * step, row, left);
          AddArc(AisleAngle, row, crates - left);
        }
      } else total = AngleOf(wishes);
      this.crates = list.ToArray();

      void AddArc(float from, int row, int count) {
        // Upper row first, as one reads.
        var above = twoRows ? Mathf.Min(row, (count + 1) / 2) : 0;
        for (var i = 0; i < count; i++) {
          var behind = twoRows && i < above;
          var angle = from + ((behind || !twoRows ? i : i - above) + 0.5f) * step;
          list.Add(On(crateMiddle, angle, crateReach + (behind ? 0.42f : 0), CrateFloor(behind)));
        }
      }

      // --- Shelves ---
      shelves = new Pose[wishes.Count];
      grids = new RoomShelf[wishes.Count];
      for (var i = 0; i < grids.Length; i++) {
        var count = columns[wishes[i].Id] = ColumnsOf(wishes[i]);
        grids[i] = new RoomShelf(Size, wishes[i].Files, count, wishes[i].Title, seated);
      }
      var cratesEnd = room == 0 ? 0 : crateReach < 2.9f ? crateMiddle.z + crateReach + 0.7f : 4.15f;
      var end = Mathf.Max(cratesEnd, 3.4f);

      if (form != Form.Walls) {
        shelfMiddle = new Vector3(0, 0, FirstMiddle);
        var angle = -total / 2 + (room > 0 ? crateAngle + Angle(GroupGap, ShelfFront) : 0);
        if (form == Form.Apse && room > 0) {
          total = AngleOf(wishes);
          angle = -total / 2;
          // Its first and last shelves come towards the user, but not into the crates.
          shelfMiddle.z = cratesEnd + 0.5f + Mathf.Max(0.4f, -Mathf.Cos(total / 2 * Mathf.Deg2Rad) * ShelfFront);
          ShelvesStart = cratesEnd + 0.35f;
        }
        for (var i = 0; i < shelves.Length; i++) {
          var wide = Angle(grids[i].Width + ShelfGap, ShelfFront);
          shelves[i] = On(shelfMiddle, angle + wide / 2, ShelfFront + RoomShelf.Depth / 2, 0);
          angle += wide;
        }
        if (shelves.Length > 0) end = Mathf.Max(end, shelfMiddle.z + ShelfFront + 0.6f);
      } else {
        // Without crates there has to be some space for the overview before the first one.
        ShelvesStart = room == 0 ? 2.1f : cratesEnd + 0.35f;
        // Up the left wall and back along the right one. Both as long as each other.
        var half = LengthOf(wishes) / 2;
        var from = 0;
        for (var length = 0f; from < shelves.Length && length + Advance(grids[from].Width) / 2 < half; from++) length += Advance(grids[from].Width);
        var z = ShelvesStart;
        for (var i = 0; i < from; i++) z = Along(i, true, z);
        end = Mathf.Max(end, z);
        z = ShelvesStart;
        for (var i = shelves.Length - 1; i >= from; i--) z = Along(i, false, z);
        end = Mathf.Max(end, z) + 0.7f;
      }
      End = Mathf.Max(end, before?.End ?? 0);

      float Along(int i, bool left, float z) {
        var wide = grids[i].Width;
        var turn = WallTurn * Mathf.Deg2Rad;
        // Turned a little to the entrance. The corner that comes closest to the aisle stays beside it.
        var x = Aisle + 0.08f + wide / 2 * Mathf.Sin(turn) + RoomShelf.Depth / 2 * Mathf.Cos(turn);
        shelves[i] = new Pose(new Vector3(left ? -x : x, 0, z + Advance(wide) / 2), Quaternion.Euler(0, left ? WallTurn - 90 : 90 - WallTurn, 0));
        return z + Advance(wide);
      }
    }

    static float Advance(float wide) => wide * Mathf.Cos(WallTurn * Mathf.Deg2Rad) + RoomShelf.Depth * Mathf.Sin(WallTurn * Mathf.Deg2Rad) + 0.04f;
    /// <summary>The angle something with this width takes up at a distance.</summary>
    static float Angle(float wide, float away) => 2 * Mathf.Atan2(wide / 2, away) * Mathf.Rad2Deg;
    static float CircleAngle(int perRow, float size) => perRow * Angle(size + CrateGap, 2.45f - size * 0.4f);
    float CircleAngle(int perRow) => CircleAngle(perRow, crateSize);

    /// <summary>On a circle, turned to its middle. Fronts look along -z.</summary>
    static Pose On(Vector3 middle, float angle, float away, float height) {
      var turn = Quaternion.Euler(0, angle, 0);
      return new Pose(middle + turn * new Vector3(0, height, away), turn);
    }

    int ColumnsOf(in Wish wish) {
      var needed = RoomShelf.ColumnsFor(Size, wish.Files);
      return columns.TryGetValue(wish.Id, out var had) && had > needed && had <= needed + 1 ? had : needed;
    }
    float WidthOf(in Wish wish) => RoomShelf.WidthFor(Size, ColumnsOf(wish), wish.Title);
    float AngleOf(IReadOnlyList<Wish> wishes) {
      var sum = 0f;
      foreach (var wish in wishes) sum += Angle(WidthOf(wish) + ShelfGap, ShelfFront);
      return sum;
    }
    float Widest(IReadOnlyList<Wish> wishes) {
      var most = 0f;
      foreach (var wish in wishes) most = Mathf.Max(most, WidthOf(wish));
      return most;
    }
    float LengthOf(IReadOnlyList<Wish> wishes) {
      var sum = 0f;
      foreach (var wish in wishes) sum += Advance(WidthOf(wish));
      return sum;
    }

    /// <summary>Whether these shelves can stand in a room together at all. Otherwise they come in sections. `already`: they do, so a few more do no harm.</summary>
    public static bool Fits(IReadOnlyList<Wish> wishes, bool compact, bool already) {
      if (wishes.Count > MostShelves) return false;
      var sum = 0f;
      var size = compact ? CardSize.Compact : CardSize.Small;
      foreach (var wish in wishes) sum += Advance(RoomShelf.WidthFor(size, RoomShelf.ColumnsFor(size, wish.Files), wish.Title));
      return sum <= 2 * LongestWall * (already ? 1.15f : 1);
    }

    /// <summary>The bottom of the front row and of the row behind it.</summary>
    public float CrateFloor(bool behind) => behind ? Seated ? 0.8f : 1.04f : !twoRows ? Seated ? 0.45f : 0.72f : Seated ? 0.24f : 0.44f;

    /// <summary>What each crate stands on, as the middle of its foot and its size.</summary>
    public IEnumerable<(Pose Foot, Vector3 Size)> Pedestals {
      get {
        foreach (var crate in crates) yield return (new Pose(new Vector3(crate.position.x, 0, crate.position.z), crate.rotation), new Vector3(crateSize + 0.05f, crate.position.y, crateSize * CrateShape.Depth + 0.05f));
      }
    }
    public CrateSpot Crate(int index, Entry entry) => new CrateSpot(entry, crates[index], crateSize);

    /// <summary>Above the crates, or their left half, for the plate that names them. High enough for what is told about a crate a hand points at.</summary>
    public Pose CrateHead {
      get {
        var last = crateReach < 2.9f ? crates.Length - 1 : 0;
        // The first one is always there. In a circle the plate stands above their middle.
        var angle = crates.Length == 0 ? 0 : crateReach < 2.9f ? MiddleAngle(last) : -66;
        return On(crateMiddle, angle, crateReach + 0.25f, CrateFloor(twoRows) + crateSize * CrateShape.High + (Seated ? 0.32f : 0.38f));
      }
    }
    float MiddleAngle(int last) {
      float least = 999, most = -999;
      foreach (var crate in crates) {
        var way = crate.position - crateMiddle;
        var angle = Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;
        (least, most) = (Mathf.Min(least, angle), Mathf.Max(most, angle));
      }
      return (least + most) / 2;
    }

    /// <summary>The foot of a shelf, and how it is divided.</summary>
    public Pose Shelf(int index) => shelves[index];
    public RoomShelf Grid(int index) => grids[index];
    /// <summary>The shelves stand apart from where the user arrives, so that part needs a sign of its own.</summary>
    public bool Apart => form != Form.Circle && shelves.Length > 0;
    public bool InCrates(Vector3 at) => crates.Length > 0 && (at - crateMiddle).sqrMagnitude < crateReach * crateReach;

    /// <summary>The light on the ground: circles with their middle and radius.</summary>
    public IEnumerable<(Vector3 Middle, float Radius)> Circles {
      get {
        if (crates.Length > 0 || form == Form.Circle) yield return (crates.Length > 0 ? crateMiddle : shelfMiddle, crateReach > 2.9f && crates.Length > 0 ? 2.5f : 1.95f);
        if (form == Form.Apse) yield return (shelfMiddle, 1.95f);
      }
    }

    /// <summary>Where lines on the ground tell where the aisle is: from where to where.</summary>
    public IEnumerable<(float From, float To)> Lines {
      get {
        var from = Entrance + 1.2f;
        foreach (var (middle, radius) in Circles) {
          var half = Mathf.Sqrt(radius * radius - (Aisle + 0.08f) * (Aisle + 0.08f));
          if (middle.z - half > from) yield return (from, middle.z - half);
          from = middle.z + half;
        }
        if (form == Form.Walls) yield return (from, End);
      }
    }

    /// <summary>Where to stand to have a shelf before oneself.</summary>
    public (Vector3 At, float Yaw) BeforeShelf(int index) {
      var shelf = Shelf(index);
      return Before(shelf.position, shelf.position - shelf.forward * (grids[index].Size <= CardSize.Medium ? 1.7f : 1.5f));
    }

    /// <summary>Where to stand to have a crate before oneself that may have been moved.</summary>
    public (Vector3 At, float Yaw) BeforeCrate(Vector3 crate) {
      crate.y = 0;
      var way = crateMiddle - crate;
      // Around the middle of its circle everything can be seen from the middle. Elsewhere it is looked at from the aisle.
      return Before(crate, way.magnitude < 4 ? crate + way.normalized * 1.75f : new Vector3(Mathf.Sign(-crate.x) * 0.35f, 0, crate.z - 1.15f));
    }

    (Vector3, float) Before(Vector3 thing, Vector3 at) {
      if (!Free(at)) at = new Vector3(Mathf.Clamp(at.x, 0.15f - Aisle, Aisle - 0.15f), 0, Mathf.Clamp(at.z, Entrance + 1, End - 0.6f));
      var way = thing - at;
      return (at, Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg);
    }

    /// <summary>The ground nothing stands on.</summary>
    public bool Free(Vector3 at) {
      at.y = 0;
      var closed = shelves.Length > 0 && form == Form.Circle || shelves.Length == 0 && crates.Length > 0;
      // The far end of a circle is closed, the aisle leads into it but not through it.
      var far = form == Form.Walls ? End - 0.4f : closed ? FirstMiddle : form == Form.Apse && shelves.Length > 0 ? shelfMiddle.z : End - 0.4f;
      if (Mathf.Abs(at.x) <= Aisle && at.z >= Entrance + 0.8f && at.z <= far) return true;
      foreach (var (middle, radius) in Circles) if ((at - middle).sqrMagnitude < (radius - 0.3f) * (radius - 0.3f)) return true;
      return false;
    }
  }
}
