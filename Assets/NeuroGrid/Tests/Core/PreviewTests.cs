using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;
using NUnit.Framework;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using Win32 = NeuroGrid.Core.Linux;
#endif

namespace NeuroGrid.Tests {
  public class PreviewTests {
    private OwnFolder folder;
    [OneTimeSetUp] public void Start() => folder = new OwnFolder();
    [OneTimeTearDown] public void End() => folder.Dispose();
    [TearDown] public void German() => L.English = false;

    // Without async tests, which not every version of the test framework in Unity knows.
    private static T Wait<T>(Task<T> task) {
      Assert.IsTrue(Task.WaitAny(new Task[] { task }, 20000) == 0, "no answer");
      return task.GetAwaiter().GetResult();
    }
    private static Trouble Fails(Task task) {
      Assert.IsTrue(Task.WaitAny(new[] { task }, 20000) == 0, "no answer");
      return Assert.Throws<FileTrouble>(() => task.GetAwaiter().GetResult()).Kind;
    }

    private string Write(string name, byte[] bytes) {
      File.WriteAllBytes(folder[name], bytes);
      return folder[name];
    }

    /// <summary>A PNG with 8 bits for each of red, green, blue and alpha.</summary>
    private static byte[] Png(int width, int height, Func<int, int, uint> rgba) {
      var rows = new MemoryStream();
      for (var y = 0; y < height; y++) {
        rows.WriteByte(0);
        for (var x = 0; x < width; x++) for (var i = 24; i >= 0; i -= 8) rows.WriteByte((byte)(rgba(x, y) >> i));
      }
      var plain = rows.ToArray();
      uint a = 1, b = 0;
      foreach (var value in plain) b = (b + (a = (a + value) % 65521)) % 65521;
      var packed = new MemoryStream();
      packed.WriteByte(0x78);
      packed.WriteByte(0x01);
      using (var deflate = new DeflateStream(packed, CompressionLevel.Fastest, true)) deflate.Write(plain, 0, plain.Length);
      packed.Write(Big(b << 16 | a), 0, 4);

      var png = new MemoryStream();
      png.Write(new byte[] { 0x89, 0x50, 0x4e, 0x47, 13, 10, 26, 10 }, 0, 8);
      void Chunk(string type, byte[] data) {
        var body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        var crc = 0xffffffff;
        foreach (var value in body) {
          crc ^= value;
          for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xedb88320 : crc >> 1;
        }
        foreach (var part in new[] { Big((uint)data.Length), body, Big(~crc) }) png.Write(part, 0, part.Length);
      }
      Chunk("IHDR", Big((uint)width).Concat(Big((uint)height)).Concat(new byte[] { 8, 6, 0, 0, 0 }).ToArray());
      Chunk("IDAT", packed.ToArray());
      Chunk("IEND", new byte[0]);
      return png.ToArray();
    }
    private static byte[] Big(uint value) => new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };

    private static byte[] Wav(int seconds) {
      var data = seconds * 8000;
      var wav = new MemoryStream();
      using (var writer = new BinaryWriter(wav)) {
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + data);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(8000);
        writer.Write(8000);
        writer.Write((short)1);
        writer.Write((short)8);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(data);
        writer.Write(Enumerable.Repeat((byte)128, data).ToArray());
      }
      return wav.ToArray();
    }

    private static int[] Colour(Picture picture, double x, double y) {
      var at = ((int)(picture.Height * y) * picture.Width + (int)(picture.Width * x)) * 4;
      return picture.Rgba.Skip(at).Take(4).Select(value => (int)value).ToArray();
    }

    private static void Near(int[] expected, int[] found) {
      for (var i = 0; i < 4; i++) Assert.That(found[i], Is.EqualTo(expected[i]).Within(6), $"expected {string.Join(",", expected)}, found {string.Join(",", found)}");
    }

    [Test] public void Reads_texts_of_all_kinds() {
      string Decode(byte[] bytes, bool cut = false) => Previews.DecodeText(bytes, cut);
      Assert.AreEqual("Grüße\n", Decode(Encoding.UTF8.GetBytes("Grüße\n")));
      Assert.AreEqual("Grüße", Decode(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("Grüße")).ToArray()));
      Assert.AreEqual("Grüße", Decode(new byte[] { 0x47, 0x72, 0xfc, 0xdf, 0x65 }));
      Assert.AreEqual("Gr\u00fc", Decode(new byte[] { 0x47, 0x72, 0xfc }));
      Assert.AreEqual("€ „a“", Decode(new byte[] { 0x80, 0x20, 0x84, 0x61, 0x93 }));
      Assert.AreEqual("Grüße", Decode(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("Grüße")).ToArray()));
      Assert.AreEqual("Grüße", Decode(Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes("Grüße")).Concat(new byte[] { 1 }).ToArray()));
      foreach (var text in new[] { "Grü", "Gr€", "Gr😀" }) {
        var bytes = Encoding.UTF8.GetBytes(text);
        for (var length = 3; length < bytes.Length; length++) Assert.AreEqual("Gr", Decode(bytes.Take(length).ToArray(), true));
        Assert.AreEqual(text, Decode(bytes, true));
      }
      Assert.IsNull(Decode(new byte[] { 0x50, 0x4b, 3, 4, 0, 0 }));
      Assert.IsNull(Decode(Encoding.ASCII.GetBytes("%PDF-1.7\n")));
      Assert.IsNull(Decode(new byte[] { 1, 2, 3, 65 }));
      Assert.AreEqual("", Decode(new byte[0]));
    }

    [Test] public void Reads_only_the_beginning_of_a_file() {
      var path = Write("groß.txt", Encoding.UTF8.GetBytes(new string('ü', 100000)));
      Assert.AreEqual(new string('ü', Previews.TextBytes / 2), Wait(Previews.Text(path)));
      path = Write("genau.txt", Encoding.UTF8.GetBytes("x" + new string('ü', 100000)));
      Assert.AreEqual("x" + new string('ü', Previews.TextBytes / 2 - 1), Wait(Previews.Text(path)));
      using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) Assert.IsNotNull(Wait(Previews.Text(path)), "a program has it open");
      Assert.IsNull(Wait(Previews.Text(folder.Path)));
      Assert.AreEqual(Trouble.NotFound, Fails(Previews.Text(folder["fehlt.txt"])));
    }

    [Test] public void Pictures_stand_upright_and_have_the_right_colours() {
      var path = Write("bild.png", Png(80, 40, (x, y) => y < 20 ? x < 40 ? 0xff0000ffu : 0x00ff00ffu : x < 40 ? 0x0000ffffu : 0xc8643280u));
      var picture = Wait(Previews.Picture(path, 256));
      Assert.IsNotNull(picture);
      Assert.AreEqual(2, picture.Width / (double)picture.Height, 0.05);
      Assert.AreEqual(picture.Width * picture.Height * 4, picture.Rgba.Length);
      Near(new[] { 255, 0, 0, 255 }, Colour(picture, 0.25, 0.25));
      Near(new[] { 0, 255, 0, 255 }, Colour(picture, 0.75, 0.25));
      Near(new[] { 0, 0, 255, 255 }, Colour(picture, 0.25, 0.75));
      Near(new[] { 200, 100, 50, 128 }, Colour(picture, 0.75, 0.75));

      path = Write("groß.png", Png(900, 300, (x, y) => y < 150 ? 0xffffffffu : 0x32190a80u));
      picture = Wait(Previews.Picture(path, 128));
      Assert.That(Math.Max(picture.Width, picture.Height), Is.LessThanOrEqualTo(128));
      Near(new[] { 255, 255, 255, 255 }, Colour(picture, 0.5, 0.2));
      Near(new[] { 50, 25, 10, 128 }, Colour(picture, 0.5, 0.8));
    }

    [Test] public void Null_where_there_is_no_picture() {
      Assert.IsNull(Wait(Previews.Picture(Write("kaputt.png", new byte[] { 1, 2, 3 }), 64)));
      Assert.IsNull(Wait(Previews.Picture(Write("daten.xyzq", new byte[] { 1, 2, 3 }), 64)));
      Assert.IsNull(Wait(Previews.Picture(folder["fehlt.png"], 64)));
      Assert.IsNull(Wait(Previews.Picture(folder.Path, 64)));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var symbol = Wait(Previews.Icon(Path.Combine(Environment.SystemDirectory, "notepad.exe"), 64));
      Assert.IsNotNull(symbol);
      Assert.IsTrue(symbol.Rgba.Where((_, i) => i % 4 == 3).Any(alpha => alpha > 200));
#else
      Assert.IsNull(Wait(Previews.Icon("/bin/sh", 64)), "programs have no symbol in them here");
#endif
    }

    [Test] public void Many_pictures_at_once() {
      var paths = Enumerable.Range(0, 40).Select(i => Write($"viele{i}.png", Png(16, 16, (x, y) => (uint)(i * 6) << 24 | 0xffu))).ToArray();
      var tasks = paths.Select(path => Previews.Picture(path, 32)).ToArray();
      for (var i = 0; i < tasks.Length; i++) Near(new[] { i * 6, 0, 0, 255 }, Colour(Wait(tasks[i]), 0.5, 0.5));
    }

    [Test] public void Puts_colours_in_order() {
      var pixels = new byte[] { 25, 50, 100, 128, 0, 0, 0, 0, 1, 2, 3, 255 };
      Previews.ToRgba(pixels);
      Assert.AreEqual(new byte[] { 100, 50, 25, 128, 0, 0, 0, 0, 3, 2, 1, 255 }, pixels);
      pixels = new byte[] { 1, 2, 3, 0, 4, 5, 6, 0 };
      Previews.ToRgba(pixels);
      Assert.AreEqual(new byte[] { 3, 2, 1, 255, 6, 5, 4, 255 }, pixels, "without transparency");
    }

    [Test] public void Can_be_cancelled() {
      using (var stop = new CancellationTokenSource()) {
        stop.Cancel();
        Assert.AreEqual(Trouble.Cancelled, Fails(Previews.Picture(folder["fehlt.png"], 64, stop.Token)));
        Assert.AreEqual(Trouble.Cancelled, Fails(Previews.Text(folder["fehlt.png"], stop.Token)));
      }
    }

    [Test] public void Goes_on_when_Windows_hangs() {
      using (var release = new ManualResetEvent(false)) {
        Task<int> Hang() => ShellThreads.Run("C:\\x.hängt", "test", 150, default, () => release.WaitOne() ? 1 : 0);
        Assert.AreEqual(Trouble.Unreachable, Fails(Hang()));
        var two = new[] { Hang(), Hang() };
        Assert.AreEqual(5, Wait(ShellThreads.Run("C:\\x.gut", "test", 5000, default, () => 5)), "others get their turn");
        foreach (var task in two) Assert.AreEqual(Trouble.Unreachable, Fails(task));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.AreEqual(Trouble.Unreachable, Fails(Hang()));
        Assert.Less(watch.ElapsedMilliseconds, 100, "this type is not tried any more");
        release.Set();
        Assert.AreEqual(5, Wait(ShellThreads.Run("C:\\x.gut", "test", 5000, default, () => 5)));
        // The threads left behind need a moment to leave before the event is gone.
        Thread.Sleep(200);
      }
    }

#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>Two threads that wait for the same lock would keep Mono from ending the program.</summary>
    [Test] public void Idle_threads_leave_when_the_program_ends() {
      using (var both = new Barrier(2)) {
        var threads = new Thread[2];
        var tasks = Enumerable.Range(0, 2).Select(i => ShellThreads.Run("/x.gut", "end", 5000, default, () => {
          threads[i] = Thread.CurrentThread;
          return both.SignalAndWait(4000);
        })).ToArray();
        foreach (var task in tasks) Assert.IsTrue(Wait(task));
        Thread.Sleep(100);
        try {
          Disk.LetGo();
          foreach (var thread in threads) Assert.IsTrue(thread.Join(1000), "still waits");
        } finally {
          DiskThreads.Stay();
        }
        Assert.AreEqual(5, Wait(ShellThreads.Run("/x.gut", "end", 5000, default, () => 5)), "and others come when they are needed");
      }
    }
#endif

    [Test] public void Names_types_in_the_language_of_the_surface() {
      foreach (var english in new[] { false, true }) {
        L.English = english;
        string Type(string name, bool isFolder = false) {
          var path = folder[name];
          if (isFolder) Directory.CreateDirectory(path);
          else File.WriteAllText(path, "x");
          return Wait(Previews.Properties(new Entry { Path = path, Name = name, IsFolder = isFolder })).First(item => item.Name == L.T("Art", "Type")).Value;
        }
        // Windows may have another name for them if it speaks this language.
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if (Win32.SpeaksAlike) continue;
#endif
        Assert.AreEqual(L.T("Ordner", "Folder"), Type("o", true));
        Assert.AreEqual(L.T("Textdatei (TXT)", "Text file (TXT)"), Type("a.txt"));
        Assert.AreEqual(L.T("PDF-Dokument", "PDF document"), Type("a.pdf"));
        Assert.AreEqual(L.T("Datei", "File"), Type("LIESMICH"));
        Assert.IsNotEmpty(Type("a.xyzzy"));
      }
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    /// <summary>These are not opened: Windows would run something else, or cannot tell them apart.</summary>
    [Test] public void Does_not_open_what_Windows_takes_for_another_file() {
      var before = Environment.GetEnvironmentVariable("NEUROGRID_OPEN");
      Environment.SetEnvironmentVariable("NEUROGRID_OPEN", null);
      try {
        var mark = folder["marke.txt"];
        foreach (var name in new[] { "probe.cmd.", "zwei. " }) {
          // Mono drops spaces at the end of names.
          using (var file = Win32.CreateStream(folder[name], null)) file.Write(new byte[] { 1 }, 0, 1);
          File.WriteAllText(folder[name.TrimEnd('.', ' ') + (name.Contains("cmd") ? "" : ".cmd")], $"@echo x> \"{mark}\"");
          Assert.AreEqual(Trouble.Invalid, Fails(Previews.Open(folder[name])), name);
        }
        Assert.IsFalse(File.Exists(mark));
      } finally {
        Environment.SetEnvironmentVariable("NEUROGRID_OPEN", before);
        foreach (var name in new[] { "probe.cmd.", "zwei. " }) Win32.Delete(folder[name], _ => true);
      }
    }
#else
    /// <summary>With a program of its own in the place of xdg-open, so that nothing is really opened.</summary>
    [Test] public void Opens_exactly_this_file_and_refuses_names_that_are_no_text() {
      var (open, path) = (Environment.GetEnvironmentVariable("NEUROGRID_OPEN"), Environment.GetEnvironmentVariable("PATH"));
      var programs = folder["programme"];
      var broken = folder["kaputt\udcff.txt"];
      var mark = folder["marke.txt"];
      Directory.CreateDirectory(programs);
      File.WriteAllText(Path.Combine(programs, "xdg-open"), $"#!/bin/sh\nprintf '%s|' \"$#\" \"$@\" >> '{mark}'\n");
      Linux.SetMode(Path.Combine(programs, "xdg-open"), 0x1C0 /* 0700 */);
      try {
        Environment.SetEnvironmentVariable("PATH", programs + ":" + path);
        Assert.AreEqual(Path.Combine(programs, "xdg-open"), Linux.FindTool("xdg-open"));
        Environment.SetEnvironmentVariable("NEUROGRID_OPEN", null);
        // A program would get other bytes than those of the name.
        MakeRaw(broken);
        Assert.AreEqual(Trouble.Invalid, Fails(Previews.Open(broken)));
        Assert.IsFalse(File.Exists(mark));

        var tricky = Write("$(touch böse) 'a\" \\b;&\n.txt", new byte[] { 1 });
        Assert.IsTrue(Previews.Open(tricky).Wait(10000));
        TestFolder.Until(() => File.Exists(mark) && File.ReadAllText(mark).EndsWith("|"), "nothing was opened");
        Assert.AreEqual("1|" + tricky + "|", File.ReadAllText(mark));
      } finally {
        Environment.SetEnvironmentVariable("NEUROGRID_OPEN", open);
        Environment.SetEnvironmentVariable("PATH", path);
        RemoveRaw(broken);
      }
    }

    // NeuroGrid itself refuses to make such files.
    private static unsafe void MakeRaw(string path) {
      int file;
      fixed (byte* p = Linux.ToBytesZ(path)) file = Linux.openat(Linux.AT_FDCWD, p, Linux.O_WRONLY | Linux.O_CREAT | Linux.O_EXCL | Linux.O_CLOEXEC, 0x180);
      Assert.GreaterOrEqual(file, 0);
      Linux.close(file);
    }
    private static unsafe void RemoveRaw(string path) {
      fixed (byte* p = Linux.ToBytesZ(path)) unlink(p);
    }
    [System.Runtime.InteropServices.DllImport(Linux.LibC)] private static extern unsafe int unlink(byte* path);
#endif

    [Test] public void Lists_properties() {
      string Value(List<(string Name, string Value)> list, string name) => list.FirstOrDefault(item => item.Name == name).Value;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      const string name = "maße.png";
      var path = Write(name, Png(30, 20, (x, y) => 0xffu));
      File.SetAttributes(path, FileAttributes.Hidden | FileAttributes.ReadOnly);
#else
      const string name = ".maße.png";
      var path = Write(name, Png(30, 20, (x, y) => 0xffu));
      Linux.SetMode(path, 0x124 /* 0444 */);
#endif
      var picture = Wait(Previews.Properties(new Entry { Path = path, Name = name }));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      File.SetAttributes(path, FileAttributes.Normal);
#else
      Assert.AreEqual("r--r--r--", Value(picture, "Rechte"));
#endif
      Assert.AreEqual(name, Value(picture, "Name"));
      Assert.AreEqual(folder.Path, Value(picture, "Ort"));
      Assert.AreEqual("30 × 20", Value(picture, "Maße"));
      Assert.AreEqual("schreibgeschützt, versteckt", Value(picture, "Merkmale"));
      StringAssert.EndsWith(" Bytes", Value(picture, "Größe"));
      Assert.That(Value(picture, "Art"), Is.Not.Null.And.Not.Empty);

      var sound = Wait(Previews.Properties(new Entry { Path = Write("ton.wav", Wav(65)) }));
      Assert.AreEqual("1:05", Value(sound, "Dauer"));
      StringAssert.StartsWith("508\u00a0KB (520.044 Bytes", Value(sound, "Größe"));

      L.English = true;
      var dir = Wait(Previews.Properties(new Entry { Path = folder.Path, IsFolder = true }));
      Assert.That(Value(dir, "Type"), Is.Not.Null.And.Not.Empty);
      Assert.IsNull(Value(dir, "Size"));
      Assert.AreEqual(Trouble.NotFound, Fails(Previews.Properties(new Entry { Path = folder["fehlt"] })));
    }

    [Test] public void Knows_what_runs_code() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      const string inside = "C:\\b.txt\\", root = "C:\\", program = "C:\\b.exe\\";
      // Windows leaves dots and spaces at the end out.
      var odd = new[] { "a.exe.", "a.exe. ." };
#else
      const string inside = "/b.txt/", root = "/", program = "/b.exe/";
      var odd = new[] { "a.desktop", "a.run", "a.AppImage" };
#endif
      foreach (var name in new[] { "a.exe", "a.EXE", "a.txt.bat", "x.lnk", "x.ps1", "x.iso", "x.url", "x.reg", "x.vhdx", "x.gadget", "x.ahk", "x.rb", "x.lua", "x.WSB", "x.docm", "x.xlsm", "x.xlsb", "x.iqy", "x.vsto", "x.mjs", "x.sln", "x.sh", "x.jar" }.Concat(odd)) Assert.IsTrue(Previews.IsRisky(inside + name), name);
      foreach (var name in new[] { "a.txt", "exe", "a.png", "a.pdf", "a.mp4", "a.docx", "a.xlsx", "a.pptx", "a.odt", "a.cs", "a.json", "a.html", "a.exe.txt", "LIESMICH" }) Assert.IsFalse(Previews.IsRisky(program + name), name);
      Assert.IsFalse(Previews.IsRisky(root));
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      // Here the name need not say it.
      var elf = Write("binfile", new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F', 0, 0, 0, 0 });
      var script = Write("skript", Encoding.ASCII.GetBytes("#!/bin/sh\necho hi\n"));
      var text = Write("safe.txt", Encoding.ASCII.GetBytes("hello\n"));
      Assert.AreEqual((true, true, false), (Previews.IsRisky(elf), Previews.IsRisky(script), Previews.IsRisky(text)));
      Linux.CreateSymlink(folder["harmlos.txt"], elf);
      Assert.IsTrue(Previews.IsRisky(folder["harmlos.txt"]), "a link to a program");
      Linux.CreateSymlink(folder["harmlos.png"], Write("start.desktop", Encoding.ASCII.GetBytes("[Desktop Entry]\nName=X\n")));
      Assert.IsTrue(Previews.IsRisky(folder["harmlos.png"]), "a link to something with another ending");
      Linux.CreateSymlink(folder["nirgends.txt"], folder["fehlt"]);
      Assert.IsFalse(Previews.IsRisky(folder["nirgends.txt"]));
      Linux.SetMode(text, 0);
      Assert.IsTrue(Previews.IsRisky(text), "nobody can tell");
      Linux.SetMode(text, 0x1A4 /* 0644 */);
      Linux.CreateSymlink(folder["brav.txt"], text);
      Assert.AreEqual((false, false, true), (Previews.IsRisky(folder["brav.txt"]), Wait(Previews.IsRiskyAsync(folder["brav.txt"])), Wait(Previews.IsRiskyAsync(folder["harmlos.png"]))));
      Linux.SetMode(text, 0x1ED /* 0755 */);
      Assert.IsTrue(Previews.IsRisky(text), "may be run");
#endif
    }

    [Test] public void Only_notes_what_would_be_opened_when_asked_to() {
      var log = folder["geöffnet.log"];
      var path = Write("öffne mich.txt", new byte[] { 65 });
      var before = Environment.GetEnvironmentVariable("NEUROGRID_OPEN");
      try {
        Environment.SetEnvironmentVariable("NEUROGRID_OPEN", log);
        Assert.IsTrue(Previews.Open(path).Wait(10000));
        Assert.AreEqual(path + "\n", File.ReadAllText(log));
        Assert.AreEqual(Trouble.NotFound, Fails(Previews.Open(folder["fehlt.txt"])));
      } finally {
        Environment.SetEnvironmentVariable("NEUROGRID_OPEN", before);
      }
    }

    [Test] public void Tells_why_there_is_no_preview() {
      Assert.AreEqual("", Previews.Problem(new Entry { Size = 5 }));
      Assert.AreEqual("", Previews.Problem(new Entry { IsFolder = true, Size = 0 }));
      foreach (var entry in new[] { new Entry { OnlineOnly = true, Size = 5 }, new Entry { IsLink = true }, new Entry { Size = 0 } }) Assert.AreNotEqual("", Previews.Problem(entry));
    }
  }
}
