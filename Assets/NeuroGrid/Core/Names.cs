using System;

namespace NeuroGrid.Core {
  public static class Names {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    /// <summary>Why Windows would not accept a name, for people to read, or "" if it does.</summary>
    public static string Problem(string name) {
      if (string.IsNullOrEmpty(name)) return L.T("Der Name fehlt", "The name is missing");
      foreach (var c in name) {
        if (c < ' ') return L.T("Steuerzeichen sind nicht erlaubt", "Control characters are not allowed");
        if ("<>:\"/\\|?*".IndexOf(c) >= 0) return L.T($"Das Zeichen {c} ist nicht erlaubt", $"The character {c} is not allowed");
      }
      // Windows would drop them without a word.
      if (name[name.Length - 1] == '.' || name[name.Length - 1] == ' ') return L.T("Am Ende darf kein Punkt oder Leerzeichen stehen", "A name cannot end with a dot or a space");
      if (IsReserved(name)) return L.T("Diesen Namen braucht Windows selbst", "Windows needs this name for itself");
      if (name.Length > 255) return L.T("Der Name ist zu lang", "The name is too long");
      return "";
    }

    /// <summary>Whether Windows takes it for a device, as in "NUL" or "com1.txt".</summary>
    public static bool IsReserved(string name) {
      var dot = name.IndexOf('.');
      var stem = (dot < 0 ? name : name.Substring(0, dot)).TrimEnd().ToLowerInvariant();
      switch (stem) {
        case "con": case "prn": case "aux": case "nul": case "conin$": case "conout$": return true;
      }
      return stem.Length == 4 && (stem.StartsWith("com", StringComparison.Ordinal) || stem.StartsWith("lpt", StringComparison.Ordinal)) && "0123456789¹²³".IndexOf(stem[3]) >= 0;
    }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>Under Linux only '/', '\0', '.' and '..' are forbidden, and names may be at most 255 bytes.</summary>
    public static string Problem(string name) {
      if (string.IsNullOrEmpty(name)) return L.T("Der Name fehlt", "The name is missing");
      if (name == "." || name == "..") return L.T("Dieser Name ist reserviert", "This name is reserved");
      if (name.IndexOf('/') >= 0) return L.T("Das Zeichen / ist nicht erlaubt", "The character / is not allowed");
      if (name.IndexOf('\0') >= 0) return L.T("Das Nullzeichen ist nicht erlaubt", "The null character is not allowed");
      if (Linux.HasRawBytes(name)) return L.T("Dieser Name enthält ungültige Bytes", "This name contains invalid bytes");
      if (Linux.ByteLength(name) > Linux.MaxNameBytes) return L.T("Der Name ist zu lang (höchstens 255 Bytes)", "The name is too long (at most 255 bytes)");
      return "";
    }

    public static bool IsReserved(string name) => false;
#endif

    /// <summary>Splits a name in front of its extension, which includes the dot. Folders have none.</summary>
    public static (string Stem, string Extension) Split(string name, bool folder) {
      var dot = folder ? -1 : name.LastIndexOf('.');
      return dot > 0 ? (name.Substring(0, dot), name.Substring(dot)) : (name, "");
    }

    /// <summary>The name for the nth thing of the same name: "Bild.jpg", "Bild (2).jpg" and so on.</summary>
    public static string Numbered(string name, int n, bool folder) {
      if (n < 2) return name;
      var (stem, extension) = Split(name, folder);
      return $"{stem} ({n}){extension}";
    }
  }
}
