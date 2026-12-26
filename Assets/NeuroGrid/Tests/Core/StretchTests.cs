using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  public class StretchTests {
    const float Frame = 1 / 90f;

    /// <summary>Moves the hands evenly and tells the last thing that was reached on the way.</summary>
    static StretchGoal Go(Stretch stretch, float from, float to, float seconds = 0.6f) {
      var reached = StretchGoal.None;
      var frames = (int)(seconds / Frame);
      for (var i = 1; i <= frames; i++) if (stretch.Move(from + (to - from) * i / frames, Frame) is var now && now != StretchGoal.None) reached = now;
      return reached;
    }
    static StretchGoal Rest(Stretch stretch, float at, float seconds = 0.4f) => Go(stretch, at, at, seconds);

    static Stretch Held(bool open, float at) {
      var stretch = new Stretch();
      stretch.Set(open);
      stretch.Begin(at);
      return stretch;
    }

    [Test]
    public void Pulling_opens_the_miniature_and_letting_go_leaves_it_open() {
      var stretch = Held(false, 0.5f);
      Assert.AreEqual(StretchGoal.Open, Go(stretch, 0.5f, 0.68f));
      Assert.IsTrue(stretch.IsOpen);
      stretch.End();
      Assert.IsTrue(stretch.IsOpen);
      Assert.AreEqual(StretchGoal.None, stretch.Goal);
    }

    [Test]
    public void One_single_pull_never_enters() {
      var stretch = Held(false, 0.3f);
      Assert.AreEqual(StretchGoal.Open, Go(stretch, 0.3f, 1.7f));
      Assert.AreEqual(StretchGoal.None, Rest(stretch, 1.7f, 3));
      Assert.IsFalse(stretch.Entered);
    }

    [Test]
    public void Taking_hold_again_and_pulling_on_enters_once() {
      var stretch = Held(true, 0.7f);
      Assert.AreEqual(StretchGoal.None, Go(stretch, 0.7f, 0.95f));
      Assert.AreEqual(StretchGoal.Enter, stretch.Goal);
      Assert.AreEqual(StretchGoal.Enter, Go(stretch, 0.95f, 1.05f));
      Assert.IsTrue(stretch.Entered);
      Assert.AreEqual(StretchGoal.None, Go(stretch, 1.05f, 1.4f));
      Assert.AreEqual(StretchGoal.None, Go(stretch, 1.4f, 0.1f));
      Assert.IsTrue(stretch.IsOpen);
    }

    [Test]
    public void Letting_go_before_the_second_threshold_does_not_enter() {
      var stretch = Held(true, 0.7f);
      Assert.AreEqual(StretchGoal.None, Go(stretch, 0.7f, 0.97f));
      Assert.Greater(stretch.Progress, 0.8f);
      stretch.End();
      Assert.AreEqual(StretchGoal.None, stretch.Move(2, 1));
      Assert.IsFalse(stretch.Entered);
      Assert.IsTrue(stretch.IsOpen);
    }

    [Test]
    public void Small_movements_do_nothing([Values] bool open) {
      var stretch = Held(open, 0.6f);
      for (var i = 0; i < 20; i++) Assert.AreEqual(StretchGoal.None, Go(stretch, 0.6f + (i % 2 == 0 ? 0.028f : -0.028f), 0.6f + (i % 2 == 0 ? -0.028f : 0.028f), 0.2f));
      Assert.AreEqual(0, stretch.Progress);
      Assert.AreEqual(open, stretch.IsOpen);
    }

    [Test]
    public void A_hand_that_jumps_for_a_moment_does_not_count([Values] bool open) {
      var stretch = Held(open, 0.6f);
      for (var i = 0; i < 5; i++) Assert.AreEqual(StretchGoal.None, stretch.Move(2.5f, Frame));
      Assert.AreEqual(StretchGoal.None, Rest(stretch, 0.6f));
      Assert.AreEqual(open, stretch.IsOpen);
      Assert.IsFalse(stretch.Entered);
    }

    [Test]
    public void Whoever_changes_their_mind_goes_back_half_the_way() {
      var stretch = Held(false, 0.5f);
      Go(stretch, 0.5f, 0.66f, 1);
      Assert.IsTrue(stretch.IsOpen);
      // A little back is not enough, so it does not flicker at the threshold.
      Assert.AreEqual(StretchGoal.None, Go(stretch, 0.66f, 0.59f));
      Assert.AreEqual(StretchGoal.Close, Go(stretch, 0.59f, 0.52f));
      Assert.IsFalse(stretch.IsOpen);
      Assert.AreEqual(StretchGoal.Open, Go(stretch, 0.52f, 0.7f));
    }

    [Test]
    public void Pressing_an_open_miniature_together_closes_it() {
      var stretch = Held(true, 0.8f);
      Assert.AreEqual(StretchGoal.None, Go(stretch, 0.8f, 0.5f));
      Assert.AreEqual(StretchGoal.Close, stretch.Goal);
      Assert.AreEqual(StretchGoal.Close, Rest(stretch, 0.42f));
      Assert.IsFalse(stretch.IsOpen);
      Assert.AreEqual(StretchGoal.None, Rest(stretch, 0.45f));
      Assert.AreEqual(StretchGoal.Open, Rest(stretch, 0.7f));
    }

    [Test]
    public void Pressing_a_closed_crate_does_nothing() {
      var stretch = Held(false, 0.6f);
      Assert.AreEqual(StretchGoal.None, Go(stretch, 0.6f, 0.05f));
      Assert.AreEqual(StretchGoal.None, stretch.Goal);
    }

    [Test]
    public void Hands_close_together_can_open_and_enter_but_not_press() {
      var stretch = Held(true, 0.1f);
      Assert.AreEqual(StretchGoal.None, Go(stretch, 0.1f, 0));
      Assert.IsTrue(stretch.IsOpen);
      Assert.AreEqual(StretchGoal.Enter, Go(stretch, 0, 0.6f));
    }

    [Test]
    public void Nobody_has_to_stretch_their_arms_too_far() {
      Assert.AreEqual(1.0f, Held(true, 0.7f).Reach(StretchGoal.Enter), 0.001f);
      Assert.AreEqual(Stretch.Span, Held(true, 1.0f).Reach(StretchGoal.Enter), 0.001f);
      Assert.AreEqual(1.1f + Stretch.LeastEnterPull, Held(true, 1.1f).Reach(StretchGoal.Enter), 0.001f);
    }

    [Test]
    public void Progress_grows_evenly_and_the_size_follows_the_hands() {
      var stretch = Held(false, 0.5f);
      var before = 0f;
      for (var at = 0.5f; at < 0.63f; at += 0.005f) {
        stretch.Move(at, Frame);
        Assert.GreaterOrEqual(stretch.Progress, before);
        Assert.Less(stretch.Progress, 1);
        Assert.AreEqual(at / 0.5f, stretch.Scale, 0.001f);
        before = stretch.Progress;
      }
      Assert.Greater(before, 0.8f);
    }

    [Test]
    public void The_menu_may_open_and_close_it_while_it_is_held() {
      var stretch = Held(false, 0.5f);
      stretch.Move(0.55f, Frame);
      stretch.Set(true);
      Assert.AreEqual(StretchGoal.None, Rest(stretch, 0.55f));
      Assert.AreEqual(StretchGoal.Enter, Go(stretch, 0.55f, 0.95f, 1));
    }

    static bool Go(Fold fold, float from, float to, float seconds = 0.6f) {
      var done = false;
      var frames = (int)(seconds / Frame);
      for (var i = 1; i <= frames; i++) done |= fold.Move(from + (to - from) * i / frames, Frame);
      return done;
    }

    [Test]
    public void Folding_the_room_needs_hands_that_come_together() {
      var fold = new Fold();
      fold.Begin(0.8f);
      Assert.IsFalse(Go(fold, 0.8f, 0.45f));
      Assert.Greater(fold.Progress, 0.5f);
      Assert.IsTrue(Go(fold, 0.45f, 0.25f));
      Assert.IsFalse(Go(fold, 0.25f, 0.1f));
    }

    [Test]
    public void Letting_go_of_the_room_early_does_nothing() {
      var fold = new Fold();
      fold.Begin(0.8f);
      Go(fold, 0.8f, 0.5f);
      fold.End();
      Assert.AreEqual(0, fold.Progress);
      Assert.IsFalse(fold.Move(0.1f, 1));
    }

    [Test]
    public void Hands_that_began_close_together_first_have_to_part() {
      var fold = new Fold();
      fold.Begin(0.25f);
      Assert.IsFalse(Go(fold, 0.25f, 0.05f));
      Assert.IsFalse(fold.Armed);
      Assert.IsFalse(Go(fold, 0.05f, 0.7f));
      Assert.IsTrue(fold.Armed);
      Assert.IsTrue(Go(fold, 0.7f, 0.2f));
    }
  }
}
