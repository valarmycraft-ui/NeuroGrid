using System;
using System.Threading.Tasks;
using NeuroGrid.Core;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Video;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  enum PlayerState { Off, Opening, Playing, Paused }

  /// <summary>
  /// Plays one sound or film, and only when it is told to. While it is off no file is open: Windows would not let anybody move or delete it.
  /// </summary>
  sealed class InspectPlayer : IDisposable {
    const float Patience = 20;
    const int MaxPixels = 1920;
    /// <summary>What Unity can read itself. It keeps the whole file in memory, so this is only for what Windows cannot decode.</summary>
    const long MaxInMemory = 200L << 20;

    AudioSource source;
    VideoPlayer video;
    RenderTexture film;
    InspectDecoder decoder;
    AudioClip clip;
    UnityWebRequest request;
    /// <summary>Counts up with everything played, so that late answers are ignored.</summary>
    int turn;
    float volume = -1, opening;
    double seekTo = -1;
    bool seeking;
    readonly float[] spectrum = new float[512];
    string clock = "", path;
    int clockSecond = -1;
    long size;

    public PlayerState State { get; private set; }
    /// <summary>Why it did not work. Null if it did.</summary>
    public Func<string> Problem { get; private set; }
    /// <summary>The moving picture, null for sounds and until it is there.</summary>
    public Texture Texture => film;
    /// <summary>How far that has to be turned clockwise.</summary>
    public int Turn { get; private set; }
    /// <summary>After another State, Problem or Texture.</summary>
    public event Action Changed;

    /// <summary>Seconds, 0 if unknown.</summary>
    public double Length { get; private set; }
    public double Position => State is PlayerState.Off or PlayerState.Opening ? 0 : seekTo >= 0 ? seekTo : video != null ? video.time : source.time;
    public bool CanSeek => Length > 0 && State is PlayerState.Playing or PlayerState.Paused && (video == null || video.canSetTime);

    public float Share {
      get => Length > 0 ? Mathf.Clamp01((float)(Position / Length)) : 0;
      set {
        if (!CanSeek) return;
        // The very end would stop it.
        var to = Math.Max(0, Math.Min(value * Length, Length - 0.3));
        if (video == null) source.time = (float)to;
        else if (seeking) seekTo = to;
        else Seek(to);
      }
    }

    void Seek(double to) {
      (seeking, seekTo) = (true, to);
      video.time = to;
    }

    public float Volume {
      get => volume >= 0 ? volume : Ng.Store != null ? Ng.Settings.Volume : 0.5f;
      set {
        volume = Mathf.Clamp01(value);
        if (source != null) source.volume = Loudness;
      }
    }
    /// <summary>As ears hear it.</summary>
    float Loudness => Volume * Volume;

    /// <summary>"0:12 / 3:45".</summary>
    public string Clock {
      get {
        if (State is PlayerState.Off or PlayerState.Opening) return "";
        var second = (int)Position;
        if (second != clockSecond) (clockSecond, clock) = (second, Format.Duration(TimeSpan.FromSeconds(second)) + (Length > 0 ? " / " + Format.Duration(TimeSpan.FromSeconds((int)Length)) : ""));
        return clock;
      }
    }

    public void Play(string path, long size, bool isFilm) {
      Stop();
      if (source == null) {
        source = new GameObject("Wiedergabe").AddComponent<AudioSource>();
        (source.playOnAwake, source.spatialBlend) = (false, 0);
      }
      source.volume = Loudness;
      (this.path, this.size, opening) = (path, size, 0);
      (Problem, clockSecond, Length, Turn) = (null, -1, 0, 0);
      Set(PlayerState.Opening);
      if (isFilm) _ = OpenFilm(turn);
      else decoder = new InspectDecoder(path);
    }

    public void Toggle() {
      if (State == PlayerState.Playing) {
        if (video != null) video.Pause();
        else source.Pause();
        Set(PlayerState.Paused);
      } else if (State == PlayerState.Paused) {
        if (video != null) video.Play();
        else source.UnPause();
        Set(PlayerState.Playing);
      } else if (State == PlayerState.Opening) Stop();
    }

    /// <summary>Ends it and closes the file.</summary>
    public void Stop() {
      turn++;
      var before = State;
      if (source != null) {
        source.Stop();
        source.clip = null;
      }
      if (video != null) {
        video.Stop();
        Object.Destroy(video);
      }
      decoder?.Dispose();
      request?.Dispose();
      if (clip != null) Object.Destroy(clip);
      var texture = film;
      (video, decoder, request, clip, film, seeking, seekTo) = (null, null, null, null, null, false, -1);
      State = PlayerState.Off;
      Problem = null;
      if (before != PlayerState.Off) Changed?.Invoke();
      // Now nobody shows it any more.
      if (texture != null) {
        texture.Release();
        Object.Destroy(texture);
      }
      if (Ng.Sound != null) Ng.Sound.Hushed = false;
    }

    void Set(PlayerState state) {
      State = state;
      if (Ng.Sound != null) Ng.Sound.Hushed = state is PlayerState.Playing or PlayerState.Opening;
      Changed?.Invoke();
    }

    void Fail(Func<string> why) {
      Stop();
      Problem = why;
      Changed?.Invoke();
    }

    // --- Films ---

    async Task OpenFilm(int mine) {
      var file = path;
      int angle;
      try {
        angle = await Task.Run(() => InspectDecoder.TurnOf(file));
      } catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) {
        // There are editions of Windows that cannot play anything.
        if (mine == turn) Fail(FilmProblem);
        return;
      }
      if (mine != turn) return;
      Turn = angle;
      video = source.gameObject.AddComponent<VideoPlayer>();
      video.playOnAwake = false;
      video.source = VideoSource.Url;
      video.url = file;
      video.renderMode = VideoRenderMode.RenderTexture;
      video.skipOnDrop = true;
      video.audioOutputMode = VideoAudioOutputMode.AudioSource;
      video.controlledAudioTrackCount = 1;
      video.EnableAudioTrack(0, true);
      video.SetTargetAudioSource(0, source);
      video.errorReceived += (_, _2) => {
        if (mine != turn) return;
        // Windows could, but Unity refuses to ask it.
        if (file.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase)) Fail(() => L.T("MKV-Filme kann NeuroGrid nicht abspielen. Öffne ihn in Windows.", "NeuroGrid cannot play MKV films. Open it in Windows."));
        else Fail(FilmProblem);
      };
      video.loopPointReached += _ => {
        if (mine == turn) Stop();
      };
      video.seekCompleted += _ => {
        if (mine != turn) return;
        // Where the user pulled it to meanwhile.
        if (seekTo >= 0 && Math.Abs(seekTo - video.time) > 1) Seek(seekTo);
        else (seeking, seekTo) = (false, -1);
      };
      video.prepareCompleted += _ => {
        if (mine == turn) FilmReady();
      };
      video.Prepare();
    }

    static string FilmProblem() => L.T("NeuroGrid kann diesen Film nicht abspielen: Das Format ist ihm unbekannt, Windows fehlt der Decoder, oder die Datei ist beschädigt. In einem Windows-Programm klappt es vielleicht.",
      "NeuroGrid cannot play this film: it does not know the format, Windows lacks the decoder, or the file is damaged. A Windows program may be able to.");

    void FilmReady() {
      if (video.width == 0 || video.height == 0) {
        Fail(FilmProblem);
        return;
      }
      var scale = Mathf.Min(1, (float)MaxPixels / Mathf.Max(video.width, video.height));
      film = new RenderTexture(Mathf.Max(1, Mathf.RoundToInt(video.width * scale)), Mathf.Max(1, Mathf.RoundToInt(video.height * scale)), 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "Film", useMipMap = true, autoGenerateMips = true, anisoLevel = 4 };
      video.targetTexture = film;
      Length = video.length;
      video.Play();
      Set(PlayerState.Playing);
    }

    // --- Sounds ---

    void WaitForSound() {
      if (request != null) {
        if (!request.isDone) return;
        if (request.result == UnityWebRequest.Result.Success) clip = DownloadHandlerAudioClip.GetContent(request);
        if (clip == null || clip.length <= 0) {
          Fail(SoundProblem);
          return;
        }
      } else if (decoder == null || !decoder.Failed && !decoder.Ready) return;
      else if (decoder.Failed) {
        decoder = null;
        if (size < MaxInMemory) LoadWhole();
        else Fail(SoundProblem);
        return;
      } else {
        // Without a known length it could be a day long.
        var length = decoder.Length > 0 ? Math.Min(decoder.Length, int.MaxValue / decoder.Channels) : decoder.Rate * 86400L;
        clip = AudioClip.Create("Ton", (int)Math.Min(length, int.MaxValue / decoder.Channels), decoder.Channels, decoder.Rate, true, decoder.Read, decoder.Seek);
      }
      Length = decoder == null || decoder.Length > 0 ? clip.length : 0;
      source.clip = clip;
      source.Play();
      Set(PlayerState.Playing);
    }

    void LoadWhole() {
      request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, AudioType.UNKNOWN);
      ((DownloadHandlerAudioClip)request.downloadHandler).streamAudio = true;
      request.SendWebRequest();
    }

    static string SoundProblem() => L.T("NeuroGrid kann das nicht abspielen: Das Format ist unbekannt, oder die Datei ist beschädigt. In einem Windows-Programm klappt es vielleicht.",
      "NeuroGrid cannot play this: its format is unknown or the file is damaged. A Windows program may be able to.");

    public void Update() {
      if (State == PlayerState.Opening) {
        if ((opening += Time.unscaledDeltaTime) > Patience) Fail(() => L.T("Das Laufwerk antwortet nicht", "The drive does not answer"));
        else if (video == null && (decoder != null || request != null)) WaitForSound();
      } else if (State == PlayerState.Playing && video == null && !source.isPlaying) Stop();
    }

    /// <summary>How loud each pitch is at the moment, from low to high, falling calmly.</summary>
    public void Hear(float[] levels, float dt) {
      source.GetSpectrumData(spectrum, 0, FFTWindow.Hanning);
      var from = 1f;
      var step = Mathf.Pow(spectrum.Length * 0.6f, 1f / levels.Length);
      for (var i = 0; i < levels.Length; i++) {
        var to = Mathf.Max(from + 1, from * step);
        var loudest = 0f;
        for (var k = (int)from; k < Mathf.Min(spectrum.Length, (int)to); k++) loudest = Mathf.Max(loudest, spectrum[k]);
        // The volume the user chose does not matter for the picture.
        var level = Mathf.Clamp01(1 + Mathf.Log10(Mathf.Max(1e-7f, loudest / Mathf.Max(0.0004f, Loudness))) / 3.4f);
        levels[i] = Mathf.Max(level, levels[i] - dt * 1.6f);
        from = to;
      }
    }

    public void Dispose() {
      Stop();
      if (source != null) Object.Destroy(source.gameObject);
    }
  }
}
