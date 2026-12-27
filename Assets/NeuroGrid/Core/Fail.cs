using System;
using System.Collections.Generic;

namespace NeuroGrid.Core {
  /// <summary>Somebody wanted a job to stop.</summary>
  sealed class Cancelled : Exception { }

  /// <summary>Something did not work. Unlike FileTrouble, its text is made when it is read, in the language of that moment.</summary>
  sealed class Fail : Exception {
    readonly Func<string> text;
    public readonly Trouble Kind;
    /// <summary>The number of Windows, or 0.</summary>
    public readonly int Code;
    public override string Message => text();

    public Fail(Trouble kind, Func<string> text, int code = 0) => (Kind, this.text, Code) = (kind, text, code);

    public static Fail Of(int error) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var kind = error == Win32.FileTooLarge ? Trouble.Full : error == Win32.NotSameDevice ? Trouble.Other : Win32.Kind(error);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      var kind = error == Linux.FileTooLarge ? Trouble.Full : error == Linux.NotSameDevice ? Trouble.Other : Linux.Kind(error);
#endif
      return new Fail(kind, () => Explain(kind, error), error);
    }

    static string Explain(Trouble kind, int error) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      switch (error) {
        case Win32.FileTooLarge: return Say.TooLargeForFat();
        case 206: return L.T("der Pfad wird zu lang", "the path gets too long");
        case Win32.FolderNotEmpty: return L.T("der Ordner ist nicht leer", "the folder is not empty");
        case 6000: case 6001: case 6002: return L.T("ist von Windows verschlüsselt, und das geht dort nicht", "is encrypted by Windows, which does not work there");
        case 225: case 226: return L.T("der Virenschutz hat es blockiert", "the virus scanner has blocked it");
        case 23: case 1117: case 483: return L.T("das Laufwerk hat einen Lesefehler gemeldet", "the drive reported a read error");
        case 19: return L.T("das Laufwerk ist schreibgeschützt", "the drive is write-protected");
      }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      switch (error) {
        case Linux.EFBIG: return Say.TooLargeForFat();
        case Linux.ENAMETOOLONG: return L.T("der Name oder Pfad wird zu lang", "the name or path gets too long");
        case Linux.ENOTEMPTY: return L.T("der Ordner ist nicht leer", "the folder is not empty");
        case Linux.EROFS: return L.T("der Datenträger ist schreibgeschützt", "the drive is write-only/read-only");
        case Linux.EIO: case Linux.EREMOTEIO: return L.T("der Datenträger hat einen Ein-/Ausgabefehler gemeldet", "the drive reported an I/O error");
        case Linux.ELOOP: return L.T("Verknüpfungsschleife", "symbolic link loop");
        case Linux.ESTALE: return L.T("der entfernte Verweis ist veraltet", "the stale remote handle is no longer valid");
      }
#endif
      switch (kind) {
        case Trouble.Denied: return L.T("kein Zugriff, oder ein Programm benutzt es gerade", "no access, or a program is using it");
        case Trouble.InUse: return L.T("ein Programm benutzt es gerade", "a program is using it");
        case Trouble.NotFound: return L.T("nicht gefunden", "not found");
        case Trouble.Full: return L.T("der Platz reicht nicht", "there is not enough space");
        case Trouble.Conflict: return L.T("gibt es dort schon", "already exists there");
        case Trouble.Unreachable: return L.T("nicht erreichbar", "cannot be reached");
        case Trouble.Invalid: return L.T("dieser Name geht hier nicht", "this name does not work here");
        default: return L.T($"unerwarteter Fehler ({error})", $"unexpected error ({error})");
      }
    }

    /// <summary>For people, whatever it was.</summary>
    public static Func<string> Text(Exception error) {
      switch (error) {
        case Fail fail: return fail.text;
        case System.IO.IOException io when (io.HResult & 0xffff0000) == unchecked((int)0x80070000): return Of(io.HResult & 0xffff).text;
        case FileTrouble trouble: return () => trouble.Message;
        default: return () => L.T($"unerwarteter Fehler ({error.Message})", $"unexpected error ({error.Message})");
      }
    }

    public static Trouble KindOf(Exception error) {
      switch (error) {
        case Fail fail: return fail.Kind;
        case FileTrouble trouble: return trouble.Kind;
        case Cancelled _: case OperationCanceledException _: return Trouble.Cancelled;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        case System.IO.IOException io when (io.HResult & 0xffff0000) == unchecked((int)0x80070000): return Win32.Kind(io.HResult & 0xffff);
#endif
        default: return Trouble.Other;
      }
    }

    /// <summary>The kind of exception that others know.</summary>
    public static FileTrouble Public(Exception error) => error as FileTrouble ?? new FileTrouble(KindOf(error), Capital(error is Cancelled ? L.T("Abgebrochen", "Cancelled") : Text(error)()), error);

    static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text.Substring(1);
  }

  /// <summary>Pieces of sentences about files.</summary>
  static class Say {
    public static string Quote(string path) => L.T($"„{Paths.Name(path)}“", $"“{Paths.Name(path)}”");
    /// <summary>What is wrong with something. Some texts name it already.</summary>
    public static string About(string path, string trouble) => trouble.StartsWith(Quote(path), StringComparison.Ordinal) ? trouble : $"{Quote(path)}: {trouble}";
    public static string Things(IReadOnlyList<string> paths) => paths.Count == 1 ? Quote(paths[0]) : Items(paths.Count);
    public static string Items(int count) => count == 1 ? L.T("1 Element", "1 item") : L.T($"{count} Elemente", $"{count} items");
    public static string TooLargeForFat() => L.T("ist zu groß für dieses Laufwerk. Mit FAT32 gehen höchstens 4 GB je Datei", "is too large for this drive. FAT32 allows at most 4 GB per file");

    /// <summary>A sentence about one or many things.</summary>
    public static string About(IReadOnlyList<string> paths, string one, string many) => $"{Things(paths)} {(paths.Count == 1 ? one : many)}";
  }
}
