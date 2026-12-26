using System;

namespace NeuroGrid.Core {
  public enum StretchGoal { None, Open, Close, Enter }

  /// <summary>
  /// What two hands that hold a crate mean when they move apart or together (progressive DataExpand). A closed crate becomes an open miniature,
  /// and stays one when it is let go. Only somebody who takes hold of an open miniature again and pulls on over the second threshold enters:
  /// one single pull never leads through both. Letting go never changes anything. Knows only the distance between the hands, in metres.
  /// </summary>
  public sealed class Stretch {
    /// <summary>So far apart from where they took hold the hands have to go.</summary>
    public const float OpenPull = 0.14f, EnterPull = 0.3f;
    /// <summary>Nobody has to stretch their arms further than this, unless they took hold almost as far apart.</summary>
    public const float Span = 1.2f, LeastEnterPull = 0.18f;
    /// <summary>An open miniature closes when the hands press it together to this share.</summary>
    public const float CloseShare = 0.55f;
    /// <summary>Unsteady hands: up to here it does not count at all.</summary>
    public const float Still = 0.03f;
    /// <summary>A threshold has to be passed for this long. When a controller is lost and found again it jumps for a moment.</summary>
    public const float Seconds = 0.1f, EnterSeconds = 0.2f;
    /// <summary>What was opened or closed goes back when the hands return half the way, as long as they do not let go.</summary>
    const float Back = 0.5f, Closest = 0.08f;

    float begin, held, over;
    bool beganOpen;

    public bool IsOpen { get; private set; }
    public bool Active { get; private set; }
    /// <summary>Opened or closed since both hands took hold, so letting go is what comes next.</summary>
    public bool Fresh => Active && IsOpen != beganOpen;
    /// <summary>The way in was asked for. Until the hands let go nothing else happens.</summary>
    public bool Entered { get; private set; }
    /// <summary>What the hands are on their way to, and how far, from 0 to 1.</summary>
    public StretchGoal Goal { get; private set; }
    public float Progress { get; private set; }
    /// <summary>How much larger or smaller than when they took hold.</summary>
    public float Scale { get; private set; } = 1;

    /// <summary>For the ways without two hands, such as the menu.</summary>
    public void Set(bool open) {
      IsOpen = open;
      if (Active) Begin(held);
    }

    /// <summary>The second hand took hold.</summary>
    public void Begin(float distance) {
      begin = held = Math.Max(distance, Closest);
      (Active, beganOpen, Entered, Goal, Progress, Scale, over) = (true, IsOpen, false, StretchGoal.None, 0, 1, 0);
    }

    /// <summary>One of the hands let go. The state stays as it is.</summary>
    public void End() => (Active, Entered, Goal, Progress, Scale, over) = (false, false, StretchGoal.None, 0, 1, 0);

    /// <summary>The distance at which the hands reach something.</summary>
    public float Reach(StretchGoal goal) => goal switch {
      StretchGoal.Open => begin + OpenPull,
      StretchGoal.Enter => Math.Max(begin + LeastEnterPull, Math.Min(begin + EnterPull, Span)),
      StretchGoal.Close => begin * CloseShare,
      _ => begin,
    };

    /// <summary>Once per frame. Tells what has just been reached.</summary>
    public StretchGoal Move(float distance, float seconds) {
      if (!Active) return StretchGoal.None;
      held = Math.Max(distance, Closest);
      Scale = held / begin;
      if (Entered) return StretchGoal.None;
      var goal = Wanted();
      if (goal != Goal) (Goal, over) = (goal, 0);
      Progress = goal == StretchGoal.None ? 0 : Share(goal);
      over = Progress >= 1 ? over + seconds : 0;
      if (Progress < 1 || over < (goal == StretchGoal.Enter ? EnterSeconds : Seconds)) return StretchGoal.None;
      if (goal == StretchGoal.Enter) Entered = true;
      else IsOpen = goal == StretchGoal.Open;
      (Goal, over) = (goal == StretchGoal.Enter ? goal : StretchGoal.None, 0);
      if (goal != StretchGoal.Enter) Progress = 0;
      return goal;
    }

    StretchGoal Wanted() {
      var pull = held - begin;
      if (!Fresh) {
        if (Math.Abs(pull) <= Still) return StretchGoal.None;
        if (pull > 0) return IsOpen ? StretchGoal.Enter : StretchGoal.Open;
        // Hands that are close together already have no way left to press.
        return IsOpen && begin * (1 - CloseShare) > Still * 2 ? StretchGoal.Close : StretchGoal.None;
      }
      // Changed within this hold: only the way back counts.
      return IsOpen ? pull < OpenPull * Back ? StretchGoal.Close : StretchGoal.None
        : held > begin * (1 - (1 - CloseShare) * Back) ? StretchGoal.Open : StretchGoal.None;
    }

    float Share(StretchGoal goal) {
      if (Fresh) return 1;
      var from = begin + (goal == StretchGoal.Close ? -Still : Still);
      return Math.Min(1, Math.Max(0, (held - from) / (Reach(goal) - from)));
    }
  }

  /// <summary>
  /// DataCollapse: both hands hold the room itself and bring it together. Nothing happens unless they began well apart, and letting go early
  /// changes nothing.
  /// </summary>
  public sealed class Fold {
    /// <summary>The hands begin at least this far apart, and end at most this far.</summary>
    public const float Least = 0.36f, Together = 0.2f;
    const float Share = 0.42f, Seconds = 0.12f;

    float begin, over;

    public bool Active { get; private set; }
    /// <summary>The hands were far enough apart once, so that bringing them together means something.</summary>
    public bool Armed => begin >= Least;
    public bool Done { get; private set; }
    /// <summary>From 0 to 1.</summary>
    public float Progress { get; private set; }

    public void Begin(float distance) => (begin, over, Active, Done, Progress) = (distance, 0, true, false, 0);
    public void End() => (Active, Done, Progress, over) = (false, false, 0, 0);

    /// <summary>Once per frame. True when it is done, once.</summary>
    public bool Move(float distance, float seconds) {
      if (!Active || Done) return false;
      // Whoever pulls further apart first starts from there.
      begin = Math.Max(begin, distance);
      if (!Armed) return false;
      var goal = Math.Max(Together, begin * Share);
      var from = begin - Stretch.Still;
      Progress = Math.Min(1, Math.Max(0, (from - distance) / (from - goal)));
      over = Progress >= 1 ? over + seconds : 0;
      return Done = over >= Seconds;
    }
  }
}
