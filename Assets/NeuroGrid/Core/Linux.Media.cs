#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace NeuroGrid.Core {
  /// <summary>What ffprobe says about a sound or film.</summary>
  public sealed class MediaInfo {
    /// <summary>Longer side of the pictures that are played. Films can be larger than anybody sees on a board.</summary>
    public const int MaxFilmSide = 1280;
    const double MaxRate = 60;

    /// <summary>Of the pictures as they are played: upright, with square pixels and not too large. 0 without pictures.</summary>
    public int Width { get; internal set; }
    public int Height { get; internal set; }
    /// <summary>Pictures per second that are played.</summary>
    public double Rate { get; internal set; }
    /// <summary>Seconds, 0 if unknown.</summary>
    public double Length { get; internal set; }
    public bool HasSound => Sound >= 0;
    /// <summary>Numbers of the streams that are played, -1 for none.</summary>
    internal int Film = -1, Sound = -1;

    /// <summary>Whether what is needed to play is installed.</summary>
    public static bool CanPlay => Linux.HasTool("ffmpeg") && Linux.HasTool("ffprobe");

    /// <summary>For a background thread. Null if the file is not understood. Fails with FileTrouble if it takes longer than `patience` milliseconds or is cancelled.</summary>
    public static MediaInfo Read(string path, int patience, CancellationToken stop) => Linux.Probe(path, patience, stop) is { } json ? Of(json) : null;

    internal static MediaInfo Of(JObject json) {
      var info = new MediaInfo { Length = Number(json["format"]?["duration"]) };
      foreach (var stream in json["streams"] as JArray ?? new JArray()) {
        var type = (string)stream["codec_type"];
        // The first film that is not only the picture on the cover, and the sound meant for most.
        if (type == "video" && info.Film < 0 && (int?)stream["disposition"]?["attached_pic"] != 1) {
          var (width, height) = Shown(stream, true);
          if (width <= 0 || height <= 0) continue;
          var scale = Math.Min(1, MaxFilmSide / Math.Max(width, height));
          info.Width = Math.Max(1, (int)Math.Round(width * scale));
          info.Height = Math.Max(1, (int)Math.Round(height * scale));
          info.Rate = PlayedRate(Fraction(stream["avg_frame_rate"], '/'), Fraction(stream["r_frame_rate"], '/'));
          info.Film = (int?)stream["index"] ?? 0;
          if (info.Length <= 0) info.Length = Number(stream["duration"]);
        } else if (type == "audio" && (info.Sound < 0 || (int?)stream["disposition"]?["default"] == 1 && !info.soundIsDefault)) {
          info.Sound = (int?)stream["index"] ?? 0;
          info.soundIsDefault = (int?)stream["disposition"]?["default"] == 1;
        }
      }
      return info;
    }
    bool soundIsDefault;

    /// <summary>
    /// The size of a picture as ffmpeg hands it out: it turns by itself what was filmed on its side and only notes it, as phones do. With `square` also
    /// widened as the shape of its pixels asks for.
    /// </summary>
    internal static (double Width, double Height) Shown(JToken stream, bool square) {
      var (width, height) = (Number(stream["width"]), Number(stream["height"]));
      if (square && Fraction(stream["sample_aspect_ratio"], ':') is > 0.1 and < 10 and var pixel) width *= pixel;
      foreach (var side in stream["side_data_list"] as JArray ?? new JArray()) {
        if (side["rotation"] != null && (int)Math.Round(Math.Abs(Number(side["rotation"])) / 90) % 2 == 1) return (height, width);
      }
      return (width, height);
    }

    /// <summary>
    /// Phones film at a changing rate. `finest` is one that fits all pictures, but can be nonsense like 90000. The average alone would leave out pictures
    /// where many follow each other.
    /// </summary>
    internal static double PlayedRate(double average, double finest) {
      var rate = finest <= 0 || finest > 1000 && average > 0 ? average : finest;
      return rate <= 0 ? 25 : Math.Min(rate, MaxRate);
    }

    static double Number(JToken token) => token != null && double.TryParse((string)token, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && !double.IsInfinity(number) && number > double.MinValue ? number : 0;
    static double Fraction(JToken token, char sign) {
      var parts = ((string)token ?? "").Split(sign);
      return parts.Length == 2 && Number(parts[0]) is > 0 and var above && Number(parts[1]) is > 0 and var below ? above / below : 0;
    }
  }

  /// <summary>A tool whose output is read while it runs. The one that reads has to Close it, all others only Kill it.</summary>
  sealed class ToolPipe {
    const int MaxErrors = 2000;
    readonly object gate = new object();
    readonly Process process;
    readonly StreamReader complaints;
    readonly Thread errors;
    bool closed;

    public Stream Output { get; }

    ToolPipe(Process process) {
      this.process = process;
      Output = process.StandardOutput.BaseStream;
      complaints = process.StandardError;
      // Nobody reads them, but a full pipe would stop the tool.
      errors = new Thread(() => {
        try {
          var part = new char[MaxErrors];
          while (complaints.Read(part, 0, part.Length) > 0) { }
        } catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { }
      }) { IsBackground = true, Name = "NeuroGrid Tool" };
      errors.Start();
    }

    /// <summary>Null if it is missing or does not start.</summary>
    public static ToolPipe Start(string name, params string[] args) {
      if (Linux.FindTool(name) is not { } tool) return null;
      return Process.Start(Linux.CleanStartInfo(tool, args)) is { } process ? new ToolPipe(process) : null;
    }

    public void Kill() {
      lock (gate) {
        if (closed) return;
        try {
          if (!process.HasExited) process.Kill();
        } catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
      }
    }

    public void Close() {
      Kill();
      // Only a drive that does not answer keeps a killed process.
      process.WaitForExit(2000);
      // Disposing the process leaves its pipes open until the garbage collector comes by.
      if (errors.Join(500)) complaints.Dispose();
      Output.Dispose();
      lock (gate) {
        if (closed) return;
        closed = true;
        process.Dispose();
      }
    }

    /// <summary>Fills all of it, or returns how much there was before the end.</summary>
    public int Read(byte[] to, int count) {
      var done = 0;
      while (done < count) {
        int some;
        try {
          some = Output.Read(to, done, count - done);
        } catch (Exception error) when (error is IOException or ObjectDisposedException) {
          some = 0;
        }
        if (some <= 0) break;
        done += some;
      }
      return done;
    }
  }

  /// <summary>
  /// Reads the pictures of a film with ffmpeg, a few ahead and never more. They come at a steady rate, so each one's number tells its time. Works on
  /// a thread of its own; while nobody takes pictures ffmpeg waits.
  /// </summary>
  public sealed class FilmReader : IDisposable {
    const int Buffers = 6;
    /// <summary>So far, in seconds, the pictures may fall behind.</summary>
    const double Patience = 0.4;

    readonly object gate = new object();
    readonly Queue<(byte[] Picture, double Time)> ready = new Queue<(byte[], double)>();
    readonly Stack<byte[]> free = new Stack<byte[]>();
    readonly string path;
    readonly MediaInfo info;
    readonly double from;
    ToolPipe pipe;
    byte[] shown;
    double shownAt;
    long count;
    int made;
    bool closed, ended;

    /// <summary>There was at least one picture.</summary>
    public bool Started { get { lock (gate) return count > 0; } }
    /// <summary>It is over without a single picture. That is no error if it began near the end.</summary>
    public bool Empty { get { lock (gate) return ended && count == 0; } }
    /// <summary>So many are waiting that it can go on, or no more will come.</summary>
    public bool Full { get { lock (gate) return ended || ready.Count >= Buffers - 1; } }
    /// <summary>Everything was taken.</summary>
    public bool Over { get { lock (gate) return ended && ready.Count == 0; } }
    /// <summary>When the last picture until now ends, in seconds of the film.</summary>
    public double End { get { lock (gate) return from + count / info.Rate; } }

    /// <summary>Begins at `from` seconds.</summary>
    public FilmReader(string path, MediaInfo info, double from) {
      (this.path, this.info, this.from) = (path, info, from);
      new Thread(() => {
        try {
          Work();
        } catch (Exception error) when (error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) {
          // The tool did not start or was closed.
        } finally {
          lock (gate) ended = true;
        }
      }) { IsBackground = true, Name = "NeuroGrid Film" }.Start();
    }

    /// <summary>
    /// The newest picture whose time has come, older ones are left out. Always the very first one. Null if there is no new one. RGBA, beginning at the bottom
    /// left as textures do. It stays as it is until the next one is returned.
    /// </summary>
    public byte[] Take(double now) {
      lock (gate) {
        byte[] next = null;
        while (ready.Count > 0 && (shown == null && next == null || ready.Peek().Time <= now)) {
          if (next != null) free.Push(next);
          (next, shownAt) = ready.Dequeue();
        }
        if (next == null) return null;
        if (shown != null) free.Push(shown);
        shown = next;
        Monitor.PulseAll(gate);
        return next;
      }
    }

    /// <summary>The computer does not keep up: whoever plays it should wait until it is Full.</summary>
    public bool Behind(double now) {
      lock (gate) return !ended && ready.Count == 0 && now > shownAt + 1 / info.Rate + Patience;
    }

    /// <summary>Does not wait for anything.</summary>
    public void Dispose() {
      ToolPipe running;
      lock (gate) {
        closed = true;
        running = pipe;
        Monitor.PulseAll(gate);
      }
      running?.Kill();
    }

    void Work() {
      lock (gate) if (closed) return;
      var opened = ToolPipe.Start("ffmpeg", Arguments(path, info, from));
      if (opened == null) return;
      try {
        lock (gate) {
          if (closed) return;
          pipe = opened;
        }
        var length = info.Width * info.Height * 4;
        while (true) {
          byte[] picture;
          lock (gate) {
            while (!closed && free.Count == 0 && made >= Buffers) Monitor.Wait(gate);
            if (closed) return;
            if (free.Count > 0) picture = free.Pop();
            else (picture, made) = (null, made + 1);
          }
          picture ??= new byte[length];
          if (opened.Read(picture, length) < length) return;
          lock (gate) ready.Enqueue((picture, from + count++ / info.Rate));
        }
      } finally {
        opened.Close();
      }
    }

    internal static string[] Arguments(string path, MediaInfo info, double from) {
      var all = new List<string>(Linux.ToolBasics);
      if (from > 0) all.AddRange(new[] { "-ss", Linux.Seconds(from) });
      // ffmpeg turns the pictures before they get here, so the size is the one after that. The rate is made steady first, so that nothing is done for pictures left out.
      all.AddRange(new[] { "-i", path, "-map", "0:" + info.Film, "-vf", $"fps={Linux.Seconds(info.Rate)}:start_time=0,scale={info.Width}:{info.Height},vflip", "-f", "rawvideo", "-pix_fmt", "rgba", "pipe:1" });
      return all.ToArray();
    }
  }

  /// <summary>Reads sound with ffmpeg, a few seconds ahead and never the whole file. Works on a thread of its own.</summary>
  public sealed class SoundReader : IDisposable {
    const float Ahead = 3, Kept = 1, Enough = 0.25f;
    const int ProbePatience = 12_000;

    readonly object gate = new object();
    readonly CancellationTokenSource stop = new CancellationTokenSource();
    readonly string path;
    /// <summary>For the sound of a film.</summary>
    readonly MediaInfo film;
    readonly double from;
    short[] ring;
    /// <summary>Counted in single values, of all channels.</summary>
    long read, written, origin, missed;
    long wanted = -1;
    bool over, closed, failed;
    ToolPipe pipe;

    public int Channels => 2;
    public int Rate => 44100;
    /// <summary>In moments, each with one value per channel. 0 if unknown.</summary>
    public long Length { get; private set; }
    /// <summary>There is enough to begin with.</summary>
    public bool Ready { get { lock (gate) return ring != null && wanted < 0 && (over || written - read >= Rate * Channels * Enough); } }
    public bool Failed { get { lock (gate) return failed; } }
    /// <summary>Everything was read.</summary>
    public bool Over { get { lock (gate) return over && read >= written && wanted < 0; } }
    /// <summary>Seconds of silence that Read had to fill in since the last Seek because the sound was not there yet. The sound is late by that much.</summary>
    public double Late { get { lock (gate) return (double)missed / Channels / Rate; } }

    public SoundReader(string path) : this(path, null, 0) { }

    /// <summary>The sound of a film, beginning at `from` seconds. Where the film has none, there is silence, so that it stays with the pictures.</summary>
    public SoundReader(string path, MediaInfo film, double from) {
      (this.path, this.film, this.from) = (path, film, from);
      new Thread(() => {
        try {
          Work();
        } catch (Exception error) when (error is FileTrouble or IOException or InvalidOperationException or System.ComponentModel.Win32Exception) {
          // The user is told by whoever asked.
          lock (gate) failed = true;
        }
      }) { IsBackground = true, Name = "NeuroGrid Sound" }.Start();
    }

    /// <summary>Does not wait for anything.</summary>
    public void Dispose() {
      ToolPipe running;
      lock (gate) {
        closed = true;
        running = pipe;
        Monitor.PulseAll(gate);
      }
      stop.Cancel();
      running?.Kill();
    }

    // --- For the audio thread ---

    /// <summary>Fills in what comes next. Silence if the drive is too slow.</summary>
    public void Read(float[] to) {
      lock (gate) {
        var count = wanted >= 0 || ring == null ? 0 : (int)Math.Min(to.Length, written - read);
        for (var i = 0; i < count; i++) to[i] = ring[(read + i) % ring.Length] / 32768f;
        Array.Clear(to, count, to.Length - count);
        read += count;
        if (wanted >= 0 || !over) missed += to.Length - count;
        Monitor.PulseAll(gate);
      }
    }

    /// <summary>Goes on somewhere else, given in moments. Unity also calls this without a reason, mostly to begin again with what it has just read.</summary>
    public void Seek(int to) {
      ToolPipe running;
      lock (gate) {
        var place = (long)to * Channels - origin;
        if (wanted < 0 && ring != null && place >= Math.Max(0, written - ring.Length) && place <= written) {
          if (Math.Abs(place - read) > Channels) (read, missed) = (place, 0);
          Monitor.PulseAll(gate);
          return;
        }
        (wanted, over, missed) = (to, false, 0);
        running = pipe;
        Monitor.PulseAll(gate);
      }
      running?.Kill();
    }

    // --- For its own thread ---

    void Work() {
      var info = film ?? MediaInfo.Read(path, ProbePatience, stop.Token);
      if (info != null && info.Length > from) Length = (long)((info.Length - from) * Rate);
      lock (gate) ring = new short[(int)(Rate * (Ahead + Kept)) * Channels];
      var any = false;
      long start = 0;
      while (true) {
        lock (gate) {
          if (closed) return;
          if (wanted >= 0) (start, wanted) = (wanted, -1);
          (read, written, origin, over) = (0, 0, start * Channels, false);
        }
        any |= Decode(from + (double)start / Rate);
        lock (gate) {
          if (closed) return;
          if (wanted >= 0) continue;
          // Behind its end there is nothing, but that is no reason to give up.
          if (!any && start == 0 && from <= 0) {
            failed = true;
            return;
          }
          over = true;
          while (!closed && wanted < 0) Monitor.Wait(gate);
        }
      }
    }

    /// <summary>Until the end, or until another place is wanted. Returns whether there was anything.</summary>
    bool Decode(double at) {
      var opened = ToolPipe.Start("ffmpeg", Arguments(path, film, at, Channels, Rate));
      if (opened == null) return false;
      try {
        lock (gate) {
          if (closed || wanted >= 0) return false;
          pipe = opened;
        }
        var part = new byte[8192];
        var any = false;
        while (true) {
          var count = opened.Read(part, part.Length) / 2;
          if (count == 0) return any;
          any = true;
          lock (gate) {
            for (var i = 0; i < count; i++) {
              while (!closed && wanted < 0 && written - read >= (long)(Rate * Ahead) * Channels) Monitor.Wait(gate);
              if (closed || wanted >= 0) return true;
              ring[written++ % ring.Length] = (short)(part[i * 2] | part[i * 2 + 1] << 8);
            }
          }
        }
      } finally {
        lock (gate) pipe = null;
        opened.Close();
      }
    }

    internal static string[] Arguments(string path, MediaInfo film, double at, int channels, int rate) {
      var all = new List<string>(Linux.ToolBasics);
      if (at > 0) all.AddRange(new[] { "-ss", Linux.Seconds(at) });
      all.AddRange(new[] { "-i", path });
      // Silence where the sound begins later than the film or has gaps.
      all.AddRange(film != null ? new[] { "-map", "0:" + film.Sound, "-af", "aresample=async=1:first_pts=0" } : new[] { "-vn" });
      all.AddRange(new[] { "-f", "s16le", "-ac", channels.ToString(CultureInfo.InvariantCulture), "-ar", rate.ToString(CultureInfo.InvariantCulture), "pipe:1" });
      return all.ToArray();
    }
  }

  /// <summary>
  /// How far a film is, in seconds. It runs evenly by itself, and follows the sound if there is one: that only tells its place in steps, and pictures that jump
  /// are noticed less than sound that does.
  /// </summary>
  public sealed class FilmClock {
    const double MaxError = 0.25, Follow = 0.1;
    public double Now { get; private set; }

    public void Set(double now) => Now = now;

    /// <summary>`sound` is where the sound is, null without one.</summary>
    public void Advance(double dt, double? sound) {
      var error = sound.HasValue ? sound.Value - (Now + dt) : 0;
      if (Math.Abs(error) > MaxError) Now = sound.Value;
      else Now += Math.Max(0, dt + error * Follow);
    }
  }

  static unsafe partial class Linux {
    /// <summary>What every ffmpeg gets first: it asks nothing and reads nothing but the file.</summary>
    internal static readonly string[] ToolBasics = { "-nostdin", "-protocol_whitelist", "file,pipe", "-loglevel", "error" };

    internal static string Seconds(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>Whether a tool may open it. Never a pipe or device: that could wait forever.</summary>
    internal static bool CanRead(string path) {
      if (HasRawBytes(path)) return false;
      try {
        return Look(path).IsRegular;
      } catch (Fail) {
        return false;
      }
    }

    /// <summary>Everything ffprobe knows about a file, or null.</summary>
    internal static JObject Probe(string path, int patience, CancellationToken stop) {
      if (!CanRead(path)) return null;
      var (code, output, _) = RunTool("ffprobe", new[] { "-v", "error", "-protocol_whitelist", "file,pipe", "-print_format", "json", "-show_format", "-show_streams", path }, patience, stop);
      if (code != 0 || output == null || output.Length == 0) return null;
      try {
        return JObject.Parse(Encoding.UTF8.GetString(output));
      } catch (Newtonsoft.Json.JsonException) {
        return null;
      }
    }
  }
}
#endif
