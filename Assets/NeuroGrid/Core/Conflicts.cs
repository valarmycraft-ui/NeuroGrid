using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NeuroGrid.Core {
  public enum ConflictKind {
    /// <summary>There is already something with this name. ConflictRule decides.</summary>
    NameTaken,
    /// <summary>It is already in the target folder. A copy gets another name then, and moving makes no sense.</summary>
    SameFolder,
    SourceMissing, TargetMissing,
    IntoItself,
    NoSpace,
    /// <summary>Windows needs it, or it may not be touched for other reasons.</summary>
    Protected,
    /// <summary>For the recycle bin: this drive has none.</summary>
    NoBin,
    /// <summary>For the recycle bin: it does not fit.</summary>
    TooLarge,
    /// <summary>It lies only in the cloud. Copying it downloads it first.</summary>
    OnlineOnly,
    Unreachable,
  }

  /// <summary>Something the user should know before a job starts.</summary>
  public sealed class Conflict {
    internal Func<string> Say;
    public ConflictKind Kind { get; internal set; }
    /// <summary>The source it is about, or the target folder.</summary>
    public string Path { get; internal set; }
    /// <summary>What is in the way, for NameTaken. Otherwise null.</summary>
    public string Existing { get; internal set; }
    /// <summary>Whether this thing cannot be done at all. The others of the same job can, except if it is about the target.</summary>
    public bool Blocks { get; internal set; }
    /// <summary>For people, in the current language.</summary>
    public string Text => Say();
  }

  /// <summary>Looks ahead before a job, without changing anything. The job checks everything again, because the answer can be outdated by then.</summary>
  public static class Conflicts {
    /// <summary>Counting very large folders is not worth waiting for. The job does it anyway.</summary>
    const int PatienceMs = 8000;

    /// <summary>What stands in the way of copying or moving things into a folder. An empty list means that nothing does. Throws FileTrouble only for invalid paths and when cancelled.</summary>
    public static Task<List<Conflict>> Check(IEnumerable<string> paths, string target, bool move = false, CancellationToken token = default) {
      var list = Guard.Outermost(paths);
      target = Paths.Normalize(target);
      return Task.Run(() => {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Win32.NoDialogs();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        Linux.NoDialogs();
#endif
        var found = new List<Conflict>();
        string real;
        try {
          real = Guard.Target(target);
        } catch (Fail fail) {
          found.Add(Of(fail, fail.Kind == Trouble.NotFound ? ConflictKind.TargetMissing : ConflictKind.Protected, target));
          return found;
        }
        var names = new Dictionary<string, string>(Paths.Comparer);
        var toCopy = new List<string>();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        var root = Win32.VolumeRoot(real);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        var root = Linux.VolumeRoot(real);
#endif
        var volumes = new Dictionary<string, string>(Paths.Comparer);
        foreach (var path in Guard.Distinct(list)) {
          if (token.IsCancellationRequested) throw Fail.Public(new Cancelled());
          try {
            Guard.Source(path, real);
            var from = move ? Guard.Touchable(path) : path;
            var name = Paths.Name(path);
            if (Guard.IsThere(path, real)) {
              found.Add(new Conflict { Kind = ConflictKind.SameFolder, Path = path, Blocks = move, Say = () => L.T($"{Say.Quote(path)} liegt schon hier", $"{Say.Quote(path)} is already here") });
              if (move) continue;
            } else {
              var there = Paths.Join(target, name);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
              var exists = Win32.Exists(there);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
              var exists = Linux.Exists(there);
#endif
              if (exists) found.Add(new Conflict { Kind = ConflictKind.NameTaken, Path = path, Existing = there, Say = () => L.T($"{Say.Quote(path)} gibt es dort schon", $"{Say.Quote(path)} already exists there") });
              else if (names.TryGetValue(name, out var other)) found.Add(new Conflict { Kind = ConflictKind.NameTaken, Path = path, Existing = other, Say = () => L.T($"{Say.Quote(path)} ist zweimal dabei", $"{Say.Quote(path)} is among them twice") });
              names[name] = path;
            }
            if (move && Paths.Same(Guard.VolumeRoot(from, volumes), root)) continue;
            toCopy.Add(path);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (Win32.Look(path).OnlineOnly) found.Add(new Conflict { Kind = ConflictKind.OnlineOnly, Path = path, Say = () => L.T($"{Say.Quote(path)} liegt nur in der Cloud und wird dafür heruntergeladen", $"{Say.Quote(path)} is only in the cloud and will be downloaded for this") });
#endif
          } catch (Fail fail) {
            found.Add(Of(fail, fail.Kind == Trouble.Conflict ? ConflictKind.IntoItself : ConflictKind.Protected, path));
          }
        }
        var bytes = Measure(toCopy, token);
        long free;
        try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
          free = Win32.Space(target).Free;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
          free = Linux.Space(target).Free;
#endif
        } catch (Fail) {
          return found;
        }
        if (bytes > free) found.Add(Of(Guard.NoSpace(bytes, free), ConflictKind.NoSpace, target));
        return found;
      });
    }

    /// <summary>What keeps things from getting into the recycle bin. Whatever is mentioned here stays where it is.</summary>
    public static Task<List<Conflict>> CheckTrash(IEnumerable<string> paths, CancellationToken token = default) => CheckTrash(paths, RecycleBin.Real, token);

    internal static Task<List<Conflict>> CheckTrash(IEnumerable<string> paths, IBin bin, CancellationToken token) {
      var list = Guard.Outermost(paths);
      return Task.Run(() => {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Win32.NoDialogs();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        Linux.NoDialogs();
#endif
        var found = new List<Conflict>();
        var volumes = new Dictionary<string, string>(Paths.Comparer);
        var bins = new Dictionary<string, (long Capacity, List<string> Paths, long Bytes)>(Paths.Comparer);
        foreach (var path in Guard.Distinct(list)) {
          if (token.IsCancellationRequested) throw Fail.Public(new Cancelled());
          try {
            var real = Guard.Trashable(path, volumes);
            var root = Guard.VolumeRoot(real, volumes);
            if (!bins.TryGetValue(root, out var there)) there = (bin.Capacity(root), new List<string>(), 0);
            if (there.Capacity == 0) {
              found.Add(Of(Guard.NoBin(root), ConflictKind.NoBin, path));
            } else {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
              var bytes = Measure(new List<string> { real }, token);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
              var bytes = there.Capacity >= LinuxTrash.NoLimit ? 0 : Measure(new List<string> { real }, token);
#endif
              if (bytes > there.Capacity) {
                found.Add(Of(Guard.TooLargeForBin(root), ConflictKind.TooLarge, path));
              } else {
                there.Paths.Add(path);
                there.Bytes += bytes;
              }
            }
            bins[root] = there;
          } catch (Fail fail) {
            found.Add(Of(fail, ConflictKind.Protected, path));
          }
        }
        foreach (var pair in bins) {
          if (pair.Value.Bytes <= pair.Value.Capacity) continue;
          foreach (var path in pair.Value.Paths) found.Add(Of(Guard.TooLargeForBin(pair.Key), ConflictKind.TooLarge, path));
        }
        return found;
      });
    }

    /// <summary>A name that is free in a folder, to suggest it: "Neuer Ordner", "Neuer Ordner (2)" and so on.</summary>
    public static Task<string> FreeName(string folder, string name, bool isFolder) {
      folder = Paths.Normalize(folder);
      return Task.Run(() => {
        try {
          return Paths.Name(Transfer.WithFreeName(folder, name, isFolder, ConflictRule.Rename, _ => { }));
        } catch (Fail) {
          return name;
        }
      });
    }

    static Conflict Of(Fail fail, ConflictKind kind, string path) {
      if (fail.Kind == Trouble.NotFound && kind != ConflictKind.TargetMissing) kind = ConflictKind.SourceMissing;
      else if (fail.Kind == Trouble.Unreachable) kind = ConflictKind.Unreachable;
      var isPlace = kind == ConflictKind.NoSpace || kind == ConflictKind.TargetMissing;
      return new Conflict { Kind = kind, Path = path, Blocks = true, Say = () => isPlace ? fail.Message : NeuroGrid.Core.Say.About(path, fail.Message) };
    }

    /// <summary>Bytes of everything, or 0 if that takes too long or cannot be read.</summary>
    static long Measure(List<string> paths, CancellationToken token) {
      using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
      limit.CancelAfter(PatienceMs);
      long sum = 0;
      foreach (var path in paths) {
        try {
          sum += Transfer.Collect(path, new Quiet(limit.Token), new List<Func<string>>()).Bytes;
        } catch (Fail) {
        } catch (Cancelled) {
          if (token.IsCancellationRequested) throw Fail.Public(new Cancelled());
          return 0;
        }
      }
      return sum;
    }
  }
}
