using System;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Something in the hub that leads somewhere: a gate or a small crate on the desk. The trigger means it, once more enters it.
  /// Files can be dropped on it.
  /// </summary>
  abstract class HubThing : Pointable, INamed, IDropTarget, IDisposable {
    protected const float Rate = 10;

    protected readonly Hub Hub;
    /// <summary>Where it leads. A file for favourites that are one, null for the way out.</summary>
    public Entry Entry { get; protected set; }
    int hands;
    bool over;

    protected HubThing(Hub hub) => Hub = hub;

    public abstract string Title { get; }
    /// <summary>What there is to know about it, one or two lines.</summary>
    public abstract string About { get; }
    public abstract Icon Icon { get; }
    /// <summary>Whether it leads somewhere at the moment.</summary>
    public abstract bool Ready { get; }
    /// <summary>Where to point at it.</summary>
    protected abstract Vector3 Middle { get; }
    protected bool Hot => hands != 0 || over;
    protected bool IsMeant => Hub.Chosen == this;

    public override void Hover(Hand hand, Vector3 at) {
      var bit = hand.Left ? 1 : 2;
      if ((hands & bit) != 0) return;
      hands |= bit;
      hand.Buzz(0.1f, 0.01f);
      Ng.Sound?.Play(Cue.Hover, at);
    }
    public override void Leave(Hand hand) => hands &= ~(hand.Left ? 1 : 2);

    public override void Release(Hand hand, bool inside) {
      if (inside) Hub.Point(this, hand);
    }

    public string DropFolder => Ready && Entry is { IsFolder: true } entry ? entry.Path : null;
    public void DropHint(bool over) => this.over = over;

    public void Names(Action<string, Vector3> tell) => tell(Title, Middle);
    public override string ToString() => Title;

    /// <summary>Forgets hands that cannot say goodbye any more.</summary>
    public void Rest() => (hands, over) = (0, false);
    public abstract void Dispose();

    protected static float Ease(float now, float goal, float dt) {
      if (Look.Reduced) return goal;
      now = Mathf.Lerp(now, goal, 1 - Mathf.Exp(-dt * Rate));
      return Mathf.Abs(now - goal) < 0.004f ? goal : now;
    }

    protected static string Counted(int folders, int files) =>
      L.T($"{Format.Number(folders)} Ordner · {Format.Number(files)} {(files == 1 ? "Datei" : "Dateien")}", $"{Format.Number(folders)} {(folders == 1 ? "folder" : "folders")} · {Format.Number(files)} {(files == 1 ? "file" : "files")}");
  }
}
