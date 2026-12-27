using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// DataScan: finds files and folders by name, kind, size and age, here or on all hosts. A path takes the user there at once. Hits come in while it
  /// searches; closing the panel ends the search but keeps the hits.
  /// </summary>
  public sealed class Scan : IPart, IDisposable {
    const int Limit = 5000;
    /// <summary>A hit that is pressed again this soon is gone to, as with things in the room.</summary>
    const float Again = 0.6f, TellSeconds = 0.25f, SortSeconds = 0.6f;

    enum Where { Here, Host, All }
    enum Order { Near, Name, Newest, Largest }

    /// <summary>One value of a filter.</summary>
    sealed class Choice {
      public Func<string> Name;
      public Icon Icon;
      public Action<SearchQuery> Set = _ => { };
      public Choice(Func<string> name, Icon icon = Icon.None) => (Name, Icon) = (name, icon);
    }

    static readonly Choice[] kinds = Choices(new Choice(() => L.T("Alles", "Everything"), Icon.SelectAll), new Choice(() => L.T("Ordner", "Folders"), Icon.Folder) { Set = query => query.Files = false },
      Kind(Icon.Image, FileKind.Picture), Kind(Icon.Film, FileKind.Film), Kind(Icon.Sound, FileKind.Sound), Kind(Icon.Slides, FileKind.Document, FileKind.Pdf), Kind(Icon.Table, FileKind.Table), Kind(Icon.Text, FileKind.Text),
      Kind(Icon.Code, FileKind.Code), Kind(Icon.Archive, FileKind.Archive), Kind(Icon.Program, FileKind.Program), Kind(Icon.Unknown, FileKind.Other));
    static readonly Choice[] sizes = Choices(new Choice(() => L.T("Jede Größe", "Any size")),
      Size(() => L.T("unter 100 KB", "below 100 KB"), null, 100L << 10), Size(() => L.T("100 KB bis 10 MB", "100 KB to 10 MB"), 100L << 10, 10L << 20), Size(() => L.T("über 10 MB", "above 10 MB"), 10L << 20, null),
      Size(() => L.T("über 100 MB", "above 100 MB"), 100L << 20, null), Size(() => L.T("über 1 GB", "above 1 GB"), 1L << 30, null));
    static readonly Choice[] ages = Choices(new Choice(() => L.T("Jedes Alter", "Any age")),
      Age(() => L.T("Heute", "Today"), today => today, null), Age(() => L.T("Letzte 7 Tage", "Last 7 days"), today => today.AddDays(-6), null), Age(() => L.T("Letzte 30 Tage", "Last 30 days"), today => today.AddDays(-29), null),
      Age(() => L.T("Dieses Jahr", "This year"), today => new DateTime(today.Year, 1, 1), null), Age(() => L.T("Älter als 1 Jahr", "Older than 1 year"), null, today => today.AddYears(-1)));
    static readonly Choice[] orders = Choices(new Choice(() => L.T("Nahes zuerst", "Near ones first"), Icon.Pin), new Choice(() => L.T("Nach Namen", "By name"), Icon.Sort), new Choice(() => L.T("Neueste zuerst", "Newest first"), Icon.Clock),
      new Choice(() => L.T("Größte zuerst", "Largest first"), Icon.Storage));

    static Choice[] Choices(params Choice[] all) => all;
    static Choice Kind(Icon icon, FileKind kind, FileKind other = FileKind.Folder) => new Choice(() => Kinds.Title(kind), icon) {
      Set = query => {
        query.Folders = false;
        query.Where = entry => !entry.IsFolder && Kinds.Of(entry) is var one && (one == kind || one == other);
      },
    };
    static Choice Size(Func<string> name, long? from, long? to) => new Choice(name) { Set = query => (query.MinSize, query.MaxSize) = (from, to - 1) };
    /// <summary>Days are those of the user.</summary>
    static Choice Age(Func<string> name, Func<DateTime, DateTime> from, Func<DateTime, DateTime> to) => new Choice(name) {
      Set = query => (query.From, query.To) = (from?.Invoke(DateTime.Today).ToUniversalTime(), to?.Invoke(DateTime.Today).ToUniversalTime()),
    };

    readonly Searcher searcher = new Searcher();
    readonly ScanWave wave = new ScanWave();
    readonly HashSet<string> picked = new HashSet<string>(Paths.Comparer);

    Board board;
    Field field;
    ListView list;
    Progress progress;
    Stack options;
    string text = "", root = "";
    Where where;
    int kind, size, age;
    Order order;
    /// <summary>Which filter shows its values instead of the hits: 1 kind, 2 size, 3 age, 4 order.</summary>
    int open;
    bool several, ended, fetching, sorting, unsorted;
    Search search;
    /// <summary>As found, and as shown.</summary>
    readonly List<Entry> found = new List<Entry>();
    List<Entry> shown = new List<Entry>();
    Func<string> problem;
    int turn, silent;
    float tell, sortWait, pressedAt;
    string pressed, room;
    CancellationTokenSource stop;

    public bool Shown => board is { Shown: true };

    public Scan() {
      if (Ng.Jobs != null) Ng.Jobs.Changed += HearJobs;
      Simulation.On("scan", line => {
        Open();
        if ((string)line["where"] is { } place) where = (Where)Enum.Parse(typeof(Where), place, true);
        if ((string)line["order"] is { } by) order = (Order)Enum.Parse(typeof(Order), by, true);
        (kind, size, age) = ((int?)line["kind"] ?? 0, (int?)line["size"] ?? 0, (int?)line["age"] ?? 0);
        Take((string)line["text"] ?? "");
      });
      Simulation.Report("scan", () => !Shown ? null : new JObject {
        ["text"] = text, ["root"] = root, ["hits"] = shown.Count, ["first"] = new JArray(shown.Take(8).Select(entry => entry.Path)), ["picked"] = picked.Count,
        ["running"] = Running, ["scanned"] = search?.Scanned ?? 0, ["status"] = Status(),
      });
    }

    bool Running => fetching || search is { Done: false };
    bool Filtered => kind + size + age > 0;

    // --- The panel ---

    void Build() {
      board = new Board(() => "DataScan", 0.8f, 0.9f) { Icon = Icon.Search };
      board.Closed += () => Show(false);
      var row = board.Body.Row(0.062f);
      field = row.Field(() => L.T("Name oder Pfad", "Name or path"));
      field.Picked = _ => Ask();
      row.Add(new Button(Icon.Keyboard, () => L.T("Eingeben", "Type"), Ask) { Width = 0.17f });

      board.Body.Add(new Tabs(chosen => {
        where = (Where)chosen;
        root = Room;
        Begin();
      }, () => L.T("Ab hier", "From here"), () => L.T("Ganzer Host", "Whole host"), () => L.T("Alle Hosts", "All hosts")) { Icons = new[] { Icon.Folder, Icon.Drive, Icon.Network }, ChosenIf = () => (int)Range, EnabledIf = () => Room != "" });
      var place = board.Body.Row(0.03f);
      place.Add(new Label(Place, Ui.Small, Look.Quiet));
      place.Add(new Button(Icon.None, () => L.T("Stattdessen in diesem Raum suchen", "Search in this room instead"), () => {
        root = Room;
        Begin();
      }) { Snug = true, Quiet = true, Size = Ui.Small, ShownIf = () => Range == Where.Here && root != "" && Room != "" && !Paths.Same(root, Room) });

      row = board.Body.Row(0.05f);
      Filter(row, 1, Icon.Filter, () => kinds[kind], () => kind > 0);
      Filter(row, 2, Icon.Storage, () => sizes[size], () => size > 0);
      Filter(row, 3, Icon.Clock, () => ages[age], () => age > 0);
      Filter(row, 4, Icon.Sort, () => orders[(int)order], () => order != Order.Near);

      options = board.Body.Grid(3, 0.058f);
      options.ShownIf = () => open > 0;

      progress = board.Body.Progress(0.008f);
      progress.Value = -1;
      progress.ShownIf = () => open == 0 && Running;
      row = board.Body.Row(0.042f);
      row.ShownIf = () => open == 0;
      status = row.Add(new Label(Status, Ui.Small * 1.05f, Look.White));
      row.Add(new Button(Icon.Stop, () => L.T("Anhalten", "Stop"), () => {
        Cancel();
        board.Reread();
      }) { Snug = true, Size = Ui.Small, ShownIf = () => Running });
      row.Add(new Button(Icon.SelectAll, () => L.T("Alle", "All"), PickAll) { Snug = true, Size = Ui.Small, ShownIf = () => several && shown.Count > 0, OnIf = () => shown.Count > 0 && picked.Count == shown.Count });
      row.Add(new Button(Icon.Select, () => L.T("Mehrere", "Several"), () => {
        several = !several;
        if (!several) picked.Clear();
        Refill();
      }) { Snug = true, Size = Ui.Small, ShownIf = () => shown.Count > 0, OnIf = () => several });

      list = board.Body.List(Fill, Press, 0.062f);
      list.ShownIf = () => open == 0;
      list.Empty = () => search is { Done: true, Cancelled: false } && problem == null ? Range != Where.All ? L.T("Such weiter oben oder auf allen Hosts", "Search further up or on all hosts") : Filtered ? L.T("Nimm einen Filter weg", "Take away a filter") : "" : "";

      row = board.Body.Row(0.08f);
      row.ShownIf = () => open == 0;
      Action(row, Icon.Pin, () => L.T("Hingehen", "Go there"), () => Go(One), () => picked.Count == 1);
      Action(row, Icon.Eye, () => L.T("Ansehen", "View"), View, () => picked.Count == 1);
      Action(row, Icon.Select, () => L.T("Markieren", "Select"), Mark, () => picked.Count > 0);
      Action(row, Icon.Copy, () => L.T("Kopieren", "Copy"), () => Collect(Intent.Copy), () => picked.Count > 0).Tint = Look.CopyColor;
      Action(row, Icon.Move, () => L.T("Verschieben", "Move"), () => Collect(Intent.Move), () => picked.Count > 0).Tint = Look.MoveColor;
      field.Show(text, text.Length);
    }
    Label status;

    void Filter(Stack row, int page, Icon icon, Func<Choice> chosen, Func<bool> on) =>
      row.Add(new Button(icon, () => chosen().Name(), () => {
        open = open == page ? 0 : page;
        ShowOptions();
      }) { Size = Ui.Small * 1.1f, OnIf = () => open == page || open == 0 && on() });

    static Button Action(Stack row, Icon icon, Func<string> words, Action run, Func<bool> possible) => row.Add(new Button(icon, words, run) { Upright = true, EnabledIf = possible, Size = Ui.Small * 1.1f });

    void ShowOptions() {
      options.Clear();
      if (open == 0) return;
      var (all, now) = open switch { 1 => (kinds, kind), 2 => (sizes, size), 3 => (ages, age), _ => (orders, (int)order) };
      for (var i = 0; i < all.Length; i++) {
        var (index, page) = (i, open);
        options.Add(new Button(all[i].Icon, all[i].Name, () => {
          if (page == 1) kind = index;
          else if (page == 2) size = index;
          else if (page == 3) age = index;
          else order = (Order)index;
          open = 0;
          options.Clear();
          if (page < 4) Begin();
          else SortNow();
          board.Reread();
        }) { On = i == now });
      }
      board.Reread();
    }

    static string Room => Ng.Rooms?.Path ?? "";
    /// <summary>In the hub there is no "here".</summary>
    Where Range => Room == "" ? Where.All : where;

    string Place() {
      if (Range == Where.All) return silent > 0 ? L.T($"Auf allen Hosts, außer {silent}, die nicht antworten", $"On all hosts except {silent} that do not answer") : L.T("Auf allen Hosts, die bereit sind", "On all hosts that are ready");
      var from = root != "" ? root : Room;
      return Range == Where.Host ? L.T($"Auf ganz {Paths.RootOf(from)}", $"On all of {Paths.RootOf(from)}") : L.T($"In „{Paths.Name(from)}“ und allem darunter", $"In “{Paths.Name(from)}” and everything below");
    }

    string Status() {
      if (problem != null) return problem();
      if (fetching) return L.T("Einen Moment …", "One moment …");
      if (search == null) return text == "" && !Filtered ? L.T("Gib einen Namen ein, oder wähle einen Filter", "Type a name or choose a filter") : "";
      var count = InspectTools.Count(shown.Count, L.T("Treffer", "hit"), L.T("Treffer", "hits"));
      var looked = L.T($"{Format.Number(search.Scanned)} Namen durchsucht", $"{Format.Number(search.Scanned)} names searched");
      if (search.Limited) return L.T($"Die ersten {count}. Grenze die Suche ein.", $"The first {count}. Narrow the search.");
      if (!search.Done) return L.T($"{count}, sucht weiter … {looked}", $"{count}, still searching … {looked}");
      if (search.Cancelled) return L.T($"{count}, angehalten nach {Format.Number(search.Scanned)} Namen", $"{count}, stopped after {Format.Number(search.Scanned)} names");
      if (search.Scanned == 0 && search.Unread > 0) return L.T("Dieser Ordner lässt sich nicht lesen", "This folder cannot be read");
      var unread = search.Unread > 0 ? L.T($"  ·  {InspectTools.Count(search.Unread, "Ordner", "Ordner")} nicht lesbar", $"  ·  {InspectTools.Count(search.Unread, "folder", "folders")} not readable") : "";
      return (shown.Count > 0 ? count : L.T($"Nichts gefunden, {looked}", $"Nothing found, {looked}")) + unread;
    }

    public void Show(bool shown) {
      if (!shown) {
        Cancel();
        board?.Show(false);
        return;
      }
      if (Shown) return;
      Open();
      // Whoever comes back wants to see the hits again.
      if (this.shown.Count == 0) Ask();
    }

    void Open() {
      if (board == null) Build();
      if (root == "" || shown.Count == 0) root = Room;
      room = Room;
      board.Reread();
      board.Show(Spot.Front);
    }

    void Ask() => Ng.Dialogs?.Type(L.T("Wonach suchst du? Du kannst auch einen Pfad eingeben.", "What are you looking for? You can also type a path."), text, _ => "", Take);

    // --- Searching ---

    /// <summary>What someone typed or pasted, perhaps in quotes as Windows copies it. Null if it is no path.</summary>
    internal static string TypedPath(string text) {
      text = text.Trim();
      if (text.Length > 1 && text[0] == '"' && text[text.Length - 1] == '"') text = text.Substring(1, text.Length - 2);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      if (text.StartsWith("%")) text = Environment.ExpandEnvironmentVariables(text);
      if (Regex.IsMatch(text, "^[a-zA-Z]:$")) return text + "\\";
      return Regex.IsMatch(text, @"^([a-zA-Z]:[\\/]|\\\\[^\\])") ? text : null;
#else
      if (text == "~") return Environment.GetEnvironmentVariable("HOME") ?? "/";
      if (text.StartsWith("~/", StringComparison.Ordinal)) return (Environment.GetEnvironmentVariable("HOME") ?? "").TrimEnd('/') + text.Substring(1);
      return text.StartsWith("/", StringComparison.Ordinal) ? text : null;
#endif
    }

    void Take(string typed) {
      if (!Shown) Open();
      text = typed.Trim();
      field.Show(text, text.Length);
      if (TypedPath(text) is { } path) _ = Jump(path);
      else Begin();
    }

    async Task Jump(string path) {
      Reset();
      var mine = turn;
      fetching = true;
      board.Reread();
      try {
        var entry = await Disk.Stat(Paths.Normalize(path));
        if (mine != turn) return;
        fetching = false;
        text = "";
        field.Show("", 0);
        Show(false);
        if (entry.IsFolder) Ng.Rooms?.Enter(entry.Path);
        else InspectTools.GoTo(entry);
      } catch (FileTrouble trouble) {
        if (mine != turn) return;
        fetching = false;
        Say(() => trouble.Message);
        Ng.Sound?.Play(Cue.Error);
      }
    }

    void Say(Func<string> what) {
      problem = what;
      status.Color = what == null ? Look.White : Color.Lerp(Look.Red, Look.White, 0.4f);
      board.Reread();
    }

    void Cancel() {
      turn++;
      fetching = false;
      stop?.Cancel();
      stop = null;
      searcher.Cancel();
      wave.Stop();
    }

    void Reset() {
      Cancel();
      search = null;
      found.Clear();
      shown = new List<Entry>();
      picked.Clear();
      pressed = null;
      silent = 0;
      Say(null);
      list.Count = 0;
      list.ScrollTo(0);
    }

    /// <summary>Searches for what is set, instead of what was searched for before.</summary>
    void Begin() {
      Reset();
      if (Range == Where.Here && root == "") root = Room;
      var query = new SearchQuery { Text = text, Hidden = Ng.Settings.ShowHidden, Limit = Limit };
      kinds[kind].Set(query);
      sizes[size].Set(query);
      ages[age].Set(query);
      if (text == "" && !Filtered) return;
      if (Range == Where.All) _ = BeginEverywhere(query);
      else Start(query, Range == Where.Host ? Paths.RootOf(root) : root);
    }

    async Task BeginEverywhere(SearchQuery query) {
      var mine = turn;
      fetching = true;
      stop = new CancellationTokenSource();
      board.Reread();
      try {
        var hosts = await Disk.Hosts(Ng.Settings.Shares, stop.Token);
        if (mine != turn) return;
        fetching = false;
        // An empty drive for discs is no host that keeps silent.
        silent = hosts.Count(host => !host.Ready && host.Kind is HostKind.Network or HostKind.Share);
        Start(query, hosts.Where(host => host.Ready).Select(host => host.Path).ToArray());
      } catch (FileTrouble trouble) {
        if (mine != turn) return;
        fetching = false;
        Say(() => trouble.Message);
      }
    }

    void Start(SearchQuery query, params string[] roots) {
      query.Roots = roots;
      if (query.IsEmpty) {
        // Kind and size can contradict each other.
        Say(() => roots.Length == 0 ? L.T("Kein Host antwortet", "No host answers") : L.T("Das passt nicht zusammen", "These filters do not go together"));
        return;
      }
      if (query.MinSize != null || query.MaxSize != null) if (!query.Files) {
        Say(() => L.T("Ordner haben keine bekannte Größe. Wähle eine andere Art.", "The size of folders is not known. Choose another kind."));
        return;
      }
      var mine = turn;
      try {
        search = searcher.Start(query, now => Main.Post(() => {
          if (mine == turn && !ended) Hear(now);
        }));
        wave.Start();
      } catch (FileTrouble trouble) {
        Say(() => trouble.Message);
      }
      board.Reread();
    }

    /// <summary>New hits, or the end.</summary>
    void Hear(Search from) {
      var news = from.Hits(found.Count);
      found.AddRange(news);
      if (from.Done) wave.Stop();
      if (order == Order.Near) {
        shown.AddRange(news);
        if (news.Count > 0) list.Count = shown.Count;
      } else {
        unsorted = true;
        if (from.Done) sortWait = 0;
      }
      status.Say(Status);
    }

    void SortNow() {
      if (order == Order.Near) {
        shown = new List<Entry>(found);
        Refill();
      } else (unsorted, sortWait) = (true, 0);
    }

    async Task Sort() {
      var (mine, by, all) = (turn, order, found.ToArray());
      (unsorted, sorting, sortWait) = (false, true, SortSeconds);
      try {
        await Task.Run(() => Array.Sort(all, (a, b) => {
          var first = by == Order.Newest ? b.Modified.CompareTo(a.Modified) : by == Order.Largest ? b.Size.CompareTo(a.Size) : Paths.Compare(a.Name, b.Name);
          return first != 0 ? first : Paths.Compare(a.Path, b.Path);
        }));
      } finally {
        sorting = false;
      }
      if (ended || mine != turn) return;
      if (by != order) {
        SortNow();
        return;
      }
      shown = new List<Entry>(all);
      Refill();
      board.Reread();
    }

    // --- The hits ---

    void Refill() => list.Count = shown.Count;

    void Fill(int index, ListRow row) {
      var hit = shown[index];
      row.Icon = Icons.For(hit);
      row.IconColor = Icons.Ink(row.Icon);
      row.Text = hit.Name;
      row.Note = hit.IsFolder || hit.Size < 0 ? "" : Format.Size(hit.Size);
      row.Second = Folder(hit);
      row.On = picked.Contains(hit.Path);
      row.Dim = hit.Hidden;
    }

    /// <summary>Where it lies, seen from where the search began.</summary>
    string Folder(Entry hit) {
      var folder = Paths.Parent(hit.Path) ?? hit.Path;
      var roots = search?.Query.Roots;
      var date = hit.Modified == default ? "" : "   ·   " + Format.Date(hit.Modified);
      if (roots is { Count: 1 }) {
        if (Paths.Same(folder, roots[0])) return L.T("direkt hier", "right here") + date;
        if (Paths.IsInside(folder, roots[0])) return folder.Substring(roots[0] == "/" ? 1 : roots[0].TrimEnd(Paths.Sep).Length + 1) + date;
      }
      return folder + date;
    }

    Entry One => shown.Find(hit => picked.Contains(hit.Path));
    List<Entry> Picked => shown.FindAll(hit => picked.Contains(hit.Path));

    void Press(int index) {
      if (index >= shown.Count) return;
      var hit = shown[index];
      if (several) {
        if (!picked.Add(hit.Path)) picked.Remove(hit.Path);
      } else {
        var again = pressed == hit.Path && Time.unscaledTime - pressedAt < Again;
        picked.Clear();
        picked.Add(hit.Path);
        if (again) Go(hit);
      }
      (pressed, pressedAt) = (hit.Path, Time.unscaledTime);
      list.Refill();
    }

    void PickAll() {
      var all = picked.Count == shown.Count;
      picked.Clear();
      if (!all) foreach (var hit in shown) picked.Add(hit.Path);
      list.Refill();
    }

    void Go(Entry hit) {
      if (hit == null) return;
      InspectTools.GoTo(hit);
      InspectTools.MakeWay(this, board);
    }

    void View() {
      if (!(One is { } hit)) return;
      InspectTools.Aside(board);
      if (Ng.Inspect is Inspect inspect) inspect.Open(hit, shown);
      else Ng.Inspect?.Inspect(hit);
    }

    void Mark() {
      var hits = Picked;
      Ng.Selection.AddRange(hits);
      var folders = hits.Select(hit => Paths.Parent(hit.Path)).Distinct(Paths.Comparer).Count();
      Ng.Sound?.Play(Cue.Select);
      Ng.Dialogs?.Notice(hits.Count == 1 ? L.T($"„{hits[0].Name}“ ist markiert", $"“{hits[0].Name}” is selected")
        : folders == 1 ? L.T($"{Format.Number(hits.Count)} Treffer sind markiert", $"{Format.Number(hits.Count)} hits are selected")
        : L.T($"{Format.Number(hits.Count)} Treffer sind markiert, in {Format.Number(folders)} Räumen. Die Markierungen siehst du dort.", $"{Format.Number(hits.Count)} hits are selected, in {Format.Number(folders)} rooms. You see the marks there."));
    }

    void Collect(Intent intent) => InspectTools.Collect(Picked, intent);

    // --- What happens elsewhere ---

    readonly HashSet<int> followed = new HashSet<int>();
    void HearJobs() => Main.Post(() => {
      if (ended || Ng.Jobs == null) return;
      foreach (var job in Ng.Jobs.Recent) {
        if (!followed.Add(job.Id) || found.Count == 0) continue;
        if (job.Moved.Count > 0) _ = Rename(job.Moved);
        if (job.Kind == JobKind.Trash) _ = Prune(job.Sources);
      }
    });

    async Task Rename(IReadOnlyList<(string From, string To)> moves) {
      var (mine, all) = (turn, found.ToArray());
      var count = 0;
      await Task.Run(() => {
        var there = new Dictionary<string, string>(Paths.Comparer);
        foreach (var (from, to) in moves) there[from] = to;
        for (var i = 0; i < all.Length; i++) {
          var hit = all[i];
          if (!(Above(hit.Path, there.ContainsKey) is { } from)) continue;
          var path = there[from] + hit.Path.Substring(from.Length);
          all[i] = new Entry { Path = path, Name = Paths.Name(path), IsFolder = hit.IsFolder, IsLink = hit.IsLink, OnlineOnly = hit.OnlineOnly, Hidden = hit.Hidden, Size = hit.Size, Modified = hit.Modified, Created = hit.Created };
          count++;
        }
      });
      if (ended || mine != turn || count == 0) return;
      // More may have been found meanwhile, but only behind these.
      for (var i = 0; i < all.Length && i < found.Count; i++) found[i] = all[i];
      Changed();
    }

    /// <summary>The first of a path and the folders above it that is meant, null if none is. There can be thousands of both, so nobody compares each with each.</summary>
    static string Above(string path, Func<string, bool> meant) {
      while (path != null && !meant(path)) path = Paths.Parent(path);
      return path;
    }

    /// <summary>Not everything that was to be thrown away is gone.</summary>
    async Task Prune(IReadOnlyList<string> paths) {
      var (mine, all) = (turn, found.ToArray());
      var thrown = new HashSet<string>(paths, Paths.Comparer);
      var gone = await Task.Run(() => new HashSet<Entry>(all.Where(hit => {
        if (Above(hit.Path, thrown.Contains) == null) return false;
        try {
          Disk.Look(hit.Path);
          return false;
        } catch (FileTrouble trouble) {
          return trouble.Kind == Trouble.NotFound;
        }
      })));
      if (ended || mine != turn || gone.Count == 0) return;
      found.RemoveAll(gone.Contains);
      foreach (var hit in gone) picked.Remove(hit.Path);
      Changed();
    }

    void Changed() {
      if (board == null) return;
      picked.IntersectWith(found.Select(hit => hit.Path));
      SortNow();
      board.Reread();
    }

    public void Update(float dt) {
      wave.Update(dt);
      if (!Shown) return;
      if (unsorted && !sorting && (sortWait -= dt) <= 0) _ = Sort();
      if (!ReferenceEquals(room, Room)) {
        room = Room;
        if (search == null) root = room;
        board.Reread();
      }
      if (search is { Done: false } && (tell -= dt) <= 0) {
        tell = TellSeconds;
        status.Say(Status);
      }
    }

    public void Dispose() {
      ended = true;
      if (Ng.Jobs != null) Ng.Jobs.Changed -= HearJobs;
      Cancel();
      searcher.Dispose();
      wave.Dispose();
      board?.Dispose();
    }
  }
}
