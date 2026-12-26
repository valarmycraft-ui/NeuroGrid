using System;
using NeuroGrid.Core;

namespace NeuroGrid.App {
  /// <summary>One thing the user can do. HUD, action wheel and keyboard all offer the same ones, so they always agree on what is possible.</summary>
  public sealed class Command {
    public readonly string Id;
    readonly Func<string> title, why;
    readonly Func<Icon> icon;
    readonly Action run;
    /// <summary>For tight places, such as the wheel.</summary>
    public Func<string> Short { get; internal set; }
    /// <summary>What it does, in one sentence.</summary>
    public Func<string> About { get; internal set; }
    /// <summary>Changes or removes something that is not easily brought back.</summary>
    public bool Grave { get; internal set; }
    /// <summary>Opens something of its own, so the HUD goes out of the way.</summary>
    public bool Leaves { get; internal set; }
    /// <summary>For what can be on or off. Null for everything else.</summary>
    public Func<bool> OnIf { get; internal set; }
    public Hotkey[] Keys { get; internal set; } = Array.Empty<Hotkey>();

    // As they were at the last look, so that nobody has to ask in every frame.
    public string Title { get; private set; }
    public Icon Icon { get; private set; }
    /// <summary>Why it is not possible at the moment, or "".</summary>
    public string Problem { get; private set; } = "";
    public bool Possible => Problem.Length == 0;

    internal Command(string id, Func<Icon> icon, Func<string> title, Func<string> why, Action run) => (Id, this.icon, this.title, this.why, this.run, Title) = (id, icon, title, why, run, id);

    /// <summary>Returns whether something changed.</summary>
    internal bool Look() {
      var (nowTitle, nowIcon, nowProblem) = (title(), icon(), why() ?? "");
      if (nowTitle == Title && nowIcon == Icon && nowProblem == Problem) return false;
      (Title, Icon, Problem) = (nowTitle, nowIcon, nowProblem);
      return true;
    }

    internal void Run() => run();

    public string ShortTitle => Short?.Invoke() ?? Title;
    /// <summary>One line for whoever points at it: why not, or what it does and which key does it, too.</summary>
    public string Hint(bool keys) {
      if (!Possible) return Problem;
      var text = About?.Invoke() ?? Title;
      return keys && Keys.Length > 0 ? $"{text}  [{Keys[0]}]" : text;
    }
  }
}
