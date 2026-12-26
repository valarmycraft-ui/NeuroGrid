using System;
using System.Collections.Generic;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// The parts of the program as others see them. Every part is created once by Boot, in the order of the fields, and can be null
  /// while the program starts or in tests of a single part. Parts talk to each other only through these interfaces and the models of NeuroGrid.Core.
  /// </summary>
  public static class Ng {
    // Logic, from NeuroGrid.Core
    public static Store Store;
    public static Jobs Jobs;
    public static Selection Selection;
    public static Bag Bag;
    public static Sizes Sizes;

    // Foundation
    public static Rig Rig;
    public static Pointing Pointing;

    // Parts
    public static ISound Sound;
    public static IDialogs Dialogs;
    public static IRooms Rooms;
    public static ICrates Crates;
    public static ICarry Carry;
    public static IHub Hub;
    public static IAtlas Atlas;
    public static IHud Hud;
    public static IPart BagView, Flow, Scan, Recycler, Storage, Overview;
    public static IInspect Inspect;
    public static ITransfers Transfers;
    public static IArchive Archive;

    /// <summary>Settings in short.</summary>
    public static Settings Settings => Store.Settings;
  }

  /// <summary>A part that can be shown and hidden, such as a panel beside the user.</summary>
  public interface IPart {
    bool Shown { get; }
    void Show(bool shown);
  }

  public enum Cue { Hover, Select, Deselect, Grab, Drop, Open, Enter, Leave, Warp, Bag, Unbag, Done, Error, Ask, Key, Reset, Teleport, Turn }

  public interface ISound {
    /// <summary>`at` is where it comes from, null for the user themselves.</summary>
    void Play(Cue cue, Vector3? at = null);
    /// <summary>Set while a film or music plays, so that the background sound goes away.</summary>
    bool Hushed { get; set; }
  }

  public enum NoticeKind { Info, Good, Bad }

  public sealed class Answer {
    public string Text;
    public Action Run;
    /// <summary>Changes or removes something. Shown in another colour and never the default.</summary>
    public bool Grave;
    public Answer(string text, Action run = null, bool grave = false) => (Text, Run, Grave) = (text, run, grave);
  }

  /// <summary>Questions, notes and the keyboard. Stand in front of the user, not glued to the head.</summary>
  public interface IDialogs {
    bool Open { get; }
    /// <summary>The last answer is the one for "back", such as Cancel.</summary>
    void Ask(string title, string text, params Answer[] answers);
    /// <summary>Asks for a text with the virtual keyboard; a real keyboard works too. `check` returns what is wrong with it, or "". `done` is only called for a text without problem.</summary>
    void Type(string title, string text, Func<string, string> check, Action<string> done, int selectLength = -1);
    /// <summary>A short note that disappears by itself.</summary>
    void Notice(string text, NoticeKind kind = NoticeKind.Info);
  }

  /// <summary>Which room the user is in, and the way from one to the next. The present room stays usable until the next one is ready; only the latest wish counts.</summary>
  public interface IRooms {
    /// <summary>Folder of the present room, "" while in the Matrix Hub.</summary>
    string Path { get; }
    /// <summary>Null in the hub and before the first room is ready.</summary>
    Listing Listing { get; }
    bool Busy { get; }
    /// <summary>What the user means: the entries selected with DataSelect, or else the one they last pointed out. Never executes anything by itself.</summary>
    IReadOnlyList<Entry> Meant { get; }
    /// <summary>The file or folder this hand points at or is about to take, null for none. What Meant says does not depend on it.</summary>
    Entry Under(Hand hand);
    /// <summary>Marks one entry as the one meant, takes the user to it if it cannot be read from where they are, and lets it shine.</summary>
    void PointOut(string path);
    /// <summary>Enters a folder. `focus` is the path of something inside to point out on arrival. Between hosts this is a Matrix Warp.</summary>
    void Enter(string folder, string focus = null);
    /// <summary>To the parent folder, from a root to the hub. The crate just left is then pointed out.</summary>
    void Up();
    void Back();
    void Forward();
    bool CanBack { get; }
    bool CanForward { get; }
    void Cancel();
    /// <summary>Reads the present folder again.</summary>
    void Refresh();
    /// <summary>Called by the hub when the user takes it as their place.</summary>
    void EnterHub();
    event Action Changed;

    // View: grouping, sorting, normal/compact. Never touches files or the selection.
    View View { get; }
    void SetView(View view);
    /// <summary>Sections of crates and shelves for choosing directly.</summary>
    Gallery Gallery { get; }
    /// <summary>Takes the user before a section of shelves (or crates) without a walk.</summary>
    void GoTo(Sector sector);

    // DataSelect
    /// <summary>While on, the trigger marks what it hits, and everything it is swept over.</summary>
    bool SelectMode { get; set; }
    /// <summary>Marks or unmarks a whole module or, with `whole`, the whole letter or group it belongs to, also what is not shown. Asks first if that is a lot.</summary>
    void SelectGroup(Sector sector, bool whole, bool on);

    // Crates
    /// <summary>Spatial Reset. None of them moves the user or touches a file.</summary>
    void ResetCrate(string folder);
    void ResetRoom();
    void ResetAll();
    bool CanUndoReset { get; }
    /// <summary>The name of the room UndoReset would bring back if that is not the present one, or null.</summary>
    string UndoResetElsewhere { get; }
    void UndoReset();
  }

  public readonly struct CrateSpot {
    public readonly Entry Entry;
    /// <summary>Middle of the bottom, and the front looks along -forward.</summary>
    public readonly Pose Home;
    /// <summary>Edge length in metres of a closed crate.</summary>
    public readonly float Size;
    public CrateSpot(Entry entry, Pose home, float size) => (Entry, Home, Size) = (entry, home, size);
  }

  /// <summary>The crates of a room: how they look, how hands open, move and enter them. The room says where they belong, and does everything else.</summary>
  public interface ICrates {
    /// <summary>Shows these and no others. Those that were there already keep their state and move to their new place calmly. Places and miniatures the user left come from Store.Memory of `folder`.</summary>
    void Show(string folder, IReadOnlyList<CrateSpot> spots);
    void Clear();
    /// <summary>The user means this one (trigger), or enters it (trigger once more shortly after, or pulled wide open). Nothing else is done with it here.</summary>
    event Action<Entry> Pointed, Wanted;
    void OpenMiniature(string folder);
    void CloseMiniature(string folder);
    bool HasMiniature(string folder);
    /// <summary>Closes it and puts it back to where the room wants it.</summary>
    void Reset(string folder);
    void ResetAll();
    /// <summary>Lets a crate shine, such as the one the user just came out of.</summary>
    void Flash(string folder);
    /// <summary>Where a crate stands, null if it is not in the room at the moment.</summary>
    Vector3? PlaceOf(string folder);
    /// <summary>Something inside of this folder changed, so its crate and miniature look into it again. What jobs change is noticed without this.</summary>
    void Changed(string folder);
  }

  /// <summary>Something that takes files that are dropped on it: a crate, a miniature, the open room, the DataBag.</summary>
  public interface IDropTarget {
    /// <summary>The folder that would take them, "" for the DataBag, null if nothing can be dropped here at the moment.</summary>
    string DropFolder { get; }
    /// <summary>Something is held over it.</summary>
    void DropHint(bool over);
  }

  /// <summary>Things in the hand. What is carried is a hologram; the files stay where they are until a job moves them.</summary>
  public interface ICarry {
    /// <summary>A hand took hold of these. They follow it until it lets go: over the DataBag they are collected, over another drop target the user is asked, elsewhere nothing happens.</summary>
    void Begin(Hand hand, IReadOnlyList<Entry> entries);
    bool Carries(Hand hand);
  }

  /// <summary>Matrix Hub and Matrix Warp.</summary>
  public interface IHub {
    /// <summary>Builds or removes the hub around the user. Called by IRooms.</summary>
    void Show(bool shown);
    /// <summary>
    /// Plays the way out of the present host. `arrive` puts the target room in place and must be called exactly once, when nothing of it can be seen;
    /// the effect ends by itself after that. Follows Settings.Warp: at Off it is only a short fade.
    /// </summary>
    void Warp(string from, string to, Action arrive);
    bool Warping { get; }
    /// <summary>What the user means in the hub: a drive, a favourite or one of their own folders. Null for nothing, and while the hub is not shown.</summary>
    Entry Meant { get; }
    /// <summary>Enters what is meant, as pulling the trigger once more does.</summary>
    void Enter();
    /// <summary>Ends the program. Asks first if jobs are still running.</summary>
    void JackOut();
  }

  public interface IAtlas : IPart { }

  public interface IInspect : IPart {
    /// <summary>Properties and preview of an entry.</summary>
    void Inspect(Entry entry);
  }

  /// <summary>Everything that changes files goes through here, so that questions and checks are never left out.</summary>
  public interface ITransfers {
    /// <summary>Puts references into the DataBag. No file is touched.</summary>
    void Collect(IReadOnlyList<Entry> entries, Intent intent);
    /// <summary>Checks sources and target again, asks about conflicts, then starts the job. Without `items` everything in the bag is placed.</summary>
    void Place(string targetFolder, IReadOnlyList<BagItem> items = null);
    /// <summary>Asks, then moves to the recycle bin.</summary>
    void Trash(IReadOnlyList<Entry> entries);
    void Undo();
  }

  /// <summary>DataCompressor.</summary>
  public interface IArchive {
    /// <summary>Asks for a name and packs the entries into a new ZIP in `folder`.</summary>
    void Pack(IReadOnlyList<Entry> entries, string folder);
    /// <summary>Shows what is inside and offers to unpack it.</summary>
    void Open(Entry archive);
  }

  public interface IHud : IPart {
    /// <summary>The action wheel for what is meant at the moment.</summary>
    void OpenWheel(Hand hand);
    void ShowSettings();
  }
}
