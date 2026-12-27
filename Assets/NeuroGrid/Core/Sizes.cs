using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace NeuroGrid.Core {
  /// <summary>Total size of a folder including all subfolders.</summary>
  public readonly struct Measured {
    /// <summary>What was found so far. -1 if nobody has asked for it yet.</summary>
    public readonly long Bytes;
    public readonly bool Done;
    /// <summary>Some subfolders could not be read, so the real size may be larger.</summary>
    public readonly bool Incomplete;
    public Measured(long bytes, bool done, bool incomplete) => (Bytes, Done, Incomplete) = (bytes, done, incomplete);
  }

  /// <summary>
  /// Measures total folder sizes in the background, but only of what it is asked for. Gently: with a single thread per host that lets
  /// others go first, because a headset must never wait. Links inside are not followed, for their target
  /// is counted where it really is. A file with several names counts under each of them.
  /// </summary>
  public sealed class Sizes : IDisposable {
    /// <summary>So many folders take turns, so a huge one cannot hold up the small ones next to it.</summary>
    const int TakeTurns = 8;
    /// <summary>Folders with fewer subfolders are quickly measured again, so their details are not kept.</summary>
    const int KeepDetailsFrom = 64;
    /// <summary>Nobody nests folders this deep on purpose. Going on would exhaust the stack.</summary>
    const int MaxDepth = 1000;
    const int Slice = 25;
    const int TellTime = 250;
    /// <summary>A thread without work for this long ends.</summary>
    const int IdleTime = 5000;

    /// <summary>What was found out about one folder. Parents always come before their subfolders.</summary>
    internal struct Visited {
      public string Path;
      /// <summary>Files directly inside.</summary>
      public long Bytes;
      public List<string> Folders;
      public bool Complete;
    }

    sealed class Folder {
      public readonly string Path;
      public Folder Parent;
      public int Depth;
      public List<Folder> Children;
      /// <summary>Children behind this index are all done.</summary>
      public int Cursor = -1;
      /// <summary>Everything found so far, including subfolders.</summary>
      public long Bytes;
      public int Folders = 1;
      /// <summary>Unfinished parts: the folder's own content plus every unfinished child.</summary>
      public int Open = 1;
      public bool Scanned, Busy, Incomplete;
      public bool Done => Open == 0;
      public Folder(string path) => Path = path;
    }

    /// <summary>Everything to be measured on one host.</summary>
    sealed class Host {
      public List<Folder> Wanted = new List<Folder>();
      public int Turn;
      public bool Running;
    }

    /// <summary>There are new results. Comes a few times per second at most, on a background thread.</summary>
    public event Action Changed;

    readonly object gate = new object();
    readonly Dictionary<string, Folder> known = new Dictionary<string, Folder>(Paths.Comparer);
    readonly Dictionary<string, Host> hosts = new Dictionary<string, Host>(Paths.Comparer);
    readonly Func<string, List<Visited>> visit;
    readonly Timer timer;
    /// <summary>What was asked for last. It stays known however small it is.</summary>
    readonly HashSet<string> asked = new HashSet<string>(Paths.Comparer);
    /// <summary>The same, in order.</summary>
    List<string> order = new List<string>();
    /// <summary>Goes up when something is forgotten. Results from before may describe an old state.</summary>
    int age;
    volatile bool news, closed;

    public Sizes() : this(null) { }

    internal Sizes(Func<string, List<Visited>> visit) {
      this.visit = visit;
      timer = new Timer(_ => {
        if (!news || closed) return;
        news = false;
        Changed?.Invoke();
      }, null, TellTime, TellTime);
    }

    /// <summary>
    /// Measures these folders from now on, instead of those asked for before; nothing pauses it. What is known already stays known.
    /// Do not ask for links the user has not entered: a folder asked for is measured even if it is one.
    /// </summary>
    public void Ask(IEnumerable<string> paths) {
      lock (gate) {
        if (closed) return;
        order = paths.Distinct(Paths.Comparer).ToList();
        asked.Clear();
        asked.UnionWith(order);
        Want();
      }
    }

    public bool Busy {
      get { lock (gate) return hosts.Values.Any(host => host.Wanted.Any(folder => !folder.Done)); }
    }

    public Measured Get(string path) {
      lock (gate) return known.TryGetValue(path, out var folder) ? new Measured(folder.Bytes, folder.Done, folder.Incomplete) : new Measured(-1, false, false);
    }

    /// <summary>
    /// Forgets folders and everything above them, because their content changed, and measures again what was asked for last. Other
    /// results stay valid, unless a folder was replaced: then everything below it is forgotten, too. That can take a moment, so not on the main thread.
    /// </summary>
    public void Forget(IEnumerable<string> changed, IEnumerable<string> replaced = null) {
      lock (gate) {
        var roots = new HashSet<string>(replaced ?? Array.Empty<string>(), Paths.Comparer);
        foreach (var path in changed.Concat(roots)) for (var up = path; up != null; up = Paths.Parent(up)) known.Remove(up);
        if (roots.Count > 0) {
          foreach (var path in known.Keys.ToList()) {
            for (var up = Paths.Parent(path); up != null; up = Paths.Parent(up)) {
              if (!roots.Contains(up)) continue;
              known.Remove(path);
              break;
            }
          }
        }
        age++;
        Want();
      }
    }

    /// <summary>Forgets everything and measures again what was asked for last.</summary>
    public void Reset() {
      lock (gate) {
        known.Clear();
        age++;
        Want();
      }
    }

    public void Dispose() {
      lock (gate) {
        closed = true;
        order.Clear();
        hosts.Clear();
        Monitor.PulseAll(gate);
      }
      timer.Dispose();
    }

    void Want() {
      if (closed) return;
      foreach (var host in hosts.Values) host.Wanted.Clear();
      foreach (var path in order) {
        if (!known.TryGetValue(path, out var folder)) known[path] = folder = new Folder(path);
        if (folder.Done) continue;
        var root = Paths.RootOf(path);
        if (!hosts.TryGetValue(root, out var host)) hosts[root] = host = new Host();
        host.Wanted.Add(folder);
        if (host.Running) continue;
        host.Running = true;
        Disk.Start("Sizes " + root, () => Work(host), ThreadPriority.BelowNormal);
      }
      news = true;
      Monitor.PulseAll(gate);
    }

    void Work(Host host) {
      using var reader = new FolderReader();
      for (;;) {
        Folder folder = null;
        int then;
        lock (gate) {
          var idle = false;
          while (!closed && (folder = Next(host)) == null) {
            if (idle) {
              host.Running = false;
              return;
            }
            idle = !Monitor.Wait(gate, IdleTime);
          }
          if (closed) return;
          folder.Busy = true;
          then = age;
        }
        var found = visit != null ? visit(folder.Path) : Visit(reader, folder.Path);
        lock (gate) folder.Busy = false;
        // In small portions, because the main thread may be waiting to ask for a size.
        for (var i = 0; i < found.Count; ) {
          lock (gate) {
            if (then != age) break;
            for (var end = Math.Min(found.Count, i + 64); i < end; i++) Record(found[i]);
            news = true;
          }
        }
      }
    }

    static Folder Next(Host host) {
      var wanted = host.Wanted;
      wanted.RemoveAll(folder => folder.Done);
      var inTurn = Math.Min(TakeTurns, wanted.Count);
      host.Turn++;
      for (var i = 0; i < wanted.Count; i++) {
        var folder = FindUnscanned(wanted[i < inTurn ? (int)((uint)(host.Turn + i) % inTurn) : i]);
        if (folder != null) return folder;
      }
      return null;
    }

    static Folder FindUnscanned(Folder folder) {
      if (!folder.Scanned) return folder.Busy ? null : folder;
      var children = folder.Children;
      while (folder.Cursor >= 0 && children[folder.Cursor].Done) folder.Cursor--;
      for (var i = folder.Cursor; i >= 0; i--) {
        var found = children[i].Done ? null : FindUnscanned(children[i]);
        if (found != null) return found;
      }
      return null;
    }

    void Record(Visited visited) {
      // The same folder may be reached twice, once of its own and once through its parent. The first result counts.
      if (!known.TryGetValue(visited.Path, out var folder) || folder.Scanned) return;
      folder.Scanned = true;
      var bytes = visited.Bytes;
      var folders = 0;
      var incomplete = !visited.Complete;
      var inside = visited.Folders;
      if (inside != null && inside.Count > 0) {
        if (folder.Depth >= MaxDepth) {
          incomplete = true;
        } else {
          folder.Children = new List<Folder>(inside.Count);
          foreach (var path in inside) {
            if (!known.TryGetValue(path, out var child)) known[path] = child = new Folder(path);
            if (child.Parent == folder) {
              // Two names that count as the same one. Measuring such a folder twice would never finish.
              incomplete = true;
              continue;
            }
            child.Parent = folder;
            child.Depth = folder.Depth + 1;
            folder.Children.Add(child);
            if (!child.Done) folder.Open++;
            bytes += child.Bytes;
            folders += child.Folders;
            incomplete |= child.Incomplete;
          }
          folder.Cursor = folder.Children.Count - 1;
        }
      }
      for (var up = folder; up != null; up = up.Parent) {
        up.Bytes += bytes;
        up.Folders += folders;
        up.Incomplete |= incomplete;
      }
      CompletePart(folder);
    }

    void CompletePart(Folder folder) {
      for (var up = folder; up != null && --up.Open == 0; up = up.Parent) {
        if (up.Folders < KeepDetailsFrom && up.Children != null) {
          // By now, another object may stand for the same path, because the folder was forgotten in between.
          foreach (var child in up.Children) {
            if (child.Parent == up && !asked.Contains(child.Path) && known.TryGetValue(child.Path, out var now) && now == child) known.Remove(child.Path);
          }
        }
        up.Children = null;
      }
    }

    /// <summary>Adds up file sizes below a folder for a short while, and tells how far it got.</summary>
    static List<Visited> Visit(FolderReader reader, string start) {
      var end = Disk.Now + Slice;
      var found = new List<Visited>();
      var stack = new Stack<string>();
      stack.Push(start);
      do {
        var visited = new Visited { Path = stack.Pop() };
        if (reader.Open(visited.Path)) {
          var prefix = Paths.Join(visited.Path, "");
          while (reader.Next()) {
            if (!reader.IsFolder) visited.Bytes += reader.Size;
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
            else if (!reader.IsLink) {
              var sub = prefix + reader.Name.ToString();
              if (!Linux.ShouldSkipInWalk(sub, start)) (visited.Folders ??= new List<string>()).Add(sub);
            }
#else
            else if (!reader.IsLink) (visited.Folders ??= new List<string>()).Add(prefix + reader.Name.ToString());
#endif
          }
          visited.Complete = reader.Error == 0;
        }
        found.Add(visited);
        if (visited.Folders != null) foreach (var folder in visited.Folders) stack.Push(folder);
      } while (stack.Count > 0 && Disk.Now < end);
      return found;
    }
  }
}
