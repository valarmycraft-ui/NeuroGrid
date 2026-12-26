using System;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>A gate at an end of the hall that can be pointed at. What leads out of the room wants a second pull, so that nobody leaves by accident.</summary>
  sealed class RoomGate : Pointable, INamed, IDisposable {
    const float Again = 1.6f;

    readonly float width, height;
    readonly bool twice;
    readonly Action run;
    readonly Tag sign;
    Func<string> words;
    Vector3 at;
    Quaternion turn = Quaternion.identity;
    float asked = -10;
    bool hot;

    public RoomGate(float width, float height, bool twice, Action run) {
      (this.width, this.height, this.twice, this.run) = (width, height, twice, run);
      sign = new Tag("", default) { Size = 0.1f, MaxWidth = 3.4f, Range = 30, Weight = 5, Shown = false };
      Enabled = false;
      Ng.Pointing.Add(this);
    }
    public void Dispose() {
      Ng.Pointing.Remove(this);
      sign.Dispose();
    }

    /// <summary>`words` null: nothing to go to.</summary>
    public void Set(Vector3 at, Quaternion turn, Func<string> words, Func<string> note) {
      (this.at, this.turn, this.words) = (at, turn, words);
      sign.Shown = Enabled = words != null;
      if (words == null) return;
      sign.Words = words;
      sign.NoteWords = () => twice && Time.unscaledTime - asked < Again ? L.T("Noch einmal, um hinauszugehen", "Once more to go out") : note?.Invoke();
      sign.At = at + turn * new Vector3(0, height * 0.6f, -0.3f);
      asked = -10;
    }

    public void Update() {
      if (words != null && Look.Eye != null) {
        // From the other end of the hall it has to be read as well as from close by. In steps, because writing it anew costs time.
        sign.Size = Mathf.Clamp(Mathf.Ceil(Vector3.Distance(at, Look.Eye.position) / 2) * 0.036f, 0.1f, 0.34f);
      }
      if (asked > 0 && Time.unscaledTime - asked >= Again) {
        asked = -10;
        Reread();
      }
    }
    void Reread() => sign.Words = words;

    public override bool Meets(Ray ray, out float distance) {
      distance = float.PositiveInfinity;
      var back = Quaternion.Inverse(turn);
      var (from, way) = (back * (ray.origin - at), back * ray.direction);
      if (way.z < 0.01f || from.z > 0) return false;
      distance = -from.z / way.z;
      var hit = from + way * distance;
      return Mathf.Abs(hit.x) < width / 2 && hit.y > 0 && hit.y < height;
    }

    public override void Hover(Hand hand, Vector3 at) {
      if (hot) return;
      hot = true;
      sign.Color = Look.Gold;
      hand.Buzz(0.08f, 0.008f);
      Ng.Sound?.Play(Cue.Hover, this.at);
    }
    public override void Leave(Hand hand) {
      hot = false;
      sign.Color = Look.White;
    }

    public override void Press(Hand hand, Vector3 at) {
      if (twice && Time.unscaledTime - asked >= Again) {
        asked = Time.unscaledTime;
        Reread();
        Ng.Sound?.Play(Cue.Select, this.at);
        return;
      }
      asked = -10;
      Reread();
      run();
    }

    public void Names(Action<string, Vector3> tell) => tell(words(), at + turn * new Vector3(0, height * 0.35f, 0));
    public override string ToString() => "Tor: " + words?.Invoke();
  }
}
