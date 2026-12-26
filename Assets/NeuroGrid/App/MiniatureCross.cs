using System;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>The cross at the corner of an open miniature that closes it.</summary>
  sealed class MiniatureCross : Pointable, INamed, IDisposable {
    const float Radius = 0.032f;
    readonly Tag sign = new Tag("×", default) { Size = 0.034f, MaxWidth = 0.2f, Weight = 4, Range = 5, Shown = false };
    readonly string name;
    readonly Action close;
    Vector3 at;

    public MiniatureCross(string name, Action close) {
      (this.name, this.close, Enabled) = (name, close, false);
      Ng.Pointing?.Add(this);
    }

    public void Put(bool shown, Vector3 at) {
      (Enabled, sign.Shown) = (shown, shown);
      this.at = sign.At = at;
    }

    /// <summary>Wins over the miniature behind it.</summary>
    public override int Layer => 1;
    public override bool Meets(Ray ray, out float distance) {
      var way = at - ray.origin;
      distance = Vector3.Dot(way, ray.direction);
      return distance > 0 && (way - ray.direction * distance).sqrMagnitude < Radius * Radius;
    }
    public override void Hover(Hand hand, Vector3 _) => sign.Color = Look.Gold;
    public override void Leave(Hand hand) => sign.Color = Look.White;
    public override void Release(Hand hand, bool inside) {
      if (inside) close();
    }

    public void Names(Action<string, Vector3> tell) => tell("Miniatur schließen: " + name, at);
    public override string ToString() => "Kreuz: " + name;

    public void Dispose() {
      Ng.Pointing?.Remove(this);
      sign.Dispose();
    }
  }
}
