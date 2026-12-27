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
  /// DataCompressor: looks into ZIP archives without unpacking anything, unpacks them into a new folder, and packs things into new ones. Existing files
  /// are never overwritten, and archives that try to get out of their folder are refused.
  /// </summary>
  public sealed class Compressor : IArchive, IDisposable {
    /// <summary>A folder in an archive, or a file. Folders often have no entry of their own.</summary>
    sealed class Node {
      public string Name;
      public ArchiveEntry File;
      public Node Parent;
      public List<Node> Inside;
      public Dictionary<string, Node> Folders;
      public long Bytes;
      public int Files;
      public bool IsFolder => Inside != null;
    }

    Board board;
    ListView list;
    Entry archive;
    ArchiveListing listing;
    Node here;
    Func<string> problem;
    CancellationTokenSource stop;
    int turn, secret;
    bool reading, unpacking, ended;
    string target, done;

    bool Shown => board is { Shown: true };

    public Compressor() {
      Simulation.On("archive", line => _ = LookUp((string)line["path"]));
      Simulation.On("pack", line => _ = LookUp(line["paths"].ToObject<string[]>(), (string)line["folder"]));
      Simulation.Report("archive", () => !Shown ? null : new JObject { ["path"] = archive?.Path, ["folder"] = PathOf(here), ["rows"] = here?.Inside.Count ?? 0, ["reading"] = reading, ["status"] = Status(), ["target"] = target, ["done"] = done });
    }

    async Task LookUp(string path) => Open(await Disk.Stat(path));
    async Task LookUp(string[] paths, string folder) {
      var entries = new List<Entry>();
      foreach (var path in paths) entries.Add(await Disk.Stat(path));
      Pack(entries, folder);
    }

    internal static bool IsZip(Entry entry) => entry is { IsFolder: false } && string.Equals(Kinds.Extension(entry.Name), "zip", StringComparison.OrdinalIgnoreCase);

    // --- Packing ---

    public void Pack(IReadOnlyList<Entry> entries, string folder) {
      if (entries == null || entries.Count == 0) {
        Ng.Dialogs?.Notice(L.T("Zeig erst auf etwas oder markiere es", "Point at something or select it first"));
        return;
      }
      if (string.IsNullOrEmpty(folder)) {
        Ng.Dialogs?.Notice(L.T("Betritt erst den Raum, in dem das Archiv entstehen soll", "First enter the room where the archive shall be"));
        return;
      }
      _ = AskForName(entries.ToArray(), folder);
    }

    static async Task AskForName(Entry[] entries, string folder) {
      var name = entries.Length == 1 ? Names.Split(entries[0].Name, entries[0].IsFolder).Stem : Paths.IsRoot(folder) ? L.T("Archiv", "Archive") : Paths.Name(folder);
      try {
        name = await Conflicts.FreeName(folder, name + ".zip", false);
      } catch (FileTrouble trouble) {
        Ng.Dialogs?.Notice(trouble.Message, NoticeKind.Bad);
        return;
      }
      var known = Ng.Rooms?.Listing is { } room && Paths.Same(room.Path, folder) ? new HashSet<string>(room.Files.Concat(room.Folders).Select(entry => entry.Name), Paths.Comparer) : new HashSet<string>();
      static string Whole(string text) => text.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? text : text + ".zip";
      var title = entries.Length == 1 ? L.T($"„{entries[0].Name}“ packen: Wie soll das ZIP-Archiv heißen?", $"Pack “{entries[0].Name}”: what shall the ZIP archive be called?")
        : L.T($"{Format.Number(entries.Length)} Einträge packen: Wie soll das ZIP-Archiv heißen?", $"Pack {Format.Number(entries.Length)} entries: what shall the ZIP archive be called?");
      Ng.Dialogs?.Type(title, name,
        text => text.Trim() == "" ? L.T("Der Name fehlt", "The name is missing") : Names.Problem(Whole(text)) is { Length: > 0 } wrong ? wrong : known.Contains(Whole(text)) ? L.T("Diesen Namen gibt es hier schon", "This name is taken here") : "",
        text => {
          try {
            Ng.Jobs.Zip(entries.Select(entry => entry.Path), folder, Whole(text));
          } catch (FileTrouble trouble) {
            Ng.Dialogs?.Notice(trouble.Message, NoticeKind.Bad);
          }
        }, Names.Split(name, false).Stem.Length);
    }

    // --- Looking inside ---

    void Build() {
      board = new Board(() => archive?.Name ?? "DataCompressor", 0.78f, 0.84f) { Icon = Icon.Archive, Tint = Look.Gold };
      board.Closed += Close;
      var row = board.Body.Row(0.05f);
      row.ShownIf = () => here != null;
      row.Add(new Button(Icon.Up, (Func<string>)null, () => Enter(here.Parent)) { Width = 0.06f, Name = () => L.T("Eine Ebene hoch", "One level up"), EnabledIf = () => here?.Parent != null });
      row.Add(new Label(() => here == null ? "" : here.Parent == null ? L.T("Ganz oben im Archiv", "Top of the archive") : PathOf(here).Replace("/", "  ›  "), Ui.Size) { Icon = Icon.FolderOpen, IconColor = Look.Gold });
      var progress = board.Body.Progress(0.008f);
      progress.Value = -1;
      progress.ShownIf = () => reading || unpacking;
      board.Body.Add(new Label(Status, Ui.Small, Look.Quiet) { Lines = 3 });
      list = board.Body.List(Fill, Press, 0.046f);
      list.Empty = () => reading || problem != null ? "" : L.T("Hier ist nichts darin", "There is nothing in here");
      board.Body.Add(new Label(() => target == null || !CanUnpack ? "" : done != null ? L.T($"Entpackt in den neuen Ordner „{NameOf(done)}“", $"Unpacked into the new folder “{NameOf(done)}”")
        : Paths.Same(target, Paths.Parent(archive.Path)) ? L.T($"Entpackt wird neben das Archiv, in einen neuen Ordner in „{NameOf(target)}“", $"Unpacks next to the archive, into a new folder in “{NameOf(target)}”")
        : L.T($"Entpackt wird in den Raum „{NameOf(target)}“, in einen neuen Ordner", $"Unpacks into the room “{NameOf(target)}”, into a new folder"), Ui.Small, Look.White) { Lines = 2 });
      row = board.Body.Row();
      row.Add(new Button(Icon.Unzip, () => L.T("Entpacken", "Unpack"), Unpack) { EnabledIf = () => CanUnpack && !unpacking });
      row.Add(new Button(Icon.Reset, () => Elsewhere ? L.T("In diesen Raum", "To this room") : L.T("Neben das Archiv", "Next to the archive"), () => {
        target = Elsewhere ? Ng.Rooms.Path : Paths.Parent(archive.Path);
        done = null;
        board.Reread();
      }) { Icon = Icon.Folder, ShownIf = () => CanUnpack && done == null && OtherTarget, Share = 1.1f });
      row.Add(new Button(Icon.Pin, () => L.T("Hingehen", "Go there"), () => _ = GoToDone()) { ShownIf = () => done != null });
      row.Add(new Button(Icon.Info, () => L.T("Eigenschaften", "Properties"), () => {
        if (!(Ng.Inspect is Inspect inspect)) return;
        inspect.Open(archive, null, board);
        Close();
      }) { ShownIf = () => archive != null, Share = 1.1f });
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      row.Add(new Button(Icon.Program, () => L.T("In Windows öffnen", "Open in Windows"), () => InspectTools.OpenOutside(archive)) { ShownIf = () => problem != null && archive != null, Share = 1.2f });
#else
      row.Add(new Button(Icon.Program, () => L.T("Im Programm öffnen", "Open in app"), () => InspectTools.OpenOutside(archive)) { ShownIf = () => problem != null && archive != null, Share = 1.2f });
#endif
    }

    static string NameOf(string path) => Paths.IsRoot(path) ? path : Paths.Name(path);
    bool CanUnpack => listing != null && listing.Problem == "" && listing.Files > secret;
    /// <summary>The room the user is in is neither the hub nor where the archive lies.</summary>
    bool OtherTarget => archive != null && !string.IsNullOrEmpty(Ng.Rooms?.Path) && !Paths.Same(Ng.Rooms.Path, Paths.Parent(archive.Path));
    /// <summary>The button offers the room, because the target is still the folder of the archive.</summary>
    bool Elsewhere => OtherTarget && target != null && !Paths.Same(target, Ng.Rooms.Path);

    static string PathOf(Node node) => node?.Parent == null ? "" : node.Parent.Parent == null ? node.Name : PathOf(node.Parent) + "/" + node.Name;

    string Status() {
      if (problem != null) return problem();
      if (reading) return L.T("Das Inhaltsverzeichnis wird gelesen …", "Reading the table of contents …");
      if (listing == null) return "";
      if (listing.Problem != "") return L.T("Lässt sich hier nicht entpacken: ", "Cannot be unpacked here: ") + listing.Problem;
      var text = L.T($"{InspectTools.Count(listing.Files, "Datei", "Dateien")}, entpackt {Format.Size(listing.Bytes)}, gepackt {Format.Size(archive.Size)}", $"{InspectTools.Count(listing.Files, "file", "files")}, {Format.Size(listing.Bytes)} unpacked, {Format.Size(archive.Size)} packed");
      return secret > 0 ? text + L.T($". {InspectTools.Count(secret, "Datei ist", "Dateien sind")} mit einem Passwort geschützt: Das kann NeuroGrid nicht entpacken.", $". {InspectTools.Count(secret, "file is", "files are")} protected by a password, which NeuroGrid cannot unpack.") : text;
    }

    void Close() {
      turn++;
      stop?.Cancel();
      (reading, listing, here) = (false, null, null);
      list.Count = 0;
      board.Show(false);
    }

    public void Open(Entry wanted) {
      if (wanted == null) return;
      if (board == null) Build();
      turn++;
      stop?.Cancel();
      (archive, listing, here, problem, done, reading, secret) = (wanted, null, null, null, null, false, 0);
      target = Paths.Parent(wanted.Path);
      list.Count = 0;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      if (!IsZip(wanted)) problem = () => L.T("NeuroGrid öffnet nur ZIP-Archive. Dieses hier öffnet vielleicht ein Windows-Programm.", "NeuroGrid only opens ZIP archives. A Windows program may open this one.");
#else
      if (!IsZip(wanted)) problem = () => L.T("NeuroGrid öffnet nur ZIP-Archive. Dieses hier öffnet vielleicht ein anderes Programm.", "NeuroGrid only opens ZIP archives. Another program may open this one.");
#endif
      else _ = Read();
      board.Reread();
      if ((Ng.Inspect as Inspect)?.Showing(wanted) is { } before) {
        board.Replace(before);
        Ng.Inspect.Show(false);
      } else board.Show(Spot.Front);
    }

    async Task Read() {
      var mine = turn;
      stop = new CancellationTokenSource();
      var token = stop.Token;
      reading = true;
      try {
        var found = await Archives.Read(archive.Path, token);
        var top = await Task.Run(() => Sort(found, token));
        if (mine != turn) return;
        (listing, secret) = (found, found.Entries.Count(entry => entry.Encrypted));
        reading = false;
        Enter(top);
      } catch (FileTrouble trouble) {
        if (mine != turn) return;
        reading = false;
        problem = () => L.T("Das Archiv lässt sich nicht lesen: ", "The archive cannot be read: ") + trouble.Message;
        board.Reread();
      } catch (OperationCanceledException) { }
    }

    /// <summary>Puts the long list of an archive into folders. Names are only shown, so even malicious ones do no harm.</summary>
    static Node Sort(ArchiveListing listing, CancellationToken token) {
      static Node Folder(string name, Node parent) => new Node { Name = name, Parent = parent, Inside = new List<Node>(), Folders = new Dictionary<string, Node>() };
      var top = Folder("", null);
      foreach (var entry in listing.Entries) {
        token.ThrowIfCancellationRequested();
        var parts = entry.Path.Split('/');
        var at = top;
        // Whoever nests deeper than this only wants to annoy.
        for (var i = 0; i < Math.Min(parts.Length, 200) - (entry.IsFolder ? 0 : 1); i++) {
          if (!at.Folders.TryGetValue(parts[i], out var next)) {
            next = Folder(parts[i], at);
            at.Folders[parts[i]] = next;
            at.Inside.Add(next);
          }
          at = next;
        }
        if (entry.IsFolder) continue;
        at.Inside.Add(new Node { Name = entry.Name, Parent = at, File = entry, Bytes = entry.Size });
        for (var each = at; each != null; each = each.Parent) {
          each.Files++;
          each.Bytes += Math.Min(entry.Size, long.MaxValue - each.Bytes);
        }
      }
      var left = new Stack<Node>();
      left.Push(top);
      while (left.Count > 0) {
        var folder = left.Pop();
        folder.Inside.Sort((a, b) => a.IsFolder != b.IsFolder ? a.IsFolder ? -1 : 1 : Paths.Compare(a.Name, b.Name));
        foreach (var inside in folder.Folders.Values) left.Push(inside);
      }
      return top;
    }

    void Enter(Node folder) {
      if (folder == null) return;
      var from = here;
      here = folder;
      list.Count = folder.Inside.Count;
      // Coming back, the folder just left is in sight.
      var index = from != null ? folder.Inside.IndexOf(from) : -1;
      list.ScrollTo(Math.Max(0, index), index >= 0);
      board.Reread();
    }

    void Fill(int index, ListRow row) {
      var node = here.Inside[index];
      row.Icon = node.IsFolder ? Icon.Folder : node.File.IsLink ? Icon.Link : node.File.Encrypted ? Icon.Lock : Icons.For(node.Name);
      row.IconColor = Icons.Ink(row.Icon);
      row.Text = node.Name;
      row.Note = node.IsFolder ? InspectTools.Count(node.Files, L.T("Datei", "file"), L.T("Dateien", "files")) + ", " + Format.Size(node.Bytes) : Format.Size(node.Bytes);
    }

    void Press(int index) {
      if (here != null && index < here.Inside.Count && here.Inside[index].IsFolder) Enter(here.Inside[index]);
    }

    // --- Unpacking ---

    async void Unpack() {
      Job job;
      var mine = turn;
      try {
        job = Ng.Jobs.Unzip(archive.Path, target);
      } catch (FileTrouble trouble) {
        Ng.Dialogs?.Notice(trouble.Message, NoticeKind.Bad);
        return;
      }
      unpacking = true;
      done = null;
      board.Reread();
      await job.Ending;
      unpacking = false;
      if (ended || mine != turn) return;
      if (job.Results.Count > 0) done = job.Results[0];
      board.Reread();
    }

    async Task GoToDone() {
      try {
        var folder = await Disk.Stat(done);
        board.Show(false);
        InspectTools.GoTo(folder);
      } catch (FileTrouble trouble) {
        Ng.Dialogs?.Notice(trouble.Message, NoticeKind.Bad);
      }
    }

    public void Update(float dt) { }

    public void Dispose() {
      ended = true;
      stop?.Cancel();
      board?.Dispose();
    }
  }
}
