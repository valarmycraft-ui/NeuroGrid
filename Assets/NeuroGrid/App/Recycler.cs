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
  /// DataRecycler: what lies in the recycle bin of Windows, where it came from and when, and the way back. Nothing here deletes for good.
  /// </summary>
  public sealed class Recycler : IPart, IDisposable {
    const int Many = 20;

    enum Order { Newest, Name, Largest }

    Board board;
    Field field;
    ListView list;
    Progress progress;
    IReadOnlyList<RecycledItem> all = Array.Empty<RecycledItem>();
    List<RecycledItem> shown = new List<RecycledItem>();
    /// <summary>By the file in the bin, because several things can have had the same name.</summary>
    readonly HashSet<string> picked = new HashSet<string>(Paths.Comparer);
    readonly HashSet<int> followed = new HashSet<int>();
    CancellationTokenSource stop;
    Func<string> problem;
    string filter = "", back;
    Order order;
    int turn, sieve;
    bool reading, ended, stale;
    long bytes;

    public bool Shown => board is { Shown: true };

    public Recycler() {
      if (Ng.Jobs != null) Ng.Jobs.Changed += HearJobs;
      Simulation.On("recycler", line => {
        Show(true);
        if ((string)line["filter"] is { } text) Take(text);
      });
      Simulation.Report("recycler", () => !Shown ? null : new JObject { ["all"] = all.Count, ["shown"] = shown.Count, ["first"] = new JArray(shown.Take(5).Select(item => item.Original)), ["picked"] = picked.Count, ["reading"] = reading, ["status"] = Status() });
    }

    void Build() {
      board = new Board(() => L.T("DataRecycler – Papierkorb", "DataRecycler – recycle bin"), 0.8f, 0.86f) { Icon = Icon.Trash, Tint = Look.Violet };
      board.Closed += () => Show(false);
      board.Head.Add(new Button(Icon.Refresh, (Func<string>)null, Read) { Width = 0.042f, Name = () => L.T("Neu lesen", "Read again"), EnabledIf = () => !reading });
      var row = board.Body.Row(0.06f);
      field = row.Field(() => L.T("Name oder alter Ort", "Name or old place"));
      field.Picked = _ => Ask();
      row.Add(new Button(Icon.Search, () => L.T("Suchen", "Search"), Ask) { Width = 0.17f });
      row.Add(new Button(Icon.Cross, (Func<string>)null, () => Take("")) { Width = 0.056f, Name = () => L.T("Alles zeigen", "Show all"), ShownIf = () => filter != "" });
      board.Body.Add(new Tabs(chosen => {
        order = (Order)chosen;
        Sift();
      }, () => L.T("Zuletzt gelöscht", "Deleted last"), () => L.T("Nach Namen", "By name"), () => L.T("Größte zuerst", "Largest first")));
      progress = board.Body.Progress(0.008f);
      progress.Value = -1;
      progress.ShownIf = () => reading;
      row = board.Body.Row(0.042f);
      row.Add(new Label(Status, Ui.Small * 1.05f));
      row.Add(new Button(Icon.SelectAll, () => L.T("Alle", "All"), PickAll) { Snug = true, Size = Ui.Small, ShownIf = () => shown.Count > 0, OnIf = () => shown.Count > 0 && picked.Count == shown.Count });

      list = board.Body.List(Fill, Press, 0.062f);
      list.Empty = () => reading || problem != null ? "" : filter != "" && all.Count > 0 ? L.T("Nichts gefunden", "Nothing found") : L.T("Der Papierkorb ist leer", "The recycle bin is empty");

      row = board.Body.Row();
      row.Add(new Button(Icon.Undo, () => picked.Count > 1 ? L.T($"{Format.Number(picked.Count)} wiederherstellen", $"Restore {Format.Number(picked.Count)}") : L.T("Wiederherstellen", "Restore"), Restore) { EnabledIf = () => picked.Count > 0, Share = 1.4f });
      row.Add(new Button(Icon.Eye, () => L.T("Ansehen", "View"), View) { EnabledIf = () => picked.Count == 1 });
      row.Add(new Button(Icon.Pin, () => L.T("Hingehen", "Go there"), () => {
        if (back != null) _ = GoBack(back);
      }) { ShownIf = () => back != null });
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      board.Body.Add(new Label(() => L.T("Hier wird nichts endgültig gelöscht. Leeren kannst du den Papierkorb in Windows.", "Nothing is deleted for good here. You can empty the bin in Windows."), Ui.Small, Look.Quiet) { Lines = 2 });
#else
      board.Body.Add(new Label(() => L.T("Hier wird nichts endgültig gelöscht. Leeren kannst du den Papierkorb in deinem Dateimanager.", "Nothing is deleted for good here. You can empty the bin in your file manager."), Ui.Small, Look.Quiet) { Lines = 2 });
#endif
    }

    string Status() {
      if (problem != null) return problem();
      if (reading && all.Count == 0) return L.T("Wird gelesen …", "Reading …");
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
      if (picked.Count == 0 && RecycleBin.Silent is { Count: > 0 } silent) {
        var there = silent.Count == 1 ? L.T($"„{Paths.Name(silent[0])}“ antwortet nicht", $"“{Paths.Name(silent[0])}” does not answer") : L.T($"{silent.Count} Laufwerke antworten nicht", $"{silent.Count} drives do not answer");
        return all.Count == 0 ? there : $"{InspectTools.Count(shown.Count, L.T("Eintrag", "entry"), L.T("Einträge", "entries"))}  ·  {there}";
      }
#endif
      if (all.Count == 0) return "";
      if (picked.Count > 0) return L.T($"{Format.Number(picked.Count)} ausgewählt, {Format.Size(PickedBytes)}", $"{Format.Number(picked.Count)} selected, {Format.Size(PickedBytes)}");
      var count = InspectTools.Count(shown.Count, L.T("Eintrag", "entry"), L.T("Einträge", "entries"));
      return filter != "" ? L.T($"{count} von {Format.Number(all.Count)} mit „{filter}“", $"{count} of {Format.Number(all.Count)} with “{filter}”") : $"{count}, {Format.Size(bytes)}";
    }
    long PickedBytes => shown.Where(item => picked.Contains(item.Data)).Sum(item => Math.Max(0, item.Size));

    public void Show(bool shown) {
      if (!shown) {
        turn++;
        stop?.Cancel();
        reading = false;
        board?.Show(false);
        return;
      }
      if (Shown) return;
      if (board == null) Build();
      back = null;
      picked.Clear();
      board.Reread();
      board.Show(Spot.Front);
      Read();
    }

    void Ask() => Ng.Dialogs?.Type(L.T("Was suchst du im Papierkorb?", "What are you looking for in the bin?"), filter, _ => "", Take);
    void Take(string text) {
      filter = text.Trim();
      field.Show(filter, filter.Length);
      picked.Clear();
      Sift();
      list.ScrollTo(0);
    }

    // --- What is in it ---

    async void Read() {
      var mine = ++turn;
      stop?.Cancel();
      stop = new CancellationTokenSource();
      (reading, stale, problem) = (true, false, null);
      board.Reread();
      try {
        var found = await RecycleBin.List(stop.Token);
        if (mine != turn) return;
        all = found;
        bytes = found.Sum(item => Math.Max(0, item.Size));
      } catch (OperationCanceledException) {
        return;
      } catch (Exception error) {
        if (mine != turn) return;
        all = Array.Empty<RecycledItem>();
        problem = () => L.T("Der Papierkorb lässt sich nicht lesen: ", "The recycle bin cannot be read: ") + error.Message;
      }
      reading = false;
      Sift();
    }

    /// <summary>Those the user looks for, in the order they want.</summary>
    async void Sift() {
      var mine = ++sieve;
      var (from, text, by) = (all, filter, order);
      var result = await Task.Run(() => {
        var fits = Match.Matcher(text);
        var some = text == "" ? from.ToList() : from.Where(item => fits(item.Name) || item.Original.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
        // They come with the newest first.
        if (by == Order.Name) some.Sort((a, b) => Paths.Compare(a.Name, b.Name) is not 0 and var first ? first : b.Deleted.CompareTo(a.Deleted));
        else if (by == Order.Largest) some.Sort((a, b) => b.Size.CompareTo(a.Size) is not 0 and var first ? first : Paths.Compare(a.Name, b.Name));
        return some;
      });
      if (ended || mine != sieve) return;
      shown = result;
      picked.IntersectWith(shown.Select(item => item.Data));
      list.Count = shown.Count;
      board.Reread();
    }

    void Fill(int index, ListRow row) {
      var item = shown[index];
      row.Icon = item.IsFolder ? Icon.Folder : Icons.For(item.Name);
      row.IconColor = Icons.Ink(row.Icon);
      row.Text = item.Name;
      row.Note = Format.Size(item.Size);
      row.Second = Format.Date(item.Deleted) + "   ·   " + (Paths.Parent(item.Original) ?? item.Original);
      row.On = picked.Contains(item.Data);
    }

    void Press(int index) {
      if (index >= shown.Count) return;
      if (!picked.Add(shown[index].Data)) picked.Remove(shown[index].Data);
      board.Reread();
    }

    void PickAll() {
      var none = picked.Count == shown.Count;
      picked.Clear();
      if (!none) foreach (var item in shown) picked.Add(item.Data);
      board.Reread();
    }

    void View() {
      var item = shown.Find(each => picked.Contains(each.Data));
      if (item == null) return;
      InspectTools.Aside(board);
      Ng.Inspect?.Inspect(new Entry { Path = item.Data, Name = item.Name, IsFolder = item.IsFolder, Size = item.IsFolder ? -1 : item.Size });
    }

    // --- The way back ---

    void Restore() {
      var items = shown.FindAll(item => picked.Contains(item.Data));
      if (items.Count == 0) return;
      void Go() {
        try {
          _ = Follow(Ng.Jobs.Restore(items));
          picked.Clear();
          board.Reread();
        } catch (FileTrouble trouble) {
          Ng.Dialogs?.Notice(trouble.Message, NoticeKind.Bad);
        }
      }
      if (items.Count < Many) {
        Go();
        return;
      }
      Ng.Dialogs?.Ask(L.T($"{Format.Number(items.Count)} Einträge wiederherstellen?", $"Restore {Format.Number(items.Count)} entries?"),
        L.T("Alles kommt dorthin zurück, wo es war. Was dort inzwischen liegt, bleibt: Das Wiederhergestellte bekommt dann einen neuen Namen.", "Everything goes back to where it was. What is there now stays: the restored thing gets another name then."),
        new Answer(L.T("Wiederherstellen", "Restore"), Go), new Answer(L.T("Abbrechen", "Cancel")));
    }

    async Task Follow(Job job) {
      await job.Ending;
      if (ended || board == null) return;
      back = job.Results.Count > 0 ? job.Results[0] : null;
      board.Reread();
    }

    async Task GoBack(string path) {
      try {
        InspectTools.GoTo(await Disk.Stat(path));
        if (Shown) InspectTools.MakeWay(this, board);
      } catch (FileTrouble trouble) {
        back = null;
        Ng.Dialogs?.Notice(trouble.Message, NoticeKind.Bad);
      }
    }

    void HearJobs() => Main.Post(() => {
      if (ended || Ng.Jobs == null) return;
      foreach (var job in Ng.Jobs.Recent) if (followed.Add(job.Id) && job.Kind is JobKind.Trash or JobKind.Restore or JobKind.Undo) stale = true;
    });

    public void Update(float dt) {
      if (stale && Shown && !reading) Read();
    }

    public void Dispose() {
      ended = true;
      if (Ng.Jobs != null) Ng.Jobs.Changed -= HearJobs;
      stop?.Cancel();
      board?.Dispose();
    }
  }
}
