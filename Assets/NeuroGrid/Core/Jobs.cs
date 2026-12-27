using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NeuroGrid.Core {
  /// <summary>How Jobs touches the drives. Tests replace parts of it to see what happens when something goes wrong.</summary>
  sealed class JobTools {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    /// <summary>Gives something another path on the same volume. Fails with Conflict if there is something, and with NotSameDevice on another volume.</summary>
    public Action<string, string> Move = Win32.Move;
    public FileCopier Copy = Win32.CopyFile;
    public IBin Bin = RecycleBin.Real;
    /// <summary>Free bytes for a folder.</summary>
    public Func<string, long> Free = folder => Win32.Space(folder).Free;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>Gives something another path on the same volume. Fails with Conflict if there is something, and with NotSameDevice on another volume.</summary>
    public Action<string, string> Move = Linux.Move;
    public FileCopier Copy = Linux.CopyFile;
    public IBin Bin = LinuxTrash.Real;
    /// <summary>Free bytes for a folder.</summary>
    public Func<string, long> Free = folder => Linux.Space(folder).Free;
#endif
    /// <summary>The folder for notes about unfinished copies, or null.</summary>
    public string Home;
    /// <summary>Called at the end, when nothing may wait for a drive any longer.</summary>
    public Action LetGo = () => { };
  }

  /// <summary>
  /// Copies, moves, renames, deletes, packs and undoes, one job after the other on a thread of its own. Three rules keep data safe: nothing is ever overwritten,
  /// things are only deleted into the recycle bin, and originals on another drive only go once all of it was copied and checked.
  /// The methods return at once with a job that waits. They only throw FileTrouble for paths and names that make no sense.
  /// </summary>
  public sealed class Jobs : IDisposable {
    const int MaxUndo = 50, MaxRecent = 100;
    /// <summary>At the end: how long to wait while there is still some progress, when to call back a drive that says nothing, and when to give up on it.</summary>
    const int EndMs = 15000, SilentMs = 500, HopelessMs = 1500;
    /// <summary>To undo a copy without a recycle bin, every single file has to be remembered.</summary>
    const int MaxRemembered = 20000;

    /// <summary>Something that was made, to find it again.</summary>
    sealed class Item {
      public string Path;
      public FileId Id;
      public static Item Of(string path) => new Item {
        Path = path,
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        Id = Win32.Look(path).Id,
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        Id = Linux.Look(path).Id,
#endif
      };
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      /// <summary>Something that was taken from another folder. Remembers what was mounted there.</summary>
      public static Item Of(string path, string from) {
        var item = Of(path);
        try {
          item.OldMount = Linux.MountOver(Paths.Parent(from) ?? "/");
        } catch (Fail) {
          // Everything is done already.
        }
        return item;
      }
      /// <summary>Null if unknown.</summary>
      public MountEntry OldMount;
#endif
      /// <summary>Whether it is still what it was.</summary>
      public bool IsStill() {
        try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
          var now = Win32.Look(Path).Id;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
          var now = Linux.Look(Path).Id;
#endif
          return !Id.Known || now.Equals(Id);
        } catch (Fail) {
          return false;
        }
      }
    }

    abstract class Change {
      public Func<string> Label;
      public JobKind Kind;
      /// <summary>In which folders it was done.</summary>
      public List<string> Folders;
      public int Order;
      /// <summary>It has failed before, because the old place cannot be reached.</summary>
      public bool Hopeless;
      /// <summary>All that is left of it was changed by somebody, and the user wanted to keep that.</summary>
      public bool Kept;
    }
    sealed class MoveChange : Change { public List<(string From, Item To)> Moves; }
    sealed class TrashChange : Change { public List<RecycledItem> Items; }
    /// <summary>
    /// Copies and other new things. Tree is null if they were not copied one by one, or if there were too many. Traces is null if they could not be looked at.
    /// </summary>
    sealed class CopyChange : Change { public List<(Item Top, Tree Tree, Traces Traces)> Copies; }
    /// <summary>An empty folder or file.</summary>
    sealed class NewChange : Change { public Item Made; }

    readonly object gate = new object();
    readonly JobTools tools;
    readonly Queue<(Job Job, Action<Job> Work)> waiting = new Queue<(Job, Action<Job>)>();
    readonly List<Job> recent = new List<Job>();
    readonly List<Change> history = new List<Change>();
    readonly Dictionary<Job, Change> undoing = new Dictionary<Job, Change>();
    readonly Dictionary<string, long> capacities = new Dictionary<string, long>(Paths.Comparer);
    readonly TempNotes temps;
    Thread thread;
    Job current;
    int lastId;
    /// <summary>Far from 0, as steps that give way to older ones get lower numbers than those.</summary>
    int lastOrder = 1 << 20;
    bool closed;
    /// <summary>The thread of the jobs, as soon as it runs, and whether it waits for Windows to fill the recycle bin, which cannot be called back.</summary>
    volatile DiskThreads.Known known;
    volatile bool isBinning;

    /// <summary>For the whole program: disposing it also ends everything that waits for a drive.</summary>
    public Jobs() : this(new JobTools { Home = Store.DefaultFolder, LetGo = DiskThreads.LetGo }) { }
    internal Jobs(JobTools tools) => (this.tools, temps) = (tools, new TempNotes(tools.Home));

    /// <summary>A job was added, started or finished, or there is something else to undo. Comes on any thread, without locks. For the progress, look at the job in every frame.</summary>
    public event Action Changed;

    /// <summary>The one that runs, or null.</summary>
    public Job Current {
      get {
        lock (gate) return current;
      }
    }

    /// <summary>The one that runs and those that wait, in their order.</summary>
    public IReadOnlyList<Job> Queue {
      get {
        lock (gate) {
          var list = new List<Job>();
          if (current != null) list.Add(current);
          foreach (var (job, _) in waiting) if (!job.Finished) list.Add(job);
          return list;
        }
      }
    }

    public bool Busy => Queue.Count > 0;

    /// <summary>What has finished in this session, the newest first. At most 100.</summary>
    public IReadOnlyList<Job> Recent {
      get {
        lock (gate) {
          var list = new List<Job>(recent);
          list.Reverse();
          return list;
        }
      }
    }

    /// <summary>What Undo would take back, as in "„a.txt“ kopiert nach „Bilder“". "" if there is nothing. Two steps can have the same text: compare UndoStep.</summary>
    public string UndoLabel {
      get {
        lock (gate) return history.Count == 0 ? "" : history[history.Count - 1].Label();
      }
    }

    /// <summary>The number of what Undo would take back, 0 if there is nothing.</summary>
    public int UndoStep {
      get {
        lock (gate) return history.Count == 0 ? 0 : history[history.Count - 1].Order;
      }
    }

    /// <summary>Whether a name belongs to a copy that is being made at the moment. Such things should not be shown.</summary>
    public static bool IsTemporary(string name) => TempNotes.IsBeingMade(name);

    /// <summary>
    /// Half copies that are still there because NeuroGrid or the computer went down in the middle of a job. Ask once after the start. Nothing is removed by itself: Trash can do
    /// that where there is a recycle bin. Until then, they are seen in their folders like everything else.
    /// </summary>
    public Task<IReadOnlyList<Leftover>> Leftovers(CancellationToken stop = default) => InBackground<IReadOnlyList<Leftover>>(stop, _ => TempNotes.Find(tools.Home));

    /// <summary>
    /// Notes how things are now. Call this before asking the user whether they shall go, and give the answer to Trash. What does not exist is left out.
    /// </summary>
    public static Task<IReadOnlyList<Mark>> Remember(IEnumerable<string> paths, CancellationToken stop = default) {
      var list = Guard.Outermost(paths);
      return InBackground<IReadOnlyList<Mark>>(stop, flow => {
        var marks = new List<Mark>();
        foreach (var path in list) {
          if (flow.Cancelled) throw new Cancelled();
          try {
            marks.Add(Mark.Of(path));
          } catch (Fail) { }
        }
        return marks;
      });
    }

    static Task<T> InBackground<T>(CancellationToken stop, Func<IFlow, T> work) => Task.Run(() => {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.NoDialogs();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.NoDialogs();
#endif
      try {
        return work(new Quiet(stop));
      } catch (Exception error) {
        throw Fail.Public(error);
      }
    });

    // Orders

    public Job Copy(IEnumerable<string> paths, string target, ConflictRule rule = ConflictRule.Rename) {
      var list = Guard.Outermost(paths);
      target = Paths.Normalize(target);
      return Add(JobKind.Copy, list, target, () => L.T(Say.About(list, "wird kopiert", "werden kopiert"), Say.About(list, "is being copied", "are being copied")), job => DoCopy(job, list, target, rule));
    }

    public Job Move(IEnumerable<string> paths, string target, ConflictRule rule = ConflictRule.Rename) {
      var list = Guard.Outermost(paths);
      target = Paths.Normalize(target);
      return Add(JobKind.Move, list, target, () => L.T(Say.About(list, "wird verschoben", "werden verschoben"), Say.About(list, "is being moved", "are being moved")), job => DoMove(job, list, target, rule));
    }

    public Job Rename(string path, string name) {
      path = Paths.Normalize(path);
      CheckName(name);
      return Add(JobKind.Rename, new[] { path }, Paths.Parent(path), () => L.T($"{Say.Quote(path)} wird umbenannt", $"{Say.Quote(path)} is being renamed"), job => DoRename(job, path, name));
    }

    /// <summary>
    /// Into the recycle bin. What does not fit, or has no bin, stays where it is. With `seen` from Remember, everything that is not as it was then stays as well.
    /// </summary>
    public Job Trash(IEnumerable<string> paths, IReadOnlyList<Mark> seen = null) {
      var list = Guard.Outermost(paths);
      Dictionary<string, Mark> marks = null;
      if (seen != null) {
        marks = new Dictionary<string, Mark>();
        foreach (var mark in seen) marks[mark.Path] = mark;
      }
      Fail Check(string path) {
        try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
          if (marks == null || marks.TryGetValue(path, out var mark) && mark.Fits(Win32.Look(path))) return null;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
          if (marks == null || marks.TryGetValue(path, out var mark) && mark.Fits(Linux.Look(path))) return null;
#endif
        } catch (Fail fail) {
          return fail;
        }
        return new Fail(Trouble.Conflict, () => L.T("hat sich seit der Frage geändert und bleibt da", "has changed since you were asked, and stays"));
      }
      return Add(JobKind.Trash, list, null, () => L.T(Say.About(list, "kommt in den Papierkorb", "kommen in den Papierkorb"), Say.About(list, "goes to the recycle bin", "go to the recycle bin")), job => DoTrash(job, list, Check, true));
    }

    public Job NewFolder(string parent, string name) => New(parent, name, true);
    public Job NewTextFile(string parent, string name) => New(parent, name, false);

    Job New(string parent, string name, bool isFolder) {
      parent = Paths.Normalize(parent);
      CheckName(name);
      var path = Paths.Join(parent, name);
      return Add(JobKind.New, new[] { path }, parent, () => L.T($"{Say.Quote(path)} wird angelegt", $"{Say.Quote(path)} is being created"), job => DoNew(job, parent, path, isFolder));
    }

    /// <summary>Brings things from RecycleBin.List back to where they were, next to what may be there now.</summary>
    public Job Restore(IEnumerable<RecycledItem> items) {
      var list = new List<RecycledItem>(items);
      if (list.Count == 0) throw new FileTrouble(Trouble.Invalid, L.T("Nichts ausgewählt", "Nothing is selected"));
      var paths = list.ConvertAll(item => item.Original);
      return Add(JobKind.Restore, paths, null, () => L.T(Say.About(paths, "wird wiederhergestellt", "werden wiederhergestellt"), Say.About(paths, "is being restored", "are being restored")), job => DoRestore(job, list));
    }

    /// <summary>Packs things into a new ZIP archive. ".zip" is added to the name if it is missing.</summary>
    public Job Zip(IEnumerable<string> paths, string targetFolder, string name) {
      var list = Guard.Outermost(paths);
      targetFolder = Paths.Normalize(targetFolder);
      if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) name += ".zip";
      CheckName(name);
      return Add(JobKind.Zip, list, targetFolder, () => L.T(Say.About(list, "wird gepackt", "werden gepackt"), Say.About(list, "is being packed", "are being packed")), job => DoZip(job, list, targetFolder, name));
    }

    /// <summary>Unpacks a ZIP archive into a new folder that is named after it.</summary>
    public Job Unzip(string archive, string targetFolder) {
      archive = Paths.Normalize(archive);
      targetFolder = Paths.Normalize(targetFolder);
      return Add(JobKind.Unzip, new[] { archive }, targetFolder, () => L.T($"{Say.Quote(archive)} wird entpackt", $"{Say.Quote(archive)} is being unpacked"), job => DoUnzip(job, archive, targetFolder));
    }

    /// <summary>
    /// Looks at what Undo would take back and whether somebody has worked on it since. Null if there is nothing to undo. Takes a while for large folders.
    /// Fails with FileTrouble only when cancelled.
    /// </summary>
    public Task<UndoOutlook> LookAtUndo(CancellationToken stop = default) {
      Change change;
      lock (gate) change = history.Count == 0 ? null : history[history.Count - 1];
      return InBackground(stop, flow => {
        if (change == null) return null;
        var outlook = new UndoOutlook { Step = change.Order, Label = change.Label(), Kind = change.Kind, Folder = change.Folders.Count == 1 ? change.Folders[0] : null };
        if (change is CopyChange copies) foreach (var (top, _, traces) in copies.Copies) Compare(top, traces, flow, outlook);
        return outlook;
      });
    }

    static void Compare(Item top, Traces traces, IFlow flow, UndoOutlook outlook) {
      if (!top.IsStill()) {
        outlook.MissingCount += traces?.Count ?? 1;
        return;
      }
      try {
        if (traces != null) traces.Compare(top.Path, flow, outlook);
        else outlook.Unclear = true;
      } catch (Fail) {
        outlook.Unclear = true;
      }
    }

    /// <summary>
    /// Takes back what UndoLabel says at this moment, even if other jobs finish before its turn. Null if there is nothing. Copies that have changed since then stay.
    /// What does not work now stays for another try.
    /// </summary>
    public Job Undo() => Undo(UndoStep);

    /// <summary>
    /// The same for the step the user was asked about, from LookAtUndo. Null if it is not the last one any more. With `evenChanged`, copies go to the recycle bin
    /// even if somebody has worked on them: only after the user has explicitly agreed to that.
    /// </summary>
    public Job Undo(int step, bool evenChanged = false) {
      Change change;
      Job job;
      lock (gate) {
        if (history.Count == 0 || closed) return null;
        change = history[history.Count - 1];
        if (change.Order != step) return null;
        history.RemoveAt(history.Count - 1);
        job = Enqueue(JobKind.Undo, Array.Empty<string>(), null, () => L.T("Rückgängig: ", "Undo: ") + change.Label(), doing => DoUndo(doing, change, evenChanged));
        undoing[job] = change;
      }
      Changed?.Invoke();
      return job;
    }

    static void CheckName(string name) {
      var problem = Names.Problem(name);
      if (problem != "") throw new FileTrouble(Trouble.Invalid, problem);
    }

    Job Add(JobKind kind, IReadOnlyList<string> sources, string target, Func<string> label, Action<Job> work) {
      Job job;
      lock (gate) {
        if (closed) throw new ObjectDisposedException(nameof(Jobs));
        job = Enqueue(kind, sources, target, label, work);
      }
      Changed?.Invoke();
      return job;
    }

    Job Enqueue(JobKind kind, IReadOnlyList<string> sources, string target, Func<string> label, Action<Job> work) {
      var job = new Job(++lastId, kind, sources, target, label, Stop);
      waiting.Enqueue((job, work));
      if (thread == null) {
        thread = new Thread(Loop) { IsBackground = true, Name = "NeuroGrid Jobs" };
        thread.Start();
      }
      Monitor.PulseAll(gate);
      return job;
    }

    void Stop(Job job) {
      lock (gate) {
        if (job.Finished) return;
        job.AskToStop();
        if (job == current) return;
        job.Stopped = true;
        job.End(JobState.Cancelled);
        Remember(job);
        if (undoing.Remove(job, out var change)) PutBack(change);
      }
      job.Announce();
      Changed?.Invoke();
    }

    void Remember(Job job) {
      recent.Add(job);
      if (recent.Count > MaxRecent) recent.RemoveAt(0);
    }

    /// <summary>
    /// Stops the running job, drops the waiting ones and waits until everything is tidied up. If a drive does not answer, it gives up after 1.5 seconds; what is left there then
    /// is in Leftovers at the next start.
    /// </summary>
    public void Dispose() {
      Job[] rest;
      lock (gate) {
        if (closed) return;
        closed = true;
        rest = new Job[waiting.Count];
        var i = 0;
        foreach (var (job, _) in waiting) rest[i++] = job;
        current?.AskToStop();
        Monitor.PulseAll(gate);
      }
      foreach (var job in rest) Stop(job);
      tools.LetGo();
      if (thread == null) return;
      long begin = Disk.Now, heard = begin, called = begin;
      var beats = -1;
      while (!thread.Join(20)) {
        var now = Disk.Now;
        if (isBinning || known == null || known.Beats != beats) {
          beats = known?.Beats ?? -1;
          heard = called = now;
        }
        if (now - heard > HopelessMs || now - begin > EndMs) {
          DiskThreads.GiveUp(known);
          return;
        }
        if (now - called <= SilentMs) continue;
        called = now;
        DiskThreads.CallBack(known);
      }
    }

    void Loop() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.NoDialogs();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.NoDialogs();
#endif
      // It has to tidy up at the end, so it is only called back if it is stuck.
      DiskThreads.Spare(true);
      known = DiskThreads.Mine;
      try {
        Work();
      } finally {
        temps.Dispose();
        DiskThreads.Leave();
      }
    }

    void Work() {
      for (;;) {
        Job job;
        Action<Job> work;
        lock (gate) {
          while (waiting.Count == 0 && !closed) Monitor.Wait(gate);
          if (waiting.Count == 0) return;
          (job, work) = waiting.Dequeue();
          if (job.Finished) continue;
          current = job;
          undoing.Remove(job);
          job.Start();
        }
        Changed?.Invoke();
        capacities.Clear();
        try {
          work(job);
        } catch (Cancelled) {
          job.Stopped = true;
        } catch (Exception error) {
          job.Problem(Fail.Text(error));
        }
        temps.Close();
        lock (gate) {
          job.End(job.Stopped ? JobState.Cancelled : job.ProblemCount == 0 ? JobState.Done : job.Achieved ? JobState.Partly : JobState.Failed);
          current = null;
          Remember(job);
        }
        job.Announce();
        Changed?.Invoke();
      }
    }

    // Helpers

    /// <summary>What was done can be undone from now on. `places` are things in the folders where it was done.</summary>
    void Keep(Job job, IEnumerable<string> places, Change change) {
      change.Kind = job.Kind;
      change.Folders = Above(places);
      lock (gate) {
        change.Order = ++lastOrder;
        PutBack(change);
      }
    }

    static List<string> Above(IEnumerable<string> paths) {
      var folders = new List<string>();
      var seen = new HashSet<string>(Paths.Comparer);
      foreach (var path in paths) if (Paths.Parent(path) is string folder && seen.Add(folder)) folders.Add(folder);
      return folders;
    }

    /// <summary>„Bilder“, or how many folders things are in.</summary>
    static string Folders(IReadOnlyList<string> folders) => folders.Count == 1 ? Say.Quote(folders[0]) : L.T($"{folders.Count} Ordnern", $"{folders.Count} folders");

    /// <summary>To where it was among the others, or behind all of them.</summary>
    void PutBack(Change change, bool last = false) {
      lock (gate) {
        if (last) change.Order = history.Count == 0 ? change.Order : Math.Min(change.Order, history[0].Order - 1);
        var at = history.Count;
        while (at > 0 && history[at - 1].Order > change.Order) at--;
        history.Insert(at, change);
        if (history.Count > MaxUndo) history.RemoveAt(0);
      }
    }

    /// <summary>Does something with each thing. A problem with one of them does not keep the others from their turn.</summary>
    static void Each<T>(Job job, IReadOnlyList<T> things, Func<T, string> path, Action<T> work) {
      foreach (var thing in things) {
        if (job.WantsToStop) {
          job.Stopped = true;
          return;
        }
        try {
          work(thing);
        } catch (Cancelled) {
          job.Stopped = true;
        } catch (Exception error) {
          var text = Fail.Text(error);
          var file = path(thing);
          job.Problem(() => Say.About(file, text()));
          if (error is Gone) job.PlaceGone = true;
        }
      }
    }

    /// <summary>Says what was done, and which things got another name because theirs was taken.</summary>
    static void Tell(Job job, List<(string From, string To)> placed, Func<string> one, Func<string> many) {
      if (placed.Count == 0) return;
      var names = placed.ConvertAll(pair => pair.From);
      var renamed = placed.FindAll(pair => Paths.Name(pair.From) != Paths.Name(pair.To));
      job.Tell(() => {
        var text = $"{Say.Things(names)} {(names.Count == 1 ? one() : many())}.";
        if (renamed.Count == 0) return text;
        if (renamed.Count > 1) return text + L.T($" {renamed.Count} heißen anders, weil ihr Name schon vergeben war.", $" {renamed.Count} have another name because theirs was taken.");
        return text + L.T($" {Say.Quote(renamed[0].From)} heißt dort {Say.Quote(renamed[0].To)}, weil der Name schon vergeben war.", $" {Say.Quote(renamed[0].From)} is called {Say.Quote(renamed[0].To)} there because the name was taken.");
      });
    }

    void TellLeft(Job job, Tree tree, string temp, string left) {
      if (left == null) {
        temps.Settled(temp);
        return;
      }
      job.Remains = true;
      job.Problem(() => L.T($"{Say.Quote(tree.From)}: eine unfertige Kopie ließ sich nicht löschen: {left}", $"{Say.Quote(tree.From)}: an unfinished copy could not be removed: {left}"));
    }

    /// <summary>Not even whether it is there can be told if the drive is gone.</summary>
    static string Remainder(string temp) {
      try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        return Win32.Exists(temp) ? temp : null;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        return Linux.Exists(temp) ? temp : null;
#endif
      } catch (Fail) {
        return temp;
      }
    }

    Transfer.Copying How(Job job) => new Transfer.Copying { Flow = job, Copier = tools.Copy, Finishing = () => job.Enter(JobStep.Finishing) };

    /// <summary>Copies a tree under a temporary name and publishes it. Returns the new path, or null if the name is taken and the rule is to skip.</summary>
    string Place(Job job, Tree tree, string folder, string name, ConflictRule rule, Transfer.Copying how, Action check = null) {
      // Even if this fails, the half of it may have been seen there.
      job.Touch(folder);
      job.Enter(JobStep.Working);
      var temp = temps.New(folder);
      try {
        Transfer.CopyTree(tree, temp, Paths.Join(folder, name), how);
      } catch {
        TellLeft(job, tree, temp, Remainder(temp));
        throw;
      }
      string path = null;
      try {
        check?.Invoke();
        path = Transfer.Publish(tree, folder, name, rule);
      } finally {
        TellLeft(job, tree, temp, path == null ? Transfer.Discard(tree) : null);
      }
      return path;
    }

    // Copying and moving

    void DoCopy(Job job, List<string> paths, string target, ConflictRule rule) {
      var real = Guard.Target(target);
      paths = Guard.Distinct(paths);
      var ready = new List<(Tree Tree, List<Func<string>> Missing)>();
      long bytes = 0;
      var items = 0;
      Each(job, paths, path => path, path => {
        Guard.Source(path, real);
        // Better now than after copying all of it.
        if (rule == ConflictRule.Skip && ExistsP(Paths.Join(target, Paths.Name(path)))) {
          job.Leave();
          return;
        }
        var missing = new List<Func<string>>();
        var tree = Transfer.Collect(path, job, missing);
        ready.Add((tree, missing));
        bytes += tree.Bytes;
        items += tree.Parts.Count;
      });
      if (job.WantsToStop) throw new Cancelled();
      job.Expect(bytes, items);
      if (ready.Count == 0) return;
      Guard.Space(bytes, tools.Free(target));

      var placed = new List<(string From, string To)>();
      var copies = new List<(Item, Tree, Traces)>();
      var bare = 0;
      Each(job, ready, next => next.Tree.From, next => {
        var (tree, missing) = next;
        var how = How(job);
        how.Skipped = missing;
        how.StreamsLost = _ => bare++;
        var to = Place(job, tree, target, Paths.Name(tree.From), rule, how);
        if (to == null) {
          job.Leave();
          return;
        }
        job.Achieved = true;
        job.Result(to);
        placed.Add((tree.From, to));
        if (missing.Count > 0) {
          job.Problem(() => {
            var first = new List<string>();
            for (var i = 0; i < Math.Min(3, missing.Count); i++) first.Add(missing[i]());
            var more = missing.Count > 3 ? L.T($" und {missing.Count - 3} weitere", $" and {missing.Count - 3} more") : "";
            return L.T($"In der Kopie von {Say.Quote(tree.From)} fehlt etwas: ", $"Something is missing in the copy of {Say.Quote(tree.From)}: ") + string.Join(", ", first) + more;
          });
        }
        copies.Add((Item.Of(to), tree.Parts.Count > MaxRemembered ? null : tree, Traces.OfCopy(tree)));
      });
      if (bare > 0) job.Problem(() => bare == 1 ? L.T("Zusatzdaten einer Datei lassen sich dort nicht speichern", "Additional data of one file cannot be stored there") : L.T($"Zusatzdaten von {bare} Dateien lassen sich dort nicht speichern", $"Additional data of {bare} files cannot be stored there"));
      Tell(job, placed, () => L.T($"ist nach {Say.Quote(target)} kopiert", $"was copied to {Say.Quote(target)}"), () => L.T($"sind nach {Say.Quote(target)} kopiert", $"were copied to {Say.Quote(target)}"));
      if (copies.Count == 0) return;
      var names = placed.ConvertAll(pair => pair.To);
      Keep(job, names, new CopyChange { Label = () => L.T($"{Say.Things(names)} kopiert nach {Say.Quote(target)}", $"{Say.Things(names)} copied to {Say.Quote(target)}"), Copies = copies });
    }

    void DoMove(Job job, List<string> paths, string target, ConflictRule rule) {
      var real = Guard.Target(target);
      paths = Guard.Distinct(paths);
      var placed = new List<(string From, string To)>();
      var moves = new List<(string, Item)>();
      void Placed(string from, string to) {
        job.Achieved = true;
        job.Result(to);
        job.Gone(from, to);
        placed.Add((from, to));
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        moves.Add((from, Item.Of(to)));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        moves.Add((from, Item.Of(to, from)));
#endif
      }
      // What only gets another path is quick, so it goes first. The rest is counted before anything is copied.
      var far = new List<Tree>();
      Each(job, paths, path => path, path => {
        Guard.Touchable(path);
        Guard.Source(path, real);
        if (Guard.IsThere(path, real)) throw new Fail(Trouble.Conflict, () => L.T("liegt schon hier", "is already here"));
        if (rule == ConflictRule.Skip && ExistsP(Paths.Join(target, Paths.Name(path)))) {
          job.Leave();
          job.Next();
          return;
        }
        var to = MoveNear(job, path, target, Paths.Name(path), rule, out var isFar);
        if (isFar) {
          far.Add(Transfer.Collect(path, job));
          return;
        }
        job.Next();
        if (to == null) job.Leave();
        else Placed(path, to);
      });
      if (far.Count > 0 && !job.WantsToStop) {
        long bytes = 0;
        var items = 0;
        foreach (var tree in far) {
          bytes += tree.Bytes;
          items += tree.Parts.Count;
        }
        job.Expect(bytes, items);
        try {
          Guard.Space(bytes, tools.Free(target));
          Each(job, far, tree => tree.From, tree => {
            var to = MoveFar(job, tree, target, Paths.Name(tree.From), rule);
            if (to == null) job.Leave();
            else Placed(tree.From, to);
          });
        } catch (Fail fail) {
          job.Problem(Fail.Text(fail));
        }
      } else if (far.Count == 0) {
        job.Expected(0);
      }
      if (job.WantsToStop && placed.Count < paths.Count) job.Stopped = true;
      Tell(job, placed, () => L.T($"ist nach {Say.Quote(target)} verschoben", $"was moved to {Say.Quote(target)}"), () => L.T($"sind nach {Say.Quote(target)} verschoben", $"were moved to {Say.Quote(target)}"));
      if (moves.Count == 0) return;
      var names = placed.ConvertAll(pair => pair.From);
      var from = Above(names);
      Keep(job, placed.ConvertAll(pair => pair.To), new MoveChange { Label = () => L.T($"{Say.Things(names)} aus {Folders(from)} verschoben nach {Say.Quote(target)}", $"{Say.Things(names)} moved from {Folders(from)} to {Say.Quote(target)}"), Moves = moves });
    }

    static bool ExistsP(string path) =>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.Exists(path);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.Exists(path);
#endif

    static FileFacts LookP(string path) =>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.Look(path);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.Look(path);
#endif

    static FileFacts LookThroughP(string path) =>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.LookThrough(path);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.LookThrough(path);
#endif

    static void FlushP(string path) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.Flush(path);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.Flush(path);
#endif
    }

    static void CreateFolderP(string path) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.CreateFolder(path);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.CreateFolder(path);
#endif
    }

    static void CreateFileP(string path) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.Create(path).Dispose();
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.Create(path).Dispose();
#endif
    }

    /// <summary>Only for what NeuroGrid has made itself.</summary>
    static bool DeleteP(string path, Func<FileFacts, bool> still) =>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.Delete(path, still);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.Delete(path, still, true);
#endif

    static void PatientlyP(Action attempt) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Win32.Patiently(attempt);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Linux.Patiently(attempt);
#endif
    }

    /// <summary>Gives something a place in another folder of the same volume. `isFar` if it is not the same.</summary>
    string MoveNear(Job job, string path, string folder, string name, ConflictRule rule, out bool isFar) {
      isFar = false;
      var facts = LookP(path);
      (job as IFlow).At(Paths.Name(path));
      try {
        var to = Transfer.WithFreeName(folder, name, facts.IsFolder, rule, free => tools.Move(path, free));
        if (to == null) return null;
        job.Touch(Paths.Parent(path));
        job.Touch(folder);
        return to;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      } catch (Fail fail) when (fail.Code == Win32.NotSameDevice) {
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      } catch (Fail fail) when (fail.Code == Linux.NotSameDevice) {
#endif
        isFar = true;
        return null;
      }
    }

    /// <summary>To another drive: copies all of it, makes sure that it has arrived, and only then removes the originals.</summary>
    string MoveFar(Job job, Tree tree, string folder, string name, ConflictRule rule) {
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      Transfer.EnsureRemovable(tree);
#endif
      var how = How(job);
      how.Strict = true;
      var to = Place(job, tree, folder, name, rule, how, () => {
        // Nothing was deleted yet, so the copies are not needed.
        if (job.WantsToStop) throw new Cancelled();
        if (!Transfer.OriginalsUnchanged(tree, job)) throw new Fail(Trouble.Other, () => L.T("hat sich währenddessen geändert und bleibt, wo es war", "has changed meanwhile and stays where it was"));
      });
      if (to == null) return null;
      try {
        // The new name has to be on the drive as well.
        FlushP(to);
      } catch (Fail) { }
      job.Touch(Paths.Parent(tree.From));
      CarryOver(tree);
      var (left, changed) = Transfer.RemoveOriginals(tree, job);
      if (left > 0) job.Problem(() => changed
        ? L.T($"{Say.Quote(tree.From)}: ist kopiert, hat sich währenddessen aber geändert. Das Geänderte liegt noch am alten Ort", $"{Say.Quote(tree.From)}: was copied, but has changed meanwhile. What has changed is still at its old place")
        : L.T($"{Say.Quote(tree.From)}: ist kopiert, ließ sich am alten Ort aber nicht ganz löschen", $"{Say.Quote(tree.From)}: was copied, but could not be removed completely from its old place"));
      return to;
    }

    string MoveInto(Job job, string path, string folder, string name) {
      var to = MoveNear(job, path, folder, name, ConflictRule.Rename, out var isFar);
      if (!isFar) return to;
      var tree = Transfer.Collect(path, job);
      job.Expect(tree.Bytes, tree.Parts.Count);
      Guard.Space(tree.Bytes, tools.Free(folder));
      return MoveFar(job, tree, folder, name, ConflictRule.Rename);
    }

    /// <summary>What is known about something for undoing would be lost with a copy, which is another file for Windows.</summary>
    void CarryOver(Tree tree) {
      var items = new Dictionary<FileId, List<Item>>();
      void Note(Item item) {
        if (!item.Id.Known) return;
        if (!items.TryGetValue(item.Id, out var same)) items[item.Id] = same = new List<Item>();
        same.Add(item);
      }
      lock (gate) {
        foreach (var change in history) {
          if (change is MoveChange move) foreach (var (_, to) in move.Moves) Note(to);
          else if (change is CopyChange copy) foreach (var (top, _, _) in copy.Copies) Note(top);
          else if (change is NewChange made) Note(made.Made);
        }
        foreach (var change in undoing.Values) {
          if (change is MoveChange move) foreach (var (_, to) in move.Moves) Note(to);
          else if (change is CopyChange copy) foreach (var (top, _, _) in copy.Copies) Note(top);
          else if (change is NewChange made) Note(made.Made);
        }
      }
      if (items.Count == 0) return;
      foreach (var part in tree.Parts) {
        try {
          if (!items.TryGetValue(LookP(tree.FromOf(part)).Id, out var known)) continue;
          var id = LookP(tree.ToOf(part)).Id;
          foreach (var item in known) item.Id = id;
        } catch (Fail) { }
      }
    }

    void DoRename(Job job, string path, string name) {
      Guard.Touchable(path);
      var to = Paths.Join(Paths.Parent(path), name);
      job.Expected(0);
      if (to != path) {
        try {
          tools.Move(path, to);
        } catch (Fail fail) when (fail.Kind == Trouble.Conflict) {
          throw new Fail(Trouble.Conflict, () => L.T($"{Say.Quote(to)} gibt es hier schon", $"{Say.Quote(to)} already exists here"));
        }
        job.Achieved = true;
        job.Touch(Paths.Parent(path));
        job.Gone(path, to);
        Keep(job, new[] { to }, new MoveChange { Label = () => L.T($"{Say.Quote(path)} umbenannt in {Say.Quote(to)}", $"{Say.Quote(path)} renamed to {Say.Quote(to)}"), Moves = new List<(string, Item)> { (path, Item.Of(to)) } });
      }
      job.Next();
      job.Result(to);
      job.Tell(() => L.T($"{Say.Quote(path)} heißt jetzt {Say.Quote(to)}.", $"{Say.Quote(path)} is now called {Say.Quote(to)}."));
    }

    void DoNew(Job job, string parent, string path, bool isFolder) {
      Guard.Target(parent);
      job.Expected(0);
      try {
        if (isFolder) CreateFolderP(path);
        else CreateFileP(path);
      } catch (Fail fail) when (fail.Kind == Trouble.Conflict || ExistsP(path)) {
        throw new Fail(Trouble.Conflict, () => L.T($"{Say.Quote(path)} gibt es hier schon", $"{Say.Quote(path)} already exists here"));
      }
      job.Achieved = true;
      job.Next();
      job.Touch(parent);
      job.Result(path);
      job.Tell(() => L.T($"{Say.Quote(path)} ist angelegt.", $"{Say.Quote(path)} was created."));
      Keep(job, new[] { path }, new NewChange { Label = () => L.T($"{Say.Quote(path)} angelegt in {Say.Quote(parent)}", $"{Say.Quote(path)} created in {Say.Quote(parent)}"), Made = Item.Of(path) });
    }

    // Recycle bin

    /// <summary>Asks only once per job.</summary>
    long Capacity(string root) {
      if (capacities.TryGetValue(root, out var capacity)) return capacity;
      try {
        return capacities[root] = tools.Bin.Capacity(root);
      } catch (Exception) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        throw new Fail(Trouble.Other, () => L.T("Windows gibt gerade keine Auskunft über den Papierkorb. Versuch es gleich noch einmal", "Windows says nothing about the recycle bin at the moment. Try again in a moment"));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        throw new Fail(Trouble.Other, () => L.T("Der Papierkorb ist gerade nicht erreichbar. Versuch es gleich noch einmal", "The recycle bin cannot be reached at the moment. Try again in a moment"));
#endif
      }
    }

    /// <summary>`check` says why something may not go after all. It is asked again right before that. `isOrder` is false for deletions that undo something themselves.</summary>
    List<string> DoTrash(Job job, List<string> paths, Func<string, Fail> check, bool isOrder) {
      paths = Guard.Distinct(paths);
      job.Handled = 0;
      var bins = new Dictionary<string, List<(string Path, string Real, long Bytes)>>(Paths.Comparer);
      var volumes = new Dictionary<string, string>(Paths.Comparer);
      var odd = new Dictionary<string, string>();
      Each(job, paths, path => path, path => {
        var real = Guard.Trashable(path, volumes);
        if (check(path) is { } objection) throw objection;
        var root = Guard.VolumeRoot(real, volumes);
        var capacity = Capacity(root);
        if (capacity == 0) throw Guard.NoBin(root);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        var tree = Transfer.Collect(real, job);
        var bytes = tree.Bytes;
        if (tree.Parts.Find(part => RecycleBin.IsOdd(Paths.Name(tree.FromOf(part)))) is { } trap) odd[real] = Paths.Name(tree.FromOf(trap));
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        // It only gets another path, so what is inside and whether that can be read does not matter.
        var bytes = capacity >= LinuxTrash.NoLimit ? 0 : Transfer.Collect(real, job).Bytes;
#endif
        // Windows would delete it for good.
        if (bytes > capacity) throw Guard.TooLargeForBin(root);
        if (!bins.TryGetValue(root, out var list)) bins[root] = list = new List<(string, string, long)>();
        list.Add((path, real, bytes));
      });
      if (job.WantsToStop) throw new Cancelled();
      var given = new Dictionary<string, string>();
      var all = new List<string>();
      foreach (var pair in bins) {
        long sum = 0;
        foreach (var (_, _, bytes) in pair.Value) sum += bytes;
        if (sum > Capacity(pair.Key)) {
          // Windows would throw out what came into the bin right before.
          var names = pair.Value.ConvertAll(item => item.Path);
          job.Problem(() => $"{Say.Things(names)}: {Guard.TooLargeForBin(pair.Key).Message}");
          continue;
        }
        foreach (var (path, real, _) in pair.Value) {
          given[real] = path;
          all.Add(real);
        }
      }
      if (isOrder) job.Expect(0, all.Count);
      var gone = new List<string>();
      var items = new List<RecycledItem>();
      if (all.Count > 0) {
        isBinning = true;
        try {
          tools.Bin.Trash(all, real => check(given[real]), () => job.WantsToStop, (real, item, fail) => {
            var path = given[real];
            job.Next();
            (job as IFlow).At(Paths.Name(path));
            // Windows gives other reasons for this, or none.
            if (fail != null && fail.Kind != Trouble.Conflict && odd.TryGetValue(real, out var name)) fail = CannotTake(path, name);
            if (fail != null || ExistsP(real)) {
              job.Problem(() => $"{Say.Quote(path)}: {(fail != null ? fail.Message : L.T("ließ sich nicht löschen", "could not be deleted"))}");
              return;
            }
            job.Achieved = true;
            job.Touch(Paths.Parent(path));
            gone.Add(path);
            if (item != null) items.Add(item);
          });
        } catch (Exception error) when (gone.Count > 0) {
          job.Problem(Fail.Text(error));
        } finally {
          isBinning = false;
        }
      }
      job.Handled = gone.Count;
      if (job.WantsToStop && gone.Count < all.Count) job.Stopped = true;
      if (gone.Count == 0) return gone;
      if (isOrder) job.Tell(() => L.T(Say.About(gone, "ist im Papierkorb.", "sind im Papierkorb."), Say.About(gone, "is in the recycle bin.", "are in the recycle bin.")));
      if (items.Count < gone.Count) job.Problem(() => L.T("Im Papierkorb ist nicht alles wiederzufinden. Sieh bitte selbst dort nach", "Not everything can be found again in the recycle bin. Please have a look there yourself"));
      if (items.Count == 0 || !isOrder) return gone;
      var labels = items.ConvertAll(item => item.Original);
      var from = Above(labels);
      Keep(job, labels, new TrashChange { Label = () => L.T($"{Say.Things(labels)} aus {Folders(from)} gelöscht", $"{Say.Things(labels)} deleted from {Folders(from)}"), Items = items });
      return gone;
    }

    static Fail CannotTake(string path, string name) => new Fail(Trouble.Invalid, () => Paths.Name(path) == name
      ? L.T("Windows kann etwas mit diesem Namen nicht in den Papierkorb legen. Benenne es erst um", "Windows cannot move something with this name to the recycle bin. Rename it first")
      : L.T($"darin ist „{name}“, und mit so einem Namen kann Windows es nicht in den Papierkorb legen. Benenne das erst um", $"“{name}” is in it, and with such a name Windows cannot move it to the recycle bin. Rename that first"));

    void DoRestore(Job job, List<RecycledItem> items) {
      job.Expected(0);
      var made = new List<(Item, Tree, Traces)>();
      var placed = new List<(string From, string To)>();
      Each(job, items, item => item.Original, item => {
        job.Next();
        var to = BringBack(job, item);
        placed.Add((item.Original, to));
        made.Add((Item.Of(to), null, Traces.Of(to)));
      });
      Tell(job, placed, () => L.T("ist wieder da", "is back"), () => L.T("sind wieder da", "are back"));
      if (made.Count == 0) return;
      var names = placed.ConvertAll(pair => pair.To);
      var folders = Above(names);
      Keep(job, names, new CopyChange { Label = () => L.T($"{Say.Things(names)} wiederhergestellt in {Folders(folders)}", $"{Say.Things(names)} restored to {Folders(folders)}"), Copies = made });
    }

    /// <summary>Takes something out of the bin again. Its description goes last.</summary>
    string BringBack(Job job, RecycledItem item) {
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      // The bin of a drive goes and comes with it.
      if (item.Mount != null && !ExistsP(item.Data) && !Linux.IsMountPoint(item.Mount, true)) throw new Gone();
#endif
      if (!ExistsP(item.Data)) throw new Fail(Trouble.NotFound, () => L.T("ist nicht mehr im Papierkorb", "is no longer in the recycle bin"));
      // Another thing may have taken the name in the bin since the list was read.
      var now = item.Info == null ? null : RecycleBin.Read(item.Info);
      if (now == null || !Paths.Same(now.Original, item.Original) || now.Deleted != item.Deleted) throw new Fail(Trouble.NotFound, () => L.T("ist nicht mehr im Papierkorb", "is no longer in the recycle bin"));
      var folder = Paths.Parent(item.Original);
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      // The bin was where the thing was. If that is another drive now, the right one is missing there. The thing itself may be a link to anywhere.
      if (Linux.MountOver(folder).MountPoint != Linux.MountOver(Paths.Parent(item.Data)).MountPoint) throw new Gone();
#endif
      MakeFolder(folder);
      Guard.Target(folder);
      (job as IFlow).At(item.Name);
      var to = Transfer.WithFreeName(folder, item.Name, item.IsFolder, ConflictRule.Rename, free => tools.Move(item.Data, free));
      try {
        DeleteP(item.Info, facts => !facts.IsFolder && !facts.IsLink);
      } catch (Fail) { }
      job.Achieved = true;
      job.Touch(folder);
      job.Result(to);
      return to;
    }

    /// <summary>The folder something should go back to is gone and cannot be made again, as when its drive was unplugged.</summary>
    sealed class Gone : Exception {
      public override string Message => L.T("der alte Ort ist nicht erreichbar", "the old place cannot be reached");
    }

#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
    /// <summary>
    /// Without its drive, a path simply leads to the one below. What went back there would be hidden as soon as the drive is mounted again. Another source can be the same
    /// drive, plugged in again, but then the folder is still there.
    /// </summary>
    static void EnsureSameDrive(MountEntry then, string folder) {
      if (then == null) return;
      var now = Linux.MountOver(folder);
      if (now.MountPoint != then.MountPoint || now.Source != then.Source && !ExistsP(folder)) throw new Gone();
    }
#endif

    internal static void MakeFolder(string folder) {
      try {
        if (LookThroughP(folder).IsFolder) return;
        throw new Gone();
      } catch (Fail fail) {
        var above = Paths.Parent(folder);
        if (fail.Kind != Trouble.NotFound || above == null) throw new Gone();
        MakeFolder(above);
        try {
          CreateFolderP(folder);
        } catch (Fail) {
          throw new Gone();
        }
      }
    }

    // Undo

    void DoUndo(Job job, Change change, bool evenChanged) {
      Change left = null;
      var wasKept = change.Kept;
      if (change is MoveChange move) left = UndoMove(job, move);
      else if (change is TrashChange trash) left = UndoTrash(job, trash);
      else if (change is NewChange made) left = UndoNew(job, made);
      else if (change is CopyChange copy) {
        try {
          left = UndoCopy(job, copy, evenChanged);
        } catch (Exception error) {
          left = copy;
          if (error is Cancelled) job.Stopped = true;
          else job.Problem(Fail.Text(error));
        }
      }
      if (left == null) return;
      if (left.Hopeless && job.PlaceGone) {
        job.Problem(() => L.T("NeuroGrid versucht das nicht noch einmal, damit ältere Änderungen an die Reihe kommen", "NeuroGrid does not try this again, so that older changes get their turn"));
        return;
      }
      left.Hopeless = job.PlaceGone;
      // Whoever keeps it again wants to get to what was done before.
      PutBack(left, left.Kept && !job.Achieved && wasKept);
    }

    static Fail Replaced() => new Fail(Trouble.NotFound, () => L.T("ist nicht mehr da oder wurde ersetzt", "is gone or was replaced"));

    Change UndoMove(Job job, MoveChange change) {
      var rest = new List<(string From, Item To)>(change.Moves);
      var order = new List<(string From, Item To)>(change.Moves);
      order.Reverse();
      job.Expect(0, order.Count);
      var placed = new List<(string From, string To)>();
      Each(job, order, move => move.To.Path, move => {
        var (from, to) = move;
        if (!to.IsStill()) {
          rest.Remove(move);
          throw Replaced();
        }
        var folder = Paths.Parent(from);
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        EnsureSameDrive(to.OldMount, folder);
#endif
        MakeFolder(folder);
        var back = Paths.Same(folder, Paths.Parent(to.Path)) ? RenameBack(job, to.Path, from) : MoveInto(job, to.Path, folder, Paths.Name(from));
        rest.Remove(move);
        job.Achieved = true;
        job.Next();
        job.Result(back);
        job.Gone(to.Path, back);
        placed.Add((from, back));
      });
      Tell(job, placed, () => L.T("ist wieder am alten Ort", "is back at its old place"), () => L.T("sind wieder am alten Ort", "are back at their old place"));
      if (rest.Count == 0) return null;
      change.Moves = rest;
      return change;
    }

    /// <summary>Takes back a new name. Says so if the old one is taken by now.</summary>
    string RenameBack(Job job, string path, string from) {
      job.Touch(Paths.Parent(from));
      if (Paths.Same(path, from)) {
        // Only other capitals: for Windows the name is taken, but by the thing itself.
        try {
          tools.Move(path, from);
          return from;
        } catch (Fail fail) when (fail.Kind == Trouble.Conflict) { }
      }
      return Transfer.WithFreeName(Paths.Parent(from), Paths.Name(from), LookP(path).IsFolder, ConflictRule.Rename, free => tools.Move(path, free));
    }

    Change UndoTrash(Job job, TrashChange change) {
      var rest = new List<RecycledItem>(change.Items);
      job.Expect(0, rest.Count);
      var placed = new List<(string From, string To)>();
      Each(job, change.Items, item => item.Original, item => {
        job.Next();
        try {
          placed.Add((item.Original, BringBack(job, item)));
          rest.Remove(item);
        } catch (Fail fail) when (fail.Kind == Trouble.NotFound) {
          rest.Remove(item);
          throw;
        }
      });
      Tell(job, placed, () => L.T("ist wieder da", "is back"), () => L.T("sind wieder da", "are back"));
      if (rest.Count == 0) return null;
      change.Items = rest;
      return change;
    }

    /// <summary>Only takes away what is still empty, so nothing can be lost.</summary>
    static Change UndoNew(Job job, NewChange change) {
      var path = change.Made.Path;
      job.Expect(0, 1);
      if (!change.Made.IsStill()) throw new Fail(Trouble.NotFound, () => $"{Say.Quote(path)}: {Replaced().Message}");
      var gone = false;
      try {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if (Win32.Streams(path).Count == 0) gone = Win32.Delete(path, facts => !facts.IsLink && facts.Size == 0);
      } catch (Fail fail) when (fail.Code == Win32.FolderNotEmpty) { }
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        if (Linux.Xattrs(path).Count == 0) gone = Linux.Delete(path, facts => !facts.IsLink && facts.Size == 0);
      } catch (Fail fail) when (fail.Code == Linux.FolderNotEmpty) { }
#endif
      if (!gone) throw new Fail(Trouble.Conflict, () => L.T($"{Say.Quote(path)} ist nicht mehr leer und bleibt da", $"{Say.Quote(path)} is not empty any more and stays"));
      job.Achieved = true;
      job.Next();
      job.Touch(Paths.Parent(path));
      job.Tell(() => L.T($"{Say.Quote(path)} ist wieder weg.", $"{Say.Quote(path)} is gone again."));
      return null;
    }

    /// <summary>
    /// Copies go into the bin, and if someone has worked on them, only if the user has agreed to that. Without a bin, only untouched copies of originals that are still there go.
    /// </summary>
    Change UndoCopy(Job job, CopyChange change, bool evenChanged) {
      List<(Item Top, Tree Tree, Traces Traces)> rest = new List<(Item, Tree, Traces)>(), kept = new List<(Item, Tree, Traces)>();
      var binned = new List<string>();
      var volumes = new Dictionary<string, string>(Paths.Comparer);
      Fail Check(string path) => change.Copies.Exists(copy => copy.Top.Path == path && copy.Top.IsStill()) ? null : Replaced();
      foreach (var copy in change.Copies) {
        var path = copy.Top.Path;
        if (!copy.Top.IsStill()) {
          job.Problem(() => $"{Say.Quote(path)}: {Replaced().Message}");
          continue;
        }
        if (!evenChanged) {
          var now = new UndoOutlook();
          Compare(copy.Top, copy.Traces, job, now);
          if (now.Touched) {
            job.Problem(() => $"{Say.Quote(path)}: {Since(now)}");
            // It can still go later, if the user agrees to that then.
            kept.Add(copy);
            continue;
          }
        }
        rest.Add(copy);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        var root = Guard.VolumeRoot(Paths.Join(Win32.RealPath(Paths.Parent(path)), Paths.Name(path)), volumes);
        if (!Win32.IsNetwork(root) && Capacity(root) > 0) binned.Add(path);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        var root = Guard.VolumeRoot(Paths.Join(Linux.RealPath(Paths.Parent(path) ?? "/"), Paths.Name(path)), volumes);
        if (!Linux.IsNetwork(root) && Capacity(root) > 0) binned.Add(path);
#endif
      }
      job.Expect(0, rest.Count);
      var removed = new List<string>();
      if (binned.Count > 0) {
        var trial = new List<string>();
        var used = new Dictionary<string, long>(Paths.Comparer);
        foreach (var path in binned) if (Fits(job, path, used, volumes)) trial.Add(path);
        if (trial.Count > 0) removed.AddRange(DoTrash(job, trial, Check, false));
      }
      rest.RemoveAll(copy => removed.Contains(copy.Top.Path));

      // What does not fit into the bin is treated as if there was none.
      foreach (var copy in rest.ToArray()) {
        var path = copy.Top.Path;
        if (job.Stopped || job.WantsToStop) {
          job.Stopped = true;
          break;
        }
        job.Touch(Paths.Parent(path));
        if (copy.Tree == null) {
          job.Problem(() => L.T($"{Say.Quote(path)}: kommt nicht in den Papierkorb, und endgültig löscht NeuroGrid nichts. Das bleibt da", $"{Say.Quote(path)}: does not get into the recycle bin, and NeuroGrid deletes nothing for good. It stays"));
        } else {
          job.Expect(copy.Tree.Bytes, copy.Tree.Parts.Count);
          bool clean;
          try {
            // It stays in the list if this is stopped, so that the rest can be removed later.
            clean = Transfer.RemoveCopy(copy.Tree, job);
          } catch (Cancelled) {
            job.Stopped = true;
            job.HalfGone = job.DoneItems > 0;
            break;
          }
          if (clean) {
            job.Achieved = true;
            removed.Add(path);
          } else {
            job.Problem(() => L.T($"{Say.Quote(path)}: geändert, oder das Original fehlt. Das bleibt da", $"{Say.Quote(path)}: changed, or the original is missing. It stays"));
          }
        }
        rest.Remove(copy);
      }
      if (removed.Count > 0) job.Tell(() => L.T(Say.About(removed, "ist wieder weg.", "sind wieder weg."), Say.About(removed, "is gone again.", "are gone again.")));
      change.Kept = rest.Count == 0;
      rest.AddRange(kept);
      if (rest.Count == 0) return null;
      change.Copies = rest;
      return change;
    }

    static string Since(UndoOutlook now) {
      if (now.ChangedCount + now.AddedCount == 0) return L.T("ob daran gearbeitet wurde, ist nicht zu erkennen. Das bleibt da", "it cannot be told whether somebody has worked on it. It stays");
      if (now.ChangedCount == 0) return L.T(now.AddedCount == 1 ? "darin ist etwas Neues. Das bleibt da" : $"darin sind {now.AddedCount} neue Dinge. Das bleibt da", now.AddedCount == 1 ? "there is something new in it. It stays" : $"there are {now.AddedCount} new things in it. It stays");
      return L.T("wurde seitdem geändert und bleibt da", "was changed since then and stays");
    }

    /// <summary>Whether something still fits into its bin, together with what is counted in `used` already.</summary>
    bool Fits(Job job, string path, Dictionary<string, long> used, Dictionary<string, string> volumes) {
      try {
        var root = Guard.VolumeRoot(Guard.Trashable(path, volumes), volumes);
        used.TryGetValue(root, out var sum);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        sum += Transfer.Collect(path, job).Bytes;
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
        if (Capacity(root) >= LinuxTrash.NoLimit) return true;
        sum += Transfer.Collect(path, job).Bytes;
#endif
        if (sum > Capacity(root)) return false;
        used[root] = sum;
        return true;
      } catch (Fail) {
        return false;
      }
    }

    // Archives

    void DoZip(Job job, List<string> paths, string target, string name) {
      Guard.Target(target);
      paths = Guard.Distinct(paths);
      var trees = new List<Tree>();
      long bytes = 0;
      var items = 0;
      var missing = new List<Func<string>>();
      Each(job, paths, path => path, path => {
        if (Paths.IsRoot(path)) throw new Fail(Trouble.Invalid, () => L.T("Laufwerke lassen sich so nicht packen", "drives cannot be packed like this"));
        var tree = Transfer.Collect(path, job, missing);
        trees.Add(tree);
        bytes += tree.Bytes;
        items += tree.Parts.Count;
      });
      if (job.WantsToStop) throw new Cancelled();
      if (trees.Count == 0) return;
      job.Expect(bytes, items);
      job.Touch(target);
      var temp = temps.New(target);
      string to = null;
      var bare = 0;
      try {
        Archives.Write(trees, temp, job, missing, _ => bare++, () => job.Enter(JobStep.Finishing));
        to = Transfer.WithFreeName(target, name, false, ConflictRule.Rename, free => tools.Move(temp, free));
      } finally {
        if (to == null) DropFile(job, temp);
        else temps.Settled(temp);
      }
      if (bare > 0) job.Problem(() => bare == 1 ? L.T("Zusatzdaten von 1 Element fehlen im Archiv, denn ZIP kann sie nicht aufnehmen", "Additional data of 1 item is missing in the archive, as ZIP cannot hold it") : L.T($"Zusatzdaten von {bare} Elementen fehlen im Archiv, denn ZIP kann sie nicht aufnehmen", $"Additional data of {bare} items is missing in the archive, as ZIP cannot hold it"));
      foreach (var text in missing) job.Problem(text);
      Made(job, to, () => L.T($"{Say.Quote(to)} ist gepackt.", $"{Say.Quote(to)} was packed."), () => L.T($"{Say.Quote(to)} gepackt in {Say.Quote(target)}", $"{Say.Quote(to)} packed in {Say.Quote(target)}"), Traces.Of(to));
    }

    void DropFile(Job job, string temp) {
      try {
        if (ExistsP(temp)) PatientlyP(() => DeleteP(temp, facts => !facts.IsFolder && !facts.IsLink));
        temps.Settled(temp);
      } catch (Fail) {
        job.Remains = true;
        job.Problem(() => L.T($"Eine unfertige Datei ließ sich nicht löschen: {temp}", $"An unfinished file could not be removed: {temp}"));
      }
    }

    void DoUnzip(Job job, string archive, string target) {
      Guard.Target(target);
      var missing = new List<Func<string>>();
      job.Touch(target);
      var tree = new Tree { From = archive };
      string to = null;
      var temp = temps.New(target);
      try {
        Archives.Extract(archive, temp, tree, job, missing, (bytes, items) => {
          Guard.Space(bytes, tools.Free(target) - Archives.Reserve);
          job.Expect(bytes, items);
        });
        job.Enter(JobStep.Finishing);
        var name = Names.Split(Paths.Name(archive), false).Stem.TrimEnd('.', ' ');
        to = Transfer.Publish(tree, target, Names.Problem(name) == "" ? name : L.T("Archiv", "Archive"), ConflictRule.Rename);
      } finally {
        TellLeft(job, tree, temp, to == null && tree.To != null ? Transfer.Discard(tree) : null);
      }
      foreach (var text in missing) job.Problem(text);
      Made(job, to, () => L.T($"{Say.Quote(archive)} ist nach {Say.Quote(to)} entpackt.", $"{Say.Quote(archive)} was unpacked to {Say.Quote(to)}."), () => L.T($"{Say.Quote(archive)} entpackt nach {Say.Quote(target)}", $"{Say.Quote(archive)} unpacked to {Say.Quote(target)}"), Traces.OfCopy(tree));
    }

    void Made(Job job, string path, Func<string> message, Func<string> label, Traces traces) {
      job.Achieved = true;
      job.Result(path);
      job.Tell(message);
      Keep(job, new[] { path }, new CopyChange { Label = label, Copies = new List<(Item, Tree, Traces)> { (Item.Of(path), null, traces) } });
    }
  }
}
