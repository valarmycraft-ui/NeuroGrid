#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Runtime.InteropServices;
using System.Threading;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Reads sound with the decoders of Windows (MP3, M4A, AAC, WMA, FLAC, WAV and whatever else is installed), a few seconds ahead and never the whole
  /// file. Works on a thread of its own; the file is closed as soon as that ends.
  /// </summary>
  sealed class InspectDecoder : IDisposable {
    const float Ahead = 3, Enough = 0.4f;
    const uint AudioStream = 0xFFFFFFFD, VideoStream = 0xFFFFFFFC, AllStreams = 0xFFFFFFFE, Source = 0xFFFFFFFF;

    readonly object gate = new object();
    short[] ring;
    /// <summary>Counted in single values, of all channels.</summary>
    long read, written;
    long wanted = -1;
    bool over, closed;

    public int Channels { get; private set; }
    public int Rate { get; private set; }
    /// <summary>In moments, each with one value per channel.</summary>
    public long Length { get; private set; }
    /// <summary>There is enough to begin with.</summary>
    public bool Ready { get { lock (gate) return ring != null && (over || written - read >= Rate * Channels * Enough); } }
    public bool Failed { get; private set; }

    public InspectDecoder(string path) => new Thread(() => {
      try {
        Work(path);
      } catch (Exception error) {
        Failed = true;
        // Expected for damaged and unknown files. The user is told by whoever asked.
        if (!(error is COMException)) Main.Post(() => Debug.LogException(error));
      }
    }) { IsBackground = true, Name = "NeuroGrid Sound" }.Start();

    public void Dispose() {
      lock (gate) {
        closed = true;
        Monitor.PulseAll(gate);
      }
    }

    // --- For the audio thread ---

    /// <summary>Fills in what comes next. Silence if the drive is too slow.</summary>
    public void Read(float[] to) {
      lock (gate) {
        var count = wanted >= 0 ? 0 : (int)Math.Min(to.Length, written - read);
        for (var i = 0; i < count; i++) to[i] = ring[(read + i) % ring.Length] / 32768f;
        Array.Clear(to, count, to.Length - count);
        read += count;
        Monitor.PulseAll(gate);
      }
    }

    long origin;
    /// <summary>Goes on somewhere else, given in moments. Unity also calls this without a reason.</summary>
    public void Seek(int to) {
      lock (gate) {
        if (wanted < 0 && Math.Abs(origin + read - (long)to * Channels) <= Channels) return;
        wanted = to;
        over = false;
        Monitor.PulseAll(gate);
      }
    }

    // --- Media Foundation ---

    static Guid AudioType = new Guid("73647561-0000-0010-8000-00AA00389B71"), Pcm = new Guid("00000001-0000-0010-8000-00AA00389B71"),
      MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), SubType = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
      SampleRate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), ChannelCount = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), BitCount = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"),
      Duration = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a"), Rotation = new Guid("c380465d-2271-428c-9b83-ecea3b4a85c1");

    [StructLayout(LayoutKind.Sequential)]
    struct Variant {
      public ushort Kind, A, B, C;
      public long Value;
      public IntPtr More;
    }

    [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll")] static extern int MFShutdown();
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IntPtr reader);

    // Of these interfaces only few methods are needed, so they are called by their place in the table.
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetNumber(IntPtr self, ref Guid key, out uint value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetGuid(IntPtr self, ref Guid key, ref Guid value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Select(IntPtr self, uint stream, int on);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetNative(IntPtr self, uint stream, uint index, out IntPtr type);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetCurrent(IntPtr self, uint stream, out IntPtr type);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetCurrent(IntPtr self, uint stream, IntPtr reserved, IntPtr type);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetPosition(IntPtr self, ref Guid format, ref Variant position);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ReadSample(IntPtr self, uint stream, uint control, out uint actual, out uint flags, out long time, out IntPtr sample);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetAttribute(IntPtr self, uint stream, ref Guid key, out Variant value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetBuffer(IntPtr self, out IntPtr buffer);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Lock(IntPtr self, out IntPtr data, out int capacity, out int length);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Unlock(IntPtr self);

    static T Of<T>(IntPtr thing, int place) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(thing), place * IntPtr.Size));
    static void Check(int result) {
      if (result < 0) throw new COMException("Media Foundation", result);
    }
    static uint Number(IntPtr type, ref Guid key) => Of<GetNumber>(type, 7)(type, ref key, out var value) < 0 ? 0 : value;

    static IntPtr Open(string path) {
      Check(MFStartup(0x20070, 1));
      var result = MFCreateSourceReaderFromURL(path, IntPtr.Zero, out var reader);
      if (result >= 0) return reader;
      MFShutdown();
      throw new COMException("Media Foundation", result);
    }

    /// <summary>How far a film has to be turned clockwise to stand upright. Phones film lying on their side and only note it. For a background thread; 0 if nobody knows.</summary>
    public static int TurnOf(string path) {
      try {
        var reader = Open(path);
        try {
          if (Of<GetNative>(reader, 5)(reader, VideoStream, 0, out var type) < 0) return 0;
          var turn = (int)Number(type, ref Rotation);
          Marshal.Release(type);
          return turn % 360;
        } finally {
          Marshal.Release(reader);
          MFShutdown();
        }
      } catch (COMException) {
        return 0;
      }
    }

    void Work(string path) {
      var reader = Open(path);
      try {
        var select = Of<Select>(reader, 4);
        select(reader, AllStreams, 0);
        Check(select(reader, AudioStream, 1));
        Check(MFCreateMediaType(out var type));
        try {
          var set = Of<SetGuid>(type, 24);
          Check(set(type, ref MajorType, ref AudioType));
          Check(set(type, ref SubType, ref Pcm));
          Check(Of<SetCurrent>(reader, 7)(reader, AudioStream, IntPtr.Zero, type));
        } finally {
          Marshal.Release(type);
        }
        Check(Of<GetCurrent>(reader, 6)(reader, AudioStream, out type));
        try {
          (Channels, Rate) = ((int)Number(type, ref ChannelCount), (int)Number(type, ref SampleRate));
          if (Number(type, ref BitCount) != 16 || Channels < 1 || Channels > 8 || Rate < 1000) throw new COMException("Media Foundation");
        } finally {
          Marshal.Release(type);
        }
        Length = Of<GetAttribute>(reader, 12)(reader, Source, ref Duration, out var ticks) < 0 ? 0 : ticks.Value * Rate / 10_000_000;
        lock (gate) ring = new short[(int)(Rate * Ahead) * Channels];
        Decode(reader);
      } finally {
        Marshal.Release(reader);
        MFShutdown();
      }
    }

    void Decode(IntPtr reader) {
      var (next, seek) = (Of<ReadSample>(reader, 9), Of<SetPosition>(reader, 8));
      var part = new short[8192];
      while (true) {
        long target;
        lock (gate) {
          while (!closed && wanted < 0 && over) Monitor.Wait(gate);
          if (closed) return;
          target = wanted;
        }
        if (target >= 0) {
          var none = Guid.Empty;
          var to = new Variant { Kind = 20, Value = target * 10_000_000 / Rate };
          var result = seek(reader, ref none, ref to);
          lock (gate) {
            if (wanted == target) wanted = -1;
            (read, written, origin) = (0, 0, target * Channels);
            over = result < 0;
          }
          continue;
        }
        Check(next(reader, AudioStream, 0, out _, out var flags, out _, out var sample));
        if (sample != IntPtr.Zero) {
          try {
            Take(sample, ref part);
          } finally {
            Marshal.Release(sample);
          }
        }
        // The end, or an error in the middle of the file: what came before can still be heard.
        if ((flags & 3) != 0) lock (gate) over = true;
      }
    }

    void Take(IntPtr sample, ref short[] part) {
      Check(Of<GetBuffer>(sample, 41)(sample, out var buffer));
      try {
        Check(Of<Lock>(buffer, 3)(buffer, out var data, out _, out var bytes));
        var count = bytes / 2;
        if (part.Length < count) part = new short[count];
        Marshal.Copy(data, part, 0, count);
        Of<Unlock>(buffer, 4)(buffer);
        var done = 0;
        lock (gate) {
          while (done < count) {
            while (!closed && wanted < 0 && written - read >= ring.Length) Monitor.Wait(gate);
            if (closed || wanted >= 0) return;
            for (var some = (int)Math.Min(count - done, ring.Length - (written - read)); some > 0; some--) ring[written++ % ring.Length] = part[done++];
          }
        }
      } finally {
        Marshal.Release(buffer);
      }
    }
  }
}
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>Linux audio decoder powered by installed ffmpeg/ffprobe (no shell, no network protocols, clean AppImage env).</summary>
  sealed class InspectDecoder : IDisposable {
    const float Ahead = 3, Enough = 0.25f;
    const int SampleRateHz = 44100, ChannelCount = 2;

    readonly object gate = new object();
    short[] ring;
    long read, written, wanted = -1, origin;
    bool over, closed;
    Process proc;

    public int Channels { get; private set; } = ChannelCount;
    public int Rate { get; private set; } = SampleRateHz;
    public long Length { get; private set; }
    public bool Ready { get { lock (gate) return ring != null && (over || written - read >= Rate * Channels * Enough); } }
    public bool Failed { get; private set; }

    public InspectDecoder(string path) => new Thread(() => {
      try {
        Work(path);
      } catch {
        Failed = true;
      }
    }) { IsBackground = true, Name = "NeuroGrid Sound" }.Start();

    public void Dispose() {
      lock (gate) {
        closed = true;
        Monitor.PulseAll(gate);
      }
      KillProc();
    }

    void KillProc() {
      try {
        var p = proc;
        proc = null;
        if (p != null && !p.HasExited) p.Kill();
        p?.Dispose();
      } catch { }
    }

    public void Read(float[] to) {
      lock (gate) {
        var count = wanted >= 0 ? 0 : (int)Math.Min(to.Length, written - read);
        for (var i = 0; i < count; i++) to[i] = ring[(read + i) % ring.Length] / 32768f;
        Array.Clear(to, count, to.Length - count);
        read += count;
        Monitor.PulseAll(gate);
      }
    }

    public void Seek(int to) {
      lock (gate) {
        if (wanted < 0 && Math.Abs(origin + read - (long)to * Channels) <= Channels) return;
        wanted = to;
        over = false;
        Monitor.PulseAll(gate);
      }
      KillProc();
    }

    static string FindExe(string name) {
      var env = Environment.GetEnvironmentVariable("PATH") ?? "/usr/local/bin:/usr/bin:/bin";
      foreach (var d in env.Split(':')) {
        if (string.IsNullOrEmpty(d)) continue;
        var p = Path.Combine(d, name);
        if (File.Exists(p)) return p;
      }
      return null;
    }

    static void CleanAppImageEnv(ProcessStartInfo info) {
      var env = info.Environment;
      if (!env.ContainsKey("NEUROGRID_APPIMAGE_ENV") && !env.ContainsKey("APPIMAGE") && !env.ContainsKey("APPDIR")) return;
      var hasOrig = env.TryGetValue("NEUROGRID_ORIG_LD_LIBRARY_PATH", out var orig);
      foreach (var k in new[] { "APPIMAGE", "APPDIR", "OWD", "ARGV0", "APPIMAGE_EXTRACT_AND_RUN", "NEUROGRID_APPIMAGE_ENV", "NEUROGRID_ORIG_LD_LIBRARY_PATH" }) env.Remove(k);
      if (hasOrig) env["LD_LIBRARY_PATH"] = orig;
      else env.Remove("LD_LIBRARY_PATH");
    }

    public static int TurnOf(string path) {
      var ffprobe = FindExe("ffprobe");
      if (ffprobe == null) return 0;
      try {
        var info = new ProcessStartInfo { FileName = ffprobe, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-v", "error", "-protocol_whitelist", "file,pipe", "-select_streams", "v:0", "-show_entries", "stream_side_data=rotation", "-of", "default=nw=1:nk=1", path }) info.ArgumentList.Add(a);
        CleanAppImageEnv(info);
        using var p = Process.Start(info);
        if (p == null) return 0;
        var text = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit(3000);
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var deg)) return ((deg % 360) + 360) % 360;
      } catch { }
      return 0;
    }

    static double ProbeDuration(string path) {
      var ffprobe = FindExe("ffprobe");
      if (ffprobe == null) return 0;
      try {
        var info = new ProcessStartInfo { FileName = ffprobe, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-v", "error", "-protocol_whitelist", "file,pipe", "-show_entries", "format=duration", "-of", "default=nw=1:nk=1", path }) info.ArgumentList.Add(a);
        CleanAppImageEnv(info);
        using var p = Process.Start(info);
        if (p == null) return 0;
        var text = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit(3000);
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var secs) && secs > 0 ? secs : 0;
      } catch { return 0; }
    }

    void Work(string path) {
      var ffmpeg = FindExe("ffmpeg");
      if (ffmpeg == null) { Failed = true; return; }
      var secs = ProbeDuration(path);
      Length = secs > 0 ? (long)(secs * Rate) : 0;
      lock (gate) ring = new short[(int)(Rate * Ahead) * Channels];

      long startSample = 0;
      var buf = new byte[8192];
      while (true) {
        lock (gate) {
          if (closed) return;
          if (wanted >= 0) {
            startSample = wanted;
            wanted = -1;
            read = written = 0;
            origin = startSample * Channels;
            over = false;
          }
        }

        var info = new ProcessStartInfo { FileName = ffmpeg, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-nostdin", "-protocol_whitelist", "file,pipe", "-loglevel", "error" }) info.ArgumentList.Add(a);
        if (startSample > 0) {
          info.ArgumentList.Add("-ss");
          info.ArgumentList.Add(((double)startSample / Rate).ToString("0.###", CultureInfo.InvariantCulture));
        }
        foreach (var a in new[] { "-i", path, "-vn", "-f", "s16le", "-ac", Channels.ToString(), "-ar", Rate.ToString(), "pipe:1" }) info.ArgumentList.Add(a);
        CleanAppImageEnv(info);

        var p = Process.Start(info);
        if (p == null) { Failed = true; return; }
        proc = p;
        System.Threading.Tasks.Task.Run(() => { try { p.StandardError.ReadToEnd(); } catch { } });
        var stdout = p.StandardOutput.BaseStream;
        var bytesReadAny = false;
        while (true) {
          int n;
          try { n = stdout.Read(buf, 0, buf.Length); } catch { n = 0; }
          if (n <= 0) break;
          bytesReadAny = true;
          var samples = n / 2;
          lock (gate) {
            for (var i = 0; i < samples; i++) {
              while (!closed && wanted < 0 && written - read >= ring.Length) Monitor.Wait(gate);
              if (closed || wanted >= 0) break;
              ring[written++ % ring.Length] = (short)(buf[i * 2] | (buf[i * 2 + 1] << 8));
            }
            if (closed || wanted >= 0) break;
          }
        }
        KillProc();
        lock (gate) {
          if (closed) return;
          if (wanted >= 0) continue;
          if (!bytesReadAny && written == 0) { Failed = true; return; }
          over = true;
          while (!closed && wanted < 0) Monitor.Wait(gate);
        }
      }
    }
  }
}
#endif
