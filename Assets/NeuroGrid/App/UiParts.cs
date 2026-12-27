using System;
using System.Collections.Generic;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>Something on a board. Derive from it for parts of your own: draw in Paint, place letters in Arrange.</summary>
  public abstract class Piece {
    const float HeatRate = 9, PushRate = 14;

    public Board Board { get; internal set; }
    /// <summary>Where it is, from the middle of the board.</summary>
    public Rect Area { get; private set; }
    /// <summary>Metres. 0 in a row: takes its share of what is left. 0 for the height: as much as it needs.</summary>
    public float Width, Height;
    /// <summary>How much of what is left it gets in a row, compared to others.</summary>
    public float Share = 1;
    /// <summary>Takes the height that is left on a board with a fixed height.</summary>
    public bool Stretch;
    /// <summary>Asked in every frame. Null for always.</summary>
    public Func<bool> ShownIf, EnabledIf;
    /// <summary>What the simulation calls it if it has no text of its own.</summary>
    public Func<string> Name;

    bool shown = true, enabled = true;
    public bool Shown {
      get => shown;
      set {
        if (value == shown) return;
        shown = value;
        if (!value) Hide();
        Board?.Refit();
      }
    }
    public bool Enabled {
      get => enabled;
      set {
        if (value == enabled) return;
        enabled = value;
        Repaint();
      }
    }

    /// <summary>From 0 to 1: how much a hand points at it, and how much it is pressed.</summary>
    protected float Heat { get; private set; }
    protected float Push { get; private set; }
    bool hot, down, read;

    public virtual bool Clickable => false;
    internal bool Usable => Clickable && enabled;

    protected void Repaint() => Board?.Repaint();
    protected void Refit() => Board?.Refit();

    /// <summary>How wide it wants to be in a row, 0 for its share.</summary>
    protected internal virtual float WantedWidth() => Width;
    protected internal virtual float WantedHeight(float width) => Height;
    protected internal virtual void Arrange(Rect area) => Area = area;
    protected internal abstract void Paint(Paint paint);
    /// <summary>Asks for its texts again.</summary>
    protected internal virtual void Reread() { }
    /// <summary>For what came onto a board that is shown already. Only before the layout, so that everything about the part is set by then.</summary>
    internal virtual void ReadFirst() {
      if (read) return;
      read = true;
      Reread();
    }
    /// <summary>Its letters must not be seen any more.</summary>
    protected internal virtual void Hide() { }
    /// <summary>Gives back its letters.</summary>
    protected internal virtual void Remove() { }
    /// <summary>From then on nobody can press it, even if the trigger went down on it before.</summary>
    internal virtual void Leave() {
      Remove();
      Board = null;
    }

    protected internal virtual void Tick(float dt) {
      if (EnabledIf != null) Enabled = EnabledIf();
      var heat = Mathf.MoveTowards(Heat, hot && enabled ? 1 : 0, dt * HeatRate);
      var push = Mathf.MoveTowards(Push, down && enabled ? 1 : 0, dt * PushRate);
      if (heat == Heat && push == Push) return;
      (Heat, Push) = (heat, push);
      Repaint();
    }

    protected internal virtual Piece Find(Vector2 at) => shown && Clickable && Area.Contains(at) ? this : null;
    internal void SetHot(bool value) => hot = value;

    /// <summary>A hand points here.</summary>
    protected internal virtual void Hover(Vector2 at) { }
    protected internal virtual void Press(Vector2 at) => down = true;
    /// <summary>The trigger is still down, wherever the hand points now.</summary>
    protected internal virtual void Drag(Vector2 at) { }
    /// <summary>The trigger was let go over it.</summary>
    protected internal virtual void Click(Vector2 at) => down = false;
    /// <summary>The trigger was let go somewhere else.</summary>
    protected internal virtual void Cancel() => down = false;
    protected internal virtual bool Scroll(float amount) => false;

    protected internal virtual void AddButtons(List<BoardButton> all) {
      if (Clickable && shown && Name != null) all.Add(Board.Named(Name(), Area.center, enabled, false));
    }
  }

  /// <summary>Parts below each other, or beside each other, or in columns.</summary>
  public sealed class Stack : Piece {
    public readonly bool Across;
    /// <summary>Between the parts.</summary>
    public float Space = Ui.Gap;
    /// <summary>Only as wide as its parts together.</summary>
    public bool Tight;
    /// <summary>Above 0: a grid of so many equal columns, filled row by row.</summary>
    public int Columns;
    readonly List<Piece> parts = new List<Piece>();
    public IReadOnlyList<Piece> Parts => parts;

    public Stack(bool across) => Across = across;

    public T Add<T>(T part) where T : Piece {
      part.Board = Board;
      if (part is Stack stack) stack.PassBoard();
      parts.Add(part);
      Board?.Refit();
      return part;
    }
    void PassBoard() {
      foreach (var part in parts) {
        part.Board = Board;
        if (part is Stack stack) stack.PassBoard();
      }
    }

    /// <summary>Removes all parts. Whatever comes instead cannot be pressed for a moment.</summary>
    public void Clear() {
      if (parts.Count == 0) return;
      foreach (var part in parts) part.Leave();
      parts.Clear();
      Board?.Refit();
      Board?.Rest();
    }
    public void Remove(Piece part) {
      if (!parts.Remove(part)) return;
      part.Leave();
      Board?.Refit();
    }

    // Short ways to add something.
    public Stack Row(float height = Ui.Row) => Add(new Stack(true) { Height = height });
    public Stack Column() => Add(new Stack(false));
    /// <summary>`height` is that of a cell.</summary>
    public Stack Grid(int columns, float height = Ui.Row) => Add(new Stack(false) { Columns = columns, cell = height });
    public Gap Gap(float size = Ui.Gap) => Add(new Gap { Height = size, Width = Across ? size : 0 });
    public Rule Line() => Add(new Rule());
    public Label Text(string words, float size = Ui.Size, Color? color = null, Side side = Side.Left) => Text(() => words, size, color, side);
    public Label Text(Func<string> words, float size = Ui.Size, Color? color = null, Side side = Side.Left) => Add(new Label(words, size, color, side));
    public Button Button(Icon icon, Func<string> words, Action click) => Add(new Button(icon, words, click));
    public Button Button(Icon icon, string words, Action click) => Add(new Button(icon, words == null ? (Func<string>)null : () => words, click));
    public Toggle Toggle(Func<string> words, Func<bool> get, Action<bool> set) => Add(new Toggle(words, get, set));
    public Slider Slider(Func<string> words, float from, float to, float step, Func<float> get, Action<float> set, Func<float, string> show = null) => Add(new Slider(words, from, to, step, get, set, show));
    public Tabs Tabs(Action<int> choose, params Func<string>[] words) => Add(new Tabs(choose, words));
    public Progress Progress(float height = 0.016f) => Add(new Progress { Height = height });
    public PictureBox Picture(float height) => Add(new PictureBox { Height = height });
    public Field Field(Func<string> empty = null) => Add(new Field { Empty = empty });
    public ListView List(Action<int, ListRow> fill, Action<int> pressed, float rowHeight = 0.046f) => Add(new ListView(fill, pressed) { RowHeight = rowHeight, Stretch = true });

    float cell;

    protected internal override float WantedWidth() {
      if (Width > 0 || !Tight) return Width;
      var sum = 0f;
      foreach (var part in parts) if (part.Shown) sum += part.WantedWidth() + (sum > 0 ? Space : 0);
      // 0 would mean a share of the rest.
      return Mathf.Max(sum, 0.001f);
    }

    int Visible { get { var count = 0; foreach (var part in parts) if (part.Shown) count++; return count; } }

    protected internal override float WantedHeight(float width) {
      if (Height > 0) return Height;
      if (Columns > 0) {
        var rows = (Visible + Columns - 1) / Columns;
        return Mathf.Max(0, rows * (cell + Space) - Space);
      }
      var sum = 0f;
      if (Across) {
        Widths(width, out var shared, out var shares);
        foreach (var part in parts) if (part.Shown) sum = Mathf.Max(sum, part.WantedHeight(WidthOf(part, shared, shares)));
        return sum;
      }
      foreach (var part in parts) if (part.Shown) sum += part.WantedHeight(width) + (sum > 0 ? Space : 0);
      return sum;
    }

    void Widths(float width, out float shared, out float shares) {
      (shared, shares) = (width - Space * Mathf.Max(0, Visible - 1), 0);
      foreach (var part in parts) {
        if (!part.Shown) continue;
        var own = part.WantedWidth();
        if (own > 0) shared -= own;
        else shares += part.Share;
      }
    }
    static float WidthOf(Piece part, float shared, float shares) => part.WantedWidth() is > 0 and var own ? own : Mathf.Max(0, shared) * part.Share / shares;

    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      if (Columns > 0) {
        var wide = (area.width - Space * (Columns - 1)) / Columns;
        var i = 0;
        foreach (var part in parts) {
          if (!part.Shown) continue;
          part.Arrange(new Rect(area.xMin + i % Columns * (wide + Space), area.yMax - cell - i / Columns * (cell + Space), wide, cell));
          i++;
        }
      } else if (Across) {
        Widths(area.width, out var shared, out var shares);
        var x = area.xMin;
        foreach (var part in parts) {
          if (!part.Shown) continue;
          var wide = WidthOf(part, shared, shares);
          part.Arrange(new Rect(x, area.yMin, wide, area.height));
          x += wide + Space;
        }
      } else {
        var (left, stretch) = (area.height - Space * Mathf.Max(0, Visible - 1), 0f);
        foreach (var part in parts) {
          if (!part.Shown) continue;
          if (part.Stretch) stretch += part.Share;
          else left -= part.WantedHeight(area.width);
        }
        var y = area.yMax;
        foreach (var part in parts) {
          if (!part.Shown) continue;
          var high = part.Stretch ? Mathf.Max(0, left) * part.Share / stretch : part.WantedHeight(area.width);
          y -= high;
          part.Arrange(new Rect(area.xMin, y, area.width, high));
          y -= Space;
        }
      }
    }

    protected internal override void Paint(Paint paint) { foreach (var part in parts) if (part.Shown) part.Paint(paint); }
    protected internal override void Reread() {
      foreach (var part in parts) {
        part.Reread();
        // A new text must not bring back what is hidden.
        if (!part.Shown) part.Hide();
      }
    }
    internal override void ReadFirst() { foreach (var part in parts) part.ReadFirst(); }
    protected internal override void Hide() { foreach (var part in parts) part.Hide(); }
    protected internal override void Remove() { foreach (var part in parts) part.Remove(); }
    internal override void Leave() {
      foreach (var part in parts) part.Leave();
      Board = null;
    }
    protected internal override void Tick(float dt) {
      base.Tick(dt);
      // By number, because what is pressed or asked may change the parts.
      for (var i = 0; i < parts.Count; i++) {
        var part = parts[i];
        if (part.ShownIf != null) part.Shown = part.ShownIf();
        if (part.Shown) part.Tick(dt);
      }
    }
    protected internal override Piece Find(Vector2 at) {
      if (!Shown || !Area.Contains(at)) return null;
      foreach (var part in parts) if (part.Find(at) is { } found) return found;
      return null;
    }
    protected internal override bool Scroll(float amount) {
      foreach (var part in parts) if (part.Shown && part.Scroll(amount)) return true;
      return false;
    }
    protected internal override void AddButtons(List<BoardButton> all) { foreach (var part in parts) if (part.Shown) part.AddButtons(all); }
  }

  /// <summary>Empty space.</summary>
  public sealed class Gap : Piece {
    protected internal override void Paint(Paint paint) { }
  }

  /// <summary>A thin line of light.</summary>
  public sealed class Rule : Piece {
    public Rule() => Height = 0.004f;
    protected internal override void Paint(Paint paint) => paint.Line(Area.xMin, Area.xMax, Area.center.y, Look.Of(Board.Tint, 0.25f));
  }

  /// <summary>A text, with more than one line if `Lines` allows that. A single line that is too long loses its middle.</summary>
  public sealed class Label : Piece {
    Func<string> words;
    readonly float size;
    readonly Side side;
    readonly Func<Color> tone;
    Color color;
    Letters letters;
    string said = "", measured;
    float measuredWidth, measuredHeight;
    /// <summary>At most so many. Only as many as needed take space.</summary>
    public int Lines = 1;
    public Icon Icon;
    /// <summary>Colour of the symbol, otherwise that of the text.</summary>
    public Color? IconColor;

    public Label(Func<string> words, float size = Ui.Size, Color? color = null, Side side = Side.Left) => (this.words, this.size, this.color, this.side) = (words, size, color ?? Look.White, side);

    public Color Color {
      get => color;
      set {
        if (color == value) return;
        color = value;
        letters?.Tone(value);
        Repaint();
      }
    }

    /// <summary>Another text from now on.</summary>
    public void Say(Func<string> words) {
      this.words = words;
      Reread();
    }
    public void Say(string words) => Say(() => words);

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    float LineHeight => size * 1.25f;
#else
    float LineHeight => size * 1.42f;
#endif
    float Left => Icon == Icon.None ? 0 : size * 1.9f;

    protected internal override float WantedWidth() => Width;
    protected internal override float WantedHeight(float width) {
      if (Height > 0) return Height;
      if (said.Length == 0 && Lines > 1) return 0;
      if (Lines == 1) return LineHeight;
      if (said != measured || width != measuredWidth) {
        letters ??= Board.NewLetters();
        (measured, measuredWidth, measuredHeight) = (said, width, letters.Measure(said, width - Left, size));
      }
      return Mathf.Clamp(measuredHeight + size * 0.08f, LineHeight, LineHeight * Lines);
    }

    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      letters ??= Board.NewLetters();
      area.xMin += Left;
      letters.Put(area, Lines == 1 ? Look.Fit(said, area.width, size) : said, size, color, side, Lines);
    }

    protected internal override void Paint(Paint paint) {
      if (Icon == Icon.None) return;
      var edge = size * 1.55f;
      var y = Lines == 1 ? Area.center.y - edge / 2 : Area.yMax - LineHeight / 2 - edge / 2;
      paint.Icon(new Rect(Area.xMin, y, edge, edge), Icon, IconColor ?? color);
    }

    protected internal override void Reread() {
      var now = words?.Invoke() ?? "";
      if (now == said) return;
      said = now;
      // Most texts that change often, such as numbers, keep their place.
      if (Lines == 1 && letters != null && Area.width > 0) letters.Say(Look.Fit(said, letters.Area.width, size));
      else Refit();
    }
    protected internal override void Hide() => letters?.Say("");
    protected internal override void Remove() {
      if (letters != null) Board.Drop(letters);
      letters = null;
    }
  }

  /// <summary>
  /// A button with a symbol, a text or both. It does its work when the trigger is let go over it.
  /// Pointed at it lights up, pressed it sinks in, `On` fills it and adds a bar at its side, disabled it is pale and has no edge.
  /// </summary>
  public class Button : Piece {
    public Icon Icon;
    public Func<string> Words;
    public Action Run;
    /// <summary>A second, smaller text at the right end, such as a key or a number.</summary>
    public Func<string> Note;
    /// <summary>Asked in every frame: whether what it stands for is on or chosen.</summary>
    public Func<bool> OnIf;
    /// <summary>Removes or changes something.</summary>
    public bool Grave;
    /// <summary>No plate until a hand points at it.</summary>
    public bool Quiet;
    /// <summary>Symbol above the text.</summary>
    public bool Upright;
    /// <summary>Only as wide as its text, in a row.</summary>
    public bool Snug;
    public float Size = Ui.Size;
    public Color? Tint;
    public Cue Cue = Cue.Key;

    /// <summary>Left free at the right end.</summary>
    protected float Reserve;
    bool on;
    Letters letters, note;
    string said = "", saidNote = "";

    public Button(Icon icon, Func<string> words, Action run) => (Icon, Words, Run, Height) = (icon, words, run, Ui.Row);

    public bool On {
      get => on;
      set {
        if (value == on) return;
        on = value;
        Repaint();
      }
    }

    public override bool Clickable => true;
    Color Color => Tint ?? (Grave ? Look.Red : Board.Tint);
    bool Alone => said.Length == 0;
    /// <summary>Texts beside a symbol begin at the same place in every button of a menu.</summary>
    float Edge => Mathf.Min(Area.height * 0.62f, 0.036f);

    protected internal override float WantedWidth() => !Snug ? Width : Alone ? 0.05f : Look.Width(said) * Size + 0.032f + (Icon == Icon.None ? 0 : 0.044f);

    protected internal override void Reread() {
      var (now, noted) = (Words?.Invoke() ?? "", Note?.Invoke() ?? "");
      if (now == said && noted == saidNote) return;
      (said, saidNote) = (now, noted);
      if (Snug) Refit();
      else if (Area.width > 0) Write();
    }

    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      Write();
    }

    void Write() {
      var ink = Ink;
      var room = Area;
      var side = Side.Middle;
      if (Icon != Icon.None && Upright) {
        room = new Rect(Area.xMin + 0.003f, Area.yMin + Area.height * 0.08f, Area.width - 0.006f, Area.height * 0.32f);
      } else {
        room.xMin += Icon == Icon.None ? 0.01f : Edge + 0.024f;
        room.xMax -= 0.01f + Reserve;
        if (Icon != Icon.None || Reserve > 0 || saidNote.Length > 0) side = Side.Left;
      }
      if (saidNote.Length > 0) {
        note ??= Board.NewLetters();
        var wide = Mathf.Min(Look.Width(saidNote) * Ui.Small, room.width * 0.5f);
        note.Put(new Rect(room.xMax - wide, room.yMin, wide, room.height), Look.Fit(saidNote, wide + 0.001f, Ui.Small), Ui.Small, Look.Of(Look.Quiet, ink.a), Side.Right);
        room.xMax -= wide + 0.008f;
      } else note?.Say("");
      if (Alone && letters == null) return;
      letters ??= Board.NewLetters();
      // Smaller letters are better than lost ones, up to a point.
      var size = Mathf.Clamp(room.width / Mathf.Max(0.01f, Look.Width(said)), Size * 0.8f, Size);
      letters.Put(room, Look.Fit(said, room.width + 0.0005f, size), size, ink, side);
    }

    Color Ink => !Enabled ? Look.Of(Look.Quiet, 0.4f) : Color.Lerp(Grave ? Color.Lerp(Look.Red, Look.White, 0.45f) : Look.White, Color.white, Heat);

    protected internal override void Paint(Paint paint) {
      var tint = Color;
      // Pressed it goes back a little.
      var inset = Push * 0.0018f;
      var plate = new Rect(Area.xMin + inset, Area.yMin + inset, Area.width - 2 * inset, Area.height - 2 * inset);
      var fill = Color.Lerp(new Color(0.09f, 0.2f, 0.28f, Quiet ? 0 : 0.55f), Look.Of(tint, 0.3f), Heat);
      if (on) fill = Look.Of(Color.Lerp(tint, Color.black, 0.35f), 0.42f + 0.18f * Heat);
      fill = Color.Lerp(fill, Look.Of(tint, 0.75f), Push * 0.7f);
      var edge = Look.Of(tint, Mathf.Lerp(Quiet && !on ? 0 : on ? 0.95f : 0.32f, 1, Heat));
      if (!Enabled) (fill, edge) = (new Color(0.09f, 0.14f, 0.18f, Quiet ? 0 : 0.3f), default);
      paint.Plate(plate, 0.007f, fill, edge, on ? 0.0018f : 0.0012f, Enabled ? Heat * 0.8f + (on ? 0.25f : 0) : 0, Quiet ? 0 : 0.01f);
      if (on && Enabled && !Quiet) paint.Plate(Upright ? new Rect(plate.xMin + plate.width * 0.3f, plate.yMin + 0.0045f, plate.width * 0.4f, 0.003f) : new Rect(plate.xMin + 0.0045f, plate.yMin + plate.height * 0.24f, 0.003f, plate.height * 0.52f), 0.0015f, tint, default, 0, 0.6f);
      if (Icon != Icon.None) {
        var edgeLength = Upright && !Alone ? Mathf.Min(Area.height * 0.5f, Area.width * 0.7f) : Alone ? Mathf.Min(Area.height, Area.width) * 0.66f : Edge;
        var at = Alone ? Area.center : Upright ? new Vector2(Area.center.x, Area.yMax - Area.height * 0.08f - edgeLength / 2) : new Vector2(Area.xMin + 0.013f + edgeLength / 2, Area.center.y);
        var ink = !Enabled ? Look.Of(Look.Quiet, 0.4f) : Color.Lerp(tint, Color.white, Mathf.Max(Heat * 0.5f, Push));
        paint.Icon(new Rect(at.x - edgeLength / 2, at.y - edgeLength / 2, edgeLength, edgeLength), Icon, ink, Enabled ? 0.25f + Heat * 0.5f : 0);
      }
      letters?.Tone(Ink);
    }

    protected internal override void Tick(float dt) {
      base.Tick(dt);
      if (OnIf != null) On = OnIf();
    }

    protected internal override void Click(Vector2 at) {
      base.Click(at);
      Ng.Sound?.Play(Cue, Board.At.TransformPoint(Area.center));
      Run?.Invoke();
    }

    protected internal override void Hide() {
      letters?.Say("");
      note?.Say("");
    }
    protected internal override void Remove() {
      if (letters != null) Board.Drop(letters);
      if (note != null) Board.Drop(note);
      (letters, note) = (null, null);
    }
    protected internal override void AddButtons(List<BoardButton> all) => all.Add(Board.Named(Alone ? Name?.Invoke() ?? Icon.ToString() : said, Area.center, Enabled, on));
  }

  /// <summary>Something that is on or off: a switch at the right end, with a check mark while it is on.</summary>
  public sealed class Toggle : Button {
    readonly Func<bool> get;
    float knob = -1;

    public Toggle(Func<string> words, Func<bool> get, Action<bool> set) : base(Icon.None, words, () => set(!get())) => (this.get, Reserve) = (get, 0.07f);

    protected internal override void Tick(float dt) {
      base.Tick(dt);
      var goal = get() ? 1 : 0;
      if (knob == goal) return;
      knob = knob < 0 ? goal : Mathf.MoveTowards(knob, goal, dt * 7);
      Repaint();
    }

    protected internal override void Paint(Paint paint) {
      base.Paint(paint);
      const float wide = 0.058f, high = 0.028f;
      var way = Mathf.SmoothStep(0, 1, Mathf.Max(0, knob));
      var rail = new Rect(Area.xMax - wide - 0.012f, Area.center.y - high / 2, wide, high);
      var alpha = Enabled ? 1 : 0.35f;
      paint.Plate(rail, high / 2, Color.Lerp(new Color(0.02f, 0.05f, 0.08f, 0.9f * alpha), Look.Of(Board.Tint, 0.45f * alpha), way), Look.Of(Color.Lerp(Look.Quiet, Board.Tint, way), 0.7f * alpha), 0.0014f, way * 0.5f * alpha);
      const float dot = high - 0.007f;
      var at = new Rect(Mathf.Lerp(rail.xMin + 0.0035f, rail.xMax - 0.0035f - dot, way), rail.center.y - dot / 2, dot, dot);
      paint.Plate(at, dot / 2, Look.Of(Color.Lerp(Look.Quiet, Color.white, way), alpha), default, 0);
      if (way > 0.5f) paint.Icon(new Rect(at.x + 0.002f, at.y + 0.002f, dot - 0.004f, dot - 0.004f), Icon.Check, Look.Of(new Color(0, 0.25f, 0.35f), alpha), 0, 0.35f);
    }

    protected internal override void AddButtons(List<BoardButton> all) {
      base.AddButtons(all);
      var mine = all[all.Count - 1];
      mine.On = get();
      all[all.Count - 1] = mine;
    }
  }

  /// <summary>A number to pull, with its name above.</summary>
  public sealed class Slider : Piece {
    readonly Func<string> words;
    readonly float from, to, step;
    readonly Func<float> get;
    readonly Action<float> set;
    readonly Func<float, string> show;
    Letters name, number;
    float shownValue = float.NaN;
    string said = "";

    public Slider(Func<string> words, float from, float to, float step, Func<float> get, Action<float> set, Func<float, string> show = null) {
      (this.words, this.from, this.to, this.step, this.get, this.set, this.show) = (words, from, to, step, get, set, show ?? (value => value.ToString("0.##")));
      Height = 0.074f;
      Name = words;
    }

    public override bool Clickable => true;
    Rect Rail => new Rect(Area.xMin + 0.012f, Area.yMin + 0.017f, Area.width - 0.024f, 0.007f);

    protected internal override void Reread() {
      said = words?.Invoke() ?? "";
      shownValue = float.NaN;
      name?.Say(said);
    }

    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      name ??= Board.NewLetters();
      number ??= Board.NewLetters();
      var line = new Rect(area.xMin + 0.01f, area.yMax - 0.034f, area.width - 0.02f, 0.03f);
      name.Put(new Rect(line.x, line.y, line.width * 0.7f, line.height), Look.Fit(said, line.width * 0.7f, Ui.Size), Ui.Size, Look.White);
      number.Put(new Rect(line.xMax - line.width * 0.3f, line.y, line.width * 0.3f, line.height), number.Shown, Ui.Size, Board.Tint, Side.Right);
    }

    protected internal override void Tick(float dt) {
      base.Tick(dt);
      var value = get();
      if (value == shownValue || number == null) return;
      shownValue = value;
      number.Say(show(value));
      Repaint();
    }

    protected internal override void Paint(Paint paint) {
      var rail = Rail;
      var part = Mathf.Clamp01(Mathf.InverseLerp(from, to, float.IsNaN(shownValue) ? get() : shownValue));
      var alpha = Enabled ? 1 : 0.35f;
      paint.Plate(rail, 0.0035f, new Color(0.02f, 0.05f, 0.08f, 0.9f * alpha), Look.Of(Look.Quiet, 0.5f * alpha), 0.001f);
      paint.Plate(new Rect(rail.x, rail.y, Mathf.Max(0.007f, rail.width * part), rail.height), 0.0035f, Look.Of(Board.Tint, 0.85f * alpha), default, 0, 0.4f * alpha);
      var edge = 0.024f + 0.005f * Heat;
      var at = new Vector2(rail.x + rail.width * part, rail.center.y);
      paint.Plate(new Rect(at.x - edge / 2, at.y - edge / 2, edge, edge), edge / 2, Color.Lerp(new Color(0.05f, 0.2f, 0.27f, alpha), Look.Of(Board.Tint, alpha), Push), Look.Of(Color.Lerp(Board.Tint, Color.white, Heat), alpha), 0.0022f, Heat * alpha);
    }

    void Take(float value) {
      value = Mathf.Clamp(step > 0 ? from + Mathf.Round((value - from) / step) * step : value, Mathf.Min(from, to), Mathf.Max(from, to));
      if (Enabled && value != get()) set(value);
    }
    protected internal override void Press(Vector2 at) {
      base.Press(at);
      Drag(at);
    }
    protected internal override void Drag(Vector2 at) => Take(Mathf.Lerp(from, to, Mathf.InverseLerp(Rail.xMin, Rail.xMax, at.x)));

    protected internal override void Hide() {
      name?.Say("");
      number?.Say("");
      shownValue = float.NaN;
    }
    protected internal override void Remove() {
      if (name != null) Board.Drop(name);
      if (number != null) Board.Drop(number);
      (name, number) = (null, null);
    }
  }

  /// <summary>One of several, side by side.</summary>
  public sealed class Tabs : Piece {
    readonly Action<int> choose;
    readonly Func<string>[] words;
    readonly Letters[] letters;
    readonly float[] heat;
    int chosen, over = -1, pressed = -1;
    /// <summary>One symbol for each, or null.</summary>
    public Icon[] Icons;
    /// <summary>Asked in every frame, if somebody else can change it too.</summary>
    public Func<int> ChosenIf;

    public Tabs(Action<int> choose, params Func<string>[] words) {
      (this.choose, this.words, letters, heat, Height) = (choose, words, new Letters[words.Length], new float[words.Length], 0.05f);
    }

    /// <summary>Setting it does not call `choose`.</summary>
    public int Chosen {
      get => chosen;
      set {
        if (value == chosen) return;
        chosen = value;
        Repaint();
      }
    }

    public override bool Clickable => true;
    Rect Cell(int index) => new Rect(Area.xMin + Area.width / words.Length * index, Area.yMin, Area.width / words.Length, Area.height);
    int At(Vector2 at) => Mathf.Clamp((int)((at.x - Area.xMin) / Area.width * words.Length), 0, words.Length - 1);

    protected internal override void Reread() {
      if (Area.width > 0) Write();
    }
    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      Write();
    }
    void Write() {
      for (var i = 0; i < words.Length; i++) {
        letters[i] ??= Board.NewLetters();
        var room = Cell(i);
        if (Icons != null) room.xMin += 0.042f;
        room.xMin += 0.004f;
        room.xMax -= 0.004f;
        var said = words[i]();
        var size = Mathf.Clamp(room.width / Mathf.Max(0.01f, Look.Width(said)), Ui.Size * 0.8f, Ui.Size);
        letters[i].Put(room, Look.Fit(said, room.width + 0.0005f, size), size, Look.White, Icons != null ? Side.Left : Side.Middle);
      }
    }

    protected internal override void Tick(float dt) {
      base.Tick(dt);
      if (ChosenIf != null) Chosen = ChosenIf();
      for (var i = 0; i < words.Length; i++) {
        var now = Mathf.MoveTowards(heat[i], i == over && Heat > 0 ? 1 : 0, dt * 9);
        if (now == heat[i]) continue;
        heat[i] = now;
        Repaint();
      }
      if (Heat == 0) over = -1;
    }

    protected internal override void Paint(Paint paint) {
      paint.Plate(Area, 0.007f, new Color(0.04f, 0.1f, 0.15f, 0.6f), Look.Of(Board.Tint, 0.25f));
      for (var i = 0; i < words.Length; i++) {
        var cell = Cell(i);
        var on = i == chosen;
        var inner = new Rect(cell.x + 0.003f, cell.y + 0.003f, cell.width - 0.006f, cell.height - 0.006f);
        if (on || heat[i] > 0) paint.Plate(inner, 0.005f, Look.Of(Board.Tint, on ? 0.3f : 0.16f * heat[i]), Look.Of(Board.Tint, on ? 0.9f : 0.7f * heat[i]), 0.0012f, on ? 0.3f : 0.5f * heat[i]);
        if (on) paint.Plate(new Rect(inner.center.x - inner.width * 0.2f, inner.yMin + 0.003f, inner.width * 0.4f, 0.0028f), 0.0014f, Board.Tint, default, 0, 0.5f);
        if (Icons != null) paint.Icon(new Rect(cell.xMin + 0.009f, cell.center.y - 0.015f, 0.03f, 0.03f), Icons[i], on ? Color.white : Board.Tint, 0.2f);
        letters[i]?.Tone(on ? Color.white : Color.Lerp(Look.Quiet, Look.White, 0.3f + heat[i]));
      }
    }

    protected internal override void Hover(Vector2 at) => over = At(at);
    protected internal override void Press(Vector2 at) {
      base.Press(at);
      pressed = At(at);
    }
    protected internal override void Click(Vector2 at) {
      base.Click(at);
      var now = At(at);
      if (now != pressed || now == chosen) return;
      Chosen = now;
      Ng.Sound?.Play(Cue.Key, Board.At.TransformPoint(at));
      choose(now);
    }

    protected internal override void Hide() { foreach (var each in letters) each?.Say(""); }
    protected internal override void Remove() {
      for (var i = 0; i < letters.Length; i++) {
        if (letters[i] != null) Board.Drop(letters[i]);
        letters[i] = null;
      }
    }
    protected internal override void AddButtons(List<BoardButton> all) {
      for (var i = 0; i < words.Length; i++) all.Add(Board.Named(words[i](), Cell(i).center, Enabled, i == chosen));
    }
  }

  /// <summary>A picture in its own proportions. The texture belongs to whoever sets it.</summary>
  public sealed class PictureBox : Piece {
    static readonly int Tint = Shader.PropertyToID("_Tint");
    Texture texture;
    MeshRenderer renderer;
    Material material;
    /// <summary>Shown while there is no picture.</summary>
    public Icon Icon = Icon.Image;
    public bool Framed = true;
    /// <summary>Pictures of Windows begin at the top.</summary>
    public bool UpsideDown;

    /// <summary>Textures should have mipmaps, or they flicker in a headset.</summary>
    public Texture Texture {
      get => texture;
      set {
        texture = value;
        Refit();
      }
    }

    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      if (texture == null || area.width <= 0 || area.height <= 0) {
        Hide();
        return;
      }
      if (renderer == null) {
        material = Look.Material("Flat");
        material.SetFloat("_Test", (float)UnityEngine.Rendering.CompareFunction.Always);
        renderer = Board.NewPicture(material);
      }
      material.mainTexture = texture;
      material.SetColor(Tint, Color.white);
      var scale = Mathf.Min(area.width / texture.width, area.height / texture.height);
      renderer.gameObject.SetActive(true);
      renderer.transform.localPosition = area.center;
      renderer.transform.localScale = new Vector3(texture.width * scale, texture.height * scale * (UpsideDown ? -1 : 1), 1);
      Shape = new Rect(area.center.x - texture.width * scale / 2, area.center.y - texture.height * scale / 2, texture.width * scale, texture.height * scale);
    }

    /// <summary>What the picture itself covers.</summary>
    public Rect Shape { get; private set; }

    protected internal override void Paint(Paint paint) {
      if (Framed) paint.Plate(Area, 0.006f, new Color(0.01f, 0.03f, 0.05f, 0.7f), Look.Of(Board.Tint, 0.25f));
      if (texture != null) return;
      var edge = Mathf.Min(Area.width, Area.height) * 0.4f;
      paint.Icon(new Rect(Area.center.x - edge / 2, Area.center.y - edge / 2, edge, edge), Icon, Look.Of(Look.Quiet, 0.5f));
    }

    protected internal override void Hide() {
      if (renderer != null) renderer.gameObject.SetActive(false);
    }
    protected internal override void Remove() {
      if (renderer != null) Board.Drop(renderer);
      if (material != null) UnityEngine.Object.Destroy(material);
      (renderer, material) = (null, null);
    }
  }

  /// <summary>How far something is. Without a known end, stripes wander instead.</summary>
  public sealed class Progress : Piece {
    float value;
    /// <summary>What is done and what is not. The board's own colour and nearly black if null.</summary>
    public Color? Done, Rest;

    /// <summary>0 to 1, or below 0 if nobody knows.</summary>
    public float Value {
      get => value;
      set {
        value = value < 0 ? -1 : Mathf.Min(1, value);
        // Less than a tenth of a millimetre makes no difference.
        if (value == this.value || value >= 0 && this.value >= 0 && value < 1 && Area.width > 0 && Mathf.Abs(value - this.value) * Area.width < 0.0001f) return;
        this.value = value;
        Repaint();
      }
    }

    public Progress() => Height = 0.016f;

    protected internal override void Paint(Paint paint) {
      var done = Done ?? Board.Tint;
      var round = Area.height / 2;
      var inner = new Rect(Area.x + 0.002f, Area.y + 0.002f, Area.width - 0.004f, Area.height - 0.004f);
      paint.Plate(Area, round, Rest is { } rest ? Look.Of(rest, 0.3f) : new Color(0.02f, 0.05f, 0.08f, 0.9f), Look.Of(Rest ?? done, 0.6f), 0.0012f);
      if (value < 0) paint.Stripes(inner, round - 0.002f, Look.Of(done, 0.7f));
      else if (value > 0) paint.Plate(new Rect(inner.x, inner.y, Mathf.Max(inner.height, inner.width * value), inner.height), round - 0.002f, done, default, 0, 0.5f);
    }
  }

  /// <summary>Shows a text that is being typed. Typing itself is the business of the keyboard.</summary>
  public sealed class Field : Piece {
    const float Edge = 0.012f, Letter = Ui.Big;
    Letters letters;
    string text = "";
    int caret, anchor, first;
    float blink;
    /// <summary>What it says while there is no text.</summary>
    public Func<string> Empty;
    /// <summary>The user pointed at a place between two letters.</summary>
    public Action<int> Picked;
    /// <summary>Something is wrong with the text.</summary>
    public bool Wrong;

    public Field() => Height = 0.062f;
    public override bool Clickable => Picked != null;

    /// <summary>`caret` and `anchor` are the two ends of what is marked, both the same if nothing is.</summary>
    public void Show(string text, int caret, int anchor = -1) {
      (this.text, this.caret, this.anchor) = (text ?? "", caret, anchor < 0 ? caret : anchor);
      blink = 0;
      Write();
      Repaint();
    }
    public string Text => text;

    float X(int index) => Look.Width(text.Substring(first, Mathf.Clamp(index - first, 0, text.Length - first))) * Letter;
    float Room => Area.width - 2 * Edge;

    void Write() {
      if (letters == null || Area.width <= 0) return;
      // The caret stays in sight, and nothing is hidden in front as long as there is room for it.
      first = Mathf.Min(first, Mathf.Clamp(caret - 1, 0, text.Length));
      while (first > 0 && Look.Width(text.Substring(first - 1)) * Letter <= Room) first--;
      while (first < caret && X(caret) > Room - 0.004f) first++;
      var end = text.Length;
      while (end > first && X(end) > Room) end--;
      var empty = text.Length == 0;
      letters.Put(new Rect(Area.xMin + Edge, Area.yMin, Room, Area.height), empty ? Look.Fit(Empty?.Invoke(), Room, Letter) : text.Substring(first, end - first), Letter, empty ? Look.Of(Look.Quiet, 0.6f) : Look.White);
    }

    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      letters ??= Board.NewLetters();
      Write();
    }
    protected internal override void Reread() => Write();

    protected internal override void Tick(float dt) {
      base.Tick(dt);
      var before = blink < 0.55f;
      blink = Mathf.Repeat(blink + dt, 1.1f);
      if (before != blink < 0.55f) Repaint();
    }

    protected internal override void Paint(Paint paint) {
      var tint = Wrong ? Look.Red : Board.Tint;
      paint.Plate(Area, 0.007f, new Color(0.01f, 0.04f, 0.06f, 0.85f), Look.Of(tint, 0.8f), 0.0014f, 0.2f + 0.4f * Heat);
      var left = Area.xMin + Edge;
      var high = Letter * 1.25f;
      if (caret != anchor) {
        var (a, b) = (left + Mathf.Min(X(caret), X(anchor)), left + Mathf.Min(Room, Mathf.Max(X(caret), X(anchor))));
        paint.Plate(new Rect(a, Area.center.y - high / 2, b - a, high), 0.002f, Look.Of(tint, 0.4f), default, 0);
      }
      if (blink < 0.55f) paint.Plate(new Rect(left + X(caret) - 0.001f, Area.center.y - high / 2, 0.0022f, high), 0.001f, Color.white, default, 0, 0.5f);
    }

    protected internal override void Click(Vector2 at) {
      base.Click(at);
      var index = first;
      while (index < text.Length && Area.xMin + Edge + (X(index) + X(index + 1)) / 2 < at.x) index++;
      Picked?.Invoke(index);
    }

    protected internal override void Hide() => letters?.Say("");
    protected internal override void Remove() {
      if (letters != null) Board.Drop(letters);
      letters = null;
    }
    protected internal override void AddButtons(List<BoardButton> all) {
      if (Clickable) all.Add(Board.Named(text, Area.center, Enabled, false));
    }
  }
}
