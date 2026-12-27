#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NeuroGrid.Core;
using NUnit.Framework;

namespace NeuroGrid.Tests {
  /// <summary>Sounds and films with ffmpeg, as far as Unity is not needed. All films are made here.</summary>
  public class MediaTests {
    TestFolder folder;

    [OneTimeSetUp]
    public void Start() {
      if (!MediaInfo.CanPlay) Assert.Ignore("ffmpeg/ffprobe fehlen");
      folder = new TestFolder("media");
    }
    [OneTimeTearDown] public void End() => folder?.Dispose();

    /// <summary>`last` are the arguments before the name of the new file.</summary>
    string Film(string name, params string[] last) {
      var path = folder.At(name);
      var (code, _, errors) = Linux.RunTool("ffmpeg", new[] { "-y", "-nostdin", "-loglevel", "error" }.Concat(last).Append(path).ToArray(), 20_000, default);
      Assert.AreEqual(0, code, errors);
      return path;
    }
    static string[] Drawn(string source) => new[] { "-f", "lavfi", "-i", source };
    static readonly string[] H264 = { "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p" };

    static MediaInfo Info(string path) => MediaInfo.Read(path, 5000, default);

    /// <summary>Ids of all running tools that were given this file, dead ones that nobody has fetched included.</summary>
    static List<int> Running(string path) {
      var found = new List<int>();
      foreach (var each in Directory.GetDirectories("/proc")) {
        if (!int.TryParse(Path.GetFileName(each), out var id)) continue;
        try {
          if (Encoding.UTF8.GetString(File.ReadAllBytes(each + "/cmdline")).Contains(path)) found.Add(id);
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
      }
      return found;
    }

    static bool Exists(int id) => Directory.Exists("/proc/" + id);

    /// <summary>All pictures of a film as fast as they come, with the time of each.</summary>
    static List<(double Time, byte[] Picture)> All(string path, MediaInfo info, double from = 0) {
      var list = new List<(double, byte[])>();
      using var reader = new FilmReader(path, info, from);
      var limit = Stopwatch.StartNew();
      for (var now = from; !reader.Over; Thread.Sleep(0)) {
        Assert.Less(limit.ElapsedMilliseconds, 20_000);
        if (reader.Take(now) is not { } picture) {
          if (reader.Full && !reader.Over) now += 0.25 / info.Rate;
          continue;
        }
        list.Add((now, (byte[])picture.Clone()));
      }
      return list;
    }

    // --- Shape ---

    /// <summary>Its left half is white; phones note that it has to be turned a quarter clockwise, so what is seen is white above.</summary>
    string Upright() {
      var flat = Film("quer.mp4", Drawn("color=black:s=640x360:r=10:d=1,drawbox=w=320:h=360:c=white:t=fill").Concat(H264).ToArray());
      return Film("hochkant.mp4", "-display_rotation", "-90", "-i", flat, "-c", "copy");
    }

    [Test]
    public void Upright_film_has_an_upright_preview() {
      var pixels = Linux.RenderPreviewRgba(Upright(), FileKind.Film, 256, out var width, out var height, default);
      Assert.AreEqual((144, 256), (width, height));
      Assert.Greater(pixels[(20 * 144 + 72) * 4], 200, "above");
      Assert.Less(pixels[(236 * 144 + 72) * 4], 50, "below");
      CollectionAssert.Contains(Linux.ProbeDetails(folder.At("hochkant.mp4"), FileKind.Film, default), (L.T("Maße", "Dimensions"), "360 × 640"));
    }

    [Test]
    public void Upright_film_plays_upright() {
      var path = Upright();
      var info = Info(path);
      Assert.AreEqual((360, 640), (info.Width, info.Height));
      var picture = All(path, info)[0].Picture;
      // Textures begin at the bottom.
      Assert.Less(picture[(20 * 360 + 180) * 4], 50, "below");
      Assert.Greater(picture[(620 * 360 + 180) * 4], 200, "above");
    }

    [Test]
    public void Upright_photo_has_an_upright_preview() {
      var flat = File.ReadAllBytes(Film("quer.jpg", Drawn("color=red:s=400x200").Concat(new[] { "-frames:v", "1" }).ToArray()));
      // Exif with nothing but the note that it has to be turned.
      var exif = new byte[] { 0xff, 0xe1, 0, 34, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0, (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 1, 1, 0x12, 0, 3, 0, 0, 0, 1, 0, 6, 0, 0, 0, 0, 0, 0 };
      var path = folder.At("hochkant.jpg");
      File.WriteAllBytes(path, flat.Take(2).Concat(exif).Concat(flat.Skip(2)).ToArray());
      Linux.RenderPreviewRgba(path, FileKind.Picture, 100, out var width, out var height, default);
      Assert.AreEqual((50, 100), (width, height));
    }

    [Test]
    public void Previews_are_not_enlarged_and_have_square_pixels() {
      var small = Film("klein.png", Drawn("color=red:s=40x30").Concat(new[] { "-frames:v", "1" }).ToArray());
      Linux.RenderPreviewRgba(small, FileKind.Picture, 256, out var width, out var height, default);
      Assert.AreEqual((40, 30), (width, height));
      var line = Film("strich.png", Drawn("color=red:s=1000x2").Concat(new[] { "-frames:v", "1" }).ToArray());
      Linux.RenderPreviewRgba(line, FileKind.Picture, 100, out width, out height, default);
      Assert.AreEqual((100, 1), (width, height));
      var wide = Film("breit.mp4", Drawn("color=red:s=720x576:r=10:d=0.5,setsar=64/45").Concat(H264).ToArray());
      Linux.RenderPreviewRgba(wide, FileKind.Film, 256, out width, out height, default);
      Assert.AreEqual((256, 144), (width, height));
      Assert.AreEqual((1024, 576), (Info(wide).Width, Info(wide).Height));
    }

    [Test]
    public void Large_films_are_played_smaller() {
      var info = Info(Film("gross.mp4", Drawn("color=red:s=2560x1440:r=10:d=0.3").Concat(H264).ToArray()));
      Assert.AreEqual((1280, 720), (info.Width, info.Height));
    }

    // --- Speed ---

    [Test]
    public void Rates() {
      Assert.AreEqual(30, MediaInfo.PlayedRate(30, 30));
      Assert.AreEqual(60, MediaInfo.PlayedRate(20.8, 60), "many pictures at times");
      Assert.AreEqual(29.7, MediaInfo.PlayedRate(29.7, 90000), "nonsense");
      Assert.AreEqual(60, MediaInfo.PlayedRate(120, 120));
      Assert.AreEqual(1, MediaInfo.PlayedRate(1, 1));
      Assert.AreEqual(24, MediaInfo.PlayedRate(24, 0));
      Assert.AreEqual(25, MediaInfo.PlayedRate(0, 0));
    }

    [TestCase("bunt", 120, "null", 2.0)]
    [TestCase("langsam", 2, "null", 4.0)]
    // As phones record: few pictures at first, then many.
    [TestCase("wechselnd", 60, "select='if(lt(t,2),not(mod(n,10)),1)'", 4.0)]
    public void Pictures_last_as_long_as_the_film(string name, int rate, string filter, double length) {
      var path = Film(name + ".mp4", Drawn($"testsrc2=s=160x90:r={rate}:d={length}").Concat(new[] { "-vf", filter, "-fps_mode", "vfr" }).Concat(H264).ToArray());
      var info = Info(path);
      using var reader = new FilmReader(path, info, 0);
      var watch = Stopwatch.StartNew();
      while (!reader.Over) {
        reader.Take(double.MaxValue);
        Thread.Sleep(1);
        Assert.Less(watch.ElapsedMilliseconds, 20_000);
      }
      Assert.AreEqual(length, reader.End, 0.11);
      Assert.AreEqual(length, info.Length, 0.11);
    }

    /// <summary>Becomes brighter by 4 with every picture, 10 per second.</summary>
    string Brighter() => Film("heller.mp4", Drawn("color=black:s=64x64:r=10:d=5,format=gray,geq=lum='20+4*N'").Concat(H264).ToArray());
    static double Moment(byte[] picture) => (picture[(32 * 64 + 32) * 4] - 20) / 4.0 / 10;

    [Test]
    public void Every_picture_comes_at_its_time_also_after_seeking() {
      var path = Brighter();
      var info = Info(path);
      var all = All(path, info);
      Assert.AreEqual(50, all.Count);
      foreach (var (time, picture) in all) Assert.AreEqual(time, Moment(picture), 0.12);
      all = All(path, info, 3.2);
      Assert.AreEqual(18, all.Count);
      foreach (var (time, picture) in all) Assert.AreEqual(time, Moment(picture), 0.12);
    }

    [Test]
    public void Late_pictures_are_left_out_and_the_shown_one_stays() {
      var path = Brighter();
      using var reader = new FilmReader(path, Info(path), 0);
      TestFolder.Until(() => reader.Full, "full");
      Assert.AreEqual(0, Moment(reader.Take(0)), 0.05);
      Assert.IsNull(reader.Take(0.05), "nothing new");
      var third = reader.Take(0.31);
      Assert.AreEqual(0.3, Moment(third), 0.05);
      TestFolder.Until(() => reader.Full, "full again");
      Assert.AreEqual(0.3, Moment(third), 0.05, "must not be overwritten");
      Assert.IsFalse(reader.Behind(0.4));
      while (reader.Take(1000) != null) { }
      Assert.IsTrue(reader.Behind(1000) || reader.Full);
    }

    [Test]
    public void Clock_runs_evenly_and_follows_the_sound() {
      var clock = new FilmClock();
      clock.Set(5);
      for (var i = 0; i < 60; i++) clock.Advance(1 / 60.0, null);
      Assert.AreEqual(6, clock.Now, 0.001);
      // Sound tells its place in steps of 50 ms.
      var before = clock.Now;
      for (var i = 1; i <= 300; i++) {
        clock.Advance(1 / 60.0, 6 + Math.Floor(i / 3.0) * 0.05);
        Assert.GreaterOrEqual(clock.Now, before);
        Assert.Less(clock.Now - before, 0.03, "even");
        before = clock.Now;
      }
      Assert.AreEqual(11, clock.Now, 0.06);
      for (var i = 0; i < 100; i++) clock.Advance(1 / 60.0, 11);
      Assert.AreEqual(11, clock.Now, 0.26, "waits for sound that is late");
      clock.Advance(1 / 60.0, 20);
      Assert.AreEqual(20, clock.Now);
    }

    // --- Tools end ---

    [Test]
    public void Nothing_is_left_of_a_film_that_was_closed_in_the_middle() {
      var path = Film("lang.mp4", Drawn("testsrc2=s=320x180:r=30:d=60").Concat(Drawn("sine=d=60")).Concat(H264).ToArray());
      var info = Info(path);
      Assert.IsTrue(info.HasSound);
      for (var i = 0; i < 5; i++) {
        var pictures = new FilmReader(path, info, i * 7);
        var sound = new SoundReader(path, info, i * 7);
        // The first ones are closed before anything has begun.
        var tools = new List<int>();
        if (i >= 2) {
          TestFolder.Until(() => pictures.Full && sound.Ready, "began");
          tools = Running(path);
          Assert.AreEqual(2, tools.Count, "waits instead of reading everything");
        }
        var watch = Stopwatch.StartNew();
        pictures.Dispose();
        sound.Dispose();
        Assert.Less(watch.ElapsedMilliseconds, 200, "the picture must not stand still");
        TestFolder.Until(() => Running(path).Count == 0 && !tools.Any(Exists), "no tool is left, not even a dead one", 5000);
      }
    }

    [Test]
    public void Pipes_of_ended_tools_are_closed_at_once() {
      var path = Film("rohre.mp4", Drawn("testsrc2=s=160x90:r=10:d=20").Concat(Drawn("sine=d=20")).Concat(H264).ToArray());
      var info = Info(path);
      int Pipes() => Directory.GetFiles("/proc/self/fd").Count(each => {
        try {
          return Linux.ReadLinkAt(Linux.AT_FDCWD, each).StartsWith("pipe:");
        } catch (FileTrouble) {
          // Closed meanwhile.
          return false;
        } catch (Fail) {
          return false;
        }
      });
      Thread.Sleep(200);
      GC.Collect();
      GC.WaitForPendingFinalizers();
      var before = Pipes();
      for (var i = 0; i < 8; i++) {
        using var pictures = new FilmReader(path, info, i);
        using var sound = new SoundReader(path, info, i);
        TestFolder.Until(() => pictures.Full && sound.Ready, "began");
        Info(path);
      }
      // Without waiting for the garbage collector.
      TestFolder.Until(() => Pipes() <= before, "closed", 3000);
    }

    [Test]
    public void Damaged_films_are_noticed() {
      var bytes = File.ReadAllBytes(Film("ganz.mp4", Drawn("testsrc2=s=160x90:r=10:d=2").Concat(H264).ToArray()));
      var text = Encoding.GetEncoding(28591).GetString(bytes);
      var (from, to) = (text.IndexOf("mdat", StringComparison.Ordinal) + 4, text.IndexOf("moov", StringComparison.Ordinal) - 4);
      Assert.Less(from, to);
      Array.Clear(bytes, from, to - from);
      var path = folder.At("kaputt.mp4");
      File.WriteAllBytes(path, bytes);
      var info = Info(path);
      Assert.AreEqual(160, info.Width, "it still says what it was");
      using var reader = new FilmReader(path, info, 0);
      TestFolder.Until(() => reader.Empty, "says that there is no picture");
      Assert.IsFalse(reader.Started);
      Assert.IsNull(reader.Take(1000));
      File.WriteAllText(path, "Das ist kein Film");
      Assert.IsNull(Info(path));
      using var sound = new SoundReader(path);
      TestFolder.Until(() => sound.Failed, "no sound");
    }

    [Test]
    public void Pipes_are_not_opened() {
      var path = folder.At("wartet.mp4");
      TestFolder.Run("mkfifo", $"\"{path}\"");
      var watch = Stopwatch.StartNew();
      Assert.IsNull(Info(path));
      Assert.IsNull(Linux.RenderPreviewRgba(path, FileKind.Film, 64, out _, out _, default));
      Assert.IsEmpty(Linux.ProbeDetails(path, FileKind.Film, default));
      Assert.Less(watch.ElapsedMilliseconds, 1000);
    }

    /// <summary>Puts a script in place of a tool.</summary>
    void WithTool(string name, string script, Action work) {
      var tools = folder.Folder("werkzeuge");
      var path = folder.File("werkzeuge/" + name, "#!/bin/sh\n" + script + "\n");
      Linux.SetMode(path, 0x1ED /* 0755 */);
      var before = Environment.GetEnvironmentVariable("PATH");
      Environment.SetEnvironmentVariable("PATH", tools + ":" + before);
      try {
        work();
      } finally {
        Environment.SetEnvironmentVariable("PATH", before);
        File.Delete(path);
      }
    }

    [Test]
    public void Ffprobe_that_hangs_is_ended() {
      var path = folder.File("haengt.mp4", "x");
      // It also complains more than a pipe holds.
      WithTool("ffprobe", "head -c 300000 /dev/zero >&2\nexec sleep 60", () => {
        var watch = Stopwatch.StartNew();
        Assert.AreEqual(Trouble.Unreachable, Assert.Throws<FileTrouble>(() => MediaInfo.Read(path, 400, default)).Kind);
        using var stop = new CancellationTokenSource(300);
        Assert.AreEqual(Trouble.Cancelled, Assert.Throws<FileTrouble>(() => MediaInfo.Read(path, 30_000, stop.Token)).Kind);
        Assert.Less(watch.ElapsedMilliseconds, 5000);
      });
      WithTool("ffprobe", $"echo $$ > \"{folder.At("nummer")}\"\nexec sleep 60", () => {
        var sound = new SoundReader(path);
        TestFolder.Until(() => File.Exists(folder.At("nummer")) && File.ReadAllText(folder.At("nummer")).EndsWith("\n"), "began");
        var id = int.Parse(File.ReadAllText(folder.At("nummer")));
        Assert.IsTrue(Exists(id));
        sound.Dispose();
        TestFolder.Until(() => !Exists(id), "ended with the sound", 5000);
      });
    }

    [Test]
    public void Slow_previews_end_in_time_and_do_not_lock_their_type() {
      var png = Film("seite.png", Drawn("color=red:s=40x30").Concat(new[] { "-frames:v", "1" }).ToArray());
      var pdf = folder.File("langsam.pdf", "x");
      var before = Linux.PreviewPatience;
      Assert.Less(before, 8000, "less than Previews waits");
      Linux.PreviewPatience = 500;
      try {
        WithTool("pdftoppm", "exec sleep 60", () => {
          for (var i = 0; i < 4; i++) {
            var watch = Stopwatch.StartNew();
            Assert.IsNull(Previews.Picture(pdf, 64).GetAwaiter().GetResult());
            Assert.Less(watch.ElapsedMilliseconds, 3000);
            Assert.Greater(watch.ElapsedMilliseconds, 400, "asked again");
          }
        });
        Linux.PreviewPatience = before;
        WithTool("pdftoppm", $"for last; do :; done\nexec cp \"{png}\" \"$last.png\"", () => Assert.AreEqual(40, Previews.Picture(pdf, 64).GetAwaiter().GetResult()?.Width));
        // All steps share the time.
        Linux.PreviewPatience = 1500;
        WithTool("pdftoppm", $"for last; do :; done\nsleep 1\nexec cp \"{png}\" \"$last.png\"", () => WithTool("ffmpeg", "exec sleep 60", () => {
          var watch = Stopwatch.StartNew();
          Assert.IsNull(Previews.Picture(pdf, 64).GetAwaiter().GetResult());
          Assert.Less(watch.ElapsedMilliseconds, 2300);
        }));
      } finally {
        Linux.PreviewPatience = before;
      }
    }

    [Test]
    public void Programs_do_not_inherit_what_AppRun_has_set() {
      var info = new ProcessStartInfo("true");
      var env = info.Environment;
      (env["NEUROGRID_APPIMAGE_ENV"], env["NEUROGRID_SET_NV_SYNC"], env["__NV_DISABLE_EXPLICIT_SYNC"]) = ("1", "1", "1");
      Linux.CleanEnvironment(info);
      foreach (var name in new[] { "NEUROGRID_APPIMAGE_ENV", "NEUROGRID_SET_NV_SYNC", "__NV_DISABLE_EXPLICIT_SYNC" }) Assert.IsFalse(env.ContainsKey(name), name);
      // The user's own choice stays.
      (env["NEUROGRID_APPIMAGE_ENV"], env["__NV_DISABLE_EXPLICIT_SYNC"]) = ("1", "1");
      Linux.CleanEnvironment(info);
      Assert.AreEqual("1", env["__NV_DISABLE_EXPLICIT_SYNC"]);
    }

    // --- Sound ---

    static float[] Next(SoundReader sound, double seconds) {
      var all = new List<float>();
      var part = new float[2048];
      var limit = Stopwatch.StartNew();
      while (all.Count < seconds * sound.Rate * sound.Channels) {
        Assert.Less(limit.ElapsedMilliseconds, 10_000);
        if (!sound.Ready) {
          Thread.Sleep(1);
          continue;
        }
        sound.Read(part);
        all.AddRange(part);
      }
      return all.ToArray();
    }
    static float Loudest(float[] all, double from, double to) => all.Skip((int)(from * 44100) * 2).Take((int)((to - from) * 44100) * 2).Max(Math.Abs);

    /// <summary>5 s of film. The sound begins after 2 s and ends after 4 s.</summary>
    string LateSound() => Film("spaeter-ton.mp4", Drawn("testsrc2=s=160x90:r=10:d=5").Concat(new[] { "-itsoffset", "2" }).Concat(Drawn("sine=f=440:d=2")).Concat(H264).ToArray());

    [Test]
    public void Sound_of_a_film_stays_with_its_pictures() {
      var path = LateSound();
      var info = Info(path);
      using (var sound = new SoundReader(path, info, 0)) {
        var all = Next(sound, 3);
        Assert.Less(Loudest(all, 0, 1.9), 0.01f);
        Assert.Greater(Loudest(all, 2.1, 2.5), 0.05f);
      }
      using (var sound = new SoundReader(path, info, 1)) {
        var all = Next(sound, 2);
        Assert.Less(Loudest(all, 0, 0.9), 0.01f);
        Assert.Greater(Loudest(all, 1.1, 1.5), 0.05f);
      }
      // Behind its end there is silence, and that is no failure.
      using (var sound = new SoundReader(path, info, 4.5)) {
        TestFolder.Until(() => sound.Over, "over");
        Assert.IsFalse(sound.Failed);
        sound.Read(new float[1000]);
        Assert.AreEqual(0, sound.Late, "its end is not late");
      }
    }

    [Test]
    public void Sound_can_be_sought_and_begun_again() {
      // Silent for 5 s, then a tone.
      var path = Film("ton.wav", Drawn("aevalsrc='if(lt(t,5),0,0.5*sin(2*PI*440*t))':d=10:s=44100"));
      using var sound = new SoundReader(path);
      Next(sound, 0.2);
      Assert.AreEqual(10, (double)sound.Length / sound.Rate, 0.01);
      var tool = Running(path);
      Assert.AreEqual(1, tool.Count);
      // What Unity does without a reason costs nothing.
      sound.Seek(0);
      Assert.IsTrue(sound.Ready);
      CollectionAssert.AreEqual(tool, Running(path));
      Assert.Less(Loudest(Next(sound, 1), 0, 1), 0.01f);
      sound.Seek(7 * 44100);
      sound.Read(new float[4410]);
      Assert.AreEqual(0.05, sound.Late, 0.001, "silence that was filled in is told");
      Assert.Greater(Loudest(Next(sound, 1), 0, 0.2), 0.3f);
      sound.Seek(4 * 44100);
      Assert.AreEqual(0, sound.Late);
      var all = Next(sound, 2);
      Assert.Less(Loudest(all, 0, 0.95), 0.01f);
      Assert.Greater(Loudest(all, 1.05, 1.2), 0.3f);
      // Behind the end and back.
      sound.Seek(20 * 44100);
      TestFolder.Until(() => sound.Over, "over");
      sound.Seek(6 * 44100);
      Assert.Greater(Loudest(Next(sound, 0.5), 0, 0.2), 0.3f);
      Assert.IsFalse(sound.Failed);
    }
  }
}
#endif
