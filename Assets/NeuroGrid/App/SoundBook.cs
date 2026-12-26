using System;
using System.Collections.Generic;

namespace NeuroGrid.App {
  /// <summary>
  /// Calculates all sounds, there are no recordings. Every cue has its own gesture, so that they can be told apart without looking: up for what
  /// is taken, opened or marked, down for what is put away or left, bells for good news, two low notes for bad. Knows nothing of Unity and
  /// may run on any thread.
  /// </summary>
  public static class SoundBook {
    public const int Rate = 48000;
    /// <summary>The background sound repeats after this many seconds.</summary>
    public const float LoopSeconds = 32;
    /// <summary>What sounds go up to at most, so that several at once stay below 1.</summary>
    const float Loudest = 0.42f;

    // --- What there is ---

    /// <summary>One channel. `seconds` is only for the warp, whose picture takes different times.</summary>
    public static float[] Make(Cue cue) {
      switch (cue) {
        // So short that they are felt more than heard.
        case Cue.Hover: return new Mix(0.05f).Tone(2350, 2350, 0, 0.032f, 0.5f, 0.003f).End(0.045f);
        case Cue.Key: return new Mix(0.09f).Tone(980, 760, 0, 0.05f, 0.7f, 0.002f).Tone(1960, 1700, 0, 0.022f, 0.25f, 0.002f).Air(2600, 1500, 0, 0.02f, 0.5f, 0.003f, 1).End(0.13f);
        case Cue.Turn: return new Mix(0.12f).Tone(420, 380, 0, 0.045f, 0.7f, 0.003f).Tone(560, 520, 0.045f, 0.05f, 0.5f, 0.003f).End(0.16f);
        case Cue.Select: return new Mix(0.3f).Bell(1318.5f, 0, 0.12f, 0.6f).Bell(1975.5f, 0.05f, 0.2f, 0.5f).End(0.2f);
        case Cue.Deselect: return new Mix(0.3f).Bell(1568, 0, 0.11f, 0.5f).Bell(1046.5f, 0.055f, 0.18f, 0.55f).End(0.18f);
        case Cue.Grab: return new Mix(0.22f).Tone(150, 310, 0, 0.13f, 1, 0.008f).Tone(300, 620, 0, 0.1f, 0.3f, 0.008f).Air(500, 1900, 0, 0.12f, 0.8f, 0.06f, 1.4f).End(0.34f);
        case Cue.Drop: return new Mix(0.3f).Tone(300, 110, 0, 0.2f, 1, 0.004f).Tone(590, 260, 0, 0.09f, 0.3f, 0.004f).Air(1300, 300, 0, 0.12f, 0.7f, 0.006f, 1.1f).End(0.36f);
        case Cue.Open: return new Mix(0.75f).Bell(659.3f, 0, 0.4f, 0.45f).Bell(987.8f, 0.07f, 0.45f, 0.42f).Bell(1318.5f, 0.14f, 0.55f, 0.36f).Hall(0.18f, 0.5f).End(0.26f);
        case Cue.Enter:
          return new Mix(1.1f).Air(240, 2300, 0, 0.75f, 1.1f, 0.3f, 1.3f).Tone(98, 196, 0, 0.7f, 0.55f, 0.12f).Pad(293.7f, 440, 0.2f, 0.7f, 0.3f).Bell(880, 0.42f, 0.5f, 0.26f).Hall(0.22f, 0.7f).End(0.36f);
        case Cue.Leave:
          return new Mix(1).Air(2000, 220, 0, 0.7f, 1, 0.12f, 1.3f).Tone(196, 87, 0, 0.6f, 0.55f, 0.05f).Pad(440, 293.7f, 0.02f, 0.6f, 0.3f).Bell(587.3f, 0.05f, 0.4f, 0.22f).Hall(0.22f, 0.7f).End(0.34f);
        // Something falls into a bag, and out of it: a bubble with gold in it.
        case Cue.Bag: return new Mix(0.55f).Tone(330, 880, 0, 0.1f, 0.8f, 0.006f).Tone(520, 1180, 0.085f, 0.1f, 0.6f, 0.006f).Bell(1568, 0.15f, 0.35f, 0.4f).Hall(0.12f, 0.4f).End(0.23f);
        case Cue.Unbag: return new Mix(0.5f).Bell(1568, 0, 0.2f, 0.3f).Tone(1050, 420, 0.05f, 0.11f, 0.7f, 0.006f).Tone(720, 270, 0.14f, 0.12f, 0.7f, 0.006f).Hall(0.12f, 0.4f).End(0.22f);
        case Cue.Done: return new Mix(1.5f).Bell(523.3f, 0, 0.7f, 0.4f).Bell(659.3f, 0.1f, 0.75f, 0.38f).Bell(784, 0.2f, 0.8f, 0.36f).Bell(1046.5f, 0.32f, 1, 0.42f).Hall(0.2f, 0.8f).End(0.28f);
        case Cue.Error: return new Mix(0.62f).Reed(233.1f, 0, 0.2f, 0.8f).Reed(174.6f, 0.2f, 0.36f, 0.9f).End(0.34f);
        case Cue.Ask: return new Mix(0.85f).Mallet(587.3f, 0, 0.3f, 0.7f).Mallet(880, 0.17f, 0.55f, 0.7f).Hall(0.15f, 0.5f).End(0.23f);
        case Cue.Reset: {
          var mix = new Mix(0.85f);
          var notes = new[] { 1174.7f, 987.8f, 784, 659.3f, 587.3f, 784 };
          for (var i = 0; i < notes.Length; i++) mix.Mallet(notes[i], i * 0.062f + (i == 5 ? 0.06f : 0), i == 5 ? 0.4f : 0.12f, 0.55f);
          return mix.Hall(0.14f, 0.45f).End(0.22f);
        }
        case Cue.Teleport: return new Mix(0.42f).Air(700, 3400, 0, 0.13f, 0.9f, 0.05f, 1.6f).Air(3000, 520, 0.11f, 0.24f, 0.9f, 0.02f, 1.6f).Tone(196, 392, 0.02f, 0.2f, 0.5f, 0.03f).End(0.3f);
        default: return Make(Cue.Key);
      }
    }

    /// <summary>
    /// The warp, for a picture that is closed after `closed` seconds, opens again from `opens` on and ends at `ends`: the world hums and dissolves,
    /// a wide chord stands in the channel, the new world falls into place with a low, soft beat.
    /// </summary>
    public static float[] Warp(float closed, float opens, float ends) {
      var mix = new Mix(ends + 0.9f);
      mix.Air(220, 1900, 0, closed * 1.25f, 1, closed * 0.85f, 1.1f);
      mix.Tone(55, 110, 0, opens + 0.2f, 0.7f, closed * 0.8f).Tone(110.4f, 220.4f, 0, opens, 0.3f, closed * 0.8f);
      // Grains of data, denser towards the middle. Always the same ones.
      var random = new Random(5);
      var scale = new[] { 587.3f, 659.3f, 880, 987.8f, 1174.7f, 1318.5f, 1760 };
      var grains = (int)(ends * 13);
      for (var i = 0; i < grains; i++) {
        var at = (float)((random.NextDouble() + random.NextDouble()) / 2) * ends;
        mix.Bell(scale[random.Next(scale.Length)], at, 0.16f, 0.05f + 0.05f * (float)random.NextDouble());
      }
      mix.Pad(146.8f, 146.8f, closed * 0.5f, ends - closed * 0.5f, 0.3f).Pad(220, 220, closed * 0.7f, ends - closed * 0.7f, 0.26f).Pad(329.6f, 440, closed * 0.8f, ends - closed * 0.8f, 0.2f);
      mix.Air(1900, 260, opens - 0.1f, ends - opens + 0.1f, 0.8f, 0.14f, 1.1f);
      mix.Tone(120, 52, opens, 0.5f, 0.9f, 0.012f).Bell(880, opens + 0.06f, 0.8f, 0.22f).Bell(1318.5f, opens + 0.16f, 0.8f, 0.16f);
      return mix.Hall(0.24f, 0.8f).End(Loudest);
    }

    /// <summary>
    /// What is heard all the time if the user wants that: a deep, slowly breathing chord and very soft air, for two ears. Its end fits its
    /// beginning, because everything in it goes round a whole number of times.
    /// </summary>
    public static float[] Ambience(out int channels) {
      channels = 2;
      var count = (int)(LoopSeconds * Rate);
      var both = new float[count * 2];
      float Whole(float pitch) => MathF.Round(pitch * LoopSeconds) / LoopSeconds;
      // Pitch, loudness, how often it swells within the loop, and where it stands: -1 left, 1 right.
      var voices = new (float Pitch, float Gain, int Swells, float Side)[] {
        (55, 0.5f, 3, 0), (82.4f, 0.32f, 4, -0.4f), (110, 0.26f, 5, 0.4f), (110.3f, 0.2f, 3, -0.6f), (164.8f, 0.13f, 7, 0.7f), (220, 0.075f, 5, -0.7f), (246.9f, 0.05f, 4, 0.5f), (329.6f, 0.032f, 6, -0.3f),
      };
      for (var v = 0; v < voices.Length; v++) {
        var (pitch, gain, swells, side) = voices[v];
        var (step, slow) = (Whole(pitch) * 2 * MathF.PI / Rate, swells * 2 * MathF.PI / count);
        var (left, right) = (MathF.Sqrt((1 - side) / 2), MathF.Sqrt((1 + side) / 2));
        for (var i = 0; i < count; i++) {
          // A trace of the octave makes low notes audible on small speakers.
          var phase = (double)step * i;
          var wave = (float)(Math.Sin(phase) + 0.16 * Math.Sin(phase * 2) + 0.05 * Math.Sin(phase * 3));
          var level = 0.55f + 0.45f * MathF.Sin(slow * i + v * 1.7f);
          wave *= gain * level * level;
          both[i * 2] += wave * left;
          both[i * 2 + 1] += wave * right;
        }
      }
      for (var ear = 0; ear < 2; ear++) {
        // Twice round, so that the filter does not know where the loop begins.
        var random = new Random(11 + ear);
        var noise = new float[count];
        for (var i = 0; i < count; i++) noise[i] = (float)random.NextDouble() * 2 - 1;
        float low = 0, lower = 0;
        for (var i = 0; i < count * 2; i++) {
          var at = i % count;
          var open = 0.016f + 0.010f * MathF.Sin(at * 2 * MathF.PI * 2 / count + ear * 2);
          low += (noise[at] - low) * open;
          lower += (low - lower) * open;
          if (i >= count) both[at * 2 + ear] += lower * 0.9f;
        }
      }
      return End(both, 0.3f);
    }

    static float[] End(float[] samples, float peak) {
      var top = 0f;
      foreach (var sample in samples) top = MathF.Max(top, MathF.Abs(sample));
      if (top > 0) for (var i = 0; i < samples.Length; i++) samples[i] *= peak / top;
      return samples;
    }

    // --- How they are made ---

    /// <summary>A piece of silence that sounds are added to. Times in seconds, pitches in hertz.</summary>
    sealed class Mix {
      float[] samples;
      static readonly float[] noise = Noise();

      public Mix(float seconds) => samples = new float[(int)(seconds * Rate)];

      static float[] Noise() {
        var random = new Random(3);
        var made = new float[Rate * 2];
        for (var i = 0; i < made.Length; i++) made[i] = (float)random.NextDouble() * 2 - 1;
        return made;
      }

      /// <summary>Swells for `attack` and fades to exactly nothing at the end. Without corners, which would click.</summary>
      static float Shape(float t, float seconds, float attack, float fall) {
        if (t < attack) return 0.5f - 0.5f * MathF.Cos(MathF.PI * t / attack);
        var left = (t - attack) / MathF.Max(1e-4f, seconds - attack);
        return left >= 1 ? 0 : MathF.Exp(-fall * left) * (0.5f + 0.5f * MathF.Cos(MathF.PI * left));
      }

      /// <summary>`waves`: how loud its harmonics are, the first being the tone itself.</summary>
      Mix Voice(float from, float to, float at, float seconds, float gain, float attack, float fall, (float Ratio, float Gain, float Fall)[] waves) {
        var first = (int)(at * Rate);
        var count = Math.Min((int)(seconds * Rate), samples.Length - first);
        foreach (var (ratio, loud, faster) in waves) {
          // Everything above would come back as a wrong tone.
          if (MathF.Max(from, to) * ratio > Rate * 0.42f) continue;
          double phase = 0;
          for (var i = 0; i < count; i++) {
            var t = i / (float)Rate;
            samples[first + i] += (float)Math.Sin(phase) * gain * loud * Shape(t, seconds, attack, fall + faster);
            phase += 2 * Math.PI * ratio * from * Math.Pow(to / from, t / seconds) / Rate;
            if (phase > 2 * Math.PI) phase -= 2 * Math.PI;
          }
        }
        return this;
      }

      static readonly (float, float, float)[] plain = { (1, 1, 0) },
        // Partials of glass: not quite harmonic, the high ones die first.
        bell = { (1, 1, 0), (2.003f, 0.32f, 1.5f), (3.01f, 0.12f, 3), (5.42f, 0.05f, 7) },
        mallet = { (1, 1, 0), (3.93f, 0.16f, 9), (2, 0.1f, 2) },
        reed = { (1, 1, 0), (2, 0.34f, 0.5f), (3, 0.24f, 1), (4, 0.09f, 1.5f), (5, 0.06f, 2) },
        pad = { (1, 1, 0), (1.004f, 0.8f, 0), (0.997f, 0.8f, 0), (2.002f, 0.22f, 0), (3, 0.06f, 0) };

      public Mix Tone(float from, float to, float at, float seconds, float gain, float attack) => Voice(from, to, at, seconds, gain, attack, 1.5f, plain);
      public Mix Bell(float pitch, float at, float seconds, float gain) => Voice(pitch, pitch, at, seconds, gain, 0.004f, 3, bell);
      public Mix Mallet(float pitch, float at, float seconds, float gain) => Voice(pitch, pitch, at, seconds, gain, 0.005f, 3.5f, mallet);
      public Mix Reed(float pitch, float at, float seconds, float gain) => Voice(pitch * 1.015f, pitch, at, seconds, gain, 0.014f, 1, reed);
      public Mix Pad(float from, float to, float at, float seconds, float gain) => Voice(from, to, at, seconds, gain, seconds * 0.4f, 0.4f, pad);

      /// <summary>Rushing air: noise through a filter that glides from one pitch to the other. The larger `narrow`, the more it whistles.</summary>
      public Mix Air(float from, float to, float at, float seconds, float gain, float attack, float narrow) {
        var first = (int)(at * Rate);
        var count = Math.Min((int)(seconds * Rate), samples.Length - first);
        float low = 0, band = 0;
        for (var i = 0; i < count; i++) {
          var t = i / (float)Rate;
          // A state variable filter in its stable form.
          var g = MathF.Tan(MathF.PI * from * MathF.Pow(to / from, t / seconds) / Rate);
          var k = 1 / narrow;
          var high = (noise[(i + first * 7) % noise.Length] - low - band * (k + g)) / (1 + g * (g + k));
          var middle = g * high + band;
          band = g * high + middle;
          var bottom = g * middle + low;
          low = g * middle + bottom;
          samples[first + i] += middle * k * gain * Shape(t, seconds, attack, 1);
        }
        return this;
      }

      /// <summary>The large hall around it: combs whose echoes get duller, and two all-pass filters that blur them.</summary>
      public Mix Hall(float share, float tail) {
        var dry = samples;
        var wet = new float[dry.Length];
        foreach (var length in new[] { 1687, 1601, 2053, 2251 }) {
          var line = new float[length];
          float dull = 0;
          var back = MathF.Pow(0.001f, length / (tail * Rate));
          for (var i = 0; i < dry.Length; i++) {
            var echo = line[i % length];
            dull += (echo - dull) * 0.55f;
            line[i % length] = dry[i] + dull * back;
            wet[i] += echo * 0.25f;
          }
        }
        foreach (var length in new[] { 241, 83 }) {
          var line = new float[length];
          for (var i = 0; i < wet.Length; i++) {
            var old = line[i % length];
            var into = wet[i] + old * 0.6f;
            line[i % length] = into;
            wet[i] = old - into * 0.6f;
          }
        }
        for (var i = 0; i < dry.Length; i++) dry[i] += wet[i] * share * 2;
        return this;
      }

      public float[] End(float peak) {
        // Echoes are cut off somewhere. Nobody hears that if they fade first.
        var fade = Math.Min(samples.Length / 4, Rate / 25);
        for (var i = 0; i < fade; i++) samples[samples.Length - 1 - i] *= 0.5f - 0.5f * MathF.Cos(MathF.PI * i / fade);
        return SoundBook.End(samples, peak);
      }
    }
  }
}
