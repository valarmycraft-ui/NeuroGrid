using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace NeuroGrid.Core {
  /// <summary>What to look for. Do not change it after the start.</summary>
  public sealed class SearchQuery {
    /// <summary>As for Match: all words, in any order, and patterns such as *.pdf. May be empty if anything else restricts the search.</summary>
    public string Text = "";
    /// <summary>Where to look, with everything below: a folder, or several hosts.</summary>
    public IReadOnlyList<string> Roots = Array.Empty<string>();
    public bool Files = true, Folders = true;
    /// <summary>Also hidden entries, and what is inside hidden folders.</summary>
    public bool Hidden;
    /// <summary>Bytes. As soon as one of them is given, folders are left out, because nobody knows their size.</summary>
    public long? MinSize, MaxSize;
    /// <summary>When it was last modified, UTC, `To` not included.</summary>
    public DateTime? From, To;
    /// <summary>Anything else, such as the kind of file. Asked last. On several background threads at once.</summary>
    public Func<Entry, bool> Where;
    /// <summary>The search ends after so many hits.</summary>
    public int Limit = 500;

    /// <summary>Would find everything, so nothing is searched.</summary>
    public bool IsEmpty => string.IsNullOrWhiteSpace(Text) && MinSize == null && MaxSize == null && From == null && To == null && Where == null || Roots.Count == 0 || !Files && !Folders;
  }

  /// <summary>One search, running or finished. Can be read from any thread.</summary>
  public sealed class Search {
    /// <summary>A slow drive only holds up itself: every root has threads of its own.</summary>
    const int Threads = 4, ThreadsOfMany = 2, Many = 3;
    const int TellTime = 100, PassTime = 400;

    /// <summary>The folders of one root that are still to be searched, nearest first.</summary>
    sealed class Queue {
      public readonly Queue<string> Folders = new Queue<string>();
      public int Busy;
    }

    public readonly SearchQuery Query;
    readonly List<Entry> hits = new List<Entry>();
    readonly Action<Search> changed;
    readonly Timer timer;
    long scanned;
    int unread, told, threads;
    volatile bool over;

    /// <summary>How many names were looked at so far.</summary>
    public long Scanned => Interlocked.Read(ref scanned);
    /// <summary>Folders that could not be read.</summary>
    public int Unread => Volatile.Read(ref unread);
    public int Count { get { lock (hits) return hits.Count; } }
    /// <summary>Finished or cancelled.</summary>
    public bool Done => over;
    public bool Cancelled { get; private set; }
    /// <summary>It ended early because there were too many hits.</summary>
    public bool Limited { get; private set; }

    internal Search(SearchQuery query, Action<Search> changed) {
      Query = query;
      this.changed = changed;
      timer = new Timer(_ => Tell(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>The hits from number `from` on, so that nobody has to fetch the same ones twice. Near ones come first.</summary>
    public List<Entry> Hits(int from = 0) {
      lock (hits) return hits.GetRange(Math.Min(from, hits.Count), Math.Max(0, hits.Count - from));
    }

    public void Cancel() {
      if (over) return;
      Cancelled = true;
      End();
    }

    internal void Run() {
      if (Query.IsEmpty) {
        End();
        return;
      }
      var all = Query.Roots.Select(Paths.Normalize).Distinct(Paths.Comparer).ToList();
      // Nothing is to be found twice.
      var roots = all.Where(root => !all.Any(other => Paths.IsInside(root, other))).ToList();
      var each = roots.Count >= Many ? ThreadsOfMany : Threads;
      threads = roots.Count * each;
      timer.Change(TellTime, TellTime);
      foreach (var root in roots) {
        var queue = new Queue();
        queue.Folders.Enqueue(root);
        for (var i = 0; i < each; i++) {
          Disk.Start("Search " + root, () => {
            try {
              Work(queue);
            } finally {
              if (Interlocked.Decrement(ref threads) == 0) End();
            }
          }, ThreadPriority.BelowNormal);
        }
      }
    }

    void Work(Queue queue) {
      var test = new NameTest(Query.Text);
      using var reader = new FolderReader();
      var below = new List<string>();
      for (;;) {
        string folder;
        lock (queue) {
          while (!over && queue.Folders.Count == 0 && queue.Busy > 0) Monitor.Wait(queue, TellTime);
          if (over || queue.Folders.Count == 0) return;
          folder = queue.Folders.Dequeue();
          queue.Busy++;
        }
        below.Clear();
        try {
          Read(reader, folder, test, below);
        } finally {
          lock (queue) {
            queue.Busy--;
            foreach (var path in below) queue.Folders.Enqueue(path);
            Monitor.PulseAll(queue);
          }
        }
      }
    }

    /// <summary>What it finds in one folder comes in the order of the shelves, "Datei 2" before "Datei 10". From a slow folder it comes in parts.</summary>
    void Read(FolderReader reader, string folder, NameTest test, List<string> below) {
      var count = 0;
      var found = new List<Entry>();
      var since = Environment.TickCount;
      void Pass() {
        found.Sort((a, b) => Paths.Compare(a.Name, b.Name));
        foreach (var entry in found) Add(entry);
        found.Clear();
        since = Environment.TickCount;
      }
      if (reader.Open(folder)) {
        var start = Paths.Join(folder, "");
        while (!over && reader.Next()) {
          count++;
          if (reader.Hidden && !Query.Hidden) continue;
          // Links are found, but not followed.
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
          if (reader.IsFolder && !reader.IsLink) {
            var sub = start + reader.Name.ToString();
            if (!Linux.ShouldSkipInWalk(sub, folder)) below.Add(sub);
          }
#else
          if (reader.IsFolder && !reader.IsLink) below.Add(start + reader.Name.ToString());
#endif
          if (Fits(reader, test)) found.Add(reader.Entry(start));
          if (found.Count >= Query.Limit || found.Count > 0 && unchecked(Environment.TickCount - since) > PassTime) Pass();
        }
      }
      Pass();
      Interlocked.Add(ref scanned, count);
      if (reader.Error != 0) Interlocked.Increment(ref unread);
    }

    bool Fits(FolderReader reader, NameTest test) {
      if (!(reader.IsFolder ? Query.Folders : Query.Files)) return false;
      if (Query.MinSize != null || Query.MaxSize != null) {
        if (reader.IsFolder || reader.IsLink || reader.Size < (Query.MinSize ?? 0) || reader.Size > (Query.MaxSize ?? long.MaxValue)) return false;
      }
      if (Query.From != null || Query.To != null) {
        var modified = reader.Modified;
        if (modified == default || modified < (Query.From ?? DateTime.MinValue) || modified >= (Query.To ?? DateTime.MaxValue)) return false;
      }
      return test.Fits(reader.Name);
    }

    void Add(Entry entry) {
      if (Query.Where != null && !Query.Where(entry)) return;
      lock (hits) {
        if (over || hits.Count >= Query.Limit) return;
        hits.Add(entry);
        if (hits.Count < Query.Limit) return;
        Limited = true;
      }
      End();
    }

    void End() {
      lock (hits) {
        if (over) return;
        over = true;
      }
      // Whoever cancels knows it already.
      if (Cancelled) timer.Dispose();
      else timer.Change(0, Timeout.Infinite);
    }

    void Tell() {
      // One after the other, even if the listener takes its time.
      lock (timer) {
        var end = over;
        if (Cancelled || told < 0) return;
        var count = Count;
        if (!end && count == told) return;
        told = end ? -1 : count;
        if (end) timer.Dispose();
        changed?.Invoke(this);
      }
    }
  }

  /// <summary>Searches for names below folders, one search at a time.</summary>
  public sealed class Searcher : IDisposable {
    readonly object gate = new object();
    bool closed;

    /// <summary>The last search, null before the first one.</summary>
    public Search Current { get; private set; }

    /// <summary>
    /// Begins a search and ends the one before. `changed` is called on a background thread when there are new hits, a few times per second at most, and
    /// once at the end, but not after Cancel. Throws FileTrouble.Invalid if a root is not a path.
    /// </summary>
    public Search Start(SearchQuery query, Action<Search> changed = null) {
      foreach (var root in query.Roots) Paths.Normalize(root);
      var search = new Search(query, changed);
      lock (gate) {
        Current?.Cancel();
        Current = search;
        if (closed) search.Cancel();
        else search.Run();
      }
      return search;
    }

    public void Cancel() {
      lock (gate) Current?.Cancel();
    }

    public void Dispose() {
      lock (gate) {
        closed = true;
        Current?.Cancel();
      }
    }
  }
}
