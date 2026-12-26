using System;
using System.Globalization;

namespace NeuroGrid.Core {
  /// <summary>Numbers and dates for people, in the current language and not that of Windows.</summary>
  public static class Format {
    private static readonly NumberFormatInfo german = new NumberFormatInfo { NumberDecimalSeparator = ",", NumberGroupSeparator = "." }, english = new NumberFormatInfo();
    private static readonly string[] units = { "B", "KB", "MB", "GB", "TB", "PB" };

    private static NumberFormatInfo Culture => L.English ? english : german;

    /// <summary>"1.234".</summary>
    public static string Number(long number) => number.ToString("N0", Culture);

    /// <summary>"1,5 MB", with a space where no line breaks. For less than 0: "unbekannt".</summary>
    public static string Size(long bytes) {
      if (bytes < 0) return L.T("unbekannt", "unknown");
      double size = bytes;
      var unit = 0;
      // Whoever would be rounded up to 1024 already gets the next unit.
      while (size >= 1023.5 && unit < units.Length - 1) {
        size /= 1024;
        unit++;
      }
      return $"{size.ToString(unit > 0 && size < 99.95 ? "#,0.#" : "N0", Culture)}\u00a0{units[unit]}";
    }

    /// <summary>"24.12.2026, 18:05" where the user is. `utc` as in Entry. "unbekannt" without a date.</summary>
    public static string Date(DateTime utc) {
      if (utc == default) return L.T("unbekannt", "unknown");
      return DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString(L.T("dd'.'MM'.'yyyy', 'HH':'mm", "d MMM yyyy', 'HH':'mm"), CultureInfo.InvariantCulture);
    }

    /// <summary>"3:07" or "1:02:03".</summary>
    public static string Duration(TimeSpan time) => time.TotalHours >= 1 ? $"{(long)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
  }
}
