using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NeuroGrid.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  /// <summary>
  /// Plays the cues and the quiet background sound. A cue with a place comes from there, all others are heard at the user themselves.
  /// The sounds are calculated in the background at the start; whoever plays one before that hears nothing.
  /// </summary>
  public sealed class Sound : ISound, IDisposable {
    const int Voices = 12;
    /// <summary>A ray that is swept over a shelf would otherwise rattle.</summary>
    const float HoverGap = 0.055f, Gap = 0.045f;
    /// <summary>When the same cue follows this soon it is softer, so that a hundred marked files do not sound like an alarm.</summary>
    const float Crowded = 0.25f;
    const float AmbienceLevel = 0.5f, AmbienceFade = 1.6f;

    static readonly int Cues = Enum.GetValues(typeof(Cue)).Length;

    sealed class Clip {
      public AudioClip Made;
      /// <summary>Kept, because Unity forgets what is in a clip when another headset or loudspeaker takes over.</summary>
      public float[] Samples;
      public float Last = -10;
      /// <summary>1 fresh, smaller while it comes again and again.</summary>
      public float Rest = 1;
    }

    readonly Clip[] clips = new Clip[Cues];
    readonly Clip[] warps = new Clip[4];
    readonly AudioSource[] sources = new AudioSource[Voices];
    readonly AudioSource around;
    readonly GameObject group = new GameObject("Klang");
    readonly Clip background = new Clip();
    readonly System.Random random = new System.Random();
    int next, played;
    float level;
    bool making, disposed;

    /// <summary>Set while a film or music plays. The background sound goes away until it is over.</summary>
    public bool Hushed { get; set; }

    public Sound() {
      Object.DontDestroyOnLoad(group);
      for (var i = 0; i < Voices; i++) {
        var source = sources[i] = new GameObject("Stimme").AddComponent<AudioSource>();
        source.transform.SetParent(group.transform, false);
        source.playOnAwake = false;
        source.dopplerLevel = 0;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        // Things across the hall are still heard well.
        (source.minDistance, source.maxDistance, source.spread) = (2.2f, 60, 20);
      }
      around = group.AddComponent<AudioSource>();
      (around.playOnAwake, around.loop, around.spatialBlend, around.volume, around.priority) = (false, true, 0, 0, 200);
      for (var i = 0; i < Cues; i++) clips[i] = new Clip();
      for (var i = 0; i < warps.Length; i++) warps[i] = new Clip();
      Task.Run(() => {
        for (var i = 0; i < Cues; i++) if ((Cue)i != Cue.Warp) Give(clips[i], ((Cue)i).ToString(), SoundBook.Make((Cue)i), 1);
        for (var i = 1; i < warps.Length; i++) {
          var times = WarpTimes.Of((WarpLevel)i, false);
          Give(warps[i], "Warp", SoundBook.Warp(times.Closed, times.Opens, times.Ends), 1);
        }
        var calm = WarpTimes.Of(WarpLevel.Comfort, true);
        Give(warps[0], "Warp", SoundBook.Warp(calm.Closed, calm.Opens, calm.Ends), 1);
      });
      AudioSettings.OnAudioConfigurationChanged += Changed;
      Simulation.Report("sound", () => new Newtonsoft.Json.Linq.JObject { ["played"] = played, ["ambience"] = around.isPlaying ? around.volume : 0, ["ready"] = clips[0].Made != null });
      // {"do":"sound","cue":"Done","at":[x,y,z]}
      Simulation.On("sound", line => Play((Cue)Enum.Parse(typeof(Cue), (string)line["cue"], true), line["at"] is { } at ? new Vector3((float)at[0], (float)at[1], (float)at[2]) : (Vector3?)null));
    }

    void Give(Clip clip, string name, float[] samples, int channels) => Main.Post(() => {
      if (disposed) return;
      clip.Samples = samples;
      clip.Made = AudioClip.Create(name, samples.Length / channels, channels, SoundBook.Rate, false);
      clip.Made.SetData(samples, 0);
    });

    void Changed(bool device) {
      if (disposed) return;
      foreach (var clip in clips) clip.Made?.SetData(clip.Samples, 0);
      foreach (var clip in warps) clip.Made?.SetData(clip.Samples, 0);
      background.Made?.SetData(background.Samples, 0);
      // Everything stopped. Update starts the background again.
      level = 0;
    }

    /// <summary>Loudness is not perceived evenly, so the lower half of the control needs finer steps.</summary>
    static float Volume => Ng.Settings.Volume * Ng.Settings.Volume;

    public void Play(Cue cue, Vector3? at = null) {
      if (Ng.Store == null || !Ng.Settings.Sounds || Ng.Settings.Volume <= 0) return;
      var now = Time.unscaledTime;
      var clip = cue != Cue.Warp ? clips[(int)cue] : warps[Ng.Settings.ReducedEffects ? 0 : (int)Ng.Settings.Warp];
      if (clip.Made == null) return;
      var since = now - clip.Last;
      if (since < (cue == Cue.Hover ? HoverGap : Gap)) return;
      clip.Rest = since > Crowded ? 1 : Mathf.Max(0.35f, clip.Rest * 0.85f);
      clip.Last = now;
      played++;
      var source = Free();
      source.clip = clip.Made;
      source.volume = Volume * clip.Rest;
      // A trace of difference keeps what is heard often from sounding like a machine.
      source.pitch = cue == Cue.Hover || cue == Cue.Key || cue == Cue.Turn ? 1 + ((float)random.NextDouble() - 0.5f) * 0.06f : 1;
      source.spatialBlend = at == null ? 0 : 0.85f;
      if (at is { } place) source.transform.position = place;
      source.Play();
    }

    /// <summary>One that is silent, or else the one that has been playing longest.</summary>
    AudioSource Free() {
      for (var i = 0; i < Voices; i++) {
        next = (next + 1) % Voices;
        if (!sources[next].isPlaying) return sources[next];
      }
      next = (next + 1) % Voices;
      return sources[next];
    }

    public void Update(float dt) {
      var settings = Ng.Settings;
      var wanted = settings.Ambience && settings.Volume > 0;
      if (wanted && background.Made == null) {
        if (making) return;
        making = true;
        Task.Run(() => Give(background, "Umgebung", SoundBook.Ambience(out var channels), channels));
        return;
      }
      var goal = wanted && !Hushed ? Volume * AmbienceLevel : 0;
      if (level == goal && (goal == 0 || around.isPlaying)) return;
      level = Mathf.MoveTowards(level, goal, dt * AmbienceLevel / AmbienceFade);
      around.volume = level;
      if (level <= 0) around.Stop();
      else if (!around.isPlaying) {
        around.clip = background.Made;
        around.Play();
      }
    }

    public void Dispose() {
      disposed = true;
      AudioSettings.OnAudioConfigurationChanged -= Changed;
      Object.Destroy(group);
      foreach (var clip in clips) Object.Destroy(clip.Made);
      foreach (var clip in warps) Object.Destroy(clip.Made);
      Object.Destroy(background.Made);
    }
  }
}
