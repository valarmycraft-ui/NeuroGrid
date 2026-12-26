using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Something hands can point at, press and grab. It registers itself with Pointing.Add and leaves with Pointing.Remove.
  /// One object may stand for many things, such as all files of a shelf, and find out itself which one is meant.
  /// All positions are in the world. Everything is called from the main thread, at most once per frame and hand.
  /// </summary>
  public abstract class Pointable {
    /// <summary>Not pointed at, pressed or grabbed while false.</summary>
    public bool Enabled = true;
    /// <summary>Wins over everything with a lower layer the ray also meets, however near that is. World 0, menus 10, dialogs 20.</summary>
    public virtual int Layer => 0;

    /// <summary>Where the ray meets it, as a distance along the ray (its direction has length 1).</summary>
    public abstract bool Meets(Ray ray, out float distance);
    /// <summary>Every frame while a hand points at it.</summary>
    public virtual void Hover(Hand hand, Vector3 at) { }
    public virtual void Leave(Hand hand) { }

    /// <summary>The trigger went down on it.</summary>
    public virtual void Press(Hand hand, Vector3 at) { }
    /// <summary>Every frame while the trigger stays down, wherever the hand points now. `ray` is where it points.</summary>
    public virtual void Drag(Hand hand, Ray ray) { }
    /// <summary>`inside` tells whether the hand still points at it, so that it counts as a click.</summary>
    public virtual void Release(Hand hand, bool inside) { }

    /// <summary>How far a hand is from it, for grabbing without a ray. Infinity if it cannot be grabbed by hand.</summary>
    public virtual float Distance(Vector3 hand) => float.PositiveInfinity;
    /// <summary>The grip went down near it (`near`), or while pointing at it. Returns whether it is held from now on.</summary>
    public virtual bool Grab(Hand hand, bool near) => false;
    /// <summary>Every frame while it is held.</summary>
    public virtual void Hold(Hand hand) { }
    public virtual void Drop(Hand hand) { }

    /// <summary>The stick of the hand that points at it was pushed up (positive) or down. Returns whether that was used, so that it does not move the user.</summary>
    public virtual bool Scroll(Hand hand, float amount) => false;
  }
}
