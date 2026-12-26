using System;
using System.Collections.Generic;

namespace NeuroGrid.Core {
  /// <summary>A place relative to a room: metres from its centre on the floor, and degrees around the vertical.</summary>
  public readonly struct Placement {
    public readonly float X, Y, Z, Yaw;
    public Placement(float x, float y, float z, float yaw) => (X, Y, Z, Yaw) = (x, y, z, yaw);
  }

  /// <summary>A folder the user has been to, "" for the hub.</summary>
  public sealed class Stop {
    public string Path { get; internal set; }
    /// <summary>Where they stood when they left. Null if unknown. The room may have changed since, so check it before use.</summary>
    public Placement? Stood;
    internal Stop(string path) => Path = path;
  }

  /// <summary>
  /// The way the user took. Call Visit, Back and Forward only when they have arrived: whoever never gets there has not moved in here either.
  /// Main thread only.
  /// </summary>
  public sealed class History {
    private const int Max = 100;
    private readonly List<Stop> stops = new List<Stop>();
    private int at = -1;

    /// <summary>Null before the first visit.</summary>
    public Stop Current => At(at);
    /// <summary>Where going back or forward would lead. Null if there is nothing.</summary>
    public Stop Previous => At(at - 1);
    public Stop Next => At(at + 1);
    public IReadOnlyList<Stop> Stops => stops;

    /// <summary>The user arrived in a folder. `instead` means that this is where they ended up because the current one is gone.</summary>
    public void Visit(string path, bool instead = false) {
      if (instead && Current != null) {
        stops[at] = new Stop(path);
        Tidy();
      }
      if (Current != null && Same(Current.Path, path)) return;
      stops.RemoveRange(at + 1, stops.Count - at - 1);
      stops.Add(new Stop(path));
      if (stops.Count > Max) stops.RemoveAt(0);
      at = stops.Count - 1;
    }

    /// <summary>The user arrived at Previous.</summary>
    public void Back() {
      if (at > 0) at--;
    }

    /// <summary>The user arrived at Next.</summary>
    public void Forward() {
      if (at < stops.Count - 1) at++;
    }

    /// <summary>A folder was renamed or moved. The way back still leads there.</summary>
    public void Moved(string from, string to) => Moved(new[] { (from, to) });

    public void Moved(IEnumerable<(string From, string To)> moves) {
      var follow = new Moves(moves);
      foreach (var stop in stops) stop.Path = follow.Path(stop.Path);
      Tidy();
    }

    /// <summary>Folders that are gone. Leaves out the one the user is in, which they have to leave with Visit(…, instead: true).</summary>
    public void Gone(IEnumerable<string> paths) {
      var gone = new HashSet<string>(paths, Paths.Comparer);
      var current = Current;
      stops.RemoveAll(stop => stop != current && Moves.Above(stop.Path, gone.Contains) != null);
      at = stops.IndexOf(current);
      Tidy();
    }

    /// <summary>The same folder twice in a row would make going back do nothing.</summary>
    private void Tidy() {
      for (var i = stops.Count - 1; i > 0; i--) {
        if (!Same(stops[i].Path, stops[i - 1].Path)) continue;
        stops.RemoveAt(i == at ? i - 1 : i);
        if (i <= at) at--;
      }
    }

    private Stop At(int index) => index >= 0 && index < stops.Count ? stops[index] : null;
    private static bool Same(string a, string b) => Paths.Same(a, b);
  }
}
