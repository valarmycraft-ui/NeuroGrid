using System;
using System.Collections.Generic;
using System.Linq;
using NeuroGrid.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// DataFlow: the board beside the user that shows what is being copied, moved, packed or deleted, what waits, and what has become of the rest.
  /// It comes by itself when something takes longer than a moment and leaves again after it went well. All numbers are measured ones.
  /// </summary>
  public sealed class Flow : IPart, IDisposable {
    /// <summary>Whatever is done sooner needs no board.</summary>
    const float ShowAfter = 0.8f, StaySeconds = 6;
    const float Width = 0.68f;

    readonly Board board;
    readonly FlowScene scene;
    readonly Label percent, word, message;
    readonly ListView problems, list;
    readonly HashSet<int> dismissed = new HashSet<int>();
    volatile bool changed = true;
    /// <summary>What the user picked from the list, or null for whatever is going on.</summary>
    Job picked;
    Job job;
    List<Job> all = new List<Job>();
    IReadOnlyList<string> troubles = Array.Empty<string>();
    string undo = "";
    /// <summary>What `undo` is about, if that can be told: the last one that has changed something.</summary>
    Job undoes;
    /// <summary>How long each has taken, in seconds.</summary>
    readonly Dictionary<int, float> took = new Dictionary<int, float>();
    bool listing, byItself;
    float running, idle;
    int seen = -1;
    JobState seenState;
    JobStep seenStep;

    public bool Shown => board.Shown;

    public Flow() {
      board = new Board(() => listing ? L.T("DataFlow – Verlauf", "DataFlow – history") : job == null ? "DataFlow" : "DataFlow – " + Kind(job.Kind), Width) { Icon = Icon.Flow };
      board.Closed += Dismiss;
      board.Head.Add(new Button(Icon.Clock, (Func<string>)null, () => {
        listing = !listing;
        board.Reread();
      }) { Width = 0.042f, Quiet = true, OnIf = () => listing, Name = () => L.T("Verlauf", "History") });

      // One job.
      var one = board.Body.Column();
      one.ShownIf = () => !listing;
      var head = one.Row(0.05f);
      var names = head.Column();
      names.Space = 0.001f;
      names.Text(() => job == null ? L.T("Gerade ist nichts unterwegs", "Nothing is under way") : About(job), Ui.Size);
      names.Text(() => job == null ? L.T("Leg etwas aus der DataBag in einen Ordner.", "Put something from the DataBag into a folder.") : StateOf(job), Ui.Small, Look.Quiet);
      percent = head.Add(new Label(Percent, Ui.Huge, Look.White, Side.Right) { Width = 0.16f, ShownIf = () => job != null && (job.State == JobState.Done || !job.Finished && Share(job) >= 0) });
      word = head.Add(new Label(() => job == null ? "" : Outcome(job), Ui.Big, Look.White, Side.Right) { Width = 0.2f, ShownIf = () => job != null && job.Finished && job.State != JobState.Done });
      scene = one.Add(new FlowScene(0.27f) { From = () => Ends(true), To = () => Ends(false) });
      var numbers = one.Row(0.036f);
      numbers.ShownIf = () => job != null;
      numbers.Add(new Label(Amount, Ui.Small * 1.12f) { Icon = Icon.Storage, IconColor = Look.Cyan, Share = 1.65f });
      numbers.Add(new Label(Speed, Ui.Small * 1.12f) { Icon = Icon.Speed, IconColor = Look.Cyan });
      numbers.Add(new Label(Left, Ui.Small * 1.12f) { Icon = Icon.Clock, IconColor = Look.Cyan, Share = 1.4f });
      one.Text(() => job != null && !job.Finished ? job.CurrentName : "", Ui.Small, Look.Quiet).ShownIf = () => job != null && !job.Finished;
      message = one.Text(() => job != null && job.Finished ? job.Message : "", Ui.Small * 1.08f, Look.White);
      message.Lines = 4;
      problems = one.Add(new ListView((index, row) => (row.Icon, row.IconColor, row.Text) = (Icon.Warning, Look.Red, troubles[index]), index => Ng.Dialogs?.Ask(L.T("Was nicht ging", "What did not work"), troubles[index], new Answer(L.T("Verstanden", "I see")))) { RowHeight = 0.04f, Height = 0.12f });
      // A single one is in the message already.
      problems.ShownIf = () => job != null && job.Finished && troubles.Count > 1;
      var buttons = one.Row();
      buttons.ShownIf = () => job != null || undo != "";
      buttons.Add(new Button(Icon.Stop, () => job != null && job.Cancelling ? L.T("Wird abgebrochen …", "Stopping …") : L.T("Abbrechen", "Cancel"), () => job?.Cancel()) { ShownIf = () => job != null && !job.Finished, EnabledIf = () => job != null && !job.Cancelling });
      buttons.Add(new Button(Icon.Right, () => L.T("Zum Ziel", "Go there"), Follow) { ShownIf = () => job != null && job.Finished && job.Results.Count > 0 });
      buttons.Add(new Button(Icon.Undo, () => L.T("Rückgängig", "Undo"), () => Ng.Transfers?.Undo()) { ShownIf = () => undo != "" && job != null && job == undoes });
      buttons.Add(new Button(Icon.Clock, () => Waiting > 0 ? L.T($"{Waiting} warten", $"{Waiting} waiting") : L.T("Verlauf", "History"), () => {
        listing = true;
        board.Reread();
      }));

      // All of this session.
      var many = board.Body.Column();
      many.ShownIf = () => listing;
      list = many.Add(new ListView(Fill, index => {
        picked = all[index];
        listing = false;
        Choose();
      }) { RowHeight = 0.062f, Height = 0.434f });
      list.Empty = () => L.T("In dieser Sitzung ist noch nichts geschehen", "Nothing has happened in this session yet");
      var below = many.Row();
      below.Add(new Button(Icon.Back, () => L.T("Zum Auftrag", "To the job"), () => {
        (listing, picked) = (false, null);
        Choose();
      }));
      below.Add(new Button(Icon.Stop, () => L.T("Alle abbrechen", "Cancel all"), () => {
        // From behind, so that none of them starts meanwhile.
        foreach (var each in Ng.Jobs.Queue.Reverse()) each.Cancel();
      }) { Grave = true, ShownIf = () => Waiting > 0 });
      below.Add(new Button(Icon.Undo, () => undo == "" ? L.T("Nichts rückgängig zu machen", "Nothing to undo") : L.T("Rückgängig", "Undo"), () => Ng.Transfers?.Undo()) { EnabledIf = () => undo != "" });

      Ng.Jobs.Changed += Heard;
      Simulation.On("flow", line => {
        if (line["show"] != null) Show((bool)line["show"]);
        if (line["list"] != null) listing = (bool)line["list"];
        board.Reread();
      });
      Simulation.Report("flow", () => new JObject { ["shown"] = Shown, ["share"] = job == null ? -1 : Share(job), ["state"] = job?.State.ToString(), ["waiting"] = Waiting, ["problems"] = troubles.Count });
    }

    void Heard() => changed = true;

    public void Show(bool shown) {
      byItself = false;
      idle = 0;
      if (!shown) {
        board.Show(false);
        Dismiss();
        return;
      }
      (picked, listing) = (null, false);
      Choose();
      board.Show(Place);
    }
    /// <summary>On the side of the pointing hand, unless the introduction stands there.</summary>
    static Spot Place => Ng.Settings.LeftHanded == Ng.Hud is Hud { TutorialShown: true } ? Spot.Right : Spot.Left;

    /// <summary>What the user sent away does not come back by itself, but the next jobs do.</summary>
    void Dismiss() {
      byItself = false;
      foreach (var each in Ng.Jobs.Queue) dismissed.Add(each.Id);
    }

    void Follow() {
      var to = job?.Results.FirstOrDefault();
      if (to == null) return;
      var folder = Paths.Parent(to);
      if (folder != null) Ng.Rooms?.Enter(folder, to);
    }

    // --- One frame ---

    public void Update(float dt) {
      if (changed) {
        changed = false;
        Choose();
      }
      var current = Ng.Jobs.Current;
      running = current == null ? 0 : current.Id == seen ? running + dt : 0;
      if (current != null) took[current.Id] = running;
      seen = current?.Id ?? -1;
      if (!board.Shown) {
        if (running < ShowAfter || dismissed.Contains(seen)) return;
        (picked, listing, byItself) = (null, false, true);
        Choose();
        board.Show(true);
        Ui.Place(board, Place);
      }
      if (job != null && (job.State != seenState || job.Step != seenStep)) {
        (seenState, seenStep) = (job.State, job.Step);
        board.Reread();
      }
      Show();
      // It came by itself, so it leaves by itself, unless there is something to read or somebody is busy with it.
      var busy = current != null || job == null || job.State != JobState.Done || listing || picked != null || Touched(Ng.Rig.Left) || Touched(Ng.Rig.Right);
      idle = busy ? 0 : idle + dt;
      if (byItself && idle > StaySeconds) {
        byItself = false;
        board.Show(false);
      }
    }

    bool Touched(Hand hand) => hand.Touching == board || hand.Held == board;

    void Choose() {
      all = Ng.Jobs.Queue.Concat(Ng.Jobs.Recent).ToList();
      job = picked ?? Ng.Jobs.Current ?? (all.Count > 0 ? all[0] : null);
      troubles = job != null && job.Finished ? job.Problems : Array.Empty<string>();
      undo = Ng.Jobs.UndoLabel;
      undoes = Ng.Jobs.Recent.FirstOrDefault(HasChanged);
      if (undoes?.Kind == JobKind.Undo) undoes = null;
      Waiting = Ng.Jobs.Queue.Count(each => each.State == JobState.Waiting);
      board.Live = job != null && !job.Finished;
      problems.Count = troubles.Count;
      list.Count = all.Count;
      message.Color = job == null || job.State == JobState.Done || job.State == JobState.Cancelled ? Look.White : new Color(1, 0.75f, 0.78f);
      word.Color = percent.Color = job == null || !job.Finished ? Look.White : Tone(job);
      board.Tint = job != null && job.Finished && job.State != JobState.Done && job.State != JobState.Cancelled ? Look.Red : Look.Cyan;
      board.Reread();
    }

    int Waiting { get; set; }

    void Show() {
      if (job == null) {
        scene.Set(-1, 0, 0);
        return;
      }
      var going = job.State == JobState.Running && !job.Cancelling;
      var rate = job.BytesPerSecond;
      // Packets run faster the more arrives, but never so fast that they flicker. Where no bytes are counted, they only tell that something is done.
      var pace = !going ? 0 : job.TotalBytes > 0 ? rate < 1 ? 0 : Mathf.Clamp(0.05f * Mathf.Log10((float)rate + 1), 0.05f, 0.45f) : 0.16f;
      scene.Set(Share(job), !job.Finished ? 0 : job.State == JobState.Done ? 1 : job.State == JobState.Cancelled ? 3 : job.State == JobState.Partly ? 4 : 2, pace);
    }

    // --- What it says ---

    /// <summary>How much has arrived, from 0 to 1, or -1 if that cannot be told. Only what was measured counts.</summary>
    static float Share(Job job) {
      if (job.State == JobState.Done) return 1;
      // What had arrived of the only thing was cleared away again.
      if (job.Finished && !HasChanged(job)) return 0;
      long total = job.TotalBytes, done = job.DoneBytes;
      // Within a drive nothing has to be copied. Then the things themselves are what is counted.
      if (total == 0 && job.TotalItems > 1 && job.Step != JobStep.Counting) return Mathf.Clamp01(job.DoneItems / (float)job.TotalItems);
      return total <= 0 || job.Step == JobStep.Counting ? -1 : Mathf.Clamp01((float)(done / (double)total));
    }

    /// <summary>Whether anything on the disks is different because of it.</summary>
    static bool HasChanged(Job job) => job.State == JobState.Done || job.State == JobState.Partly || job.Finished && (job.Results.Count > 0 || job.Moved.Count > 0);

    string Percent() {
      if (job == null) return "";
      if (job.State == JobState.Done) return "100 %";
      var share = Share(job);
      // The last one is only for what Windows has confirmed.
      return share < 0 ? "" : Mathf.Min(99, Mathf.FloorToInt(share * 100)) + " %";
    }

    static string Outcome(Job job) => job.State switch {
      JobState.Done => L.T("Fertig", "Done"),
      JobState.Partly => L.T("Teilweise", "Partly"),
      JobState.Failed => L.T("Fehler", "Failed"),
      JobState.Cancelled => L.T("Abgebrochen", "Cancelled"),
      JobState.Waiting => L.T("Wartet", "Waiting"),
      _ => L.T("Läuft", "Running"),
    };

    static Color Tone(Job job) => job.State switch { JobState.Done => Look.Green, JobState.Cancelled => Look.Quiet, JobState.Partly => Look.Orange, JobState.Failed => Look.Red, _ => Look.Cyan };

    static string StateOf(Job job) {
      if (job.Cancelling) return L.T("Wird abgebrochen und aufgeräumt …", "Stopping and tidying up …");
      if (job.State == JobState.Waiting) return L.T("Wartet, bis die anderen fertig sind", "Waits until the others are done");
      if (job.State == JobState.Running) {
        if (job.Step == JobStep.Counting) return L.T("Zählt, was zu tun ist …", "Counting what there is to do …");
        if (job.Step == JobStep.Finishing) return L.T("Alles angekommen. Wird geprüft und benannt …", "All of it has arrived. Checking and naming it …");
      }
      var items = job.State == JobState.Done || job.TotalItems <= 1 ? "" : L.T($"{Format.Number(job.DoneItems)} von {Format.Number(job.TotalItems)} Elementen", $"{Format.Number(job.DoneItems)} of {Format.Number(job.TotalItems)} items");
      if (job.State == JobState.Running) return items == "" ? L.T("Läuft", "Running") : items;
      return items == "" ? Outcome(job) : Outcome(job) + ", " + items;
    }

    static string Kind(JobKind kind) => kind switch {
      JobKind.Copy => L.T("Kopieren", "Copy"),
      JobKind.Move => L.T("Verschieben", "Move"),
      JobKind.Rename => L.T("Umbenennen", "Rename"),
      JobKind.Trash => L.T("Papierkorb", "Recycle bin"),
      JobKind.New => L.T("Anlegen", "Create"),
      JobKind.Restore => L.T("Wiederherstellen", "Restore"),
      JobKind.Zip => L.T("Packen", "Pack"),
      JobKind.Unzip => L.T("Entpacken", "Unpack"),
      _ => L.T("Rückgängig", "Undo"),
    };
    static Icon IconOf(JobKind kind) => kind switch {
      JobKind.Copy => Icon.Copy, JobKind.Move => Icon.Move, JobKind.Rename => Icon.Rename, JobKind.Trash => Icon.Trash, JobKind.New => Icon.Plus, JobKind.Restore => Icon.Reset, JobKind.Zip => Icon.Archive, JobKind.Unzip => Icon.Unzip, _ => Icon.Undo,
    };

    static string About(Job job) {
      if (job.Sources.Count == 0) return job.Label;
      var what = FlowText.Name(Paths.Name(job.Sources[0])) + (job.Sources.Count > 1 ? L.T($" und {Format.Number(job.Sources.Count - 1)} weitere", $" and {Format.Number(job.Sources.Count - 1)} more") : "");
      return job.Target == null || job.Kind == JobKind.New || job.Kind == JobKind.Rename ? what : what + " → " + FlowText.Place(job.Target);
    }

    /// <summary>The two ends of the path: the host, and the folder on it.</summary>
    (string, string) Ends(bool from) {
      if (job == null) return from ? (L.T("Quelle", "Source"), "") : (L.T("Ziel", "Target"), "");
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      var bin = (L.T("Papierkorb", "Recycle bin"), "Windows");
      if (from && job.Kind == JobKind.Restore || !from && job.Kind == JobKind.Trash) return bin;
      if (job.Kind == JobKind.Undo) return from ? (L.T("Jetzt", "Now"), "") : (L.T("Vorher", "Before"), "");
      var folder = from || job.Target == null ? Paths.Parent(job.Sources[0]) ?? job.Sources[0] : job.Target;
      var root = Paths.RootOf(folder).TrimEnd('\\');
      var rest = folder.Substring(Math.Min(folder.Length, root.Length));
      // The end of a path tells more than its beginning.
      return (root, rest == "" ? "\\" : FlowText.Short(folder, 34).Substring(root.Length));
#else
      var bin = (L.T("Papierkorb", "Recycle bin"), "System");
      if (from && job.Kind == JobKind.Restore || !from && job.Kind == JobKind.Trash) return bin;
      if (job.Kind == JobKind.Undo) return from ? (L.T("Jetzt", "Now"), "") : (L.T("Vorher", "Before"), "");
      var folder = from || job.Target == null ? Paths.Parent(job.Sources[0]) ?? job.Sources[0] : job.Target;
      var rawRoot = Paths.RootOf(folder);
      var root = rawRoot == "/" ? "/" : rawRoot.TrimEnd('/');
      var rest = folder.Substring(Math.Min(folder.Length, root.Length));
      return (root, rest == "" ? "/" : FlowText.Short(folder, 34).Substring(Math.Min(root.Length, FlowText.Short(folder, 34).Length)));
#endif
    }

    string Amount() {
      if (job == null) return "";
      long total = job.TotalBytes, done = job.DoneBytes;
      if (total > 0) return job.State == JobState.Done ? Format.Size(total) : Format.Size(job.Finished && !HasChanged(job) ? 0 : done) + " / " + Format.Size(total);
      if (total < 0 && !job.Finished) return L.T("Menge unbekannt", "Amount unknown");
      return job.Finished ? Outcome(job) : job.TotalItems > 0 ? L.T($"{Format.Number(job.DoneItems)} von {Format.Number(job.TotalItems)}", $"{Format.Number(job.DoneItems)} of {Format.Number(job.TotalItems)}") : "–";
    }

    string Speed() {
      var rate = job == null || job.Finished && job.State != JobState.Done ? 0 : job.BytesPerSecond;
      return rate < 1 ? "–" : Format.Size((long)rate) + "/s";
    }

    string Left() {
      if (job == null) return "";
      if (job.Finished) return took.TryGetValue(job.Id, out var needed) ? L.T("in ", "in ") + Time(needed) : "–";
      return job.SecondsLeft is { } left ? L.T("noch ~ ", "~ ") + Time(left) + L.T("", " left") : "–";
    }
    static string Time(double seconds) {
      if (seconds < 60) return $"{Math.Max(1, Math.Ceiling(seconds)):0} s";
      return seconds < 3600 ? $"{Math.Ceiling(seconds / 60):0} min" : $"{(int)(seconds / 3600)} h {(int)(seconds / 60) % 60} min";
    }

    void Fill(int index, ListRow row) {
      var one = all[index];
      (row.Icon, row.IconColor) = (IconOf(one.Kind), Tone(one));
      row.Text = Kind(one.Kind) + ": " + About(one);
      row.Note = Outcome(one);
      row.Second = one.Finished ? one.Message : StateOf(one);
      row.On = one == job;
      row.Dim = one.State == JobState.Waiting;
    }

    public void Dispose() {
      Ng.Jobs.Changed -= Heard;
      board.Dispose();
    }
  }
}
