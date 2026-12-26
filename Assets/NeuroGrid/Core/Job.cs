using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace NeuroGrid.Core {
  public enum JobKind { Copy, Move, Rename, Trash, New, Restore, Zip, Unzip, Undo }

  public enum JobState {
    Waiting, Running,
    /// <summary>Everything worked, and Windows has confirmed it.</summary>
    Done,
    /// <summary>Some of it worked. Problems says what did not.</summary>
    Partly,
    /// <summary>Nothing worked, and nothing was changed.</summary>
    Failed,
    /// <summary>Stopped by the user. Results may still have what was finished before.</summary>
    Cancelled,
  }

  public enum JobStep {
    /// <summary>Looking at what there is to do. The totals are not known yet.</summary>
    Counting,
    Working,
    /// <summary>All bytes are there. Now they are checked and get their real names, or originals are removed.</summary>
    Finishing,
  }

  /// <summary>
  /// One order to Jobs, from waiting to its end. All of it can be read from any thread at any time, without locks that last.
  /// Texts are in the language of the moment they are read. Paths in the lists are the ones that were given, not resolved.
  /// </summary>
  public sealed class Job : IFlow {
    const int MaxProblems = 200;
    /// <summary>The speed is that of the last few seconds. Before the first is over, it would only be a guess.</summary>
    const double SampleSeconds = 0.25, WindowSeconds = 3, FirstSeconds = 1;

    readonly object gate = new object();
    readonly TaskCompletionSource<Job> finished = new TaskCompletionSource<Job>(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Action<Job> stop;
    readonly Func<string> label;
    readonly Log<Func<string>> problems = new Log<Func<string>>();
    readonly Log<string> results = new Log<string>(), folders = new Log<string>();
    readonly Log<(string From, string To)> moved = new Log<(string, string)>();
    readonly HashSet<string> known = new HashSet<string>(Paths.Comparer);
    readonly Stopwatch clock = new Stopwatch();
    volatile int state, step;
    volatile bool cancelled;
    long totalBytes = -1, doneBytes, copiedBytes, speed;
    int totalItems, doneItems, missing;
    volatile string current = "";
    Func<string> message = () => "";
    string[] problemTexts;
    int problemsFor = -1;
    double sampleAt;
    readonly Queue<(double At, long Bytes)> samples = new Queue<(double, long)>();

    internal Job(int id, JobKind kind, IReadOnlyList<string> sources, string target, Func<string> label, Action<Job> stop) {
      (Id, Kind, Sources, Target, this.label, this.stop) = (id, kind, sources, target, label, stop);
      totalItems = sources.Count;
    }

    public int Id { get; }
    public JobKind Kind { get; }
    /// <summary>What it is about. Empty for Undo.</summary>
    public IReadOnlyList<string> Sources { get; }
    /// <summary>The folder where something goes to, or null.</summary>
    public string Target { get; }
    /// <summary>What it does, as in "„Bild.jpg“ wird kopiert".</summary>
    public string Label => label();
    public JobState State => (JobState)state;
    public JobStep Step => (JobStep)step;
    public bool Finished => state > (int)JobState.Running;
    /// <summary>Finished also counts for jobs that were cancelled or failed; it never throws. Continuations run on any thread.</summary>
    public Task<Job> Ending => finished.Task;

    /// <summary>Bytes that have to be copied. -1 as long as that is unknown, 0 if nothing has to be copied, as when moving on the same drive.</summary>
    public long TotalBytes => Interlocked.Read(ref totalBytes);
    /// <summary>Bytes that have arrived. Can go down a little if a file has to be given up.</summary>
    public long DoneBytes => Interlocked.Read(ref doneBytes);
    /// <summary>Files, folders and links including everything inside, or only the things that were asked for if they are handled as a whole.</summary>
    public int TotalItems => Volatile.Read(ref totalItems);
    public int DoneItems => Volatile.Read(ref doneItems);
    /// <summary>Of the last seconds while running, 0 in the first moment, when nothing can be said yet, or nothing arrives any more. At the end the average of the whole job.</summary>
    public double BytesPerSecond {
      get {
        var value = BitConverter.Int64BitsToDouble(Interlocked.Read(ref speed));
        if (Finished) return value;
        double idle;
        lock (gate) idle = clock.Elapsed.TotalSeconds - sampleAt;
        // Without news there is no new measurement, but it surely has become slower.
        return idle < 1.5 ? value : idle > 15 ? 0 : value * Math.Exp(1.5 - idle);
      }
    }
    /// <summary>Null if unknown.</summary>
    public double? SecondsLeft {
      get {
        long total = TotalBytes, done = DoneBytes;
        var rate = BytesPerSecond;
        return State != JobState.Running || total <= 0 || rate < 1 ? (double?)null : Math.Max(0, total - done) / rate;
      }
    }
    /// <summary>The file or folder it is at, or "".</summary>
    public string CurrentName => current;
    /// <summary>What has become of it, for people. "" while it runs.</summary>
    public string Message => Volatile.Read(ref message)();
    /// <summary>What did not work, one text for each thing. At most 200.</summary>
    public IReadOnlyList<string> Problems {
      get {
        var list = problems.All;
        lock (gate) {
          var version = list.Length * 2 + (L.English ? 1 : 0);
          if (problemTexts == null || problemsFor != version) {
            problemTexts = Array.ConvertAll(list, text => text());
            problemsFor = version;
          }
          return problemTexts;
        }
      }
    }
    /// <summary>Where the things are now: copies, moved, renamed, new or restored ones.</summary>
    public IReadOnlyList<string> Results => results.All;
    /// <summary>What has another path now, for everybody who remembers paths.</summary>
    public IReadOnlyList<(string From, string To)> Moved => moved.All;
    /// <summary>Folders whose content has changed.</summary>
    public IReadOnlyList<string> Folders => folders.All;
    /// <summary>Things that were left out because of ConflictRule.Skip.</summary>
    public int Skipped { get; private set; }
    /// <summary>It was asked to stop, but still tidies up.</summary>
    public bool Cancelling => cancelled && !Finished;

    /// <summary>Stops it at the next safe point and removes what is half finished. A job that still waits ends at once. Does not wait.</summary>
    public void Cancel() => stop(this);

    // For Jobs

    internal bool WantsToStop => cancelled;
    bool IFlow.Cancelled => cancelled;
    internal void AskToStop() => cancelled = true;
    /// <summary>Something was left undone because of that.</summary>
    internal bool Stopped;
    /// <summary>Something has changed on the drive.</summary>
    internal bool Achieved;
    /// <summary>Some of a copy is already gone, but not all of it.</summary>
    internal bool HalfGone;
    /// <summary>The place something should go back to cannot be reached.</summary>
    internal bool PlaceGone;
    /// <summary>Half of a copy could not be removed.</summary>
    internal bool Remains;
    /// <summary>How many of the sources have gone where they should. -1 if it is the number of Results.</summary>
    internal int Handled = -1;
    internal int ProblemCount => problems.Count + missing;

    internal void Start() {
      state = (int)JobState.Running;
      clock.Start();
    }

    /// <summary>Now it is known what there is to do.</summary>
    internal void Expect(long bytes, int items) {
      Interlocked.Exchange(ref totalBytes, bytes);
      Interlocked.Exchange(ref doneBytes, 0);
      Volatile.Write(ref totalItems, items);
      Volatile.Write(ref doneItems, 0);
      step = (int)JobStep.Working;
      lock (gate) {
        samples.Clear();
        Sample(clock.Elapsed.TotalSeconds);
        Interlocked.Exchange(ref speed, 0);
      }
    }

    void Sample(double now) {
      sampleAt = now;
      samples.Enqueue((now, copiedBytes));
    }
    internal void Enter(JobStep now) => step = (int)now;

    void IFlow.Bytes(long more) {
      Interlocked.Add(ref doneBytes, more);
      copiedBytes += more;
      lock (gate) {
        var now = clock.Elapsed.TotalSeconds;
        if (samples.Count > 0 && now - sampleAt < SampleSeconds) return;
        Sample(now);
        while (now - samples.Peek().At > WindowSeconds && samples.Count > 2) samples.Dequeue();
        var (since, bytes) = samples.Peek();
        if (now - since >= FirstSeconds) Interlocked.Exchange(ref speed, BitConverter.DoubleToInt64Bits(Math.Max(0, copiedBytes - bytes) / (now - since)));
      }
    }
    void IFlow.At(string name) {
      current = name;
      DiskThreads.Beat();
    }
    void IFlow.Step() => Interlocked.Increment(ref doneItems);
    internal void Next() => Interlocked.Increment(ref doneItems);
    /// <summary>What is left out does not have to arrive any more.</summary>
    internal void Expected(long bytes) => Interlocked.Exchange(ref totalBytes, bytes);

    internal void Problem(Func<string> text) {
      if (problems.Count < MaxProblems) problems.Add(text);
      else missing++;
    }
    internal void Leave() => Skipped++;
    internal void Result(string path) => results.Add(path);
    internal void Gone(string from, string to) => moved.Add((from, to));
    internal void Touch(string folder) {
      if (folder != null && known.Add(folder)) folders.Add(folder);
    }
    internal void Tell(Func<string> text) => Volatile.Write(ref message, text);

    internal void End(JobState how) {
      var seconds = clock.Elapsed.TotalSeconds;
      clock.Stop();
      Interlocked.Exchange(ref speed, BitConverter.DoubleToInt64Bits(copiedBytes > 0 && seconds > 0 ? copiedBytes / seconds : 0));
      current = "";
      var before = message;
      var stopped = how == JobState.Cancelled;
      var list = problems.All;
      var more = list.Length - 3 + missing;
      var skipped = Skipped;
      Tell(() => {
        var parts = new List<string>();
        if (stopped) parts.Add(L.T("Abgebrochen.", "Cancelled."));
        var done = before();
        if (done != "") parts.Add(done);
        if (stopped && Undone() is string rest && rest != "") parts.Add(rest);
        if (skipped > 0) parts.Add(skipped == 1 ? L.T("1 übersprungen, weil es den Namen dort schon gibt.", "1 skipped because its name already exists there.") : L.T($"{skipped} übersprungen, weil es die Namen dort schon gibt.", $"{skipped} skipped because their names already exist there."));
        if (list.Length > 0) {
          var texts = new List<string>();
          for (var i = 0; i < Math.Min(3, list.Length); i++) texts.Add(list[i]());
          parts.Add(string.Join("; ", texts) + (more > 0 ? L.T($" … und {more} weitere Probleme", $" … and {more} more problems") : ""));
        }
        return string.Join(" ", parts);
      });
      state = (int)how;
    }

    /// <summary>What a stopped job has left as it was.</summary>
    string Undone() {
      var count = Handled < 0 ? results.Count : Handled;
      var left = Sources.Count - count - Skipped;
      // Then the problems tell it better.
      if (left <= 0 && Kind != JobKind.Undo || Remains) return "";
      string There(string german, string english, string germanMany, string englishMany) => Say.Items(left) + " " + (left == 1 ? L.T(german, english) : L.T(germanMany, englishMany));
      switch (Kind) {
        case JobKind.Copy: case JobKind.Zip: case JobKind.Unzip:
          var folder = Paths.Parent(Sources[0]);
          var originals = Sources.Count > 1 || folder == null ? L.T("Die Originale sind unverändert.", "The originals are unchanged.")
            : L.T($"{Say.Quote(Sources[0])} liegt unverändert in {Say.Quote(folder)}.", $"{Say.Quote(Sources[0])} is unchanged in {Say.Quote(folder)}.");
          return (count == 0 ? L.T("Am Ziel ist nichts angelegt. ", "Nothing was created at the target. ") : There("ist nicht kopiert. ", "was not copied. ", "sind nicht kopiert. ", "were not copied. ")) + originals;
        case JobKind.Move:
          if (count > 0) return There("ist, wo es war.", "is where it was.", "sind, wo sie waren.", "are where they were.");
          return L.T("Am Ziel ist nichts angelegt. ", "Nothing was created at the target. ") + Say.About(Sources, L.T("ist, wo es war.", "is where it was."), L.T("sind, wo sie waren.", "are where they were."));
        case JobKind.Trash:
          return There("ist nicht gelöscht.", "was not deleted.", "sind nicht gelöscht.", "were not deleted.");
        case JobKind.Restore:
          return There("ist noch im Papierkorb.", "is still in the recycle bin.", "sind noch im Papierkorb.", "are still in the recycle bin.");
        default:
          return HalfGone ? L.T("Ein Teil der Kopie ist schon weg. Noch einmal „Rückgängig“ entfernt auch den Rest. Die Originale sind unverändert.", "Part of the copy is already gone. “Undo” once more removes the rest as well. The originals are unchanged.")
            : Achieved ? "" : L.T("Es ist nichts geändert.", "Nothing was changed.");
      }
    }

    /// <summary>Separate from End, so that Jobs knows about it before anybody else does.</summary>
    internal void Announce() => finished.TrySetResult(this);

    /// <summary>A list that one thread writes and others read.</summary>
    sealed class Log<T> {
      readonly List<T> list = new List<T>();
      T[] copy = Array.Empty<T>();
      public int Count {
        get {
          lock (list) return list.Count;
        }
      }
      public void Add(T item) {
        lock (list) list.Add(item);
      }
      public T[] All {
        get {
          lock (list) return copy.Length == list.Count ? copy : copy = list.ToArray();
        }
      }
    }
  }
}
