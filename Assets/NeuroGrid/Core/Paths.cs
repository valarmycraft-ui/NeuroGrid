using System;
using System.Collections.Generic;
using System.Text;

namespace NeuroGrid.Core {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
  /// <summary>
  /// Absolute paths on drives ("C:\", "C:\a\b") and network shares ("\\server\share", "\\server\share\a").
  /// Everything except Normalize expects paths that are already normal, as all parts of NeuroGrid.Core return them.
  /// </summary>
  public static class Paths {
    public const char Sep = '\\';
    public const string SepText = "\\";
    const int MaxLength = 32000;

    /// <summary>
    /// How Windows tells names apart. Use it wherever paths or names are keys. In a folder made for Linux, "a" and "A" can still be two files:
    /// whoever changes files must not take them for one.
    /// </summary>
    public static readonly StringComparer Comparer = new LikeWindows();

    /// <summary>The same for the folder, but the last name has to be spelled alike. For things that come from reading folders, where every name is as it is on the drive.</summary>
    public static readonly StringComparer Precise = new LikeWindows { isPrecise = true };

    /// <summary>With the capital letters of Windows. .NET has others: it takes "5 µm" with the sign for micro and with the Greek letter for the same name, but both can be in one folder.</summary>
    sealed class LikeWindows : StringComparer {
      static readonly char[] capitals = Capitals();
      public bool isPrecise;

      static char[] Capitals() {
        var all = new char[char.MaxValue + 1];
        for (var c = 0; c < all.Length; c++) all[c] = (char)Win32.RtlUpcaseUnicodeChar((ushort)c);
        return all;
      }

      public static bool Starts(string text, string with) {
        if (text.Length < with.Length) return false;
        for (var i = 0; i < with.Length; i++) if (text[i] != with[i] && capitals[text[i]] != capitals[with[i]]) return false;
        return true;
      }

      public override bool Equals(string a, string b) => ReferenceEquals(a, b) || a != null && b != null && a.Length == b.Length && Starts(a, b) && (!isPrecise || Last(a, b));

      static bool Last(string a, string b) {
        var start = Math.Max(0, a.LastIndexOf('\\'));
        return string.CompareOrdinal(a, start, b, start, a.Length) == 0;
      }

      public override int GetHashCode(string text) {
        var hash = 5381;
        foreach (var c in text) hash = unchecked(hash * 33 ^ capitals[c]);
        return hash;
      }

      public override int Compare(string a, string b) {
        if (a == null || b == null) return a == b ? 0 : a == null ? -1 : 1;
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++) if (capitals[a[i]] != capitals[b[i]]) return capitals[a[i]] - capitals[b[i]];
        return a.Length != b.Length ? a.Length - b.Length : isPrecise && !Last(a, b) ? string.CompareOrdinal(a, b) : 0;
      }
    }

    /// <summary>Brings a path into its normal form. Refuses relative and device paths, streams and wildcards with FileTrouble.Invalid.</summary>
    public static string Normalize(string path) {
      if (string.IsNullOrEmpty(path) || path.Length > MaxLength) throw Bad();
      path = path.Replace('/', '\\');
      string root;
      int start;
      if (path.Length >= 3 && IsLetter(path[0]) && path[1] == ':' && path[2] == '\\') {
        root = char.ToUpperInvariant(path[0]) + ":\\";
        start = 3;
      } else if (path.StartsWith("\\\\", StringComparison.Ordinal)) {
        var server = path.IndexOf('\\', 2);
        if (server < 0) throw Bad();
        var end = path.IndexOf('\\', server + 1);
        if (end < 0) end = path.Length;
        var names = new[] { path.Substring(2, server - 2), path.Substring(server + 1, end - server - 1) };
        foreach (var name in names) if (name.Length == 0 || name == "." || name == ".." || name == "?" || HasBad(name)) throw Bad();
        root = "\\\\" + names[0] + "\\" + names[1];
        start = end;
      } else {
        throw Bad();
      }

      var parts = new List<string>();
      foreach (var part in path.Substring(start).Split('\\')) {
        if (part.Length == 0 || part == ".") continue;
        if (part == "..") {
          if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
          continue;
        }
        if (HasBad(part)) throw Bad();
        // Names that end with a dot or space stay as they are: Windows would quietly mean another file.
        parts.Add(part);
      }
      if (parts.Count == 0) return root;
      var text = new StringBuilder(root);
      if (root[root.Length - 1] == '\\') text.Length--;
      foreach (var part in parts) text.Append('\\').Append(part);
      return text.ToString();
    }

    /// <summary>"C:\" or "\\server\share".</summary>
    public static string RootOf(string path) {
      if (path[0] != '\\') return path.Substring(0, 3);
      var end = path.IndexOf('\\', path.IndexOf('\\', 2) + 1);
      return end < 0 ? path : path.Substring(0, end);
    }

    public static bool IsRoot(string path) => path[0] == '\\' ? path.IndexOf('\\', path.IndexOf('\\', 2) + 1) < 0 : path.Length <= 3;

    /// <summary>The folder above, or null for a root.</summary>
    public static string Parent(string path) {
      if (IsRoot(path)) return null;
      var end = path.LastIndexOf('\\');
      return path.Substring(0, end == 2 && path[1] == ':' ? 3 : end);
    }

    /// <summary>The last part. "C:" and "\\server\share" for roots.</summary>
    public static string Name(string path) {
      if (IsRoot(path)) return path.TrimEnd('\\');
      return path.Substring(path.LastIndexOf('\\') + 1);
    }

    public static string Join(string folder, string name) => folder[folder.Length - 1] == '\\' ? folder + name : folder + "\\" + name;

    public static bool Same(string a, string b) => Comparer.Equals(a, b);

    /// <summary>Whether something lies below a folder, at any depth. A folder does not lie inside itself.</summary>
    public static bool IsInside(string path, string folder) {
      if (path == null || string.IsNullOrEmpty(folder)) return false;
      var length = folder[folder.Length - 1] == '\\' ? folder.Length - 1 : folder.Length;
      return path.Length > length + 1 && path[length] == '\\' && LikeWindows.Starts(path, folder);
    }

    /// <summary>The form for functions of Windows. It allows long paths and takes every name literally.</summary>
    public static string Raw(string path) {
      var raw = path[0] == '\\' ? "\\\\?\\UNC" + path.Substring(1) : "\\\\?\\" + path;
      return raw[raw.Length - 1] != '\\' && IsRoot(path) ? raw + "\\" : raw;
    }

    /// <summary>
    /// The order of names as in the Explorer: numbers by value, ä next to a, upper and lower case alike. Never 0 for different names.
    /// </summary>
    public static unsafe int Compare(string a, string b) {
      if (ReferenceEquals(a, b)) return 0;
      if (a == null || b == null) return a == null ? -1 : 1;
      int order;
      fixed (char* locale = "de-DE", one = a, two = b) {
        order = Win32.CompareStringEx(locale, Win32.NaturalOrder, one, a.Length > 0 ? a.Length : -1, two, b.Length > 0 ? b.Length : -1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) - 2;
      }
      return order != 0 && order != -2 ? order : string.CompareOrdinal(a, b);
    }

    static bool IsLetter(char c) => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z';

    static bool HasBad(string name) {
      foreach (var c in name) if (c < ' ' || c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|') return true;
      return false;
    }

    static FileTrouble Bad() => new FileTrouble(Trouble.Invalid, L.T("Dieser Pfad ist ungültig", "This path is not valid"));
  }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
  /// <summary>
  /// Absolute POSIX paths on Linux ("/", "/home/user", "/run/media/user/drive").
  /// Case-sensitive; backslash, colon and newline are valid characters in filenames and are never rewritten.
  /// </summary>
  public static class Paths {
    public const char Sep = '/';
    public const string SepText = "/";

    public static readonly StringComparer Comparer = StringComparer.Ordinal;
    public static readonly StringComparer Precise = StringComparer.Ordinal;

    /// <summary>Brings a Linux path into normal form. Only '/' and '\0' have special meaning.</summary>
    public static string Normalize(string path) {
      if (string.IsNullOrEmpty(path) || path[0] != '/') throw Bad();
      if (path.IndexOf('\0') >= 0) throw Bad();
      var parts = new List<string>();
      var start = 1;
      while (start <= path.Length) {
        var slash = path.IndexOf('/', start);
        if (slash < 0) slash = path.Length;
        if (slash > start) {
          var part = path.Substring(start, slash - start);
          if (part == "..") {
            if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
          } else if (part != ".") {
            parts.Add(part);
          }
        }
        if (slash == path.Length) break;
        start = slash + 1;
      }
      if (parts.Count == 0) return "/";
      var sb = new StringBuilder(path.Length);
      foreach (var part in parts) sb.Append('/').Append(part);
      return sb.ToString();
    }

    /// <summary>
    /// What someone typed or pasted as a path, not normal yet. Null if it is none. A path that begins with '/' stays as it is, as spaces and quotes at its end can belong to the name.
    /// </summary>
    public static string Typed(string text) {
      if (text.StartsWith("/", StringComparison.Ordinal)) return text;
      text = text.Trim();
      if (text.Length > 1 && text[0] == '"' && text[text.Length - 1] == '"') text = text.Substring(1, text.Length - 2);
      if (text.StartsWith("/", StringComparison.Ordinal)) return text;
      if (text != "~" && !text.StartsWith("~/", StringComparison.Ordinal)) return null;
      var home = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      return home.TrimEnd('/') + "/" + text.Substring(Math.Min(2, text.Length));
    }

    /// <summary>Deepest displayed Matrix Hub gate containing path. Uses cached mount table and never hits disk.</summary>
    public static string RootOf(string path) => Linux.RootOfCached(path);

    /// <summary>True for "/" and every displayed Matrix Hub gate.</summary>
    public static bool IsRoot(string path) => Linux.IsGateCached(path);

    /// <summary>The folder above, or null for a gate/root.</summary>
    public static string Parent(string path) {
      if (string.IsNullOrEmpty(path) || IsRoot(path)) return null;
      var end = path.LastIndexOf('/');
      if (end <= 0) return "/";
      return path.Substring(0, end);
    }

    /// <summary>The last component. "/" for the filesystem root.</summary>
    public static string Name(string path) {
      if (string.IsNullOrEmpty(path) || path == "/") return "/";
      var end = path.LastIndexOf('/');
      return end < 0 ? path : path.Substring(end + 1);
    }

    public static string Join(string folder, string name) {
      if (string.IsNullOrEmpty(folder) || folder == "/") return "/" + name;
      return folder[folder.Length - 1] == '/' ? folder + name : folder + "/" + name;
    }

    public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);

    /// <summary>Whether something lies strictly below a folder at any depth.</summary>
    public static bool IsInside(string path, string folder) {
      if (path == null || string.IsNullOrEmpty(folder)) return false;
      if (folder == "/") return path.Length > 1 && path[0] == '/';
      var len = folder[folder.Length - 1] == '/' ? folder.Length - 1 : folder.Length;
      return path.Length > len + 1 && path[len] == '/' && string.CompareOrdinal(path, 0, folder, 0, len) == 0;
    }

    /// <summary>Linux needs no \\?\ prefix.</summary>
    public static string Raw(string path) => path;

    /// <summary>Trims trailing separator while keeping "/" intact for the root.</summary>
    public static string TrimRoot(string path) => string.IsNullOrEmpty(path) || path == "/" ? path : path.TrimEnd('/');

    /// <summary>Natural order: numbers by value, ä next to a, case-insensitive primary, never 0 for different names.</summary>
    public static int Compare(string a, string b) {
      if (ReferenceEquals(a, b)) return 0;
      if (a == null || b == null) return a == null ? -1 : 1;
      int ia = 0, ib = 0;
      while (ia < a.Length && ib < b.Length) {
        if (IsAsciiDigit(a[ia]) && IsAsciiDigit(b[ib])) {
          var startA = ia;
          var startB = ib;
          while (ia < a.Length && a[ia] == '0') ia++;
          while (ib < b.Length && b[ib] == '0') ib++;
          int digA = ia, digB = ib;
          while (ia < a.Length && IsAsciiDigit(a[ia])) ia++;
          while (ib < b.Length && IsAsciiDigit(b[ib])) ib++;
          int lenA = ia - digA, lenB = ib - digB;
          if (lenA != lenB) return lenA - lenB;
          for (var k = 0; k < lenA; k++) {
            var diff = a[digA + k] - b[digB + k];
            if (diff != 0) return diff;
          }
          // Same numeric value: fewer leading zeros comes first (stable tie-breaker later).
          var zDiff = (digA - startA) - (digB - startB);
          if (zDiff != 0) continue;
          continue;
        }
        var ca = FoldChar(a[ia]);
        var cb = FoldChar(b[ib]);
        var ra = CharRank(ca);
        var rb = CharRank(cb);
        if (ra != rb) return ra - rb;
        if (ca != cb) return ca - cb;
        ia++;
        ib++;
      }
      if (ia != a.Length || ib != b.Length) return (a.Length - ia) - (b.Length - ib);
      return string.CompareOrdinal(a, b);
    }

    static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';

    /// <summary>Explorer-style ordering: punctuation/symbols before digits before letters.</summary>
    static int CharRank(char c) => IsAsciiDigit(c) ? 1 : char.IsLetter(c) ? 2 : 0;

    static char FoldChar(char c) {
      if (c >= 'A' && c <= 'Z') return (char)(c + 32);
      return c switch {
        'ä' or 'Ä' or 'à' or 'À' or 'á' or 'Á' or 'â' or 'Â' or 'ã' or 'Ã' or 'å' or 'Å' => 'a',
        'ö' or 'Ö' or 'ò' or 'Ò' or 'ó' or 'Ó' or 'ô' or 'Ô' or 'õ' or 'Õ' or 'ø' or 'Ø' => 'o',
        'ü' or 'Ü' or 'ù' or 'Ù' or 'ú' or 'Ú' or 'û' or 'Û' => 'u',
        'ë' or 'Ë' or 'è' or 'È' or 'é' or 'É' or 'ê' or 'Ê' => 'e',
        'ï' or 'Ï' or 'ì' or 'Ì' or 'í' or 'Í' or 'î' or 'Î' => 'i',
        'ß' or 'ẞ' => 's',
        'ç' or 'Ç' => 'c',
        'ñ' or 'Ñ' => 'n',
        'ÿ' or 'Ÿ' or 'ý' or 'Ý' => 'y',
        _ => char.ToLowerInvariant(c),
      };
    }

    static FileTrouble Bad() => new FileTrouble(Trouble.Invalid, L.T("Dieser Pfad ist ungültig", "This path is not valid"));
  }
#endif
}
