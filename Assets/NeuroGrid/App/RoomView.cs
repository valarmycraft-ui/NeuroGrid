using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Everything of a room that can be seen: the hall, the sign with the path, the places of the crates, the shelves and the desk with the
  /// overview. Rooms tells it what to show and what the user wants of it.
  /// </summary>
  sealed class RoomView : IDisposable {
    /// <summary>How far before the user the desk floats, how far they have to look down to its middle, and how large it is.</summary>
    const float DeskAway = 1.5f, DeskDown = 23.4f, DeskScale = 1.19f;
    const float SignWide = 2.1f;

    readonly Rooms rooms;
    readonly Hall hall = new Hall();
    readonly Shelves shelves;
    readonly RoomGate back, next;
    readonly RoomHead head = new RoomHead();
    readonly RoomFloor floor;
    readonly Boxes board = new Boxes(Make.Block, 4);
    readonly Tag name, path, about, empty, area, areaNote, rear;
    readonly OverviewPanel desk;
    readonly Transform deskAt = new GameObject("Pult").transform;
    bool deskWanted;
    CrateSpot[] spots = Array.Empty<CrateSpot>();
    RoomPlan plan;
    Gallery gallery;
    Color tone;
    IReadOnlyList<Sector> modules = Array.Empty<Sector>();
    int crateSet, section;
    /// <summary>All shelves of the folder stand in the room at once.</summary>
    bool together;
    bool shown;

    public Shelves Shelves => shelves;
    public RoomPlan Plan => plan;
    public IReadOnlyList<CrateSpot> Spots => spots;
    public int CrateSet => crateSet;
    public int Section => section;
    /// <summary>The shelves that stand here.</summary>
    public IReadOnlyList<Sector> Modules => modules;
    public bool Shows(Sector sector) => sector.Kind == SectorKind.Crates ? sector.Section == crateSet : together || sector.Section == section;

    public RoomView(Rooms rooms) {
      this.rooms = rooms;
      shelves = new Shelves(rooms);
      back = new RoomGate(Hall.ReturnWidth, Hall.ReturnHeight, true, rooms.Up);
      next = new RoomGate(Hall.GateWidth, Hall.GateHeight, false, () => rooms.GoTo(gallery.Sections[(section + 1) % gallery.Sections.Count].Modules[0]));
      floor = new RoomFloor(this);
      name = new Tag("", default) { Facing = false, Plate = false, Size = 0.17f, MaxWidth = SignWide - 0.15f, Range = 30, Weight = 40 };
      path = new Tag("", default) { Facing = false, Plate = false, Size = 0.09f, MaxWidth = SignWide - 0.15f, Range = 14, Weight = 20, Color = Look.Cyan };
      about = new Tag("", default) { Facing = false, Plate = false, Size = 0.09f, MaxWidth = SignWide - 0.15f, Range = 12, Weight = 20, Color = Look.Quiet };
      empty = new Tag("", default) { Size = 0.08f, MaxWidth = 2.6f, Weight = 9, Shown = false };
      area = new Tag("", default) { Facing = false, Plate = false, Size = 0.2f, MaxWidth = 1.9f, Range = 24, Weight = 30, Color = Look.Gold };
      areaNote = new Tag("", default) { Facing = false, Plate = false, Size = 0.095f, MaxWidth = 1.9f, Range = 9, Weight = 10, Color = Look.Quiet };
      rear = new Tag("", default) { Facing = false, Plate = false, Turn = Quaternion.Euler(0, 180, 0), Size = 0.17f, MaxWidth = 1.9f, Range = 24, Weight = 12, Color = Look.Quiet };
      desk = new OverviewPanel(rooms, true);
      deskAt.localScale = Vector3.one * DeskScale;
      desk.Board.At.SetParent(deskAt, false);
      Rehearse();
    }

    /// <summary>
    /// Builds a room with several sections nobody sees, as it is still dark. The first time of everything takes many times as long, and would be felt
    /// on the way into the first real room. It stays for one picture, because much is made only when it is drawn. Its folder has a letter of another
    /// font, and is looked at like any other.
    /// </summary>
    void Rehearse() {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      Entry File(string name, bool folder) => new Entry { Path = "C:\\" + name, Name = name, IsFolder = folder, Size = folder ? -1 : 1, Modified = DateTime.UtcNow };
      var files = new Entry[Gallery.FilesPerShelf * (RoomPlan.MostShelves + 1)];
      for (var i = 0; i < files.Length; i++) files[i] = File($"{(char)('A' + i % 26)} {i:000}.txt", false);
      var folder = File("A日", true);
      Show(Gallery.Build(new Listing { Path = "C:\\", Folders = new[] { folder }, Files = files }, new View()), 0, 0, false);
#else
      Entry File(string name, bool folder) => new Entry { Path = "/" + name, Name = name, IsFolder = folder, Size = folder ? -1 : 1, Modified = DateTime.UtcNow };
      var files = new Entry[Gallery.FilesPerShelf * (RoomPlan.MostShelves + 1)];
      for (var i = 0; i < files.Length; i++) files[i] = File($"{(char)('A' + i % 26)} {i:000}.txt", false);
      var folder = File("A日", true);
      Show(Gallery.Build(new Listing { Path = "/", Folders = new[] { folder }, Files = files }, new View()), 0, 0, false);
#endif
      (Ng.Crates as Crates)?.Update(0);
      CrateText.Pack(CrateText.About(folder, new CrateInsight { Glimpse = new Glimpse { Files = 1 } }, false), 20);
      RoomText.About(files[0]);
      Main.Post(Clear);
    }

    public void Dispose() {
      hall.Dispose();
      shelves.Dispose();
      back.Dispose();
      next.Dispose();
      head.Dispose();
      floor.Dispose();
      board.Dispose();
      foreach (var tag in new[] { name, path, about, empty, area, areaNote, rear }) tag.Dispose();
      desk.Dispose();
      UnityEngine.Object.Destroy(deskAt.gameObject);
    }

    void Hide() {
      shown = false;
      hall.Show(false);
      board.Shown = floor.Enabled = false;
      foreach (var tag in new[] { name, path, about, empty, area, areaNote, rear }) tag.Shown = false;
      desk.Board.Show(false);
      back.Set(default, Quaternion.identity, null, null);
      next.Set(default, Quaternion.identity, null, null);
      head.Hide();
    }

    /// <summary>Leaves nothing of the room behind.</summary>
    public void Clear() {
      Hide();
      (gallery, plan, spots, modules, together) = (null, null, Array.Empty<CrateSpot>(), Array.Empty<Sector>(), false);
      shelves.Clear();
      Ng.Crates?.Clear();
    }

    /// <summary>`calm`: the user is in this room already, so everything stays where it is as far as possible.</summary>
    public void Show(Gallery gallery, int crateSet, int section, bool calm) {
      calm &= shown;
      var before = this.gallery?.View;
      var turned = calm && (together || this.section == section) && before.Compact == gallery.View.Compact;
      this.gallery = gallery;
      this.crateSet = gallery.Crates.Count == 0 ? 0 : Mathf.Clamp(crateSet, 0, gallery.Crates.Count - 1);
      this.section = gallery.Sections.Count == 0 ? 0 : Mathf.Clamp(section, 0, gallery.Sections.Count - 1);
      var crates = gallery.Crates.Count == 0 ? Array.Empty<Entry>() : gallery.Crates[this.crateSet].Items;
      var view = gallery.View;
      together = RoomPlan.Fits(Wishes(gallery.Shelves, 0, gallery.Shelves.Count, view), view.Compact, calm && together);
      modules = together ? gallery.Shelves : gallery.Sections[this.section].Modules;
      var first = together ? 0 : this.section * Gallery.ShelvesPerSection;
      var wishes = Wishes(gallery.Shelves, first, modules.Count, view);
      // A last set with few crates stands where the full ones did, or the shelves would jump on the way there.
      var most = gallery.Crates.Count == 0 ? 0 : gallery.Crates[0].Items.Count;
      var stays = calm && plan.Seated == Ng.Settings.Seated && before.Compact == view.Compact && before.Group == view.Group;
      plan = new RoomPlan(crates.Count, most, wishes, view.Compact, !together, Ng.Settings.Seated, stays ? plan : null);
      tone = Look.ToneOf(gallery.Listing.Path);
      hall.Build(plan, !together, tone);
      hall.Show(true);
      shelves.Show(gallery.Shelves, first, modules.Count, plan, view, turned);
      if (!turned) shelves.Appear();

      spots = new CrateSpot[crates.Count];
      for (var i = 0; i < spots.Length; i++) spots[i] = plan.Crate(i, crates[i]);
      Ng.Crates?.Show(gallery.Listing.Path, spots);

      ShowSign();
      ShowHead();
      ShowEmpty();
      var parent = Paths.Parent(gallery.Listing.Path);
      back.Set(new Vector3(0, 0, RoomPlan.Entrance), Quaternion.Euler(0, 180, 0), () => RoomText.NameOf(parent), () => parent == null ? L.T("Zurück zu allen Hosts", "Back to all hosts") : L.T("Eine Ebene höher", "One level up"));
      if (!together) {
        var to = gallery.Sections[(this.section + 1) % gallery.Sections.Count];
        next.Set(new Vector3(0, 0, hall.End), Quaternion.identity, () => L.T($"Weiter: {to.Title}", $"Next: {to.Title}"), () => to.Index == 0 ? L.T("Wieder zum ersten Abschnitt", "Back to the first section") : L.T($"Abschnitt {to.Index + 1} von {gallery.Sections.Count}", $"Section {to.Index + 1} of {gallery.Sections.Count}"));
      } else next.Set(default, Quaternion.identity, null, null);
      ShowDesk(calm);
      shown = true;
      board.Shown = true;
    }

    void ShowSign() {
      const float high = 0.56f, z = 4.3f;
      var bottom = Ng.Settings.Seated ? 2.2f : 2.48f;
      board.Clear();
      board.Add(new Box(new Vector3(0, bottom, z), new Vector3(SignWide, high, 0.05f), tone, 0.1f));
      var (listing, folder) = (gallery.Listing, gallery.Listing.Path);
      name.Words = () => RoomText.NameOf(folder);
      path.Words = () => folder;
      about.Words = () => {
        if (rooms.Trouble != "") return rooms.Trouble;
        var parts = new List<string>();
        if (gallery.Folders > 0) parts.Add(RoomText.Folders(gallery.Folders));
        if (gallery.Files > 0) parts.Add(RoomText.Files(gallery.Files));
        if (gallery.Hidden > 0) parts.Add(L.T($"{gallery.Hidden} versteckt", $"{gallery.Hidden} hidden"));
        return parts.Count == 0 ? L.T("Leer", "Empty") : string.Join("  ·  ", parts);
      };
      about.Color = rooms.Trouble != "" ? Look.Orange : Look.Quiet;
      (name.At, path.At, about.At) = (new Vector3(0, bottom + 0.42f, z - 0.035f), new Vector3(0, bottom + 0.235f, z - 0.035f), new Vector3(0, bottom + 0.1f, z - 0.035f));
      name.Shown = path.Shown = about.Shown = true;

      // For those who look back.
      rear.Words = () => RoomText.NameOf(folder);
      rear.At = new Vector3(0, bottom + 0.3f, z + 0.035f);
      rear.Shown = true;

      // Where the shelves begin, if they stand apart: which ones these are.
      area.Shown = areaNote.Shown = plan.Apart;
      if (!plan.Apart) return;
      var at = new Vector3(0, bottom - 0.28f, Mathf.Max(plan.ShelvesStart + 0.3f, z + 1.1f));
      board.Add(new Box(at, new Vector3(2, 0.4f, 0.05f), Look.Gold, -0.1f));
      (area.At, areaNote.At, rear.At) = (at + new Vector3(0, 0.255f, -0.035f), at + new Vector3(0, 0.085f, -0.035f), at + new Vector3(0, 0.2f, 0.035f));
      var (from, all) = (section, together);
      var (first, last) = (modules[0], modules[modules.Count - 1]);
      area.Words = () => all ? L.T("Dateien", "Files") : gallery.Sections[Mathf.Min(from, gallery.Sections.Count - 1)].Title;
      areaNote.Words = () => all ? first.Key == last.Key ? RoomText.Files(gallery.Files) : $"{first.Name} – {last.Name}" : L.T($"Abschnitt {from + 1} von {gallery.Sections.Count}  ·  {RoomText.Files(gallery.Files)}", $"Section {from + 1} of {gallery.Sections.Count}  ·  {RoomText.Files(gallery.Files)}");
    }

    static List<RoomPlan.Wish> Wishes(IReadOnlyList<Sector> all, int first, int count, View view) {
      // Not more than can stand together anyway: there may be thousands.
      count = Mathf.Min(count, RoomPlan.MostShelves + 1);
      var wishes = new List<RoomPlan.Wish>(count);
      for (var i = first; i < first + count; i++) {
        var shelf = all[i];
        var head = Look.Width(RoomText.HeadOf(all, i, view));
        wishes.Add(new RoomPlan.Wish(shelf.Id, shelf.Items.Count, Mathf.Clamp(Mathf.Max(head * 0.11f + 0.1f, Look.Width(RoomText.CountOf(all, i, view)) * 0.045f + 0.08f + (shelf.Of > 1 ? 2 : 1) * 0.12f), 0, 1.25f)));
      }
      return wishes;
    }

    public void Reread() {
      if (shown) ShowSign();
    }

    void ShowHead() {
      if (gallery.Crates.Count == 0) {
        head.Hide();
        return;
      }
      var set = gallery.Crates[crateSet];
      head.Set(plan.CrateHead, () => set.Title, () => set.Of > 1 ? $"{Format.Number(set.Items.Count)} {L.T("von", "of")} {Format.Number(gallery.Folders)}" : RoomText.Folders(set.Items.Count));
      head.Add(1, Icon.Select, () => L.T($"Diese Ordner markieren ({set.Items.Count})", $"Select these folders ({set.Items.Count})"), () => rooms.SelectGroup(set, false, !rooms.HasAll(set)), () => rooms.HasAll(set));
      if (set.Of < 2) return;
      head.Add(2, Icon.SelectAll, () => L.T($"Alle Ordner markieren ({Format.Number(gallery.Folders)})", $"Select all folders ({Format.Number(gallery.Folders)})"), () => rooms.SelectGroup(set, true, !rooms.HasGroup(set)), () => rooms.HasGroup(set));
      Sector before = gallery.Crates[(crateSet + set.Of - 1) % set.Of], after = gallery.Crates[(crateSet + 1) % set.Of];
      head.Add(-1, Icon.Right, () => after.Title, () => rooms.ShowCrates(after));
      head.Add(-2, Icon.Left, () => before.Title, () => rooms.ShowCrates(before));
    }

    void ShowEmpty() {
      empty.Shown = gallery.Folders + gallery.Files == 0;
      empty.At = new Vector3(0, Ng.Settings.Seated ? 1.15f : 1.5f, 2.4f);
      empty.Words = () => gallery.Hidden > 0 ? L.T("Hier ist nichts zu sehen", "There is nothing to see here") : L.T("Dieser Ordner ist leer", "This folder is empty");
      empty.NoteWords = () => gallery.Hidden > 0 ? L.T($"{RoomText.Things(gallery.Hidden)} versteckt. Zeigen kannst du sie in den Einstellungen.", $"{RoomText.Things(gallery.Hidden)} hidden. You can show them in the settings.")
        : L.T("Lege etwas aus deiner DataBag ab oder erstelle etwas Neues.", "Place something from your DataBag or create something new.");
    }

    /// <summary>
    /// The desk with the overview, only where not all shelves can be seen at once. It floats low over the aisle before the place where the user
    /// arrives: there they see all of it at once, and it covers nothing but the ground, neither for those who sit nor for those who stand.
    /// </summary>
    void ShowDesk(bool calm) {
      deskWanted = !together;
      if (!deskWanted) {
        desk.Board.Show(false);
        return;
      }
      if (!calm) {
        var eyes = Mathf.Clamp(Ng.Rig?.EyeHeight ?? 1.6f, 1, 1.9f);
        deskAt.SetPositionAndRotation(new Vector3(0, eyes - DeskAway * Mathf.Tan(DeskDown * Mathf.Deg2Rad), DeskAway), Quaternion.Euler(DeskDown, 0, 0));
      }
      desk.Fill(true);
    }

    public void DropHint(bool over) => hall.DropHint(over);

    public void RefreshMarks() {
      shelves.RefreshMarks();
      head.Refresh();
    }

    /// <summary>The file or folder a ray meets first, for sweeping over them.</summary>
    public Entry Meet(Ray ray) {
      var found = shelves.Meet(ray, out var distance);
      foreach (var spot in spots) {
        if (!(Ng.Crates?.PlaceOf(spot.Entry.Path) is { } at)) continue;
        var half = spot.Size * 0.55f;
        var middle = at + Vector3.up * half - ray.origin;
        var along = Vector3.Dot(middle, ray.direction);
        if (along < 0 || along - half > distance || (middle - ray.direction * along).sqrMagnitude > half * half) continue;
        (distance, found) = (along - half, spot.Entry);
      }
      return found;
    }

    public void Update(float dt) {
      if (!shown) return;
      hall.Update(dt);
      shelves.Update(dt);
      back.Update();
      next.Update();
      floor.Enabled = Ng.Carry is { } carry && Ng.Rig is { } rig && (rig.Left.Squeeze && carry.Carries(rig.Left) || rig.Right.Squeeze && carry.Carries(rig.Right));
      // What is carried has a sign of its own that would lie on this one.
      var nothing = gallery.Folders + gallery.Files == 0 && !floor.Enabled;
      if (empty.Shown != nothing) empty.Shown = nothing;
      if (Look.Eye is not { } eye) return;
      // While the user is on the way through the warp, the desk of the room they leave or come to must not stand in it.
      // The same overview is not needed twice, and the map and miniatures need the place before the user for themselves.
      var near = deskWanted && !(Ng.Hub is { Warping: true }) && !(Ng.Overview is Overview { Shown: true }) && !(Ng.Atlas is { Shown: true }) && deskAt.position.z - eye.position.z > (desk.Board.Shown ? 0.4f : 0.6f)
        && !(Ng.Crates is Crates crates && crates.HasMiniatureAt(deskAt.position, 0.9f));
      desk.Board.Show(near);
      if (near) desk.Update();
    }

    public void ChangeOverview() {
      if (deskWanted) desk.Refresh();
    }
  }

  /// <summary>The ground of the room, only there while something is carried that could be put down.</summary>
  sealed class RoomFloor : Pointable, IDropTarget, IDisposable {
    readonly RoomView view;
    public RoomFloor(RoomView view) {
      this.view = view;
      Enabled = false;
      Ng.Pointing.Add(this);
    }
    public void Dispose() => Ng.Pointing.Remove(this);

    public override bool Meets(Ray ray, out float distance) {
      distance = float.PositiveInfinity;
      if (ray.direction.y > -0.02f || view.Plan == null) return false;
      distance = -ray.origin.y / ray.direction.y;
      var at = ray.GetPoint(distance);
      return Mathf.Abs(at.x) < RoomPlan.Side && at.z > RoomPlan.Entrance && at.z < view.Plan.End;
    }
    public string DropFolder => Ng.Rooms?.Path is { Length: > 0 } path ? path : null;
    public void DropHint(bool over) => view.DropHint(over);
    public override string ToString() => "Boden";
  }
}
