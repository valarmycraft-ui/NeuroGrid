using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace NeuroGrid.Core {
  /// <summary>What is remembered about one folder. Things in it are noted by name, so that this outlasts moving the folder.</summary>
  public sealed class FolderMemory {
    /// <summary>Null if the user did not choose one here.</summary>
    public View View;
    /// <summary>Crates the user put elsewhere, by the name of their folder.</summary>
    public Dictionary<string, Placement> Crates = new Dictionary<string, Placement>(Paths.Comparer);
    /// <summary>Names of the folders whose miniatures are open.</summary>
    public HashSet<string> Open = new HashSet<string>(Paths.Comparer);
    /// <summary>Sector.Id of the crates and shelves last visited. Null if unknown.</summary>
    public string CrateSector, ShelfSector;

    /// <summary>Whether a Spatial Reset would change anything.</summary>
    public bool HasLayout => Crates.Count > 0 || Open.Count > 0;
    internal bool IsEmpty => View == null && !HasLayout && CrateSector == null && ShelfSector == null;

    internal long Used;

    internal FolderMemory Clone() => new FolderMemory {
      View = View, Crates = new Dictionary<string, Placement>(Crates, Paths.Comparer), Open = new HashSet<string>(Open, Paths.Comparer),
      CrateSector = CrateSector, ShelfSector = ShelfSector, Used = Used,
    };
  }

  /// <summary>Layouts as they were before a reset, to undo it. For this session only.</summary>
  public sealed class LayoutState {
    internal readonly Dictionary<string, FolderMemory> Folders;
    internal LayoutState(Dictionary<string, FolderMemory> folders) => Folders = folders;
  }

  /// <summary>
  /// Spatial Memory: what the rooms looked like when the user left them. Saved by the Store shortly after every change. Holds the folders last used,
  /// others are forgotten. Safe on all threads. Only knows about the look, never touches the folders.
  /// </summary>
  public sealed class Memory {
    public const int MaxFolders = 2000;
    private const int MaxCrates = 1000;
    private readonly Dictionary<string, FolderMemory> folders = new Dictionary<string, FolderMemory>(Paths.Comparer);
    private readonly Action changed;
    private long clock;

    internal Memory(Action changed) => this.changed = changed;

    public int Count { get { lock (folders) return folders.Count; } }
    /// <summary>Whether ForgetAll would change anything.</summary>
    public bool HasLayouts { get { lock (folders) return folders.Values.Any(memory => memory.HasLayout); } }

    /// <summary>What is known about a folder. A copy, never null; changing it changes nothing here.</summary>
    public FolderMemory Of(string folder) {
      lock (folders) {
        if (!folders.TryGetValue(folder, out var memory)) return new FolderMemory();
        memory.Used = ++clock;
        return memory.Clone();
      }
    }

    /// <summary>Changes what is known about a folder.</summary>
    public void Change(string folder, Action<FolderMemory> change) {
      lock (folders) {
        var memory = folders.TryGetValue(folder, out var known) ? known.Clone() : new FolderMemory();
        change(memory);
        Put(folder, memory);
      }
      changed();
    }

    /// <summary>Forgets moved crates and open miniatures of a folder. The view the user chose stays, and so does the section they were at.</summary>
    public void Forget(string folder) => Change(folder, memory => {
      memory.Crates.Clear();
      memory.Open.Clear();
    });

    /// <summary>Forgets moved crates and open miniatures of all folders. Ask the user first.</summary>
    public void ForgetAll() {
      lock (folders)
        foreach (var folder in folders.Keys.ToArray()) {
          var memory = folders[folder];
          memory.Crates.Clear();
          memory.Open.Clear();
          if (memory.IsEmpty) folders.Remove(folder);
        }
      changed();
    }

    /// <summary>Forgets the views chosen for single folders, so that all follow Settings.DefaultView.</summary>
    public void ForgetViews() {
      lock (folders)
        foreach (var folder in folders.Keys.ToArray()) {
          folders[folder].View = null;
          if (folders[folder].IsEmpty) folders.Remove(folder);
        }
      changed();
    }

    /// <summary>The layout of one folder, or of all of them. Take it before a reset.</summary>
    public LayoutState Export(string folder = null) {
      lock (folders) {
        var state = new Dictionary<string, FolderMemory>(Paths.Comparer);
        if (folder == null) foreach (var pair in folders) state[pair.Key] = pair.Value.Clone();
        else state[folder] = folders.TryGetValue(folder, out var memory) ? memory.Clone() : new FolderMemory();
        return new LayoutState(state);
      }
    }

    /// <summary>Puts moved crates and open miniatures back as they were. Views chosen meanwhile stay.</summary>
    public void Restore(LayoutState state) {
      lock (folders)
        foreach (var pair in state.Folders) {
          var before = pair.Value.Clone();
          var memory = folders.TryGetValue(pair.Key, out var known) ? known.Clone() : new FolderMemory();
          (memory.Crates, memory.Open) = (before.Crates, before.Open);
          Put(pair.Key, memory);
        }
      changed();
    }

    /// <summary>A folder was renamed or moved. What is known about it and everything in it goes with it.</summary>
    public void Moved(string from, string to) => Moved(new[] { (from, to) });

    public void Moved(IEnumerable<(string From, string To)> moves) {
      moves = moves.ToArray();
      var follow = new Moves(moves);
      var any = false;
      lock (folders) {
        foreach (var move in moves) {
          // Its own crate stands in the room above.
          string room = Paths.Parent(move.From), name = Paths.Name(move.From);
          if (room == null || !folders.TryGetValue(room, out var memory)) continue;
          var open = memory.Open.Remove(name);
          var placed = memory.Crates.TryGetValue(name, out var place) && memory.Crates.Remove(name);
          any |= open || placed;
          // In another room the old place means nothing.
          if (Paths.Same(Paths.Parent(move.To), room)) {
            if (open) memory.Open.Add(Paths.Name(move.To));
            if (placed) memory.Crates[Paths.Name(move.To)] = place;
          }
          if (memory.IsEmpty) folders.Remove(room);
        }
        var moved = folders.Where(pair => follow.Path(pair.Key) != pair.Key).ToArray();
        any |= moved.Length > 0;
        foreach (var pair in moved) folders.Remove(pair.Key);
        foreach (var pair in moved) folders[follow.Path(pair.Key)] = pair.Value;
      }
      if (any) changed();
    }

    private void Put(string folder, FolderMemory memory) {
      memory.Used = ++clock;
      if (memory.IsEmpty) folders.Remove(folder);
      else folders[folder] = memory;
      while (folders.Count > MaxFolders) folders.Remove(folders.Aggregate((a, b) => a.Value.Used <= b.Value.Used ? a : b).Key);
    }

    internal JObject ToJson() {
      lock (folders) {
        // The order tells which ones were used last.
        var list = new JArray(folders.OrderBy(pair => pair.Value.Used).Select(pair => {
          var memory = pair.Value;
          var json = new JObject { ["path"] = pair.Key };
          if (memory.View != null) json["view"] = Json.Of(memory.View);
          if (memory.Crates.Count > 0) json["crates"] = new JArray(memory.Crates.Select(crate => new JObject { ["name"] = crate.Key, ["at"] = new JArray(crate.Value.X, crate.Value.Y, crate.Value.Z, crate.Value.Yaw) }));
          if (memory.Open.Count > 0) json["open"] = new JArray(memory.Open);
          if (memory.CrateSector != null) json["crateSector"] = memory.CrateSector;
          if (memory.ShelfSector != null) json["shelfSector"] = memory.ShelfSector;
          return json;
        }));
        return new JObject { ["folders"] = list };
      }
    }

    internal void Load(JObject json) {
      if (!(json?["folders"] is JArray list)) return;
      lock (folders)
        foreach (var item in list.OfType<JObject>()) {
          var path = Json.Text(item["path"]);
          if (path == null) continue;
          var memory = new FolderMemory { View = Json.View(item["view"]), CrateSector = Json.Text(item["crateSector"]), ShelfSector = Json.Text(item["shelfSector"]) };
          foreach (var name in Json.Texts(item["open"], MaxCrates)) memory.Open.Add(name);
          if (item["crates"] is JArray crates)
            foreach (var crate in crates.OfType<JObject>().Take(MaxCrates)) {
              var at = crate["at"] as JArray;
              if (!(Json.Text(crate["name"]) is string name) || at?.Count != 4) continue;
              var values = new[] { float.NaN, float.NaN, float.NaN, float.NaN };
              // No room is that large. Whatever lies further away would be lost to the user.
              for (var i = 0; i < 4; i++) Json.Read(at[i], ref values[i], i == 3 ? -720 : -100, i == 3 ? 720 : 100);
              if (!values.Any(float.IsNaN)) memory.Crates[name] = new Placement(values[0], values[1], values[2], values[3]);
            }
          Put(path, memory);
        }
    }
  }
}
