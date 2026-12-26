using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace NeuroGrid.Core {
  /// <summary>
  /// Which shelf a file belongs on. Groups have keys that are the same in all languages; Title turns them into words.
  /// Letters: A to Z, then "0–9", "#" for special characters, then all letters that have no place in A to Z, such as Greek ones.
  /// </summary>
  public static class Grouping {
    public const string Digits = "0–9", Symbols = "#";
    /// <summary>All Chinese characters together. Each on its own would give almost every file its own shelf.</summary>
    public const string Ideographs = "漢字";

    /// <summary>Letters that Unicode does not take apart into one from A to Z and an accent, and where dictionaries put them.</summary>
    private static readonly Dictionary<char, char> relatives = Pairs("ÆA ŒO ØO ÐD ĐD ÞT ŁL ĦH ŦT ŊN ƏE ĸK ıI ßS ẞS ſS ƁB ƇC ƉD ƊD ƑF ƓG ƘK ƝN ƤP ƬT ƲV ƳY ƵZ ȺA ȻC ȽL ȾT ɃB ɆE ɈJ ɌR ɎY ǝE ƎE ƐE ƟO ƆO ﬀF ﬁF ﬂF ﬃF ﬄF ﬅS ﬆS");
    /// <summary>The Korean first sounds as they are written on their own.</summary>
    private const string Korean = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";
    private static readonly string[] latin = Array.ConvertAll("ABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray(), c => c.ToString());

    /// <summary>The key of a file for a view. `now` in UTC.</summary>
    public static string KeyOf(Entry entry, GroupBy group, DateTime now) => group switch {
      GroupBy.Letter => Letter(entry.Name),
      GroupBy.Type => Kinds.Of(entry).ToString(),
      GroupBy.Age => AgeOf(entry.Modified, now).ToString(),
      _ => "",
    };

    /// <summary>The letter a name is filed under: "Ärger" and "agenda" under "A", "7 Zwerge" under "0–9", ".git" under "#".</summary>
    public static string Letter(string name) {
      if (string.IsNullOrEmpty(name)) return Symbols;
      var c = name[0];
      if (c < 128) return c >= 'a' && c <= 'z' ? latin[c - 'a'] : c >= 'A' && c <= 'Z' ? latin[c - 'A'] : c >= '0' && c <= '9' ? Digits : Symbols;
      if (char.IsSurrogate(c)) return Rare(name);
      switch (CharUnicodeInfo.GetUnicodeCategory(c)) {
        case UnicodeCategory.DecimalDigitNumber: case UnicodeCategory.OtherNumber: return Digits;
        case UnicodeCategory.UppercaseLetter: case UnicodeCategory.LowercaseLetter: case UnicodeCategory.TitlecaseLetter:
        case UnicodeCategory.ModifierLetter: case UnicodeCategory.OtherLetter: case UnicodeCategory.LetterNumber: break;
        default: return Symbols;
      }
      if (c >= '가' && c <= '힣') return Korean[(c - '가') / 588].ToString();
      if (IsIdeograph(c)) return Ideographs;
      if (!relatives.TryGetValue(c, out var letter)) {
        // Takes ä apart into a and two dots. Accents that belong to other scripts go the same way.
        var plain = c.ToString().Normalize(NormalizationForm.FormKD);
        letter = char.ToUpperInvariant(plain[0]);
        if (letter >= 128 && relatives.TryGetValue(letter, out var relative)) letter = relative;
      }
      return letter >= 'A' && letter <= 'Z' ? latin[letter - 'A'] : letter >= '0' && letter <= '9' ? Digits : letter.ToString();
    }

    /// <summary>Characters outside the first 65536: emoji, rare Chinese characters, ancient scripts.</summary>
    private static string Rare(string name) {
      // Windows allows halves of characters in names.
      if (name.Length < 2 || !char.IsSurrogatePair(name[0], name[1])) return Symbols;
      var code = char.ConvertToUtf32(name[0], name[1]);
      if (code >= 0x20000 && code < 0x40000) return Ideographs;
      var category = CharUnicodeInfo.GetUnicodeCategory(name, 0);
      return category <= UnicodeCategory.OtherLetter ? name.Substring(0, 2) : category == UnicodeCategory.DecimalDigitNumber ? Digits : Symbols;
    }

    private static bool IsIdeograph(char c) => c >= '㐀' && c <= '䶿' || c >= '一' && c <= '鿿' || c >= '豈' && c <= '\ufaff';

    /// <summary>The order of letters on the shelves.</summary>
    public static int CompareKeys(string a, string b) {
      var order = Rank(a) - Rank(b);
      return order != 0 ? order : string.CompareOrdinal(a, b);
    }

    private static int Rank(string letter) => letter == Digits ? 1 : letter == Symbols ? 2 : letter == Ideographs ? 4 : letter.Length == 1 && letter[0] < 128 ? 0 : 3;

    /// <summary>The order of groups. It does not depend on the direction of the sorting.</summary>
    public static int Compare(GroupBy group, string a, string b) => group switch {
      GroupBy.Letter => CompareKeys(a, b),
      GroupBy.Type => Kind(a) - Kind(b),
      GroupBy.Age => (int)Age(a) - (int)Age(b),
      _ => 0,
    };

    /// <summary>A group for people, in the current language.</summary>
    public static string Title(GroupBy group, string key) => group switch {
      GroupBy.Letter => key,
      GroupBy.Type => Kinds.Title(Kind(key)),
      GroupBy.Age => Title(Age(key)),
      _ => L.T("Dateien", "Files"),
    };

    /// <summary>`modified` and `now` in UTC. Days begin at midnight where the user is. Without a date, a file counts as old.</summary>
    public static AgeGroup AgeOf(DateTime modified, DateTime now) {
      if (modified == default) return AgeGroup.Older;
      var days = (now.ToLocalTime().Date - modified.ToLocalTime().Date).TotalDays;
      return days < 1 ? AgeGroup.Today : days < 7 ? AgeGroup.Week : days < 31 ? AgeGroup.Month : days < 365 ? AgeGroup.Year : AgeGroup.Older;
    }

    private static string Title(AgeGroup age) => age switch {
      AgeGroup.Today => L.T("Heute", "Today"),
      AgeGroup.Week => L.T("Letzte 7 Tage", "Last 7 days"),
      AgeGroup.Month => L.T("Letzter Monat", "Last month"),
      AgeGroup.Year => L.T("Letztes Jahr", "Last year"),
      _ => L.T("Älter", "Older"),
    };

    private static FileKind Kind(string key) => Enum.TryParse<FileKind>(key, out var kind) ? kind : FileKind.Other;
    private static AgeGroup Age(string key) => Enum.TryParse<AgeGroup>(key, out var age) ? age : AgeGroup.Older;

    private static Dictionary<char, char> Pairs(string text) {
      var pairs = new Dictionary<char, char>();
      foreach (var pair in text.Split(' ')) {
        pairs[pair[0]] = pair[1];
        var lower = char.ToLowerInvariant(pair[0]);
        if (!pairs.ContainsKey(lower)) pairs[lower] = pair[1];
      }
      return pairs;
    }
  }

  public enum AgeGroup { Today, Week, Month, Year, Older }
}
