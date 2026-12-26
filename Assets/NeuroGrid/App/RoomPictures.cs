using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using NeuroGrid.Core;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  /// <summary>
  /// What can be seen on cards: pictures, films and the first page of a PDF, as Windows shows them. Only for what is near and in view, a few at
  /// a time and one new one per frame, all of them in one texture. What is only online is never fetched for it.
  /// </summary>
  sealed class RoomPictures : IDisposable {
    const int Pixels = 192, Places = 80, AtOnce = 3;
    const float Near = 5.5f, ChooseSeconds = 0.25f, FadeRate = 14;

    [StructLayout(LayoutKind.Sequential)]
    struct Sent {
      public Vector3 At; public float Place;
      public Vector4 Turn;
      public Vector2 Size, Share;
      public Vector2 Card; public float Near, Fade;
      public float Chosen, Sign, Dim, Deep;
    }

    sealed class Place {
      public string Path;
      public DateTime Changed;
      /// <summary>Share of the square the picture fills. 0 while there is none.</summary>
      public Vector2 Share;
      public float Wanted, Fade, Hot;
      public int Card = -1;
    }

    static readonly int PicturesId = Shader.PropertyToID("_Pictures"), Cards = Shader.PropertyToID("_Cards");

    readonly Shelves shelves;
    readonly Place[] places = new Place[Places];
    readonly Dictionary<string, Place> byPath = new Dictionary<string, Place>(Paths.Precise);
    /// <summary>What Windows has no picture of, so that nobody asks again as long as it does not change.</summary>
    readonly Dictionary<string, DateTime> none = new Dictionary<string, DateTime>(Paths.Precise);
    readonly List<(float Away, int Card)> near = new List<(float, int)>();
    static readonly Comparison<(float Away, int Card)> nearestFirst = (a, b) => a.Away.CompareTo(b.Away);
    readonly Sent[] sent = new Sent[Places];
    readonly Queue<(Place Place, Entry Entry, Picture Picture)> ready = new Queue<(Place, Entry, Picture)>();
    Texture2DArray texture;
    Texture2D one;
    byte[] square;
    Material material;
    MaterialPropertyBlock look;
    GraphicsBuffer buffer;
    CancellationTokenSource stop = new CancellationTokenSource();
    int asking;
    float wait;

    public RoomPictures(Shelves shelves) {
      this.shelves = shelves;
      for (var i = 0; i < Places; i++) places[i] = new Place();
      Make();
      // Once without anything to show, so that all of this is ready when the first pictures come.
      Choose(default, Vector3.forward);
      Draw(0);
    }

    public void Dispose() {
      stop.Cancel();
      buffer?.Dispose();
      foreach (var thing in new Object[] { texture, one, material }) Object.Destroy(thing);
    }

    /// <summary>Other cards stand there now. `calm`: many of them are the same as before.</summary>
    public void Begin(bool calm) {
      foreach (var place in places) place.Card = -1;
      wait = 0;
      if (calm) return;
      stop.Cancel();
      stop = new CancellationTokenSource();
      asking = 0;
      none.Clear();
    }

    public static bool Fits(Entry entry) => !entry.OnlineOnly && !entry.IsLink && entry.Size > 0 && Kinds.Of(entry) is FileKind.Picture or FileKind.Film or FileKind.Pdf;

    void Make() {
      texture = new Texture2DArray(Pixels, Pixels, Places, TextureFormat.RGBA32, true, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
      texture.Apply(false, true);
      one = new Texture2D(Pixels, Pixels, TextureFormat.RGBA32, true, false);
      square = new byte[Pixels * Pixels * 4];
      material = Look.Material("RoomPicture");
      buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Places, Marshal.SizeOf<Sent>());
      look = new MaterialPropertyBlock();
      look.SetTexture(PicturesId, texture);
      look.SetBuffer(Cards, buffer);
    }

    public void Update(float dt) {
      if (shelves.Count == 0 || Look.Eye == null) return;
      wait -= dt;
      if (wait <= 0) {
        wait = ChooseSeconds;
        Choose(Look.Eye.position, Look.Eye.forward);
      }
      if (ready.Count > 0) Take(ready.Dequeue());
      Draw(dt);
    }

    void Choose(Vector3 eye, Vector3 forward) {
      near.Clear();
      for (var i = 0; i < shelves.Count; i++) {
        if (!shelves.CanBePicture(i)) continue;
        var entry = shelves.EntryAt(i);
        var way = shelves.MiddleOf(i) - eye;
        var away = way.magnitude;
        if (away > Near || Vector3.Dot(way, forward) < away * 0.2f) continue;
        if (none.TryGetValue(entry.Path, out var changed) && changed == entry.Modified) continue;
        near.Add((away, i));
      }
      if (near.Count > Places) near.Sort(nearestFirst);
      var now = Time.unscaledTime;
      for (var k = 0; k < near.Count && k < Places; k++) if (byPath.TryGetValue(shelves.EntryAt(near[k].Card).Path, out var place)) place.Wanted = now;
      for (var k = 0; k < near.Count && k < Places; k++) {
        var card = near[k].Card;
        var entry = shelves.EntryAt(card);
        if (byPath.TryGetValue(entry.Path, out var place) && place.Changed == entry.Modified) {
          if (place.Card != card) (place.Card, place.Fade) = (card, place.Share.x > 0 && place.Card < 0 ? 1 : place.Fade);
          continue;
        }
        if (asking >= AtOnce) continue;
        place ??= Oldest(now);
        if (place == null) return;
        Ask(place, entry, card);
      }
      foreach (var place in places) if (place.Card >= 0) shelves.Pictured(place.Card, place.Share.x > 0);
    }

    /// <summary>The place nobody has looked at for the longest time.</summary>
    Place Oldest(float now) {
      Place oldest = null;
      foreach (var place in places) if (place.Wanted < now && (oldest == null || place.Wanted < oldest.Wanted)) oldest = place;
      return oldest;
    }

    async void Ask(Place place, Entry entry, int card) {
      if (place.Path != null) {
        byPath.Remove(place.Path);
        if (place.Card >= 0 && place.Card < shelves.Count) shelves.Pictured(place.Card, false);
      }
      (place.Path, place.Changed, place.Share, place.Card, place.Fade, place.Wanted) = (entry.Path, entry.Modified, default, card, 0, Time.unscaledTime);
      byPath[entry.Path] = place;
      asking++;
      var here = stop.Token;
      Picture picture = null;
      try {
        picture = await Previews.Picture(entry, Pixels, here);
      } catch (FileTrouble) { }
      if (here.IsCancellationRequested) {
        // Asked again if it is still on show.
        if (place.Path == entry.Path && place.Share.x == 0) Free(place);
        return;
      }
      asking--;
      wait = 0;
      if (place.Path != entry.Path || place.Changed != entry.Modified) return;
      if (picture != null && picture.Width > 0 && picture.Height > 0 && picture.Width <= Pixels && picture.Height <= Pixels) ready.Enqueue((place, entry, picture));
      else {
        none[entry.Path] = entry.Modified;
        Free(place);
      }
    }

    void Free(Place place) {
      byPath.Remove(place.Path);
      (place.Path, place.Card, place.Wanted) = (null, -1, 0);
    }

    void Take((Place Place, Entry Entry, Picture Picture) next) {
      var (place, entry, picture) = next;
      if (place.Path != entry.Path || place.Changed != entry.Modified) return;

      // Its edges go on to the end of the square, so that smaller versions of it do not become dark there.
      for (var y = 0; y < Pixels; y++) {
        var from = Mathf.Min(y, picture.Height - 1) * picture.Width * 4;
        var to = y * Pixels * 4;
        Buffer.BlockCopy(picture.Rgba, from, square, to, picture.Width * 4);
        for (var x = picture.Width; x < Pixels; x++) Buffer.BlockCopy(square, to + (picture.Width - 1) * 4, square, to + x * 4, 4);
      }
      one.SetPixelData(square, 0);
      one.Apply(true);
      Graphics.CopyTexture(one, 0, texture, Array.IndexOf(places, place));
      place.Share = new Vector2(picture.Width / (float)Pixels, picture.Height / (float)Pixels);
      wait = 0;
    }

    void Draw(float dt) {
      var count = 0;
      var bounds = new Bounds();
      for (var i = 0; i < Places; i++) {
        var place = places[i];
        if (place.Share.x == 0 || place.Card < 0 || place.Card >= shelves.Count) continue;
        var box = shelves.BoxAt(place.Card);
        // As the card itself comes closer.
        var goal = (box.Marks & Mark.Hot) != 0 ? 1 : (box.Marks & Mark.Meant) != 0 ? 0.6f : 0;
        place.Hot = Mathf.Lerp(place.Hot, goal, 1 - Mathf.Exp(-dt * FadeRate));
        place.Fade = Look.Reduced ? 1 : Mathf.MoveTowards(place.Fade, 1, dt * 4);
        // Whole, in the largest size that leaves the corner of the card free.
        var room = new Vector2(box.Size.x * 0.86f, box.Size.y * 0.74f);
        var scale = Mathf.Min(room.x / place.Share.x, room.y / place.Share.y);
        ref var to = ref sent[count++];
        (to.At, to.Place, to.Turn, to.Share) = (box.At, i, new Vector4(box.Turn.x, box.Turn.y, box.Turn.z, box.Turn.w), place.Share);
        (to.Size, to.Card) = (place.Share * scale, new Vector2(box.Size.x, box.Size.y));
        (to.Deep, to.Near, to.Fade, to.Dim) = (box.Size.z, place.Hot, place.Fade, (box.Marks & Mark.Dim) != 0 ? 0.35f : 1);
        to.Chosen = (box.Marks & Mark.Chosen) != 0 ? 1 : 0;
        to.Sign = (box.Marks & (Mark.Copy | Mark.Move)) != 0 ? 1 : 0;
        if (count == 1) bounds = new Bounds(box.At, Vector3.one);
        else bounds.Encapsulate(new Bounds(box.At, Vector3.one));
      }
      if (count == 0) return;
      buffer.SetData(sent, 0, 0, count);
      Graphics.RenderMeshPrimitives(new RenderParams(material) { matProps = look, worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, Shapes.Board(), 0, count);
    }
  }
}
