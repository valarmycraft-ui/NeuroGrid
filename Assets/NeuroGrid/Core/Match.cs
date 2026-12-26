using System;
using System.Collections.Generic;
using System.Text;

namespace NeuroGrid.Core {
  /// <summary>Turns what someone typed into a test for names.</summary>
  public static class Match {
    /// <summary>All words have to occur, in any order. Words with * or ? have to match the whole name, as in *.pdf. An empty query fits everything.</summary>
    public static Func<string, bool> Matcher(string query) => new NameTest(query).Fits;
  }

  /// <summary>The same test, also for characters that are not a string yet. Can be used by several threads.</summary>
  sealed class NameTest {
    readonly List<string> patterns = new List<string>(), plain = new List<string>();
    readonly bool ascii = true;

    public NameTest(string query) {
      foreach (var word in Fold(query ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries)) {
        (word.IndexOfAny(new[] { '*', '?' }) >= 0 ? patterns : plain).Add(word);
        foreach (var c in word) ascii &= c < 128;
      }
    }

    public bool Fits(string name) => Fits(name.AsSpan());

    public bool Fits(ReadOnlySpan<char> name) {
      if (plain.Count == 0 && patterns.Count == 0) return true;
      Span<char> room = stackalloc char[256];
      ReadOnlySpan<char> folded = room;
      if (name.Length <= room.Length && ToLower(name, room)) {
        // Most names are plain. Millions of them need not become garbage.
        if (!ascii) return false;
        folded = folded.Slice(0, name.Length);
      } else {
        folded = Fold(name.ToString()).AsSpan();
      }
      foreach (var word in plain) if (folded.IndexOf(word.AsSpan(), StringComparison.Ordinal) < 0) return false;
      foreach (var pattern in patterns) if (!Fits(folded, pattern)) return false;
      return true;
    }

    static bool ToLower(ReadOnlySpan<char> name, Span<char> lower) {
      for (var i = 0; i < name.Length; i++) {
        var c = name[i];
        if (c >= 128) return false;
        lower[i] = c >= 'A' && c <= 'Z' ? (char)(c | 32) : c;
      }
      return true;
    }

    static string Fold(string text) {
      text = text.ToLowerInvariant();
      try {
        return text.Normalize(NormalizationForm.FormC);
      } catch (ArgumentException) {
        // Windows allows names that are not valid Unicode.
        return text;
      }
    }

    /// <summary>
    /// Whether a whole name fits a pattern. Remembers only the last star, because trying every combination,
    /// as a regular expression does, can take forever with several of them.
    /// </summary>
    static bool Fits(ReadOnlySpan<char> name, string pattern) {
      int n = 0, p = 0, star = -1, starEnd = 0;
      while (n < name.Length) {
        if (p < pattern.Length && pattern[p] == '*') {
          star = p++;
          starEnd = n;
        } else if (p < pattern.Length && (pattern[p] == '?' || pattern[p] == name[n])) {
          p++;
          n++;
        } else if (star >= 0) {
          // Let the last star swallow one more character and try again from there.
          p = star + 1;
          n = ++starEnd;
        } else {
          return false;
        }
      }
      while (p < pattern.Length && pattern[p] == '*') p++;
      return p == pattern.Length;
    }
  }
}
