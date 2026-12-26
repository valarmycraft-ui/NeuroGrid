using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using TMPro;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// A name in the world, with a smaller line below it if there is a note. It costs next to nothing by itself: only the most important ones that
  /// are near enough to be read get letters, never more than Limit. Either flat on something, or facing the user with a plate behind it.
  /// </summary>
  public sealed class Tag : IDisposable {
    public const int Limit = 140;
    const float ChooseSeconds = 0.12f, FadeRate = 9, LeastNote = 0.62f;
    /// <summary>Letters smaller than this, as height by distance, cannot be read in a headset.</summary>
    const float Readable = 0.0085f;

    /// <summary>Writing letters takes time. When many names come into sight at once, the most important ones come first and the others in the next frames.</summary>
    const int PerFrame = 8;
    /// <summary>So many signs are made in the first seconds, a few per frame, instead of when they are needed.</summary>
    const int Stock = 110, StockPerFrame = 2;

    static readonly List<Tag> all = new List<Tag>(), wanted = new List<Tag>(), shown = new List<Tag>(), fresh = new List<Tag>();
    static int made;
    static readonly Stack<Sign> free = new Stack<Sign>();
    static readonly Comparison<Tag> bestFirst = (a, b) => b.score.CompareTo(a.score);
    static float wait;
    static bool listening, english;

    // --- One name ---

    Func<string> words, note;
    Vector3 at;
    Quaternion turn = Quaternion.identity;
    float size = 0.05f, maxWidth = 1, noteSize = LeastNote, score, away;
    Color color = Look.White;
    bool facing = true, plate = true, over, visible = true, chosen;
    Sign sign;

    /// <summary>`at`: middle of the name in the world.</summary>
    public Tag(string text, Vector3 at) : this(() => text, at) { }
    public Tag(Func<string> text, Vector3 at) {
      (words, this.at) = (text, at);
      all.Add(this);
      wait = 0;
      if (listening) return;
      listening = true;
      english = L.English;
      Heart.Beat += Tick;
    }

    public string Text { set => Words = () => value; }
    public Func<string> Words { set { words = value; Stale(); } }
    /// <summary>Null for none. May have several lines.</summary>
    public string Note { set => NoteWords = value == null ? (Func<string>)null : () => value; }
    public Func<string> NoteWords { set { note = value; Stale(); } }
    /// <summary>Height of the letters of the note, compared to those of the name. One that is too long gets smaller first.</summary>
    public float NoteSize { set { if (noteSize == value) return; noteSize = value; Stale(); } }
    public Vector3 At {
      get => at;
      set {
        at = value;
        sign?.Place(this);
      }
    }
    /// <summary>For flat ones. The front looks along -z, like that of boards and boxes.</summary>
    public Quaternion Turn { set { turn = value; sign?.Place(this); } }
    /// <summary>Always turned to the user. Otherwise it lies flat as Turn says.</summary>
    public bool Facing { set { facing = value; sign?.Place(this); } }
    /// <summary>Dark glass behind the letters.</summary>
    public bool Plate { set { plate = value; Stale(); } }
    /// <summary>Seen through everything that is in front of it. For the one a hand points at.</summary>
    public bool Over { set { if (over == value) return; over = value; Stale(); } }
    /// <summary>Height of the letters in metres. At least 0.011 for every metre of distance is good to read.</summary>
    public float Size { set { if (size == value) return; size = value; Stale(); } }
    /// <summary>Longer names get a little smaller first and then lose their middle.</summary>
    public float MaxWidth { set { if (maxWidth == value) return; maxWidth = value; Stale(); } }
    public Color Color { set { if (color == value) return; color = value; sign?.Tone(this); } }
    public bool Shown { get => visible; set { if (visible == value) return; visible = value; wait = 0; } }
    /// <summary>Not shown from farther away than this.</summary>
    public float Range = 14;
    /// <summary>Above 1 it is preferred when there are too many.</summary>
    public float Weight = 1;

    void Stale() => sign?.Write(this);

    public void Dispose() {
      all.Remove(this);
      Release();
    }

    void Release() {
      if (sign == null) return;
      sign.Show(false);
      free.Push(sign);
      sign = null;
      shown.Remove(this);
    }

    // --- All of them ---

    static void Tick(float dt) {
      var eye = Look.Eye;
      if (eye == null) return;
      if (english != L.English) {
        english = L.English;
        foreach (var tag in shown) tag.Stale();
      }
      if (!Look.Warm()) for (var i = 0; i < StockPerFrame && made < Stock; i++) free.Push(new Sign());
      wait -= dt;
      if (wait <= 0) {
        wait = ChooseSeconds;
        Choose(eye.position, eye.forward);
      }
      foreach (var tag in shown) {
        tag.sign.Fade(dt);
        if (tag.facing) tag.sign.Place(tag);
      }
    }

    static void Choose(Vector3 eye, Vector3 forward) {
      wanted.Clear();
      foreach (var tag in all) {
        tag.chosen = false;
        if (!tag.visible) continue;
        var way = tag.at - eye;
        tag.away = way.magnitude;
        if (tag.away > tag.Range || tag.away < 0.05f) continue;
        var apparent = tag.size / tag.away;
        // Once it can be read it stays until it is clearly too small, or it would flicker.
        if (apparent < Readable * (tag.sign != null ? 0.85f : 1)) continue;
        // The head turns between two choices, so those beside the view count too.
        if (tag.away > 1 && Vector3.Dot(way, forward) < tag.away * 0.25f) continue;
        // From behind or from the side nothing of a flat one can be seen.
        if (!tag.facing && Vector3.Dot(way, tag.turn * Vector3.forward) < tag.away * 0.08f) continue;
        tag.score = apparent * tag.Weight * (tag.sign != null ? 1.15f : 1);
        wanted.Add(tag);
      }
      if (wanted.Count > Limit) {
        wanted.Sort(bestFirst);
        wanted.RemoveRange(Limit, wanted.Count - Limit);
      }
      foreach (var tag in wanted) tag.chosen = true;
      for (var i = shown.Count - 1; i >= 0; i--) if (!shown[i].chosen) shown[i].Release();
      fresh.Clear();
      foreach (var tag in wanted) if (tag.sign == null) fresh.Add(tag);
      if (fresh.Count > PerFrame) {
        fresh.Sort(bestFirst);
        wait = 0;
      }
      for (var i = 0; i < fresh.Count && i < PerFrame; i++) {
        var tag = fresh[i];
        tag.sign = free.Count > 0 ? free.Pop() : new Sign();
        tag.sign.Show(true);
        tag.sign.Write(tag);
        shown.Add(tag);
      }
      // The nearest one last, so that every plate covers what is behind it, and after them those that are seen through everything. They are nearly in
      // order from the last time.
      for (var i = 1; i < shown.Count; i++) {
        var one = shown[i];
        var k = i;
        for (; k > 0 && (shown[k - 1].over == one.over ? shown[k - 1].away < one.away : !one.over); k--) shown[k] = shown[k - 1];
        shown[k] = one;
      }
      for (var i = 0; i < shown.Count; i++) shown[i].sign.SetOrder(1 + i * 2);
    }

    /// <summary>The letters and the plate one name borrows while it can be seen.</summary>
    sealed class Sign {
      static readonly int FadeId = Shader.PropertyToID("_Fade"), SizeId = Shader.PropertyToID("_Size"), TintId = Shader.PropertyToID("_Tint");
      static Transform group;
      static Material glass, glassOver;
      readonly Transform at;
      readonly TextMeshPro name, note;
      readonly MeshRenderer nameLook, noteLook, plate;
      readonly MaterialPropertyBlock look = new MaterialPropertyBlock(), plateLook = new MaterialPropertyBlock();
      float fade;
      int order;
      bool foreign;

      public Sign() {
        made++;
        if (group == null) group = new GameObject("Schilder").transform;
        if (glass == null) {
          (glass, glassOver) = (Look.Material("Sign"), Look.Material("Sign"));
          glassOver.SetFloat("_Test", (float)UnityEngine.Rendering.CompareFunction.Always);
          // It lies on other signs, and nobody can read two texts at once.
          glassOver.SetFloat("_Cover", 1);
        }
        at = new GameObject("Schild").transform;
        at.SetParent(group, false);
        plate = Shapes.Show("Glas", Shapes.Board(), glass, at);
        name = Look.Text(at, 1);
        note = Look.Text(at, LeastNote);
        (nameLook, noteLook) = (name.GetComponent<MeshRenderer>(), note.GetComponent<MeshRenderer>());
        name.rectTransform.sizeDelta = note.rectTransform.sizeDelta = new Vector2(100, 1);
        note.color = Look.Quiet;
        at.gameObject.SetActive(false);
      }

      public void Show(bool shown) {
        at.gameObject.SetActive(shown);
        fade = Look.Reduced ? 1 : 0;
      }

      public void Write(Tag tag) {
        var size = tag.size;
        var text = tag.words() ?? "";
        var small = tag.note?.Invoke();
        var room = tag.maxWidth / size;
        // Its unit is the height of the letters.
        var scale = Mathf.Clamp(room / Mathf.Max(0.01f, Look.Width(text)), 0.78f, 1);
        name.text = Look.Fit(text, room, scale);
        name.fontSize = scale * 10;
        name.fontSharedMaterial = note.fontSharedMaterial = tag.over ? Look.TextOnTop : Look.TextInside;
        var width = Look.Width(name.text) * scale;
        var lines = 0;
        var noteScale = tag.noteSize;
        if (!string.IsNullOrEmpty(small)) {
          var each = small.Split('\n');
          lines = each.Length;
          var longest = 0.01f;
          foreach (var line in each) longest = Mathf.Max(longest, Look.Width(line));
          noteScale = Mathf.Clamp(room / longest, Mathf.Min(LeastNote, noteScale), noteScale);
          if (lines == 1) longest = Look.Width(small = Look.Fit(small, room, noteScale));
          note.text = small;
          note.fontSize = noteScale * 10;
          width = Mathf.Max(width, longest * noteScale);
        } else note.text = "";
        var below = lines * noteScale * 1.22f;
        name.transform.localPosition = new Vector3(0, tag.plate ? below / 2 : 0, 0);
        note.transform.localPosition = new Vector3(0, name.transform.localPosition.y - 0.62f - below / 2, 0);
        note.rectTransform.sizeDelta = new Vector2(100, Mathf.Max(1, below));
        plate.enabled = tag.plate;
        if (tag.plate) {
          plate.sharedMaterial = tag.over ? glassOver : glass;
          var area = new Vector2(width + 0.95f, 1.45f + below);
          plate.transform.localScale = new Vector3(area.x, area.y, 1);
          plateLook.SetVector(SizeId, area);
        }
        foreign = false;
        foreach (var letter in name.text) foreign |= letter > 0x24f;
        foreach (var letter in note.text) foreign |= letter > 0x24f;
        if (foreign) {
          name.ForceMeshUpdate();
          note.ForceMeshUpdate();
        }
        Tone(tag);
        Place(tag);
        SetOrder(order);
        Send();
      }

      public void Tone(Tag tag) {
        name.color = tag.color;
        plateLook.SetColor(TintId, tag.color == Look.White ? Look.Cyan : tag.color);
        if (plate.enabled) plate.SetPropertyBlock(plateLook);
      }

      public void Place(Tag tag) {
        var turn = tag.turn;
        if (tag.facing && Look.Eye is { } eye) {
          var way = tag.at - eye.position;
          // Names stay level while the head tilts.
          if (way.sqrMagnitude > 1e-6f) turn = Quaternion.LookRotation(way, Mathf.Abs(way.normalized.y) > 0.98f ? eye.up : Vector3.up);
        }
        at.SetPositionAndRotation(tag.at, turn);
        if (at.localScale.x != tag.size) at.localScale = Vector3.one * tag.size;
      }

      public void Fade(float dt) {
        if (fade >= 1) return;
        fade = Mathf.Min(1, fade + dt * FadeRate);
        Send();
      }

      void Send() {
        look.SetFloat(FadeId, fade);
        plateLook.SetFloat(FadeId, fade);
        nameLook.SetPropertyBlock(look);
        noteLook.SetPropertyBlock(look);
        if (plate.enabled) plate.SetPropertyBlock(plateLook);
        if (!foreign) return;
        foreach (var other in at.GetComponentsInChildren<TMP_SubMesh>()) other.renderer.SetPropertyBlock(look);
      }

      public void SetOrder(int value) {
        order = value;
        plate.sortingOrder = value;
        name.sortingOrder = value + 1;
        note.sortingOrder = value + 1;
        if (!foreign) return;
        foreach (var other in at.GetComponentsInChildren<TMP_SubMesh>()) other.renderer.sortingOrder = value + 1;
      }
    }
  }
}
