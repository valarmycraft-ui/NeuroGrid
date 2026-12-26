using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>What a miniature shows: numbers only, never single files, and never what is in the folders of the folder.</summary>
  sealed class MiniatureContent {
    public int Folders, Files;
    /// <summary>The first few subfolders.</summary>
    public IReadOnlyList<string> Names = Array.Empty<string>();
    /// <summary>Shelves: title and number of files.</summary>
    public IReadOnlyList<(string Title, int Count)> Shelves = Array.Empty<(string, int)>();
    public bool IsEmpty => Folders == 0 && Files == 0;

    public static MiniatureContent Of(Glimpse glimpse) {
      var shelves = new (string, int)[glimpse.Letters.Count];
      for (var i = 0; i < shelves.Length; i++) shelves[i] = (Grouping.Title(GroupBy.Letter, glimpse.Letters[i].Key), glimpse.Letters[i].Count);
      return new MiniatureContent { Folders = glimpse.Folders, Files = glimpse.Files, Names = glimpse.FolderNames, Shelves = shelves };
    }

    /// <summary>The room the user is in, as it is grouped right now.</summary>
    public static MiniatureContent Of(Gallery gallery) {
      var names = new List<string>();
      foreach (var sector in gallery.Crates) foreach (var entry in sector.Items) if (names.Count < Miniature.MaxCrates) names.Add(entry.Name);
      var shelves = new List<(string, int)>();
      foreach (var shelf in gallery.Shelves) if (shelf.Index == 0) shelves.Add((shelf.Name, shelf.GroupCount));
      return new MiniatureContent { Folders = gallery.Folders, Files = gallery.Files, Names = names, Shelves = shelves };
    }
  }

  /// <summary>
  /// The small world that stands in an open crate: its folders on steps in front, a shelf for every letter behind them with as much gold as there
  /// are files, and at the end of the aisle the gate into the room itself. All of it is one unit wide and is scaled as a whole.
  /// </summary>
  sealed class Miniature : IDisposable {
    public const int MaxCrates = 24, MaxShelves = 40;
    /// <summary>Of the open crate around it, for a width of 1.</summary>
    public const float Height = 0.27f, Depth = 0.86f;
    /// <summary>How high things reach.</summary>
    public const float Top = 0.4f;
    const float AisleHalf = 0.068f, SideWidth = 0.405f, Front = -0.392f, Rear = 0.33f, Ground = 0.026f, GateScale = 0.105f, GateAt = 0.375f;
    const int CardRows = 3, CardColumns = 4;

    static readonly int Tint = Shader.PropertyToID("_Tint"), Size = Shader.PropertyToID("_Size"), OpenId = Shader.PropertyToID("_Open");
    static Mesh arch, opening;
    static Material stone;

    sealed class Letter {
      public Tag Tag;
      public Vector3 At;
      public float Size, Width;
      public bool Flat;
    }

    readonly Transform root;
    readonly Boxes solids, cards, crates;
    readonly MeshRenderer gate, light;
    readonly Material portal;
    readonly List<Letter> signs = new List<Letter>();
    float written;
    bool named = true, detailed = true;

    public Miniature() {
      root = new GameObject("Miniatur").transform;
      solids = new Boxes(Make.Block, 64, root) { Range = 14 };
      cards = new Boxes(Make.Block, 64, root) { Range = 7 };
      crates = new Boxes(Make.Crate, MaxCrates, root) { Range = 14 };
      if (arch == null) {
        (arch, opening) = (Shapes.Arch(1.2f, 2.5f, 0.24f, 0.4f), Shapes.Opening(1.2f, 2.5f));
        stone = Look.Material("Metal");
        stone.SetColor(Tint, Look.Violet);
      }
      portal = Look.Material("Portal");
      portal.SetVector(Size, new Vector2(1.2f, 2.5f));
      gate = Shapes.Show("Tor", arch, stone, root);
      light = Shapes.Show("Licht", opening, portal, root);
      gate.transform.localPosition = light.transform.localPosition = new Vector3(0, Ground, GateAt);
      // Something is there from the beginning, even while the folder is still being read.
      Fill(null);
    }

    /// <summary>With letters, numbers and names, and with files on the shelves. Without them it still shows how much there is of what.</summary>
    public bool Detailed {
      set {
        if (detailed == value) return;
        detailed = cards.Shown = value;
        Name();
      }
    }

    /// <summary>Null while it is not known what is inside, or if it cannot be read.</summary>
    public void Fill(MiniatureContent content) {
      foreach (var sign in signs) sign.Tag.Dispose();
      signs.Clear();
      solids.Clear();
      cards.Clear();
      crates.Clear();
      var known = content != null;
      portal.SetFloat(OpenId, known ? 1 : 0);
      portal.SetColor(Tint, known ? Look.Gold : Look.Violet);
      Solid(new Vector3(0, 0.012f, 0), new Vector3(0.95f, 0.014f, 0.81f), Look.Cyan, -0.55f);
      Solid(new Vector3(0, 0.02f, -0.01f), new Vector3(AisleHalf * 1.7f, 0.006f, 0.76f), Look.Violet, 0.1f);
      if (known) {
        var behind = Crates(content);
        Shelves(content, behind);
        if (content.IsEmpty) Sign(L.T("leer", "empty"), null, new Vector3(0, 0.14f, 0), 0.05f, 0.5f, Look.White);
      }
      written = 0;
      Name();
    }

    int Solid(Vector3 at, Vector3 size, Color tint, float glow = 0) => solids.Add(new Box(at, size, tint, glow));

    void Sign(string text, string note, Vector3 at, float size, float width, Color color, bool flat = false) =>
      signs.Add(new Letter { Tag = new Tag(text, default) { Note = note, Color = color, Plate = false, Facing = !flat, Range = 5, Shown = false }, At = at, Size = size, Width = width, Flat = flat });

    /// <summary>Where the one with this number stands from left to right. A row that is not full keeps to the middle of both sides.</summary>
    static float Across(int index, int count, int perSide) {
      var row = index / (perSide * 2) * perSide * 2;
      var (column, inRow) = (index - row, Mathf.Min(perSide * 2, count - row));
      var left = (inRow + 1) / 2;
      var here = column < left ? left : inRow - left;
      var place = (column < left ? column : column - left) - (here - 1) / 2f;
      return (column < left ? -1 : 1) * (AisleHalf + SideWidth / 2) + place * SideWidth / perSide;
    }

    /// <summary>A step on both sides of the aisle.</summary>
    void Steps(float from, float to, float height) {
      if (height <= Ground + 0.004f) return;
      foreach (var side in new[] { -1, 1 }) Solid(new Vector3(side * (AisleHalf + SideWidth / 2), Ground, (from + to) / 2), new Vector3(SideWidth + 0.008f, height - Ground, to - from), Look.Violet, -0.45f);
    }

    /// <summary>Returns where they end.</summary>
    float Crates(MiniatureContent content) {
      var count = Mathf.Min(content.Folders, MaxCrates);
      if (count == 0) return -0.3f;
      var alone = content.Shelves.Count == 0;
      var perSide = count <= 2 ? 1 : count <= (alone ? 8 : 4) ? 2 : count <= 12 ? 3 : 4;
      var wide = Mathf.Min(alone ? 0.19f : 0.15f, SideWidth / perSide - 0.018f);
      var deep = wide * CrateShape.Depth + 0.022f;
      var rows = (count + perSide * 2 - 1) / (perSide * 2);
      // With the room for themselves they stand in its middle.
      var start = alone ? Front + Mathf.Max(0, Rear - Front - rows * deep) / 2 : Front;
      for (var row = 0; row < rows; row++) Steps(start + row * deep, start + (row + 1) * deep, Ground + row * wide * 0.5f);
      for (var i = 0; i < count; i++) {
        var row = i / (perSide * 2);
        var at = new Vector3(Across(i, count, perSide), Ground + row * wide * 0.5f, start + (row + 0.5f) * deep);
        var size = CrateShape.Closed(wide);
        crates.Add(Box.Crate(at, Quaternion.identity, size));
        if (i < content.Names.Count) Sign(content.Names[i], null, at + new Vector3(0, size.y * 0.3f, -size.z / 2 - 0.003f), wide * 0.13f, wide * 0.9f, Look.White, true);
      }
      var end = start + rows * deep;
      if (content.Folders > count) Sign("+" + Format.Number(content.Folders - count), L.T("Ordner", "folders"), new Vector3(0, Ground + 0.07f, end - deep / 2), 0.03f, 0.3f, Look.Cyan);
      return end;
    }

    void Shelves(MiniatureContent content, float from) {
      var count = Mathf.Min(content.Shelves.Count, MaxShelves);
      if (count == 0) return;
      from += 0.035f;
      var perSide = count <= 4 ? 2 : count <= 12 ? 3 : count <= 24 ? 4 : 5;
      var rows = (count + perSide * 2 - 1) / (perSide * 2);
      var pitch = Mathf.Min(content.Folders > 0 ? 0.18f : 0.21f, (Rear - from) / rows);
      // Few rows stand at the end, beside the gate, or in the middle if there is nothing else.
      from = content.Folders > 0 ? Rear - rows * pitch : (from + Rear - rows * pitch) / 2;
      var wide = Mathf.Min(0.13f, SideWidth / perSide - 0.014f);
      // Every row can be read above the one before it.
      var (high, deep) = (Mathf.Min(0.115f, 0.03f + pitch * 0.42f), Mathf.Min(0.05f, pitch * 0.5f));
      const float Step = 0.06f;
      var first = content.Folders > 0 ? 0.03f : 0;
      for (var row = 0; row < rows; row++) Steps(from + row * pitch, from + (row + 1) * pitch, Ground + first + row * Step);
      for (var i = 0; i < count; i++) {
        var row = i / (perSide * 2);
        var at = new Vector3(Across(i, count, perSide), Ground + first + row * Step, from + (row + 0.55f) * pitch);
        Shelf(at, wide, high, deep, content.Shelves[i].Count);
        // Words such as those for kinds and ages need more room than letters.
        var title = content.Shelves[i].Title;
        Sign(title, Format.Number(content.Shelves[i].Count), at + new Vector3(0, high + 0.03f, 0), title.Length > 3 ? 0.021f : 0.03f, SideWidth / perSide, Look.Gold);
      }
      if (content.Shelves.Count > count) Sign("+" + (content.Shelves.Count - count), L.T("Regale", "shelves"), new Vector3(0, 0.3f, Rear), 0.03f, 0.3f, Look.Gold);
    }

    void Shelf(Vector3 at, float wide, float high, float deep, int files) {
      Solid(at + new Vector3(0, 0, deep / 2), new Vector3(wide, high, 0.006f), Look.Cyan, -0.3f);
      var floor = high / CardRows;
      for (var row = 0; row <= CardRows; row++) Solid(at + new Vector3(0, row * (floor - 0.0013f), 0), new Vector3(wide, 0.004f, deep), Look.Cyan, -0.1f);
      // Twice as many files are always the same step more, so that one file and thousands of them can stand beside each other.
      var gold = Mathf.Clamp(Mathf.RoundToInt(Mathf.Log(files, 2) * 1.05f) + 1, 1, CardRows * CardColumns);
      for (var i = 0; i < gold; i++) {
        var cell = (wide - 0.006f) / CardColumns;
        cards.Add(new Box(at + new Vector3((i % CardColumns - (CardColumns - 1) / 2f) * cell, i / CardColumns * floor + 0.004f, -deep * 0.12f), new Vector3(cell * 0.72f, floor * 0.7f, deep * 0.45f), Look.Gold, 0.35f));
      }
    }

    void Name() {
      foreach (var sign in signs) sign.Tag.Shown = named && detailed;
    }

    /// <summary>
    /// `width` in metres. `open` from 0 to 1 lets everything rise out of the ground. Names only appear at the end.
    /// `calm` if it stays that size, so that letters need not be set again in every frame meanwhile.
    /// </summary>
    public void Place(Pose at, float width, float open, bool calm) {
      root.SetPositionAndRotation(at.position, at.rotation);
      root.localScale = Vector3.one * width;
      solids.AppearAt(open);
      crates.AppearAt(open);
      cards.AppearAt(open);
      var rise = Mathf.SmoothStep(0, 1, open * 1.4f - 0.4f);
      gate.enabled = light.enabled = rise > 0.01f;
      gate.transform.localScale = light.transform.localScale = new Vector3(1, Mathf.Max(0.01f, rise), 1) * GateScale;
      if (named != open > 0.8f) {
        named = !named;
        Name();
      }
      if (!named) return;
      var resize = written == 0 || Mathf.Abs(width / written - 1) > (calm ? 0.01f : 0.15f);
      if (resize) written = width;
      foreach (var sign in signs) {
        sign.Tag.At = root.TransformPoint(sign.At);
        if (sign.Flat) sign.Tag.Turn = at.rotation;
        if (!resize) continue;
        sign.Tag.Size = sign.Size * width;
        sign.Tag.MaxWidth = sign.Width * width;
      }
    }

    /// <summary>How brightly the way in shines, from 0 to 1, while it is pulled open.</summary>
    public float Call { set => portal.SetFloat(Glow, 1 + value * 1.2f); }
    static readonly int Glow = Shader.PropertyToID("_Glow");

    public void Dispose() {
      foreach (var sign in signs) sign.Tag.Dispose();
      signs.Clear();
      solids.Dispose();
      cards.Dispose();
      crates.Dispose();
      UnityEngine.Object.Destroy(portal);
      UnityEngine.Object.Destroy(root.gameObject);
    }
  }
}
