using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// The shelves of a room: all of its files, or those of one section if there are too many. Files are golden cards; larger ones are thicker and
  /// brighter, and pictures can be seen on them. Every shelf is only as wide as what is on it.
  /// When the order changes, cards glide to their new places while the user stays where they are.
  /// </summary>
  public sealed class Shelves : IDisposable {
    const float MoveSeconds = 0.45f, FrameThick = 0.006f, FrameGap = 0.008f, AboutNote = 0.78f;


    sealed class Card {
      public Entry Entry;
      public Module Module;
      public int Slot;
      public Vector3 From, To, Size;
      public Quaternion TurnFrom, TurnTo;
      public Icon Icon;
      public Color Tint;
      public float Glow;
      public bool New;
      public Tag Name;
      public bool CanBePicture, Pictured;
    }

    readonly Rooms rooms;
    readonly Boxes blocks = new Boxes(Make.Block, 128), glass = new Boxes(Make.Glass, 96), boxes = new Boxes(Make.Card, 400), frame = new Boxes(Make.Block, 4);
    readonly RoomPictures pictures;
    readonly List<Module> modules = new List<Module>();
    readonly List<Card> cards = new List<Card>();
    readonly Stack<Tag> spare = new Stack<Tag>();
    readonly Dictionary<string, Card> byPath = new Dictionary<string, Card>(Paths.Precise);
    readonly Tag[] about = new Tag[2];
    readonly int[] aboutCard = { -1, -1 };
    int framed = -1;
    int shown, headSigns;
    float moving = 1;
    string flashing;
    float flash;

    public Shelves(Rooms rooms) {
      this.rooms = rooms;
      for (var i = 0; i < RoomPlan.MostShelves; i++) modules.Add(new Module(this));
      pictures = new RoomPictures(this);
      for (var i = 0; i < 2; i++) about[i] = new Tag("", default) { Over = true, Size = 0.03f, MaxWidth = 0.95f, NoteSize = AboutNote, Weight = 100, Shown = false };
    }

    public void Dispose() {
      foreach (var module in modules) module.Dispose();
      foreach (var card in cards) card.Name.Dispose();
      foreach (var tag in spare) tag.Dispose();
      foreach (var tag in about) tag.Dispose();
      blocks.Dispose();
      glass.Dispose();
      boxes.Dispose();
      frame.Dispose();
      pictures.Dispose();
    }

    // --- What stands there ---

    /// <summary>
    /// `count` of all shelves of the folder, starting with `first`. `calm`: the same folder as before, so what was there glides to its new place.
    /// Otherwise everything appears anew.
    /// </summary>
    public void Show(IReadOnlyList<Sector> all, int first, int count, RoomPlan plan, View view, bool calm) {
      blocks.Clear();
      glass.Clear();
      calm &= !Look.Reduced;
      foreach (var card in cards) {
        card.Name.Shown = false;
        spare.Push(card.Name);
      }
      var before = calm ? new Dictionary<string, Card>(byPath, Paths.Precise) : null;
      var t = Ease(moving);
      cards.Clear();
      byPath.Clear();
      shown = count;
      var moved = false;
      for (var i = 0; i < modules.Count; i++) {
        var module = modules[i];
        module.First = cards.Count;
        if (i < shown) module.Set(all, first + i, view, plan.Shelf(i), plan.Grid(i));
        else module.Set();
        if (i >= shown) continue;
        Build(module);
        for (var slot = 0; slot < module.Sector.Items.Count; slot++) {
          var entry = module.Sector.Items[slot];
          var card = Lay(module, entry, slot);
          if (before != null && before.TryGetValue(entry.Path, out var old)) {
            (card.From, card.TurnFrom) = (Vector3.Lerp(old.From, old.To, t), Quaternion.Slerp(old.TurnFrom, old.TurnTo, t));
            moved |= (card.From - card.To).sqrMagnitude > 1e-6f;
          } else {
            (card.From, card.TurnFrom, card.New) = (card.To, card.TurnTo, calm);
            moved |= calm;
          }
          byPath[entry.Path] = card;
          cards.Add(card);
        }
      }
      moving = moved ? 0 : 1;
      boxes.Count = cards.Count + headSigns;
      for (var i = 0; i < 2; i++) Tell(i, -1);
      for (var i = 0; i < cards.Count; i++) Draw(i);
      AddHeads();
      foreach (var card in cards) card.Name.Shown = moving >= 1;
      pictures.Begin(calm);
    }

    public void Clear() => Show(Array.Empty<Sector>(), 0, 0, null, new View(), false);

    /// <summary>Lets everything rise out of its place, for a room that is new.</summary>
    public void Appear() {
      foreach (var each in new[] { blocks, glass, boxes }) {
        each.Appear(false, true);
        each.Appear(true);
      }
    }

    Card Lay(Module module, Entry entry, int slot) {
      var grid = module.Grid;
      // From a few bytes to many gigabytes. What is not known stays neutral.
      var size = entry.Size < 0 ? 0.35f : Mathf.Clamp01(Mathf.Log10(entry.Size + 1) / 10);
      var thick = Mathf.Lerp(0.008f, 0.085f, size * size);
      var large = Mathf.Lerp(0.9f, 1, size);
      var at = grid.Place(slot, thick);
      // What stands low leans back a little towards the eyes. More would hide names behind it.
      var lean = Mathf.Lerp(6, 0, Mathf.InverseLerp(0.4f, 1.3f, at.y));
      var card = new Card {
        Entry = entry, Module = module, Slot = slot, CanBePicture = RoomPictures.Fits(entry), Icon = Icons.For(entry), Size = new Vector3(grid.CardWide * large, grid.CardHigh * large, thick),
        Glow = entry.Size < 0 ? -0.25f : Mathf.Lerp(-0.2f, 0.7f, size), Tint = Aged(entry), To = module.At + module.Turn * at, TurnTo = module.Turn * Quaternion.Euler(lean, 0, 0),
        Name = spare.Count > 0 ? spare.Pop() : new Tag("", default) { Facing = false, Plate = false },
      };
      var name = card.Name;
      (name.Text, name.Size, name.MaxWidth, name.Range) = (entry.Name, grid.Letters, grid.Wide * 0.95f, grid.Letters / 0.0088f);
      name.Turn = module.Turn;
      name.Color = Look.White;
      name.At = module.At + module.Turn * grid.NameAt(slot);
      return card;
    }

    /// <summary>What was changed lately shines in fresh gold, what is old in bronze. Only a hint, the date can be read elsewhere.</summary>
    static Color Aged(Entry entry) {
      if (entry.Modified == default) return Color.Lerp(Look.Gold, Look.Quiet, 0.5f);
      var days = Mathf.Max(0, (float)(DateTime.UtcNow - entry.Modified).TotalDays);
      return Color.Lerp(Look.Gold, new Color(0.62f, 0.42f, 0.27f), Mathf.Clamp01((Mathf.Log10(days + 1) - 0.8f) / 2.6f) * 0.7f);
    }

    void Build(Module module) {
      var grid = module.Grid;
      float wide = grid.Width - 2 * RoomShelf.Side, tall = grid.High - grid.Low;
      const float deep = RoomShelf.Depth, side = RoomShelf.Side;
      void Block(float x, float y, float z, Vector3 size, Color tint, float glow = 0) => blocks.Add(new Box(module.At + module.Turn * new Vector3(x, y, z), size, tint, glow) { Turn = module.Turn });
      foreach (var way in new[] { -1, 1 }) Block(way * (grid.Width - side) / 2, grid.Low - 0.03f, 0, new Vector3(side, tall + 0.03f, deep), Look.Cyan, -0.15f);
      // What it stands on, set back so that it does not look like a wall.
      Block(0, 0, 0.03f, new Vector3(grid.Width - 0.1f, grid.Low - 0.03f, deep - 0.08f), Look.Violet, -0.45f);
      Block(0, 0, 0, new Vector3(grid.Width, 0.035f, deep), Look.Violet, -0.2f);
      // A dark back, so that nothing behind it disturbs the eye.
      Block(0, grid.Low - 0.03f, deep / 2 - 0.012f, new Vector3(wide, tall + 0.03f, 0.012f), Look.Cyan, -0.75f);
      for (var row = 0; row < grid.Rows; row++) {
        var y = grid.RowAt(row);
        glass.Add(new Box(module.At + module.Turn * new Vector3(0, y, 0), new Vector3(wide, 0.012f, deep - 0.02f), Look.Cyan) { Turn = module.Turn });
        // Names stand on a dark edge in front of the feet of the cards.
        Block(0, y + 0.004f, -deep / 2 + 0.004f, new Vector3(wide, grid.Strip + 0.006f, 0.006f), Look.Cyan, -0.7f);
      }
      // Its letter, large enough to be read from the entrance.
      Block(0, grid.High, -0.02f, new Vector3(grid.Width, RoomShelf.HeadHeight, 0.08f), Look.Gold, -0.1f);
    }

    void AddHeads() {
      headSigns = 0;
      for (var i = 0; i < shown; i++) {
        var module = modules[i];
        module.FirstSign = cards.Count + headSigns;
        headSigns += module.Signs;
      }
      boxes.Count = cards.Count + headSigns;
      for (var i = 0; i < shown; i++) {
        var module = modules[i];
        for (var k = 0; k < module.Signs; k++)
          boxes[module.FirstSign + k] = new Box(module.SignPlace(k), new Vector3(Module.SignWide, Module.SignWide, 0.012f), Look.Cyan, 0.1f) {
            Turn = module.Turn, Ink = Look.Cyan, Icon = k == 0 ? Icon.Select : Icon.SelectAll,
          };
      }
      framed = -1;
      RefreshMarks();
    }

    static float Ease(float t) => t * t * (3 - 2 * t);

    void Draw(int index) {
      var card = cards[index];
      var t = Ease(moving);
      var size = card.New ? card.Size * Mathf.Max(0.02f, t) : card.Size;
      boxes[index] = new Box(Vector3.Lerp(card.From, card.To, t), size, card.Tint, card.Glow) { Turn = Quaternion.Slerp(card.TurnFrom, card.TurnTo, t), Ink = Icons.Ink(card.Icon), Icon = card.Pictured ? Icon.None : card.Icon, Marks = MarksOf(index) };
    }

    // --- What RoomPictures needs ---

    internal int Count => moving >= 1 && !boxes.Appearing ? cards.Count : 0;
    internal bool CanBePicture(int index) => cards[index].CanBePicture;
    internal Entry EntryAt(int index) => cards[index].Entry;
    internal Vector3 MiddleOf(int index) => cards[index].To + Vector3.up * (cards[index].Size.y / 2);
    internal Quaternion TurnOf(int index) => cards[index].TurnTo;
    internal Box BoxAt(int index) => boxes[index];
    internal void Pictured(int index, bool pictured) {
      if (cards[index].Pictured == pictured) return;
      cards[index].Pictured = pictured;
      Draw(index);
    }

    // --- Marks ---

    int hotLeft = -1, hotRight = -1;

    Mark MarksOf(int index) {
      var entry = cards[index].Entry;
      var marks = entry.Hidden ? Mark.Dim : 0;
      if (index == hotLeft || index == hotRight) marks |= Mark.Hot;
      if (Ng.Selection.Has(entry.Path)) marks |= Mark.Chosen;
      if (rooms.IsPointed(entry.Path) || flash > 0 && entry.Path == flashing) marks |= Mark.Meant;
      if (Ng.Bag.Find(entry.Path) is { } item) marks |= item.Intent == Intent.Move ? Mark.Move : Mark.Copy;
      return marks;
    }

    /// <summary>After something was selected, collected or pointed out.</summary>
    public void RefreshMarks() {
      var meant = -1;
      for (var i = 0; i < cards.Count; i++) {
        var marks = MarksOf(i);
        boxes.SetMarks(i, marks);
        if ((marks & Mark.Meant) != 0 && (meant < 0 || rooms.IsPointed(cards[i].Entry.Path))) meant = i;
      }
      Frame(meant);
      for (var i = 0; i < shown; i++) {
        var module = modules[i];
        for (var k = 0; k < module.Signs; k++) boxes.SetMarks(module.FirstSign + k, (module.All(k == 1) ? Mark.Chosen : 0) | (module.HotSign(k) ? Mark.Hot : 0));
      }
    }

    /// <summary>A golden frame around the card the user means and its name. Among hundreds that glow, light alone is not enough to find it.</summary>
    void Frame(int index) {
      if (moving < 1) index = -1;
      if (index == framed) return;
      if (framed >= 0 && framed < cards.Count) cards[framed].Name.Color = Look.White;
      framed = index;
      frame.Clear();
      if (index < 0) return;
      var card = cards[index];
      card.Name.Color = Look.Gold;
      var grid = card.Module.Grid;
      var name = grid.NameAt(card.Slot);
      float wide = grid.Wide - 0.012f, low = name.y - grid.Strip * 0.52f - FrameGap, high = low + grid.Tall - FrameThick, z = -RoomShelf.Depth / 2 - 0.012f;
      void Bar(float x, float y, float w, float h) => frame.Add(new Box(card.Module.At + card.Module.Turn * new Vector3(name.x + x, y, z), new Vector3(w, h, FrameThick), Look.Gold, 1.2f) { Turn = card.Module.Turn });
      Bar(0, low, wide, FrameThick);
      Bar(0, high - FrameThick, wide, FrameThick);
      Bar(-(wide - FrameThick) / 2, low, FrameThick, high - low);
      Bar((wide - FrameThick) / 2, low, FrameThick, high - low);
    }

    void Refresh(int index) {
      if (index >= 0 && index < cards.Count) boxes.SetMarks(index, MarksOf(index));
    }

    /// <summary>A card shines for a moment, so that the user finds it.</summary>
    public void Flash(string path) {
      (flashing, flash) = (path, 1.6f);
      RefreshMarks();
    }

    public void Update(float dt) {
      // Whoever reads the map does not want to look through a sign.
      var map = Ng.Atlas is { Shown: true };
      (about[0].Shown, about[1].Shown) = (hotLeft >= 0 && !map, hotRight >= 0 && !map);
      if (moving < 1) {
        moving = Mathf.Min(1, moving + dt / MoveSeconds);
        for (var i = 0; i < cards.Count; i++) Draw(i);
        if (moving >= 1) {
          foreach (var card in cards) card.Name.Shown = true;
          RefreshMarks();
        }
      }
      pictures.Update(dt);
      if (flash > 0) {
        flash -= dt;
        if (flash <= 0) RefreshMarks();
        // Beats in light rather than in place.
        else if (byPath.TryGetValue(flashing ?? "", out var card) && moving >= 1) {
          var index = cards.IndexOf(card);
          var box = boxes[index];
          box.Glow = card.Glow + (flash > 0.02f ? 1.1f * Mathf.Abs(Mathf.Sin(flash * 5)) : 0);
          boxes[index] = box;
        }
      }
    }

    // --- Pointing ---

    /// <summary>The file a ray meets, or null.</summary>
    public Entry Meet(Ray ray, out float distance) {
      distance = float.PositiveInfinity;
      Entry found = null;
      for (var i = 0; i < shown; i++) {
        if (!modules[i].Meets(ray, out var away) || away >= distance) continue;
        (distance, found) = (away, null);
        var index = modules[i].CardAt(ray.GetPoint(away));
        if (index >= 0) found = cards[index].Entry;
      }
      return found;
    }

    /// <summary>The file a hand points at or could take, or null.</summary>
    public Entry Under(Hand hand) {
      var index = hand.Near is Module near ? near.CardAt(hand.Grip.position) : hand.Left ? hotLeft : hotRight;
      return index >= 0 && index < cards.Count ? cards[index].Entry : null;
    }

    void Point(Hand hand, int index) {
      ref var hot = ref hand.Left ? ref hotLeft : ref hotRight;
      if (hot == index) return;
      var before = hot;
      hot = index;
      Refresh(before);
      Refresh(index);
      Tell(hand.Left ? 0 : 1, index);
      if (index < 0) return;
      hand.Buzz(0.08f, 0.008f);
      Ng.Sound?.Play(Cue.Hover, cards[index].To);
    }

    /// <summary>
    /// Name and details of what a hand points at, with the whole name however long it is. Below the name on the shelf, so that it covers none that
    /// belongs to another card, and without it if that can be read in full.
    /// </summary>
    void Tell(int side, int index) {
      var tag = about[side];
      tag.Shown = index >= 0;
      if (index < 0) {
        if (side == 0) hotLeft = -1; else hotRight = -1;
        return;
      }
      var card = cards[index];
      var entry = card.Entry;
      // As large to the eye from afar as from close by.
      var away = Vector3.Distance(card.To, Look.Eye.position);
      var far = Mathf.Clamp(away / 1.7f, 0.9f, 3.5f);
      var grid = card.Module.Grid;
      var plain = away < grid.ReadableFrom * 1.15f && Look.Width(entry.Name) * grid.Letters <= grid.Wide * 0.95f;
      var size = (plain ? 0.026f : 0.03f) * far;
      (tag.Size, tag.MaxWidth) = (size, 0.95f * far);
      var lines = plain ? Array.Empty<string>() : RoomText.Lines(entry.Name, 0.95f / 0.03f);
      string[] Told() => (string.Concat(Array.ConvertAll(lines, line => line + "\n")) + RoomText.About(entry)).Split('\n');
      tag.Words = () => Told()[0];
      tag.NoteWords = () => string.Join("\n", Told(), 1, Told().Length - 1);
      var high = size * (1.45f + (Told().Length - 1) * AboutNote * 1.22f);
      tag.At = card.Module.At + card.Module.Turn * (grid.NameAt(card.Slot) - new Vector3(0, grid.Strip * 0.6f + 0.02f + high / 2, 0.1f));
    }

    // --- One shelf ---

    sealed class Module : Pointable, INamed, IDropTarget {
      public const float SignWide = 0.105f;
      const float HeadHeight = RoomShelf.HeadHeight, Row = 0.066f, HeadFront = -0.06f;
      const int NoCard = -1;

      readonly Shelves all;
      readonly Tag letter, count, hint, rear;
      readonly Hand[] overSign = new Hand[2];
      public Sector Sector;
      public Vector3 At;
      public Quaternion Turn = Quaternion.identity;
      public int First, FirstSign;
      public RoomShelf Grid;
      Quaternion back;

      public Module(Shelves all) {
        this.all = all;
        Enabled = false;
        letter = new Tag("", default) { Facing = false, Plate = false, Range = 40, Weight = 30 };
        rear = new Tag("", default) { Facing = false, Plate = false, Range = 24, Weight = 12, Color = Look.Quiet };
        count = new Tag("", default) { Facing = false, Plate = false, Color = Look.Quiet, Weight = 3 };
        hint = new Tag("", default) { Over = true, Size = 0.027f, Weight = 90, MaxWidth = 1.4f, Shown = false };
        Ng.Pointing.Add(this);
      }
      public void Dispose() {
        Ng.Pointing.Remove(this);
        letter.Dispose();
        count.Dispose();
        rear.Dispose();
        hint.Dispose();
      }

      /// <summary>One sign marks this shelf, the other the whole group if it has more than one shelf.</summary>
      public int Signs => Sector == null ? 0 : Sector.Of > 1 ? 2 : 1;
      float SignAt(int sign) => Grid.Width / 2 - 0.022f - SignWide * (sign + 0.5f) - sign * 0.014f;
      public Vector3 SignPlace(int sign) => World(SignAt(sign), Grid.High + Row - SignWide / 2, HeadFront - 0.012f);
      public bool HotSign(int sign) => overSign[sign] != null;

      /// <summary>Nothing stands here.</summary>
      public void Set() {
        (Sector, Enabled) = (null, false);
        letter.Shown = count.Shown = rear.Shown = hint.Shown = false;
        overSign[0] = overSign[1] = null;
      }

      public void Set(IReadOnlyList<Sector> sectors, int index, View view, Pose pose, RoomShelf grid) {
        Set();
        (Sector, At, Turn, back, Grid, Enabled) = (sectors[index], pose.position, pose.rotation, Quaternion.Inverse(pose.rotation), grid, true);
        letter.Shown = count.Shown = rear.Shown = true;
        letter.Words = () => RoomText.HeadOf(sectors, index, view);
        letter.Size = Mathf.Min(0.2f, (grid.Width - 0.1f) / Look.Width(RoomText.HeadOf(sectors, index, view)));
        letter.MaxWidth = grid.Width - 0.05f;
        letter.Turn = Turn;
        letter.At = World(0, grid.High + 0.235f, HeadFront - 0.006f);
        // For those who look back on the way.
        rear.Words = () => RoomText.HeadOf(sectors, index, view);
        (rear.Size, rear.MaxWidth) = (Mathf.Min(0.2f, (grid.Width - 0.1f) / Look.Width(RoomText.HeadOf(sectors, index, view))), grid.Width - 0.05f);
        (rear.Turn, rear.At) = (Turn * Quaternion.Euler(0, 180, 0), World(0, grid.High + 0.18f, 0.026f));
        var left = -grid.Width / 2 + 0.02f;
        var right = SignAt(Signs - 1) - SignWide / 2 - 0.01f;
        count.Words = () => RoomText.CountOf(sectors, index, view);
        var size = Mathf.Clamp((right - left) / Look.Width(RoomText.CountOf(sectors, index, view)), 0.036f, 0.07f);
        // Not from where it would be too small to read.
        (count.Size, count.Range) = (size, size / 0.011f);
        count.MaxWidth = right - left;
        count.Turn = Turn;
        count.At = World((left + right) / 2, grid.High + Row, HeadFront - 0.006f);
      }
      Vector3 World(float x, float y, float z) => At + Turn * new Vector3(x, y, z);

      public bool All(bool group) {
        if (!group) {
          foreach (var entry in Sector.Items) if (!Ng.Selection.Has(entry.Path)) return false;
          return true;
        }
        return all.rooms.HasGroup(Sector);
      }

      // --- Where a hand points ---

      public override bool Meets(Ray ray, out float distance) {
        distance = float.PositiveInfinity;
        if (Sector == null) return false;
        var (from, way) = (back * (ray.origin - At), back * ray.direction);
        if (way.z <= 1e-4f) return false;
        distance = (-RoomShelf.Depth / 2 + 0.01f - from.z) / way.z;
        if (distance < 0) return false;
        var at = from + way * distance;
        return at.y >= 0 && at.y <= Grid.High + HeadHeight && Mathf.Abs(at.x) <= Grid.Width / 2;
      }

      public int CardAt(Vector3 world) {
        if (all.moving < 1 || Sector == null) return NoCard;
        var at = back * (world - At);
        var slot = Grid.SlotAt(at.x, at.y);
        return slot >= 0 && slot < Sector.Items.Count ? First + slot : NoCard;
      }

      /// <summary>0: marks this shelf, 1: marks the whole group, -1: neither.</summary>
      int SignOver(Vector3 world) {
        var at = back * (world - At);
        if (at.y < Grid.High) return -1;
        return Signs > 1 && Mathf.Abs(at.x - SignAt(1)) < SignWide * 0.56f && at.y < Grid.High + Row + SignWide * 0.6f ? 1 : 0;
      }

      public override void Hover(Hand hand, Vector3 at) {
        all.Point(hand, CardAt(at));
        Over(hand, SignOver(at));
      }

      public override void Leave(Hand hand) {
        all.Point(hand, NoCard);
        Over(hand, -1);
      }

      void Over(Hand hand, int sign) {
        var changed = false;
        for (var i = 0; i < 2; i++) {
          var now = i == sign ? hand : overSign[i] == hand ? null : overSign[i];
          changed |= now != overSign[i];
          overSign[i] = now;
        }
        if (!changed) return;
        all.RefreshMarks();
        Explain();
        if (sign < 0) return;
        hand.Buzz(0.08f, 0.008f);
        Ng.Sound?.Play(Cue.Hover, letter.At);
      }

      void Explain() {
        var sign = overSign[1] != null ? 1 : overSign[0] != null ? 0 : -1;
        hint.Shown = sign >= 0;
        if (sign < 0) return;
        var sector = Sector;
        hint.Words = () => SignText(sector, sign == 1);
        hint.At = World(0, Grid.High + HeadHeight + 0.05f, -0.15f);
      }

      static string SignText(Sector sector, bool whole) => whole ? L.T($"Ganz „{sector.Name}“ markieren ({Format.Number(sector.GroupCount)})", $"Select all of “{sector.Name}” ({Format.Number(sector.GroupCount)})")
        : L.T($"Regal {sector.Title} markieren ({sector.Items.Count})", $"Select shelf {sector.Title} ({sector.Items.Count})");

      // --- What a hand does ---

      public override void Press(Hand hand, Vector3 at) {
        var sign = SignOver(at);
        if (sign >= 0) {
          all.rooms.SelectGroup(Sector, sign == 1, !All(sign == 1));
          return;
        }
        var index = CardAt(at);
        if (index >= 0) all.rooms.Point(all.cards[index].Entry, hand, at);
        else if (all.moving >= 1) all.rooms.PointNothing(hand);
      }

      public override float Distance(Vector3 hand) {
        if (Sector == null || all.moving < 1) return float.PositiveInfinity;
        var at = back * (hand - At);
        if (Mathf.Abs(at.x) > Grid.Width / 2 || Mathf.Abs(at.z + 0.1f) > 0.3f || at.y > Grid.High) return float.PositiveInfinity;
        var index = CardAt(hand);
        if (index < 0) return float.PositiveInfinity;
        var card = all.cards[index];
        return Vector3.Distance(hand, card.To + Vector3.up * (card.Size.y / 2)) - 0.04f;
      }

      public override bool Grab(Hand hand, bool near) {
        var index = CardAt(near ? hand.Grip.position : hand.TouchPoint);
        if (index < 0 || Ng.Carry == null) return false;
        var entry = all.cards[index].Entry;
        Ng.Carry.Begin(hand, all.rooms.Taken(entry));
        return true;
      }

      // --- Dropping something into the room ---

      public string DropFolder => all.rooms.Path == "" ? null : all.rooms.Path;
      public void DropHint(bool over) => all.rooms.DropHint(over);

      public void Names(Action<string, Vector3> tell) {
        if (all.moving < 1) return;
        for (var i = 0; i < Sector.Items.Count; i++) {
          var card = all.cards[First + i];
          tell(card.Entry.Name, card.To + Vector3.up * (card.Size.y / 2));
        }
        tell(SignText(Sector, false), World(SignAt(0), Grid.High + Row, HeadFront));
        if (Signs > 1) tell(SignText(Sector, true), World(SignAt(1), Grid.High + Row, HeadFront));
      }

      public override string ToString() => "Regal " + Sector?.Title;
    }
  }
}
