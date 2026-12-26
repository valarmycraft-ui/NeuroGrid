using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  /// <summary>Rings of light that wander over the floor, away from the user, while DataScan searches. They stay where the search began. Slow and faint, and none with reduced effects.</summary>
  sealed class ScanWave : IDisposable {
    const float Reach = 11, Height = 0.02f, FadeRate = 1.4f;
    static readonly int Strength = Shader.PropertyToID("_Strength"), Phase = Shader.PropertyToID("_Phase");
    /// <summary>A ring takes so long to the edge.</summary>
    const float Seconds = 4.5f;

    MeshRenderer ring;
    Material material;
    float strength, phase;
    bool running;

    public void Start() {
      running = !Look.Reduced;
      if (!running || Ng.Rig == null) return;
      if (ring == null) {
        material = Look.Material("ScanWave");
        ring = Shapes.Show("Suchwelle", Shapes.Plate(), material);
        ring.transform.localScale = new Vector3(Reach * 2, 1, Reach * 2);
      }
      if (strength <= 0) phase = 0;
      ring.transform.position = Ng.Rig.Feet + Vector3.up * Height;
      ring.gameObject.SetActive(true);
    }

    public void Stop() => running = false;

    public void Update(float dt) {
      if (ring == null || !running && strength <= 0) return;
      strength = Mathf.MoveTowards(strength, running && !Look.Reduced ? 1 : 0, dt * FadeRate);
      phase = Mathf.Repeat(phase + dt / Seconds, 1);
      material.SetFloat(Strength, strength);
      material.SetFloat(Phase, phase);
      if (strength <= 0) ring.gameObject.SetActive(false);
    }

    public void Dispose() {
      if (ring != null) Object.Destroy(ring.gameObject);
      if (material != null) Object.Destroy(material);
    }
  }
}
