using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  /// <summary>The round hall of the hub: an arcade of pointed arches around the gates, rings of light in the vault, the name above it all.</summary>
  sealed class HubHall : IDisposable {
    const int Arches = 14;
    const float Radius = 8.4f, High = 6.2f, Frame = 0.34f, VaultHeight = 7.2f, VaultSize = 15.5f;

    readonly List<Object> made = new List<Object>();

    public HubHall(Transform parent) {
      Shapes.Sky(parent);
      var floor = Shapes.Floor(parent);
      floor.sharedMaterial.SetVector("_Center", new Vector4(0, 0, 3.6f, 1.2f));
      made.Add(floor.sharedMaterial);

      // One mesh for each colour, so that the whole arcade is drawn with two calls.
      var width = 2 * Radius * Mathf.Tan(Mathf.PI / Arches) - Frame * 2.6f;
      var (arch, column) = (Shapes.Arch(width, High, Frame, 0.6f), Shapes.Column(0.2f, VaultHeight));
      Join("Arkaden", arch, i => Matrix4x4.TRS(Around(i, Radius), Quaternion.Euler(0, i * 360f / Arches, 0), Vector3.one), Look.Violet, 0.5f, parent);
      Join("Säulen", column, i => Matrix4x4.TRS(Around(i + 0.5f, Radius / Mathf.Cos(Mathf.PI / Arches) - 0.35f), Quaternion.Euler(0, (i + 0.5f) * 360f / Arches, 0), Vector3.one), Look.Cyan, 0.55f, parent);
      Object.Destroy(arch);
      Object.Destroy(column);

      var halo = Look.Material("HubHalo");
      made.Add(halo);
      var vault = Shapes.Show("Gewölbe", Shapes.Plate(), halo, parent).transform;
      vault.localPosition = new Vector3(0, VaultHeight, 0);
      vault.localScale = Vector3.one * VaultSize;

      Write("NEUROGRID", 0.52f, 5.2f, Look.Of(Look.White, 0.95f), 18, parent);
      Write("Don't browse your files. Enter your data.", 0.155f, 4.76f, Look.Of(Look.Cyan, 0.8f), 4, parent);
    }

    static void Write(string words, float size, float height, Color color, float spacing, Transform parent) {
      var text = Look.Text(parent, size);
      text.text = words;
      text.characterSpacing = spacing;
      text.color = color;
      text.rectTransform.sizeDelta = new Vector2(20, 1);
      text.transform.localPosition = new Vector3(0, height, Radius - 0.6f);
      text.renderer.sortingOrder = 0;
    }

    static Vector3 Around(float i, float radius) => Quaternion.Euler(0, i * 360f / Arches, 0) * Vector3.forward * radius;

    void Join(string name, Mesh mesh, Func<int, Matrix4x4> place, Color tint, float glow, Transform parent) {
      var parts = new CombineInstance[Arches];
      for (var i = 0; i < Arches; i++) parts[i] = new CombineInstance { mesh = mesh, transform = place(i) };
      var all = new Mesh { indexFormat = IndexFormat.UInt32 };
      all.CombineMeshes(parts);
      var material = Look.Material("Metal");
      material.SetColor("_Tint", tint);
      material.SetFloat("_Glow", glow);
      Shapes.Show(name, all, material, parent);
      made.Add(all);
      made.Add(material);
    }

    public void Dispose() {
      foreach (var thing in made) Object.Destroy(thing);
    }
  }
}
