using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>The overview beside the user, wherever they are in the room. More on it than on the desk they arrive at.</summary>
  public sealed class Overview : IPart, IDisposable {
    OverviewPanel panel;

    public bool Shown => panel != null && panel.Board.Shown;

    public void Show(bool shown) {
      if (!shown || !(Ng.Rooms is Rooms { Gallery: { } } rooms)) {
        panel?.Board.Show(false);
        return;
      }
      if (panel == null) {
        panel = new OverviewPanel(rooms, false);
        panel.Gone = () => InspectTools.MakeWay(this, panel.Board);
        rooms.Changed += Follow;
      }
      panel.Fill(rooms.Gallery.Files > 0);
      panel.Board.Show(Spot.Front);
    }

    void Follow() {
      if (!Shown) return;
      if (Ng.Rooms.Gallery == null) Show(false);
      else panel.Refresh();
    }

    public void Update(float dt) {
      if (Shown) panel.Update();
    }

    public void Dispose() => panel?.Dispose();
  }

  /// <summary>
  /// All letters or other groups of a room, and all sets of crates, to go to any of them directly. A group with many shelves opens and shows
  /// them one by one with the names they begin with.
  /// </summary>
  sealed class OverviewPanel : IDisposable {
    const int DeskLetters = 14;

    readonly struct Cell {
      public readonly string Text, Note;
      public readonly Action Run;
      public readonly bool On;
      public Cell(string text, string note, bool on, Action run) => (Text, Note, On, Run) = (text, note, on, run);
    }

    readonly Rooms rooms;
    readonly bool desk;
    readonly int rows;
    public readonly Board Board;
    readonly Tabs kinds, groups;
    readonly Stack grid, pages;
    readonly Button[] buttons;
    readonly List<Cell> cells = new List<Cell>();
    readonly Label which;
    bool files, stale;
    /// <summary>The group that is open, null for all groups.</summary>
    string open;
    int page;

    /// <summary>After the user was taken somewhere, as the panel would cover it.</summary>
    public Action Gone;

    int PerPage => grid.Columns * rows;
    int Pages => Mathf.Max(1, (cells.Count + PerPage - 1) / PerPage);

    /// <summary>`desk`: a low and wide one that belongs to the room, with only what leads to the shelves.</summary>
    public OverviewPanel(Rooms rooms, bool desk) {
      (this.rooms, this.desk, rows) = (rooms, desk, desk ? 2 : 4);
      buttons = new Button[rows * (desk ? DeskLetters : 6)];
      Board = new Board(desk ? (Func<string>)null : () => L.T("Übersicht", "Overview"), 0.79f, 0, !desk) { Icon = Icon.Shelf, Movable = !desk, Level = desk ? 5 : 10 };
      var body = Board.Body;
      if (desk) grid = body.Grid(DeskLetters, 0.05f);
      var bar = desk ? body.Row(0.042f) : body;
      kinds = bar.Tabs(i => Choose(i == 1), () => L.T("Ordner", "Folders") + Count(rooms.Gallery?.Folders), () => L.T("Dateien", "Files") + Count(rooms.Gallery?.Files));
      kinds.Icons = new[] { Icon.Folder, Icon.File };
      kinds.Share = 1.2f;
      grid ??= body.Grid(6, 0.058f);
      for (var i = 0; i < buttons.Length; i++) {
        var index = i;
        var button = grid.Button(Icon.None, () => At(index).Text, () => At(index).Run?.Invoke());
        if (!desk) button.Note = () => At(index).Note;
        button.Tint = Look.Gold;
        button.Size = 0.027f;
        buttons[i] = button;
      }
      pages = bar.Row(desk ? 0.042f : 0.046f);
      var home = pages.Button(Icon.Back, desk ? (Func<string>)null : () => L.T("Alle Gruppen", "All groups"), () => Open(null));
      home.Name = () => L.T("Alle Gruppen", "All groups");
      home.ShownIf = () => open != null;
      pages.Button(Icon.Left, (string)null, () => Turn(-1)).Width = 0.07f;
      which = pages.Text(() => desk ? $"{page + 1} / {Pages}" : L.T($"Seite {page + 1} von {Pages}", $"Page {page + 1} of {Pages}"), Ui.Small, Look.Quiet, Side.Middle);
      pages.Button(Icon.Right, (string)null, () => Turn(1)).Width = 0.07f;
      if (!desk) body.Line();
      groups = bar.Tabs(i => rooms.SetView(rooms.View.With(group: (GroupBy)i)), () => L.T("Buchstabe", "Letter"), () => L.T("Art", "Type"), () => L.T("Alter", "Age"), () => L.T("Ohne", "None"));
      groups.ChosenIf = () => (int)rooms.View.Group;
      groups.ShownIf = () => files;
      groups.Share = 1.6f;
      if (desk) return;
      var row = body.Row(0.05f);
      row.Toggle(() => L.T("Kompakt", "Compact"), () => rooms.View.Compact, value => rooms.SetView(rooms.View.With(compact: value))).ShownIf = () => files;
      row.Toggle(() => L.T("Auswahlmodus", "Select mode"), () => rooms.SelectMode, value => rooms.SelectMode = value);
    }

    public void Dispose() => Board.Dispose();

    /// <summary>There is no room for it on the desk, and the sign of the room tells it.</summary>
    string Count(int? count) => desk ? "" : $" ({Format.Number(count ?? 0)})";

    Cell At(int index) => page * PerPage + index < cells.Count && index < PerPage ? cells[page * PerPage + index] : default;

    /// <summary>For a room the user just came into.</summary>
    public void Fill(bool files) {
      var gallery = rooms.Gallery;
      if (gallery == null) return;
      this.files = files && gallery.Files > 0 || gallery.Folders == 0;
      (open, page) = (null, 0);
      Refresh();
    }

    void Choose(bool files) {
      this.files = files;
      Open(null);
    }
    void Open(string group) {
      (open, page) = (group, 0);
      Refresh();
      Board.Rest();
    }
    void Turn(int way) {
      page = (page + way + Pages) % Pages;
      Refresh();
    }

    /// <summary>After the content, the view or the section on show changed.</summary>
    public void Refresh() => stale = true;

    public void Update() {
      if (stale && rooms.Gallery != null) Write(rooms.Gallery);
    }

    void Write(Gallery gallery) {
      stale = false;
      if (files && gallery.Files == 0 || !files && gallery.Folders == 0) (files, open, page) = (gallery.Files > 0, null, 0);
      kinds.Shown = gallery.Folders > 0 && gallery.Files > 0;
      kinds.Chosen = files ? 1 : 0;
      cells.Clear();
      if (!files) foreach (var set in gallery.Crates) cells.Add(new Cell(set.Of > 1 ? Range(set) : set.Title, null, set.Index == rooms.CrateSet, () => GoTo(set)));
      else if (open == null) {
        foreach (var shelf in gallery.Shelves) {
          if (shelf.Index > 0) continue;
          var last = shelf;
          var many = shelf.Of > 1;
          cells.Add(new Cell(shelf.Name, Format.Number(shelf.GroupCount), OnShow(gallery, shelf), () => {
            // They will want to choose one of its shelves next.
            if (many) Open(shelf.Key);
            GoTo(shelf);
          }));
        }
      } else {
        foreach (var shelf in gallery.Shelves) if (shelf.Key == open) cells.Add(new Cell($"{shelf.Index + 1}   {shelf.Items[0].Name}", null, rooms.Shows(shelf), () => GoTo(shelf)));
        if (cells.Count == 0) {
          open = null;
          Refresh();
          return;
        }
      }
      // Letters are short, everything else needs more space.
      var letters = open == null && files && gallery.View.Group == GroupBy.Letter;
      grid.Columns = desk ? letters ? DeskLetters : 4 : letters ? 6 : 3;
      page = Mathf.Clamp(page, 0, Pages - 1);
      // If everything stands in the room, that needs no light. It would only look as if all of it were chosen.
      var lit = cells.Exists(cell => !cell.On);
      for (var i = 0; i < buttons.Length; i++) {
        buttons[i].Shown = At(i).Text != null;
        if (desk) buttons[i].Size = letters ? 0.032f : Ui.Size;
        buttons[i].On = lit && At(i).On;
      }
      pages.Shown = open != null || Pages > 1;
      Board.Reread();
    }

    void GoTo(Sector sector) {
      rooms.GoTo(sector);
      Gone?.Invoke();
    }

    static string Range(Sector set) => $"{set.Index + 1}   {set.Items[0].Name}";

    /// <summary>Whether a shelf of the group stands in the room.</summary>
    bool OnShow(Gallery gallery, Sector group) {
      foreach (var shelf in gallery.Shelves) if (shelf.Key == group.Key && rooms.Shows(shelf)) return true;
      return false;
    }
  }
}
