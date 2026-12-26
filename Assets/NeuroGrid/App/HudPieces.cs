using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>A button for a command. It is pale while that is not possible, but still tells why when somebody points at it or presses it.</summary>
  sealed class HudButton : Button {
    static readonly Func<string> none = () => "";
    readonly Commands commands;
    readonly Action<Command> pointed;
    bool full;
    public readonly Command Command;

    /// <summary>`pointed` is called in every frame in which a hand points at it. `full` shows the long title.</summary>
    public HudButton(Commands commands, string id, Action<Command> pointed, bool full = false) : base(commands[id].Icon, none, null) {
      (this.commands, this.pointed, this.full, Command) = (commands, pointed, full, commands[id]);
      Words = () => this.full ? Command.Title : Command.ShortTitle;
      Run = () => commands.Run(Command);
      (OnIf, Grave) = (Command.OnIf, Command.Grave);
    }

    /// <summary>Only the symbol.</summary>
    public HudButton Bare() {
      Words = none;
      Name = () => Command.Title;
      return this;
    }

    protected internal override void Tick(float dt) {
      Enabled = Command.Possible;
      if (Icon != Command.Icon) {
        Icon = Command.Icon;
        Repaint();
      }
      base.Tick(dt);
    }

    protected internal override void Hover(Vector2 at) => pointed(Command);
    protected internal override void Press(Vector2 at) {
      base.Press(at);
      if (!Enabled) commands.Run(Command);
    }
  }

  /// <summary>The path of the room as a row of places to go to. What does not fit is left out in the middle; the last ones matter most.</summary>
  sealed class HudPath : Piece {
    const float Between = 0.018f, Inset = 0.01f, Widest = 0.2f, HomeWide = 0.05f;

    struct Part {
      public string Path, Text;
      public Rect Area;
      public Letters Letters;
    }

    readonly Part[] parts = new Part[12];
    readonly Action<string> go;
    readonly List<string> above = new List<string>();
    int count, over = -1, pressed = -1;
    string path;

    public HudPath(Action<string> go) => (this.go, Height) = (go, 0.046f);

    /// <summary>What a hand points at, null for nothing.</summary>
    public string Over => Heat > 0 && over >= 0 && over < count ? parts[over].Path : null;
    public override bool Clickable => true;

    public void Show(string path) {
      if (path == this.path) return;
      this.path = path;
      (over, pressed) = (-1, -1);
      if (Area.width > 0) Write();
      Repaint();
    }

    protected internal override void Arrange(Rect area) {
      base.Arrange(area);
      Write();
    }
    protected internal override void Reread() {
      if (Area.width > 0) Write();
    }

    static float Wide(string text, float most) => Mathf.Min(most, Look.Width(text) * Ui.Size + 2 * Inset);

    void Write() {
      above.Clear();
      for (var at = string.IsNullOrEmpty(path) ? null : path; at != null; at = Paths.Parent(at)) above.Add(at);
      // From the room upwards as long as there is space, always with the host.
      var room = Area.width - HomeWide - Between;
      count = 1;
      parts[0].Path = "";
      parts[0].Text = above.Count == 0 ? "Matrix Hub" : "";
      if (above.Count > 0) {
        // The host is only a drive letter, or a server with a share.
        var host = above[above.Count - 1];
        var hostWide = Wide(Paths.Name(host), above.Count == 1 ? room : Widest);
        var left = room - (above.Count > 1 ? hostWide + Between : 0);
        var shown = 0;
        for (var i = 0; i < Mathf.Max(1, above.Count - 1) && shown < parts.Length - 4; i++) {
          // Room for the sign that something was left out.
          var spare = i < above.Count - 2 ? 0.04f + Between : 0;
          var wide = Wide(Paths.Name(above[i]), i == 0 ? Mathf.Max(Widest, left - spare) : Widest);
          if (i > 0 && wide + spare > left) break;
          left -= wide + Between;
          shown++;
        }
        if (above.Count > 1) Add(host, Paths.Name(host));
        if (shown < above.Count - 1) Add(above[shown], "…");
        for (var i = shown - 1; i >= 0; i--) Add(above[i], Paths.Name(above[i]));
      }
      var x = Area.xMin;
      for (var i = 0; i < count; i++) {
        ref var part = ref parts[i];
        var rest = Area.xMax - x;
        var wide = i == 0 ? above.Count == 0 ? rest : HomeWide : Mathf.Min(rest, part.Text == "…" ? 0.04f : Wide(part.Text, i == count - 1 ? rest : Widest));
        part.Area = new Rect(x, Area.yMin, wide, Area.height);
        part.Letters ??= Board.NewLetters();
        var inside = part.Area;
        inside.xMin += i == 0 ? HomeWide : Inset;
        inside.xMax -= i == 0 ? 0 : Inset;
        part.Letters.Put(inside, Look.Fit(part.Text, inside.width + 0.001f, Ui.Size), Ui.Size, Ink(i), i == 0 ? Side.Left : Side.Middle);
        x += wide + Between;
      }
      for (var i = count; i < parts.Length; i++) parts[i].Letters?.Say("");
    }

    void Add(string path, string text) {
      parts[count].Path = path;
      parts[count++].Text = text;
    }

    bool Hot(int i) => i == over && Heat > 0;
    Color Ink(int i) => i == count - 1 ? Look.White : Color.Lerp(Look.Quiet, Color.white, Hot(i) ? 1 : 0.35f);

    protected internal override void Paint(Paint paint) {
      paint.Plate(Area, 0.008f, new Color(0.02f, 0.06f, 0.1f, 0.75f), Look.Of(Board.Tint, 0.35f));
      for (var i = 0; i < count; i++) {
        var part = parts[i];
        if (Hot(i)) paint.Plate(new Rect(part.Area.x + 0.002f, part.Area.y + 0.003f, (i == 0 ? HomeWide : part.Area.width) - 0.004f, part.Area.height - 0.006f), 0.006f, Look.Of(Board.Tint, 0.22f + 0.4f * Push), Look.Of(Board.Tint, 0.9f), 0.0012f, 0.5f);
        if (i > 0) paint.Icon(new Rect(part.Area.x - Between - 0.001f, Area.center.y - 0.01f, 0.02f, 0.02f), Icon.Right, Look.Of(Look.Quiet, 0.7f));
        else paint.Icon(new Rect(part.Area.x + 0.008f, Area.center.y - 0.017f, 0.034f, 0.034f), Icon.Home, Board.Tint, 0.3f);
        part.Letters?.Tone(Ink(i));
      }
    }

    int At(Vector2 at) {
      for (var i = 0; i < count; i++) if (parts[i].Area.Contains(at)) return i;
      return -1;
    }

    protected internal override void Hover(Vector2 at) {
      var now = At(at);
      if (now == over) return;
      over = now;
      Repaint();
    }
    protected internal override void Press(Vector2 at) {
      base.Press(at);
      pressed = At(at);
    }
    protected internal override void Click(Vector2 at) {
      base.Click(at);
      var now = At(at);
      if (now < 0 || now != pressed || now == count - 1) return;
      Ng.Sound?.Play(Cue.Key, Board.At.TransformPoint(at));
      go(parts[now].Path);
    }

    protected internal override void Hide() { for (var i = 0; i < parts.Length; i++) parts[i].Letters?.Say(""); }
    protected internal override void Remove() {
      for (var i = 0; i < parts.Length; i++) {
        if (parts[i].Letters != null) Board.Drop(parts[i].Letters);
        parts[i].Letters = null;
      }
    }
    protected internal override void AddButtons(List<BoardButton> all) {
      for (var i = 0; i < count; i++) all.Add(Board.Named(i == 0 ? "Matrix Hub" : parts[i].Text, new Vector2(parts[i].Area.xMin + (i == 0 ? HomeWide : parts[i].Area.width) / 2, Area.center.y), i < count - 1, false));
    }
  }
}
