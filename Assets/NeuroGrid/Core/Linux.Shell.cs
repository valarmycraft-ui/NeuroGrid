#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace NeuroGrid.Core {
  static unsafe partial class Linux {
    /// <summary>Creates a ProcessStartInfo with no shell and a clean environment stripped of AppImage variables.</summary>
    public static ProcessStartInfo CleanStartInfo(string program, params string[] args) {
      var info = new ProcessStartInfo {
        FileName = program,
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
      };
      // Mono on Linux re-parses ProcessStartInfo.Arguments via POSIX shell-like rules and mangles quotes/backslashes
      // when using ArgumentList. Single-quoting every argument preserves spaces, quotes, backslashes, $, newlines verbatim.
      info.Arguments = JoinArgs(args);
      CleanEnvironment(info);
      return info;
    }

    public static string QuoteArg(string arg) {
      if (arg == null) return "''";
      return "'" + arg.Replace("'", "'\\''") + "'";
    }

    public static string JoinArgs(params string[] args) {
      if (args == null || args.Length == 0) return "";
      var sb = new StringBuilder();
      for (var i = 0; i < args.Length; i++) {
        if (i > 0) sb.Append(' ');
        sb.Append(QuoteArg(args[i]));
      }
      return sb.ToString();
    }

    public static void CleanEnvironment(ProcessStartInfo info) {
      var env = info.Environment;
      var inAppImage = env.ContainsKey("NEUROGRID_APPIMAGE_ENV") || env.ContainsKey("APPIMAGE") || env.ContainsKey("APPDIR");
      if (!inAppImage) return;
      var hasOrigLd = env.TryGetValue("NEUROGRID_ORIG_LD_LIBRARY_PATH", out var origLd);
      foreach (var key in new[] { "APPIMAGE", "APPDIR", "OWD", "ARGV0", "APPIMAGE_EXTRACT_AND_RUN", "NEUROGRID_APPIMAGE_ENV", "NEUROGRID_ORIG_LD_LIBRARY_PATH" }) {
        env.Remove(key);
      }
      if (hasOrigLd) env["LD_LIBRARY_PATH"] = origLd;
      else env.Remove("LD_LIBRARY_PATH");
      // AppRun sets this only for NeuroGrid, and only if the user has not.
      if (env.Remove("NEUROGRID_SET_NV_SYNC")) env.Remove("__NV_DISABLE_EXPLICIT_SYNC");
    }

    /// <summary>Opens a file with its default Linux application via xdg-open (no shell, clean env).</summary>
    public static int Execute(string path) {
      if (string.IsNullOrEmpty(path) || path[0] != '/') return EINVAL;
      if (HasRawBytes(path)) return EINVAL;
      var xdg = FindTool("xdg-open");
      if (xdg == null) return ENOENT;
      try {
        var info = CleanStartInfo(xdg, path);
        info.RedirectStandardOutput = false;
        info.RedirectStandardError = false;
        info.RedirectStandardInput = false;
        using var process = Process.Start(info);
        if (process == null) return EIO;
        // Wait only briefly to catch immediate launch failures (e.g. no handler).
        if (process.WaitForExit(300)) {
          return process.ExitCode == 0 ? 0 : process.ExitCode == 3 ? ENOENT : EIO;
        }
        return 0;
      } catch (Exception) {
        return EIO;
      }
    }

    /// <summary>Reads the first `length` bytes of a regular file without following symlinks or blocking on FIFOs.</summary>
    public static byte[] ReadStart(string path, int length) {
      var facts = Look(path);
      if (facts.IsSpecial) throw new Fail(Trouble.Invalid, () => L.T("Gerätedateien, Pipes und Sockets lassen sich nicht lesen", "Device files, pipes and sockets cannot be read"));
      var bytes = ToBytesZ(path);
      int fd;
      fixed (byte* p = bytes) fd = openat(AT_FDCWD, p, O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC, 0);
      if (fd < 0) throw FailRead(Errno);
      try {
        Statx stx;
        var empty = new byte[] { 0 };
        fixed (byte* e = empty) if (statx(fd, e, AT_EMPTY_PATH, STATX_TYPE, &stx) != 0) throw FailRead(Errno);
        if ((stx.Mode & S_IFMT) != S_IFREG) throw new Fail(Trouble.Invalid, () => L.T("Keine reguläre Datei", "Not a regular file"));

        var result = new byte[length];
        var done = 0;
        fixed (byte* b = result) {
          while (done < length) {
            var n = pread(fd, b + done, (nuint)(length - done), done);
            if (n < 0) {
              if (Errno == EINTR) continue;
              throw FailRead(Errno);
            }
            if (n == 0) break;
            done += (int)n;
          }
        }
        Array.Resize(ref result, done);
        return result;
      } finally {
        close(fd);
      }
    }

    /// <summary>Checks whether opening a file may execute code on Linux. Respects FAT/exFAT/NTFS where all files often have +x.</summary>
    public static bool IsRiskyFile(string path) {
      try {
        var facts = Look(path);
        if (facts.IsLink) {
          // What it leads to is opened, so its name counts as well. Links that lead nowhere stay as they are.
          var real = RealPath(path);
          return real != path && Previews.IsRisky(real);
        }
        if (facts.IsFolder || !facts.IsRegular) return false;
        var mount = MountOf(path, false);
        var fakeExec = mount != null && (mount.IsFatLike || mount.IsNtfs);
        if (!fakeExec && (facts.Mode & (S_IXUSR | S_IXGRP | S_IXOTH)) != 0) return true;
        // Check ELF magic or shebang (#!) especially on FAT/exFAT/NTFS.
        if (facts.Size >= 2) {
          var head = ReadStart(path, 4);
          if (head.Length >= 4 && head[0] == 0x7F && head[1] == (byte)'E' && head[2] == (byte)'L' && head[3] == (byte)'F') return true;
          if (head.Length >= 2 && head[0] == (byte)'#' && head[1] == (byte)'!') return true;
        }
      } catch (Fail fail) when (fail.Kind == Trouble.NotFound || fail.Code == ENOTDIR) {
        // There is nothing to open.
      } catch (Exception error) when (error is Fail || error is FileTrouble) {
        // It is there, but does not show what it is. Better ask once too often.
        return true;
      }
      return false;
    }

    // --- External preview tools (ffmpeg, ffprobe, pdftoppm, xdg-open) ---

    public static string FindTool(string name) {
      var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "/usr/local/bin:/usr/bin:/bin";
      foreach (var dir in pathEnv.Split(':')) {
        if (string.IsNullOrEmpty(dir)) continue;
        var candidate = Path.Combine(dir, name);
        if (File.Exists(candidate)) return candidate;
      }
      foreach (var dir in new[] { "/usr/bin", "/usr/local/bin", "/bin" }) {
        var candidate = Path.Combine(dir, name);
        if (File.Exists(candidate)) return candidate;
      }
      return null;
    }

    public static bool HasTool(string name) => FindTool(name) != null;

    /// <summary>Runs an external tool without shell, with strict timeout and cancellation.</summary>
    public static (int ExitCode, byte[] Stdout, string Stderr) RunTool(string toolName, string[] args, int timeoutMs, CancellationToken stop) {
      var tool = FindTool(toolName);
      if (tool == null) return (-1, null, $"missing:{toolName}");
      var info = CleanStartInfo(tool, args);
      using var process = Process.Start(info);
      if (process == null) return (-1, null, "failed to start");

      byte[] output = null;
      string errText = "";
      // Whoever reads them closes them. Disposing the process would leave them open until the garbage collector comes by.
      var (fromOut, fromErr) = (process.StandardOutput, process.StandardError);
      var readOut = System.Threading.Tasks.Task.Run(() => {
        using var from = fromOut;
        using var ms = new MemoryStream();
        from.BaseStream.CopyTo(ms);
        output = ms.ToArray();
      });
      var readErr = System.Threading.Tasks.Task.Run(() => {
        using var from = fromErr;
        errText = from.ReadToEnd();
      });

      var watch = Stopwatch.StartNew();
      while (!process.HasExited) {
        if (stop.IsCancellationRequested || watch.ElapsedMilliseconds > timeoutMs) {
          try { process.Kill(); } catch { }
          throw stop.IsCancellationRequested ? new FileTrouble(Trouble.Cancelled, L.T("Abgebrochen", "Cancelled")) : new FileTrouble(Trouble.Unreachable, L.T("Antwortet nicht", "Does not answer"));
        }
        Thread.Sleep(15);
      }
      readOut.Wait(1000);
      readErr.Wait(1000);
      return (process.ExitCode, output, errText);
    }

    /// <summary>For all tools of one preview together, in milliseconds. A little less than Previews waits, so that the tool ends first and its type of file is not taken for one that hangs.</summary>
    internal static int PreviewPatience = 7000;

    /// <summary>Decodes an image, video frame, or PDF first page to raw RGBA pixels using ffmpeg/pdftoppm.</summary>
    public static byte[] RenderPreviewRgba(string path, FileKind kind, int maxPixels, out int width, out int height, CancellationToken stop) {
      width = height = 0;
      if (!CanRead(path)) return null;
      var watch = Stopwatch.StartNew();
      int Left() => Math.Max(1, PreviewPatience - (int)watch.ElapsedMilliseconds);
      string source = path;
      string tempPng = null;
      try {
        if (kind == FileKind.Pdf) {
          if (!HasTool("pdftoppm")) return null;
          var tempBase = Path.Combine(Path.GetTempPath(), "neurogrid-pdf-" + Guid.NewGuid().ToString("N"));
          tempPng = tempBase + ".png";
          var (pdfCode, _, _) = RunTool("pdftoppm", new[] { "-png", "-f", "1", "-l", "1", "-scale-to", maxPixels.ToString(), "-singlefile", path, tempBase }, Left(), stop);
          if (pdfCode != 0 || !File.Exists(tempPng)) return null;
          source = tempPng;
        }
        if (!HasTool("ffmpeg") || !HasTool("ffprobe")) return null;

        var (code, pngBytes, _) = RunTool("ffmpeg", ToolBasics.Concat(new[] { "-i", source, "-frames:v", "1", "-vf", ScaleFilter(maxPixels), "-f", "image2pipe", "-vcodec", "bmp", "pipe:1" }).ToArray(), Left(), stop);
        if (code != 0 || pngBytes == null || pngBytes.Length < 54) return null;
        return DecodeBmpToRgba(pngBytes, out width, out height);
      } finally {
        if (tempPng != null) {
          try { File.Delete(tempPng); } catch { }
        }
      }
    }

    /// <summary>
    /// Makes a picture smaller but never larger, and its pixels square. ffmpeg has to calculate this itself: it first turns what was taken on its side, as phones do,
    /// and only then knows width and height.
    /// </summary>
    static string ScaleFilter(int maxPixels) {
      var share = $"min(1\\,min({maxPixels}/(iw*sar)\\,{maxPixels}/ih))";
      return $"scale=w=max(1\\,round(iw*sar*{share})):h=max(1\\,round(ih*{share}))";
    }

    static byte[] DecodeBmpToRgba(byte[] bmp, out int width, out int height) {
      width = height = 0;
      if (bmp.Length < 54 || bmp[0] != (byte)'B' || bmp[1] != (byte)'M') return null;
      var offset = BitConverter.ToInt32(bmp, 10);
      var w = BitConverter.ToInt32(bmp, 18);
      var h = BitConverter.ToInt32(bmp, 22);
      var bpp = BitConverter.ToUInt16(bmp, 28);
      var compression = BitConverter.ToInt32(bmp, 30);
      if (offset < 54 || w < 1 || w > 8192 || h == int.MinValue || Math.Abs(h) < 1 || Math.Abs(h) > 8192 || (bpp != 24 && bpp != 32) || (compression != 0 && compression != 3)) return null;
      var topDown = h < 0;
      height = Math.Abs(h);
      width = w;
      var bytesPerPixel = bpp / 8;
      var stride = ((w * bytesPerPixel + 3) / 4) * 4;
      if ((long)offset + (long)stride * height > bmp.Length) return null;
      var rgba = new byte[width * height * 4];
      for (var y = 0; y < height; y++) {
        var srcY = topDown ? y : (height - 1 - y);
        var srcRow = offset + srcY * stride;
        var dstRow = y * width * 4;
        for (var x = 0; x < width; x++) {
          var si = srcRow + x * bytesPerPixel;
          var di = dstRow + x * 4;
          rgba[di] = bmp[si + 2];     // R
          rgba[di + 1] = bmp[si + 1]; // G
          rgba[di + 2] = bmp[si];     // B
          rgba[di + 3] = bytesPerPixel == 4 ? bmp[si + 3] : (byte)255;
        }
      }
      if (bytesPerPixel == 4) {
        var allZero = true;
        for (var i = 3; i < rgba.Length && allZero; i += 4) allZero = rgba[i] == 0;
        if (allZero) for (var i = 3; i < rgba.Length; i += 4) rgba[i] = 255;
      }
      return rgba;
    }

    /// <summary>Extracts media/document details using ffprobe without shell or network access.</summary>
    public static List<(string Name, string Value)> ProbeDetails(string path, FileKind kind, CancellationToken stop) {
      var list = new List<(string, string)>();
      if (kind != FileKind.Picture && kind != FileKind.Film && kind != FileKind.Sound) return list;
      try {
        var json = Probe(path, 6000, stop);
        if (json == null) return list;
        void Add(string name, string value) {
          if (!string.IsNullOrEmpty(value)) list.Add((name, value.Length > 300 ? value.Substring(0, 300) + " …" : value));
        }
        var streams = json["streams"] as JArray;
        if (streams != null) {
          foreach (var s in streams) {
            var type = (string)s["codec_type"];
            if (type == "video" && s["width"] != null && s["height"] != null) {
              var (width, height) = MediaInfo.Shown(s, false);
              Add(L.T("Maße", "Dimensions"), $"{width} × {height}");
              break;
            }
          }
        }
        var format = json["format"] as JObject;
        if (format != null) {
          if (double.TryParse((string)format["duration"], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var secs) && secs > 0) {
            Add(L.T("Dauer", "Length"), Format.Duration(TimeSpan.FromSeconds(secs)));
          }
          var tags = format["tags"] as JObject;
          if (tags != null) {
            string Tag(string key) => (string)(tags[key] ?? tags[key.ToUpperInvariant()] ?? tags[key.ToLowerInvariant()]);
            Add(L.T("Titel", "Title"), Tag("title"));
            Add(L.T("Interpret", "Artist"), Tag("artist"));
            Add(L.T("Album", "Album"), Tag("album"));
          }
        }
      } catch (FileTrouble trouble) when (trouble.Kind == Trouble.Cancelled) {
        throw;
      } catch { }
      return list;
    }

    public static string MissingPreviewToolHint(FileKind kind) {
      if (kind == FileKind.Pdf && !HasTool("pdftoppm")) {
        return L.T("Für PDF-Vorschauen fehlt pdftoppm (Paket poppler).", "pdftoppm (poppler package) is needed for PDF previews.");
      }
      if ((kind == FileKind.Film || kind == FileKind.Sound || kind == FileKind.Picture) && (!HasTool("ffmpeg") || !HasTool("ffprobe"))) {
        return L.T("Für diese Vorschau fehlen ffmpeg/ffprobe.", "ffmpeg/ffprobe are needed for this preview.");
      }
      return "";
    }

    public static string TypeName(Entry entry) {
      var own = Kinds.Name(entry);
      return own != "" ? own : L.T("Datei", "File");
    }

    /// <summary>Returns the Linux MIME type fallback description or basic POSIX facts string.</summary>
    public static string ModeString(ushort mode) {
      var chars = new char[9];
      chars[0] = (mode & 0x100) != 0 ? 'r' : '-';
      chars[1] = (mode & 0x080) != 0 ? 'w' : '-';
      chars[2] = (mode & 0x040) != 0 ? 'x' : '-';
      chars[3] = (mode & 0x020) != 0 ? 'r' : '-';
      chars[4] = (mode & 0x010) != 0 ? 'w' : '-';
      chars[5] = (mode & 0x008) != 0 ? 'x' : '-';
      chars[6] = (mode & 0x004) != 0 ? 'r' : '-';
      chars[7] = (mode & 0x002) != 0 ? 'w' : '-';
      chars[8] = (mode & 0x001) != 0 ? 'x' : '-';
      return new string(chars);
    }
  }
}
#endif
