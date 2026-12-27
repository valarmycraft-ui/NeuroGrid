using System;
using System.Collections.Generic;
using System.IO;

namespace NeuroGrid.Core {
  /// <summary>What may be changed, and where something may go. Throws Fail if not. Everything is asked for its real path, so that links and other names of the same thing do not help.</summary>
  static class Guard {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    /// <summary>The part of Windows that deletes knows no longer ones. What is inside of a folder does not matter.</summary>
    const int MaxShellPath = 260;
    /// <summary>Windows would not work without these any more, nor without anything in them.</summary>
    static readonly string Windows = Environment.GetEnvironmentVariable("SystemRoot") ?? "C:\\Windows";
    /// <summary>Nor the account of the user without these. What is in them may be changed.</summary>
    static readonly List<string> Keep = KeptFolders();

    static List<string> KeptFolders() {
      var home = Environment.GetEnvironmentVariable("USERPROFILE") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      var list = new List<string>();
      foreach (var name in new[] { "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "ProgramData", "PUBLIC", "APPDATA", "LOCALAPPDATA" }) list.Add(Environment.GetEnvironmentVariable(name));
      if (!string.IsNullOrEmpty(home)) list.AddRange(new[] { home, Paths.Parent(home), Paths.Join(home, "AppData") });
      list.RemoveAll(string.IsNullOrEmpty);
      return list;
    }

    static bool IsIn(string path, string folder) => Paths.Same(path, folder) || Paths.IsInside(path, folder);

    static string TopName(string path) {
      var root = Paths.RootOf(path);
      return path.Substring(Math.Min(path.Length, root.Length)).TrimStart('\\').Split('\\')[0];
    }

    static bool IsSystem(string path) {
      var top = TopName(path);
      return IsIn(path, Windows) || Paths.Same(top, "$Recycle.Bin") || Paths.Same(top, "System Volume Information") || path[0] == '\\' && IsAbove(IdOf(Windows), path);
    }

    /// <summary>This computer can also be reached through the network, as in \\localhost\C$. Then only the numbers of the folders tell.</summary>
    static bool IsKept(string path) => Keep.Exists(folder => IsIn(folder, path)) || path[0] == '\\' && IdOf(path) is { Known: true } id && Keep.Exists(folder => IdOf(folder).Equals(id));

    static FileId IdOf(string path) {
      try {
        return Win32.Look(path).Id;
      } catch (Fail) {
        return default;
      }
    }

    static void CheckTouchable(string path) {
      if (Paths.IsRoot(path)) throw new Fail(Trouble.Invalid, () => L.T("Laufwerke lassen sich so nicht verändern", "drives cannot be changed like this"));
      if (IsSystem(path) || IsKept(path)) throw new Fail(Trouble.Denied, () => L.T("Windows braucht das", "Windows needs this"));
    }

    /// <summary>Makes sure that something may be changed. Returns its real path. Only the folders above are looked through, not the thing itself, which may be a link.</summary>
    public static string Touchable(string path) {
      CheckTouchable(path);
      var real = Paths.Join(Win32.RealPath(Paths.Parent(path)), Win32.TrueName(path));
      CheckTouchable(real);
      if (!Win32.Look(real).IsLink) CheckTouchable(Win32.RealPath(real));
      return real;
    }

    /// <summary>Makes sure that something can be put into a folder. Returns its real path.</summary>
    public static string Target(string folder) {
      Fail Gone() => new Fail(Trouble.NotFound, () => L.T($"Den Ordner {Say.Quote(folder)} gibt es nicht mehr", $"The folder {Say.Quote(folder)} no longer exists"));
      try {
        if (!Win32.LookThrough(folder).IsFolder) throw Gone();
      } catch (Fail fail) when (fail.Code != 0) {
        if (fail.Kind == Trouble.NotFound) throw Gone();
        throw new Fail(fail.Kind, () => $"{Say.Quote(folder)}: {fail.Message}", fail.Code);
      }
      var real = Win32.RealPath(folder);
      if (IsSystem(real)) throw new Fail(Trouble.Denied, () => L.T("In diesen Ordner von Windows legt NeuroGrid nichts", "NeuroGrid puts nothing into this folder of Windows"));
      return real;
    }

    /// <summary>Makes sure that something can be copied to where it should go. A folder does not fit into itself.</summary>
    public static void Source(string path, string realTarget) {
      if (Paths.IsRoot(path)) throw new Fail(Trouble.Invalid, () => L.T("Laufwerke lassen sich so nicht kopieren", "drives cannot be copied like this"));
      var facts = Win32.Look(path);
      if (facts.IsLink || !facts.IsFolder) return;
      if (IsIn(realTarget, Win32.RealPath(path)) || IsAbove(facts.Id, realTarget)) throw new Fail(Trouble.Conflict, () => L.T("ein Ordner passt nicht in sich selbst", "a folder does not fit into itself"));
    }

    /// <summary>The same folder can have names that do not look alike, such as two names of one server.</summary>
    static bool IsAbove(FileId id, string folder) {
      if (!id.Known) return false;
      for (; folder != null; folder = Paths.Parent(folder)) if (IdOf(folder).Equals(id)) return true;
      return false;
    }

    /// <summary>The volume of something, given its real path. Windows takes milliseconds to tell, so for many files it is asked only once per folder.</summary>
    public static string VolumeRoot(string real, Dictionary<string, string> known) {
      // A link can be the entrance to another volume. Everything else is where its folder is.
      if (Paths.IsRoot(real) || Win32.Look(real).IsLink) return Win32.VolumeRoot(real);
      var folder = Paths.Parent(real);
      return known.TryGetValue(folder, out var root) ? root : known[folder] = Win32.VolumeRoot(folder);
    }

    /// <summary>Whether something is already in the folder it should go to.</summary>
    public static bool IsThere(string path, string realTarget) {
      var folder = Win32.RealPath(Paths.Parent(path));
      if (Paths.Same(folder, realTarget)) return true;
      FileId a = Win32.Look(folder).Id, b = Win32.Look(realTarget).Id;
      return a.Known && a.Equals(b);
    }

    /// <summary>
    /// Makes sure that something can go into the recycle bin, apart from its size. Returns its real path. The part of Windows that deletes would leave out a dot
    /// or space at the end, and take something else that has the name without it. `volumes` as for VolumeRoot.
    /// </summary>
    public static string Trashable(string path, Dictionary<string, string> volumes) {
      var real = Touchable(path);
      if (Win32.IsNetwork(VolumeRoot(real, volumes))) throw new Fail(Trouble.Other, () => L.T("Netzlaufwerke haben keinen Papierkorb, und endgültig löscht NeuroGrid nichts", "network drives have no recycle bin, and NeuroGrid deletes nothing for good"));
      if (real.Length >= MaxShellPath) throw new Fail(Trouble.Invalid, () => L.T("der Pfad ist zu lang für den Papierkorb. Gib einem Ordner darüber einen kürzeren Namen", "the path is too long for the recycle bin. Give a folder above it a shorter name"));
      foreach (var name in real.Split('\\')) {
        if (name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal)) {
          throw new Fail(Trouble.Invalid, () => L.T("Windows kann Namen mit Punkt oder Leerzeichen am Ende nicht löschen. Benenne es erst um", "Windows cannot delete names that end with a dot or space. Rename it first"));
        }
      }
      return real;
    }

    public static Fail NoBin(string root) => new Fail(Trouble.Other, () => L.T($"Das Laufwerk {root.TrimEnd('\\')} hat keinen Papierkorb, und endgültig löscht NeuroGrid nichts", $"The drive {root.TrimEnd('\\')} has no recycle bin, and NeuroGrid deletes nothing for good"));
    public static Fail TooLargeForBin(string root) => new Fail(Trouble.Full, () => L.T($"zu groß für den Papierkorb von {root.TrimEnd('\\')}, und endgültig löscht NeuroGrid nichts", $"too large for the recycle bin of {root.TrimEnd('\\')}, and NeuroGrid deletes nothing for good"));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    static volatile HashSet<string> protectedExact;

    /// <summary>Is made again until every drive that one of these folders leads to has answered. Without its real path such a folder would not be protected there.</summary>
    static HashSet<string> ProtectedExact {
      get {
        if (protectedExact is { } known) return known;
        var set = BuildProtected(out var isWhole);
        if (isWhole) protectedExact = set;
        return set;
      }
    }

    internal static HashSet<string> BuildProtected() => BuildProtected(out _);

    internal static HashSet<string> BuildProtected(out bool isWhole) {
      var whole = true;
      var set = new HashSet<string>(StringComparer.Ordinal) {
        "/", "/usr", "/etc", "/boot", "/efi", "/dev", "/proc", "/sys", "/run", "/var", "/opt", "/root", "/home",
        "/bin", "/sbin", "/lib", "/lib64", "/srv",
      };
      void AddWithReal(string raw) {
        if (string.IsNullOrEmpty(raw) || raw[0] != '/') return;
        try {
          var norm = Paths.Normalize(raw);
          set.Add(norm);
          var real = Linux.RealPath(norm);
          if (!string.IsNullOrEmpty(real)) set.Add(real);
        } catch (FileTrouble) {
        } catch (Fail) {
          whole = false;
        }
      }
      var home = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      if (!string.IsNullOrEmpty(home)) {
        home = home.TrimEnd('/');
        if (home.Length > 0) {
          AddWithReal(home);
          foreach (var sub in new[] { ".config", ".local", ".local/share", ".local/share/Trash", ".ssh", ".gnupg" }) AddWithReal(home + "/" + sub);
          var xdgCfg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
          var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
          if (!string.IsNullOrEmpty(xdgCfg)) AddWithReal(xdgCfg);
          if (!string.IsNullOrEmpty(xdgData)) {
            AddWithReal(xdgData);
            AddWithReal(xdgData.TrimEnd('/') + "/Trash");
          }
          // XDG user dirs (Desktop, Documents, Downloads, etc.)
          var userDirsFile = Path.Combine(string.IsNullOrEmpty(xdgCfg) ? Path.Combine(home, ".config") : xdgCfg, "user-dirs.dirs");
          try {
            if (File.Exists(userDirsFile)) {
              foreach (var raw in File.ReadAllLines(userDirsFile)) {
                var line = raw.Trim();
                if (!line.StartsWith("XDG_", StringComparison.Ordinal)) continue;
                var eq = line.IndexOf('=');
                if (eq < 0) continue;
                var val = line.Substring(eq + 1).Trim().Trim('"').Replace("$HOME", home);
                if (val.StartsWith("/", StringComparison.Ordinal)) AddWithReal(val);
              }
            }
          } catch { }
        }
      }
      isWhole = whole;
      return set;
    }

    static bool IsIn(string path, string folder) => Paths.Same(path, folder) || Paths.IsInside(path, folder);

    /// <summary>Also what a protected folder is in: it would go along with that.</summary>
    internal static bool IsKept(HashSet<string> kept, string path) {
      foreach (var folder in kept) if (IsIn(folder, path)) return true;
      return false;
    }

    static bool IsProtected(string path) {
      if (IsKept(ProtectedExact, path)) return true;
      if (Linux.IsMountPoint(path, true)) return true;
      return false;
    }

    static bool IsSystemWriteBlocked(string path) {
      foreach (var sys in new[] { "/usr", "/etc", "/boot", "/efi", "/dev", "/proc", "/sys", "/var", "/opt", "/root", "/bin", "/sbin", "/lib", "/lib64", "/srv" }) {
        if (IsIn(path, sys)) return true;
      }
      return false;
    }

    static void CheckTouchable(string path) {
      Linux.EnsureWriteAllowed(path);
      if (Paths.IsRoot(path)) throw new Fail(Trouble.Invalid, () => L.T("Einhängepunkte lassen sich so nicht verändern", "mount points cannot be changed like this"));
      if (IsProtected(path) || IsSystemWriteBlocked(path)) throw new Fail(Trouble.Denied, () => L.T("Dieser System- oder Benutzerordner ist geschützt", "This system or user folder is protected"));
      if (Linux.HasMountInside(path, true)) throw new Fail(Trouble.Denied, () => L.T("Darin ist ein anderer Datenträger eingehängt. Dieser Ordner darf nicht verschoben, umbenannt oder gelöscht werden", "Another drive is mounted inside this folder. It cannot be moved, renamed, or deleted"));
    }

    public static string Touchable(string path) {
      CheckTouchable(path);
      var parent = Paths.Parent(path) ?? "/";
      var real = Paths.Join(Linux.RealPath(parent), Paths.Name(path));
      CheckTouchable(real);
      var facts = Linux.Look(real);
      if (!facts.IsLink && facts.IsFolder) CheckTouchable(Linux.RealPath(real));
      return real;
    }

    public static string Target(string folder) {
      Fail Gone() => new Fail(Trouble.NotFound, () => L.T($"Den Ordner {Say.Quote(folder)} gibt es nicht mehr", $"The folder {Say.Quote(folder)} no longer exists"));
      try {
        // A drive that is mounted on demand has to be there first, or what is found out about the target would be about the empty place.
        if (!Reach.To(folder, out var there, opens: true)) throw Fail.Of(Linux.ETIMEDOUT);
        if (there != null && Reach.DriveOf(there)?.FsType == "autofs") Linux.ReadMounts(true);
        if (!Linux.LookThrough(folder).IsFolder) throw Gone();
      } catch (Fail fail) when (fail.Code != 0) {
        if (fail.Kind == Trouble.NotFound) throw Gone();
        throw new Fail(fail.Kind, () => $"{Say.Quote(folder)}: {fail.Message}", fail.Code);
      }
      var real = Linux.RealPath(folder);
      Linux.EnsureWriteAllowed(real);
      if (IsSystemWriteBlocked(real)) throw new Fail(Trouble.Denied, () => L.T("In diesen Systemordner legt NeuroGrid nichts", "NeuroGrid puts nothing into this system folder"));
      return real;
    }

    public static void Source(string path, string realTarget) {
      if (Linux.HasRawBytes(path)) throw new Fail(Trouble.Invalid, () => L.T("Dieser Name enthält ungültige Bytes und darf nicht geändert werden", "This name contains invalid bytes and cannot be changed"));
      if (Paths.IsRoot(path)) throw new Fail(Trouble.Invalid, () => L.T("Einhängepunkte lassen sich so nicht kopieren", "mount points cannot be copied like this"));
      var facts = Linux.Look(path);
      if (facts.IsLink || !facts.IsFolder) return;
      if (IsIn(realTarget, Linux.RealPath(path)) || IsAbove(facts.Id, realTarget)) throw new Fail(Trouble.Conflict, () => L.T("ein Ordner passt nicht in sich selbst", "a folder does not fit into itself"));
    }

    static FileId IdOf(string path) {
      try {
        return Linux.Look(path).Id;
      } catch (Fail) {
        return default;
      }
    }

    static bool IsAbove(FileId id, string folder) {
      if (!id.Known) return false;
      for (; folder != null; folder = Paths.Parent(folder)) if (IdOf(folder).Equals(id)) return true;
      return false;
    }

    public static string VolumeRoot(string real, Dictionary<string, string> known) {
      if (Paths.IsRoot(real) || Linux.Look(real).IsLink) return Linux.VolumeRoot(real);
      var folder = Paths.Parent(real) ?? "/";
      return known.TryGetValue(folder, out var root) ? root : known[folder] = Linux.VolumeRoot(folder);
    }

    public static bool IsThere(string path, string realTarget) {
      var folder = Linux.RealPath(Paths.Parent(path) ?? "/");
      if (Paths.Same(folder, realTarget)) return true;
      FileId a = Linux.Look(folder).Id, b = Linux.Look(realTarget).Id;
      return a.Known && a.Equals(b);
    }

    /// <summary>Makes sure that something can go into the recycle bin. Returns its real path. Here the bin takes everything as it is.</summary>
    public static string Trashable(string path, Dictionary<string, string> volumes) => Touchable(path);

    public static Fail NoBin(string root) => new Fail(Trouble.Other, () => L.T($"Für {Paths.TrimRoot(root)} gibt es keinen Papierkorb, und endgültig löscht NeuroGrid nichts", $"There is no recycle bin for {Paths.TrimRoot(root)}, and NeuroGrid deletes nothing for good"));
    public static Fail TooLargeForBin(string root) => new Fail(Trouble.Full, () => L.T($"zu groß für den Papierkorb von {Paths.TrimRoot(root)}, und endgültig löscht NeuroGrid nichts", $"too large for the recycle bin of {Paths.TrimRoot(root)}, and NeuroGrid deletes nothing for good"));
#endif

    public static void Space(long needed, long free) {
      if (needed > free) throw NoSpace(needed, free);
    }

    public static Fail NoSpace(long needed, long free) => new Fail(Trouble.Full, () => L.T($"dafür reicht der Platz am Ziel nicht: {Format.Size(needed)} nötig, {Format.Size(free)} frei", $"there is not enough space at the target: {Format.Size(needed)} needed, {Format.Size(free)} free"));

    /// <summary>
    /// Normal paths, without doubles and without what is inside of something else in the list. Does not touch the drive, so what differs only in upper and
    /// lower case stays in: that can be two files. See Distinct.
    /// </summary>
    public static List<string> Outermost(IEnumerable<string> paths) {
      if (paths == null) throw new ArgumentNullException(nameof(paths));
      var all = new HashSet<string>();
      var list = new List<string>();
      foreach (var path in paths) {
        var normal = Paths.Normalize(path);
        if (all.Add(normal)) list.Add(normal);
      }
      if (list.Count == 0) throw new FileTrouble(Trouble.Invalid, L.T("Nichts ausgewählt", "Nothing is selected"));
      list.RemoveAll(path => {
        for (var above = Paths.Parent(path); above != null; above = Paths.Parent(above)) if (all.Contains(above)) return true;
        return false;
      });
      return list;
    }

    /// <summary>What remains of such a list if paths are left out that are only another spelling of the same thing, or lead into it.</summary>
    public static List<string> Distinct(List<string> list) {
      var alike = new Dictionary<string, List<string>>(Paths.Comparer);
      foreach (var path in list) {
        if (!alike.TryGetValue(path, out var others)) alike[path] = others = new List<string>();
        others.Add(path);
      }
      bool IsThere(string path, string other) {
        try {
          return other != path && Transfer.IsSameThing(other, path);
        } catch (Fail) {
          return false;
        }
      }
      return list.FindAll(path => {
        foreach (var other in alike[path]) {
          if (other == path) break;
          if (IsThere(path, other)) return false;
        }
        for (var above = Paths.Parent(path); above != null; above = Paths.Parent(above)) if (alike.TryGetValue(above, out var others) && others.Exists(other => IsThere(above, other))) return false;
        return true;
      });
    }
  }
}
