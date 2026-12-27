using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Everything that changes files: looks ahead, asks, starts the job, and tells what has become of it, also of jobs others have started.
  /// What the bag gives away leaves it when the job starts. Whatever does not arrive comes back.
  /// </summary>
  public sealed class Transfers : ITransfers, IDisposable {
    /// <summary>Whoever answers later than this gets a second look first, because the folders may have changed.</summary>
    const float FreshSeconds = 15;
    /// <summary>A check that takes longer than this is mentioned.</summary>
    const float QuietSeconds = 0.6f;
    const int MaxMessage = 320;

    /// <summary>One intent with what stands in its way.</summary>
    sealed class Plan {
      public Intent Intent;
      public string Target;
      public List<BagItem> Items;
      public List<Conflict> Found;
      /// <summary>What cannot be done at all, and why nothing can.</summary>
      public List<Conflict> Blocked = new List<Conflict>();
      public Conflict Never;
      public List<BagItem> Ready = new List<BagItem>();
      public List<Conflict> Taken = new List<Conflict>(), Here = new List<Conflict>(), Online = new List<Conflict>();
      public bool Possible => Never == null && Ready.Count > 0;
      public bool Smooth => Possible && Blocked.Count + Taken.Count + Here.Count + Online.Count == 0;
    }

    sealed class Flight {
      public Job Job;
      public List<BagItem> Items;
    }

    readonly List<Flight> flights = new List<Flight>();
    readonly HashSet<int> told = new HashSet<int>();
    CancellationTokenSource looking;
    float lookingSince;
    bool mentioned;

    /// <summary>Sources and target are being checked at the moment.</summary>
    public bool Checking => looking != null;

    public Transfers() {
      Ng.Jobs.Changed += Heard;
      Simulation.On("collect", line => Read(line, entries => Collect(entries, IntentOf(line))));
      Simulation.On("place", line => Place((string)line["folder"]));
      Simulation.On("drop", line => Read(line, entries => Drop((string)line["folder"], entries)));
      Simulation.On("trash", line => Read(line, Trash));
      Simulation.On("undo", line => Undo());
    }

    internal static Intent IntentOf(JObject line) => (string)line["intent"] == "Move" ? Intent.Move : Intent.Copy;

    /// <summary>For the simulation: the entries of {"paths":[...]}.</summary>
    internal static void Read(JObject line, Action<IReadOnlyList<Entry>> then) {
      var paths = line["paths"].ToObject<string[]>();
      After(Task.Run(() => (IReadOnlyList<Entry>)paths.Select(Disk.Look).ToList()), then, error => Debug.LogException(error));
    }

    public void Update(float dt) {
      if (looking == null || mentioned || Time.unscaledTime - lookingSince < QuietSeconds) return;
      mentioned = true;
      Ng.Dialogs?.Notice(L.T("Ich prüfe, ob alles passt …", "Checking whether everything fits …"));
    }

    public void Dispose() {
      Ng.Jobs.Changed -= Heard;
      looking?.Cancel();
      looking = null;
    }

    /// <summary>Goes on with the result on the main thread.</summary>
    static void After<T>(Task<T> task, Action<T> done, Action<Exception> failed) => task.ContinueWith(ended => Main.Post(() => {
      if (Main.Ending) return;
      if (ended.IsFaulted) failed(ended.Exception.GetBaseException());
      else if (!ended.IsCanceled) done(ended.Result);
    }), TaskScheduler.Default);

    static void Complain(string text) {
      Ng.Sound?.Play(Cue.Error);
      Ng.Dialogs?.Notice(text, NoticeKind.Bad);
    }

    // --- Into the bag ---

    public void Collect(IReadOnlyList<Entry> entries, Intent intent) => Collect(entries, intent, false);

    /// <summary>`seen`: the user has put them in with their own hand. Then only what did not fit in is worth a word.</summary>
    internal void Collect(IReadOnlyList<Entry> entries, Intent intent, bool seen) {
      if (entries == null || entries.Count == 0) {
        Ng.Dialogs?.Notice(L.T("Zeig erst auf etwas oder markiere es.", "Point at something or select it first."));
        return;
      }
      var refused = Ng.Bag.Put(entries, intent);
      // Something that was in the bag before can be refused too, if its folder joined it now.
      var taken = entries.Count(entry => Ng.Bag.Find(entry.Path) != null);
      if (taken > 0) Ng.Sound?.Play(Cue.Bag);
      var texts = new List<string>();
      if (taken > 0 && !seen) {
        var what = taken == 1 ? FlowText.Name(entries.First(entry => Ng.Bag.Find(entry.Path) != null).Name) : FlowText.Items(taken);
        texts.Add(intent == Intent.Copy ? L.T($"{what} zum Kopieren in der DataBag.", $"{what} in the DataBag, to be copied.") : L.T($"{what} zum Verschieben in der DataBag.", $"{what} in the DataBag, to be moved."));
      }
      if (refused.Any(entry => Paths.IsRoot(entry.Path))) texts.Add(L.T("Laufwerke passen nicht hinein.", "Drives do not fit in."));
      var covered = refused.Count(entry => !Paths.IsRoot(entry.Path));
      if (covered > 0) texts.Add(covered == 1 ? L.T("1 Element ist mit seinem Ordner schon drin.", "1 item is already in there with its folder.") : L.T($"{covered} Elemente sind mit ihrem Ordner schon drin.", $"{covered} items are already in there with their folder."));
      if (texts.Count > 0) Ng.Dialogs?.Notice(string.Join(" ", texts), taken > 0 ? NoticeKind.Info : NoticeKind.Bad);
    }

    // --- Down in a folder ---

    public void Place(string targetFolder, IReadOnlyList<BagItem> items = null) {
      items ??= Ng.Bag.Items;
      if (items.Count == 0) {
        Ng.Dialogs?.Notice(L.T("Die DataBag ist leer.", "The DataBag is empty."));
        return;
      }
      if (!IsPlace(targetFolder)) return;
      Look(targetFolder, items, plans => Ask(plans, false));
    }

    /// <summary>Things were let go over a folder without saying what for: asks whether to copy or move them, and starts that.</summary>
    public void Drop(string targetFolder, IReadOnlyList<Entry> entries) {
      if (entries.Count == 0 || !IsPlace(targetFolder)) return;
      var now = DateTime.UtcNow;
      var both = entries.Select(entry => new BagItem(entry, Intent.Copy, now)).Concat(entries.Select(entry => new BagItem(entry, Intent.Move, now))).ToList();
      Look(targetFolder, both, plans => {
        var possible = plans.Where(plan => plan.Possible).ToList();
        if (possible.Count == 0) {
          Refuse(plans.GetRange(0, 1));
          return;
        }
        var lines = new List<string> { What(plans[0].Items), From(plans[0].Items), To(targetFolder) };
        if (possible.Any(plan => plan.Taken.Count > 0)) lines.Add(L.T("Dort sind schon Namen vergeben. Was damit geschehen soll, frage ich dich danach.", "Some names are taken there. You will be asked about them next."));
        foreach (var plan in plans) if (!plan.Possible) lines.Add((plan.Intent == Intent.Copy ? L.T("Kopieren geht nicht: ", "Cannot copy: ") : L.T("Verschieben geht nicht: ", "Cannot move: ")) + Reason(plan));
        var answers = possible.Select(plan => new Answer(Verb(plan.Intent), () => {
          var one = new List<Plan> { plan };
          if (plan.Smooth) Begin(one, ConflictRule.Rename);
          else Ask(one, false);
        })).ToList();
        answers.Add(new Answer(L.T("Abbrechen", "Cancel")));
        Ng.Sound?.Play(Cue.Ask);
        Ng.Dialogs?.Ask(entries.Count == 1 ? L.T("Was soll damit geschehen?", "What shall happen to it?") : L.T("Was soll mit ihnen geschehen?", "What shall happen to them?"), string.Join("\n", lines), answers.ToArray());
      });
    }

    static bool IsPlace(string folder) {
      if (!string.IsNullOrEmpty(folder)) return true;
      Complain(L.T("Hier lässt sich nichts ablegen. Betritt erst ein Laufwerk oder einen Ordner.", "Nothing can be put down here. Enter a drive or folder first."));
      return false;
    }

    /// <summary>Checks everything in the background. Only the latest wish counts.</summary>
    void Look(string target, IReadOnlyList<BagItem> items, Action<List<Plan>> then) {
      looking?.Cancel();
      var mine = looking = new CancellationTokenSource();
      (lookingSince, mentioned) = (Time.unscaledTime, false);
      var plans = new[] { Intent.Copy, Intent.Move }.Select(intent => new Plan { Intent = intent, Target = target, Items = items.Where(item => item.Intent == intent).ToList() }).Where(plan => plan.Items.Count > 0).ToList();
      var tasks = plans.Select(plan => Task.Run(() => Conflicts.Check(plan.Items.Select(item => item.Entry.Path), target, plan.Intent == Intent.Move, mine.Token))).ToArray();
      After(Task.WhenAll(tasks), found => {
        if (looking != mine) return;
        looking = null;
        for (var i = 0; i < plans.Count; i++) Sort(plans[i], found[i]);
        then(plans);
      }, error => {
        if (looking != mine) return;
        looking = null;
        if (error is FileTrouble { Kind: Trouble.Cancelled }) return;
        if (!(error is FileTrouble)) Debug.LogException(error);
        Complain(error.Message);
      });
    }

    static void Sort(Plan plan, List<Conflict> found) {
      plan.Found = found;
      var out_ = new HashSet<string>(Paths.Comparer);
      foreach (var one in found) {
        if (one.Blocks && Paths.Same(one.Path, plan.Target)) plan.Never ??= one;
        else if (one.Blocks) {
          plan.Blocked.Add(one);
          out_.Add(one.Path);
        } else if (one.Kind == ConflictKind.NameTaken) plan.Taken.Add(one);
        else if (one.Kind == ConflictKind.SameFolder) plan.Here.Add(one);
        else plan.Online.Add(one);
      }
      foreach (var item in plan.Items) if (!out_.Contains(item.Entry.Path)) plan.Ready.Add(item);
    }

    static string Verb(Intent intent) => intent == Intent.Copy ? L.T("Kopieren", "Copy") : L.T("Verschieben", "Move");
    static string Reason(Plan plan) => plan.Never?.Text ?? (plan.Blocked.Count > 0 ? List(plan.Blocked) : "");

    static string What(IReadOnlyList<BagItem> items) => L.T("Was: ", "What: ") + FlowText.Things(items.Select(item => item.Entry).ToList());
    static string From(IReadOnlyList<BagItem> items) {
      var folders = items.Select(item => Paths.Parent(item.Entry.Path) ?? "").Distinct(Paths.Comparer).ToList();
      return L.T("Von: ", "From: ") + (folders.Count == 1 ? FlowText.Short(folders[0]) : L.T($"{folders.Count} verschiedenen Ordnern, etwa {FlowText.Short(folders[0], 30)}", $"{folders.Count} different folders, such as {FlowText.Short(folders[0], 30)}"));
    }
    static string To(string target) => L.T("Nach: ", "To: ") + FlowText.Short(target);

    static string List(IReadOnlyList<Conflict> conflicts) {
      var texts = conflicts.Take(3).Select(one => one.Text).ToList();
      if (conflicts.Count > 3) texts.Add(L.T($"und {conflicts.Count - 3} weitere", $"and {conflicts.Count - 3} more"));
      return string.Join("; ", texts);
    }
    static string NamesOf(IReadOnlyList<Conflict> conflicts) {
      var text = string.Join(", ", conflicts.Take(3).Select(one => FlowText.Name(Paths.Name(one.Path))));
      return conflicts.Count > 3 ? text + L.T($" und {conflicts.Count - 3} weitere", $" and {conflicts.Count - 3} more") : text;
    }

    /// <summary>Says exactly what is going to happen, and asks what to do about names that are taken.</summary>
    void Ask(List<Plan> plans, bool changed) {
      var possible = plans.Where(plan => plan.Possible).ToList();
      if (possible.Count == 0) {
        Refuse(plans);
        return;
      }
      var ready = possible.SelectMany(plan => plan.Ready).ToList();
      var taken = possible.SelectMany(plan => plan.Taken).ToList();
      var here = possible.SelectMany(plan => plan.Here).ToList();
      var online = possible.SelectMany(plan => plan.Online).ToList();

      var lines = new List<string>();
      if (changed) lines.Add(L.T("Inzwischen hat sich etwas geändert. Bitte schau noch einmal hin.", "Something has changed meanwhile. Please have another look."));
      if (possible.Count == 1) lines.Add(What(possible[0].Ready));
      else foreach (var plan in possible) lines.Add(Verb(plan.Intent) + ": " + FlowText.Things(plan.Ready.Select(item => item.Entry).ToList()));
      lines.Add(From(ready));
      lines.Add(To(plans[0].Target));
      if (taken.Count > 0) {
        lines.Add(taken.Count == 1
          ? L.T($"Den Namen {NamesOf(taken)} gibt es dort schon. Überschrieben wird nichts.", $"The name {NamesOf(taken)} is taken there. Nothing will be overwritten.")
          : L.T($"{taken.Count} Namen gibt es dort schon: {NamesOf(taken)}. Überschrieben wird nichts.", $"{taken.Count} names are taken there: {NamesOf(taken)}. Nothing will be overwritten."));
      }
      if (here.Count > 0) {
        lines.Add(here.Count == 1
          ? L.T($"{NamesOf(here)} liegt schon hier. Die Kopie bekommt einen neuen Namen.", $"{NamesOf(here)} is already here. The copy gets a new name.")
          : L.T($"{here.Count} liegen schon hier. Ihre Kopien bekommen neue Namen.", $"{here.Count} are already here. Their copies get new names."));
      }
      if (online.Count > 0) lines.Add(List(online) + ".");
      var left = plans.SelectMany(plan => plan.Never != null ? new List<Conflict> { plan.Never } : plan.Blocked).ToList();
      if (left.Count > 0) lines.Add(L.T("Bleibt, wo es ist: ", "Stays where it is: ") + List(left) + ".");

      var answers = new List<Answer>();
      if (taken.Count > 0) {
        answers.Add(new Answer(L.T("Unter neuem Namen", "Under a new name"), () => Begin(possible, ConflictRule.Rename)));
        // Those that are here already would be left out as well, so this is only offered if something remains.
        if (ready.Count > taken.Count + here.Count) answers.Add(new Answer(taken.Count == 1 ? L.T("Überspringen", "Skip it") : L.T("Diese überspringen", "Skip these"), () => Begin(possible, ConflictRule.Skip)));
      } else answers.Add(new Answer(possible.Count == 1 ? Verb(possible[0].Intent) : L.T("Ablegen", "Put down"), () => Begin(possible, ConflictRule.Rename)));
      answers.Add(new Answer(L.T("Abbrechen", "Cancel")));

      var folder = FlowText.Place(plans[0].Target);
      var title = possible.Count > 1 ? L.T($"In {folder} ablegen?", $"Put down in {folder}?") : possible[0].Intent == Intent.Copy ? L.T($"Nach {folder} kopieren?", $"Copy to {folder}?") : L.T($"Nach {folder} verschieben?", $"Move to {folder}?");
      Ng.Sound?.Play(Cue.Ask);
      Ng.Dialogs?.Ask(title, string.Join("\n", lines), answers.ToArray());
    }

    static void Refuse(List<Plan> plans) {
      var text = string.Join("\n", plans.Select(Reason).Where(reason => reason != "").Distinct());
      Ng.Sound?.Play(Cue.Error);
      Ng.Dialogs?.Ask(L.T("Das geht hier nicht", "That is not possible here"), text + "\n" + L.T("Es ist nichts geändert.", "Nothing was changed."), new Answer(L.T("Verstanden", "I see")));
    }

    static string Signature(List<Plan> plans) => string.Join("|", plans.SelectMany(plan => plan.Found.Select(one => plan.Intent + ":" + one.Kind + ":" + one.Path)));

    /// <summary>The user has agreed. If that took long, everything is checked once more, and only what is still as they saw it is done without another question.</summary>
    void Begin(List<Plan> plans, ConflictRule rule) {
      if (Time.unscaledTime - lookingSince < FreshSeconds) {
        Start(plans, rule);
        return;
      }
      var seen = Signature(plans);
      Look(plans[0].Target, plans.SelectMany(plan => plan.Items).ToList(), again => {
        if (Signature(again) == seen) Start(again.Where(plan => plan.Possible).ToList(), rule);
        else Ask(again, true);
      });
    }

    void Start(List<Plan> plans, ConflictRule rule) {
      foreach (var plan in plans) {
        var paths = plan.Ready.Select(item => item.Entry.Path).ToList();
        try {
          var job = plan.Intent == Intent.Copy ? Ng.Jobs.Copy(paths, plan.Target, rule) : Ng.Jobs.Move(paths, plan.Target, rule);
          var mine = plan.Ready.Where(item => Ng.Bag.Find(item.Entry.Path) == item).ToList();
          if (mine.Count == 0) continue;
          flights.Add(new Flight { Job = job, Items = mine });
          Ng.Bag.Remove(mine.Select(item => item.Entry.Path));
        } catch (FileTrouble trouble) {
          Complain(trouble.Message);
          return;
        }
      }
      Ng.Sound?.Play(Cue.Drop);
    }

    // --- Recycle bin and undo ---

    public void Trash(IReadOnlyList<Entry> entries) {
      if (entries == null || entries.Count == 0) {
        Ng.Dialogs?.Notice(L.T("Zeig erst auf etwas oder markiere es.", "Point at something or select it first."));
        return;
      }
      looking?.Cancel();
      var mine = looking = new CancellationTokenSource();
      (lookingSince, mentioned) = (Time.unscaledTime, false);
      var paths = entries.Select(entry => entry.Path).ToList();
      After(Task.Run(async () => {
        // What the question is about, so that nothing else goes that has got the same name in the meantime.
        var seen = await Jobs.Remember(paths, mine.Token);
        return (await Conflicts.CheckTrash(paths, mine.Token), seen);
      }), result => {
        if (looking != mine) return;
        looking = null;
        AskTrash(entries, result.Item1, result.seen);
      }, error => {
        if (looking != mine) return;
        looking = null;
        if (error is FileTrouble { Kind: Trouble.Cancelled }) return;
        if (!(error is FileTrouble)) Debug.LogException(error);
        Complain(error.Message);
      });
    }

    static void AskTrash(IReadOnlyList<Entry> entries, List<Conflict> found, IReadOnlyList<Core.Mark> seen) {
      var stays = new HashSet<string>(found.Where(one => one.Blocks).Select(one => one.Path), Paths.Comparer);
      var goes = entries.Where(entry => !stays.Contains(entry.Path)).ToList();
      if (goes.Count == 0) {
        Ng.Sound?.Play(Cue.Error);
        Ng.Dialogs?.Ask(L.T("Das kann nicht in den Papierkorb", "This cannot go to the recycle bin"), List(found) + ".\n" + L.T("Es bleibt alles, wo es ist.", "Everything stays where it is."), new Answer(L.T("Verstanden", "I see")));
        return;
      }
      var items = goes.Select(entry => new BagItem(entry, Intent.Move, default)).ToList();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var lines = new List<string> { What(items), From(items), L.T("Nach: Windows-Papierkorb. Von dort lässt es sich wiederherstellen.", "To: Windows recycle bin. It can be restored from there.") };
#else
      var lines = new List<string> { What(items), From(items), L.T("Nach: Papierkorb. Von dort lässt es sich wiederherstellen.", "To: Recycle bin. It can be restored from there.") };
#endif
      if (stays.Count > 0) lines.Add(L.T("Bleibt, wo es ist: ", "Stays where it is: ") + List(found.Where(one => one.Blocks).ToList()) + ".");
      Ng.Sound?.Play(Cue.Ask);
      Ng.Dialogs?.Ask(
        goes.Count == 1 ? L.T($"{FlowText.Name(goes[0].Name)} in den Papierkorb legen?", $"Move {FlowText.Name(goes[0].Name)} to the recycle bin?") : L.T($"{FlowText.Items(goes.Count)} in den Papierkorb legen?", $"Move {FlowText.Items(goes.Count)} to the recycle bin?"),
        string.Join("\n", lines),
        new Answer(L.T("In den Papierkorb", "To the recycle bin"), () => {
          try {
            Ng.Jobs.Trash(goes.Select(entry => entry.Path), seen);
          } catch (FileTrouble trouble) {
            Complain(trouble.Message);
          }
        }, true),
        new Answer(L.T("Abbrechen", "Cancel")));
    }

    public void Undo() {
      looking?.Cancel();
      looking = null;
      if (Ng.Jobs.UndoStep == 0) {
        Ng.Dialogs?.Notice(L.T("Es gibt nichts rückgängig zu machen.", "There is nothing to undo."));
        return;
      }
      var mine = looking = new CancellationTokenSource();
      (lookingSince, mentioned) = (Time.unscaledTime, false);
      After(Ng.Jobs.LookAtUndo(mine.Token), outlook => {
        if (looking != mine) return;
        looking = null;
        if (outlook == null) Undo();
        else AskUndo(outlook);
      }, error => {
        if (looking != mine) return;
        looking = null;
        if (error is FileTrouble { Kind: Trouble.Cancelled }) return;
        if (!(error is FileTrouble)) Debug.LogException(error);
        Complain(error.Message);
      });
    }

    void AskUndo(UndoOutlook step) {
      // Another job may have ended while the question was open.
      void Go(bool evenChanged) {
        if (Ng.Jobs.Undo(step.Step, evenChanged) == null) Undo();
      }
      var lines = new List<string> { step.Label + "." };
      var answers = new List<Answer>();
      if (step.Touched) {
        if (step.ChangedCount > 0) lines.Add(L.T("Seitdem geändert: ", "Changed since then: ") + Some(step.Changed, step.ChangedCount) + ".");
        if (step.AddedCount > 0) lines.Add(L.T("Seitdem dazugekommen: ", "Added since then: ") + Some(step.Added, step.AddedCount) + ".");
        if (step.Unclear) lines.Add(L.T("Bei manchem ist unklar, ob es sich geändert hat.", "For some of it, it is unclear whether it has changed."));
        lines.Add(L.T("Eine geänderte Kopie bleibt ganz liegen oder kommt mit in den Papierkorb.", "A changed copy stays as a whole, or goes to the recycle bin as well."));
        answers.Add(new Answer(L.T("Geändertes behalten", "Keep what has changed"), () => Go(false)));
        answers.Add(new Answer(L.T("Alles in den Papierkorb", "Everything to the recycle bin"), () => Go(true), true));
      } else {
        lines.Add(Meaning(step.Kind));
        answers.Add(new Answer(L.T("Rückgängig machen", "Undo"), () => Go(false)));
      }
      answers.Add(new Answer(L.T("Abbrechen", "Cancel")));
      Ng.Sound?.Play(Cue.Ask);
      Ng.Dialogs?.Ask(L.T("Rückgängig machen?", "Undo this?"), string.Join("\n", lines), answers.ToArray());
    }

    static string Some(IReadOnlyList<string> paths, int count) {
      var text = string.Join(", ", paths.Take(3).Select(path => FlowText.Name(Paths.Name(path))));
      return count > 3 ? text + L.T($" und {Format.Number(count - 3)} weitere", $" and {Format.Number(count - 3)} more") : text;
    }

    static string Meaning(JobKind kind) => kind switch {
      JobKind.Move => L.T("Alles kommt an seinen alten Ort zurück.", "Everything goes back to its old place."),
      JobKind.Rename => L.T("Der alte Name kommt zurück.", "The old name comes back."),
      JobKind.Trash => L.T("Es kommt aus dem Papierkorb an seinen alten Ort zurück.", "It comes back from the recycle bin to its old place."),
      JobKind.New => L.T("Es kommt nur weg, wenn es noch leer ist.", "It only goes away if it is still empty."),
      JobKind.Restore => L.T("Es kommt wieder in den Papierkorb.", "It goes back to the recycle bin."),
      _ => L.T("Die Kopien kommen in den Papierkorb. Die Originale bleiben, wie sie sind.", "The copies go to the recycle bin. The originals stay as they are.")
    };

    // --- What has become of it ---

    void Heard() => Main.Post(Tell);

    void Tell() {
      if (Main.Ending) return;
      foreach (var job in Ng.Jobs.Recent.Reverse()) {
        if (!told.Add(job.Id)) continue;
        Announce(job);
        var flight = flights.Find(one => one.Job == job);
        if (flight == null) continue;
        flights.Remove(flight);
        if (job.State != JobState.Done) Return(job, flight.Items);
      }
    }

    static void Announce(Job job) {
      var good = job.State == JobState.Done;
      Ng.Sound?.Play(good ? Cue.Done : job.State == JobState.Cancelled ? Cue.Deselect : Cue.Error);
      var text = job.Message;
      if (string.IsNullOrEmpty(text)) text = good ? L.T("Fertig: ", "Done: ") + job.Label : L.T("Nicht gelungen: ", "Failed: ") + job.Label;
      if (text.Length > MaxMessage) text = text.Substring(0, MaxMessage) + " …";
      Ng.Dialogs?.Notice(text, good ? NoticeKind.Good : job.State == JobState.Cancelled ? NoticeKind.Info : NoticeKind.Bad);
    }

    /// <summary>What did not arrive is in the bag again, as far as it still exists.</summary>
    static void Return(Job job, List<BagItem> items) {
      var arrived = Arrived(job, items);
      var left = items.Where(item => !arrived.Contains(item.Entry.Path)).ToList();
      if (left.Count == 0) return;
      After(Task.Run(() => {
        var there = new List<BagItem>();
        foreach (var item in left) {
          try {
            there.Add(new BagItem(Disk.Look(item.Entry.Path), item.Intent, item.Added));
          } catch (FileTrouble trouble) when (trouble.Kind == Trouble.NotFound) {
          } catch (FileTrouble) {
            there.Add(item);
          }
        }
        return there;
      }), there => {
        foreach (var intent in new[] { Intent.Copy, Intent.Move }) {
          var some = there.Where(item => item.Intent == intent).Select(item => item.Entry).ToList();
          if (some.Count > 0) Ng.Bag.Put(some, intent);
        }
      }, Debug.LogException);
    }

    /// <summary>
    /// Sources that have got where they should. A move tells that itself. Copies come one after the other in the order of the sources, with
    /// their own name or a numbered one.
    /// </summary>
    internal static HashSet<string> Arrived(Job job, IReadOnlyList<BagItem> items) {
      var arrived = new HashSet<string>(Paths.Comparer);
      foreach (var (from, _) in job.Moved) arrived.Add(from);
      if (job.Kind != JobKind.Copy) return arrived;
      var next = 0;
      foreach (var result in job.Results) {
        for (; next < items.Count; next++) {
          if (!IsCopyOf(Paths.Name(result), items[next].Entry)) continue;
          arrived.Add(items[next++].Entry.Path);
          break;
        }
      }
      return arrived;
    }

    static bool IsCopyOf(string name, Entry entry) {
      if (Paths.Comparer.Equals(name, entry.Name)) return true;
      var (stem, extension) = Names.Split(entry.Name, entry.IsFolder);
      return name.StartsWith(stem + " (", StringComparison.OrdinalIgnoreCase) && name.EndsWith(")" + extension, StringComparison.OrdinalIgnoreCase);
    }
  }

  /// <summary>Names, amounts and paths in short, for questions and for what the bag and the flow say.</summary>
  static class FlowText {
    const int LongestName = 46;

    public static string Name(string name) {
      if (name.Length > LongestName) name = name.Substring(0, LongestName * 2 / 3) + "…" + name.Substring(name.Length - LongestName / 3);
      return L.T($"„{name}“", $"“{name}”");
    }

    public static string Items(int count) => count == 1 ? L.T("1 Element", "1 item") : L.T($"{Format.Number(count)} Elemente", $"{Format.Number(count)} items");

    /// <summary>"„a.txt“, „b.txt“, „c.txt“ und 5 weitere (1,2 MB und 2 Ordner)". Folders are not measured.</summary>
    public static string Things(IReadOnlyList<Entry> entries) {
      var text = string.Join(", ", entries.Take(3).Select(entry => Name(entry.Name)));
      if (entries.Count > 3) text += L.T($" und {Format.Number(entries.Count - 3)} weitere", $" and {Format.Number(entries.Count - 3)} more");
      return $"{text} ({Amount(entries.Count(entry => !entry.IsFolder), entries.Count(entry => entry.IsFolder), entries.Where(entry => !entry.IsFolder).Sum(entry => Math.Max(0, entry.Size)))})";
    }

    /// <summary>"3 Dateien mit 1,2 MB und 2 Ordner".</summary>
    public static string Amount(int files, int folders, long bytes) {
      var first = files == 0 ? "" : (files == 1 ? L.T("1 Datei", "1 file") : L.T($"{Format.Number(files)} Dateien", $"{Format.Number(files)} files")) + $", {Format.Size(bytes)}";
      var second = folders == 0 ? "" : folders == 1 ? L.T("1 Ordner", "1 folder") : L.T($"{Format.Number(folders)} Ordner", $"{Format.Number(folders)} folders");
      return first == "" ? second : second == "" ? first : first + L.T(" und ", " and ") + second;
    }

    /// <summary>The name of a folder in quotes, or the drive.</summary>
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    public static string Place(string folder) => Paths.IsRoot(folder) ? folder.TrimEnd('\\') : Name(Paths.Name(folder));

    /// <summary>Keeps the host and as many folders at the end as there is room for.</summary>
    public static string Short(string path, int longest = 46) {
      if (path.Length <= longest) return path;
      var root = Paths.RootOf(path).TrimEnd('\\');
      var tail = "";
      foreach (var part in path.Substring(root.Length).Split('\\').Reverse()) {
        if (part == "") continue;
        if (tail != "" && root.Length + tail.Length + part.Length + 3 > longest) break;
        tail = "\\" + part + tail;
      }
      if (tail.Length > longest) tail = "\\…" + tail.Substring(tail.Length - longest);
      return root + (root.Length + tail.Length < path.Length ? "\\…" : "") + tail;
    }
#else
    public static string Place(string folder) => Paths.IsRoot(folder) ? (folder == "/" ? "/" : folder.TrimEnd('/')) : Name(Paths.Name(folder));

    /// <summary>Keeps the gate and as many folders at the end as there is room for.</summary>
    public static string Short(string path, int longest = 46) {
      if (path.Length <= longest) return path;
      var rawRoot = Paths.RootOf(path);
      var root = rawRoot == "/" ? "" : rawRoot.TrimEnd('/');
      var tail = "";
      foreach (var part in path.Substring(root.Length).Split('/').Reverse()) {
        if (part == "") continue;
        if (tail != "" && root.Length + tail.Length + part.Length + 3 > longest) break;
        tail = "/" + part + tail;
      }
      if (tail == "") return rawRoot;
      if (tail.Length > longest) tail = "/…" + tail.Substring(tail.Length - longest);
      return root + (root.Length + tail.Length < path.Length ? "/…" : "") + tail;
    }
#endif
  }
}
