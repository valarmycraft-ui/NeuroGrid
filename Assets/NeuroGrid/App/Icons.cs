using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  public enum Icon {
    None, Folder, FolderOpen, FolderPlus, File, Image, Film, Sound, Text, Pdf, Archive, Program, Code, Table, Slides, Letter, Disc, Link, Cloud, Lock, Warning,
    Drive, Usb, Network, Share, Star, StarFull, Search, Bag, Trash, Gear, Atlas, Left, Right, Up, Down, Back, Home, Copy, Move, Rename, Info, Check, Cross, Plus, Minus,
    Undo, Refresh, Sort, Group, Compact, Eye, EyeOff, Play, Pause, Stop, Clock, Speed, Storage, Select, SelectAll, Deselect, Warp, Power, Keyboard, Backspace, Enter, Shift,
    More, Menu, Hand, Pin, Flow, Unzip, Help, Mute, Crate, Shelf, Reset, Person, Filter, Model, Paste, Rise, Fall, Unknown, Download,
  }

  /// <summary>
  /// Symbols, drawn from lines at the start. The atlas holds the distance to the nearest line, so they stay sharp at any size and can glow.
  /// Shaders find it as _NgIcons, see Icon() in NeuroGrid.hlsl.
  /// </summary>
  public static class Icons {
    // 24 units wide, the pen is about 1.6 of them. Commands as in SVG (M L H V C Z, small letters relative), and also
    // O x y r: circle, R x y width height radius: box with round corners, D x y: dot.
    static readonly Dictionary<Icon, string> lines = new Dictionary<Icon, string> {
      [Icon.Folder] = "M3.5 18.5 V6 C3.5 5.2 4 4.8 4.8 4.8 H9 L11 7.3 H19.2 C20 7.3 20.5 7.8 20.5 8.6 V18.5 C20.5 19.2 20 19.6 19.2 19.6 H4.8 C4 19.6 3.5 19.2 3.5 18.5 Z M3.5 10.6 H20.5",
      [Icon.FolderOpen] = "M4 18.8 V6 C4 5.2 4.4 4.8 5.2 4.8 H9 L11 7.3 H17.8 C18.6 7.3 19 7.8 19 8.6 V10.5 M4 18.8 L6.8 10.6 H21 L18.4 18.8 Z",
      [Icon.FolderPlus] = "M3.5 18.5 V6 C3.5 5.2 4 4.8 4.8 4.8 H9 L11 7.3 H19.2 C20 7.3 20.5 7.8 20.5 8.6 V18.5 C20.5 19.2 20 19.6 19.2 19.6 H4.8 C4 19.6 3.5 19.2 3.5 18.5 Z M12 10.4 V16.4 M9 13.4 H15",
      [Icon.File] = "M6 3.5 H14 L18.5 8 V20.5 H6 Z M14 3.5 V8 H18.5",
      [Icon.Image] = "R3.5 5 17 14 1.5 O8.3 9.6 1.5 M4 17 L9.4 12.6 L12.6 15.4 L16 11.6 L20.4 16",
      [Icon.Film] = "R3.5 5 17 14 1.5 M7.6 5 V19 M16.4 5 V19 M3.5 9.7 H7.6 M3.5 14.3 H7.6 M16.4 9.7 H20.5 M16.4 14.3 H20.5 M10.7 9.6 L14 12 L10.7 14.4 Z",
      [Icon.Sound] = "M9 17.2 V5.8 L18.8 4 V15.4 M9 9 L18.8 7.2 O6.5 17.2 2.5 O16.3 15.4 2.5",
      [Icon.Text] = "M6 3.5 H14 L18.5 8 V20.5 H6 Z M14 3.5 V8 H18.5 M8.8 11.4 H15.7 M8.8 14.2 H15.7 M8.8 17 H13",
      [Icon.Pdf] = "M6 3.5 H14 L18.5 8 V20.5 H6 Z M14 3.5 V8 H18.5 M8.4 17.6 C11.4 15.6 12.4 12.6 11.8 10.9 C11.4 9.8 10.4 10.4 10.9 11.9 C11.6 14.2 13.6 15.9 16 15.5 C16.7 15.3 16.4 14.3 15.4 14.3 C12.8 14.3 10.4 15.4 8.4 17.6",
      [Icon.Archive] = "R4 4 16 4.4 1 M5.2 8.4 V20 H18.8 V8.4 M12 8.4 V9.4 M12 11.2 V12.2 M10.3 14 H13.7 V17 H10.3 Z",
      [Icon.Program] = "R3.5 4.5 17 15 1.5 M3.5 8.6 H20.5 D6 6.6 D8.4 6.6 M7.4 11.8 L10 14 L7.4 16.2 M12 16.4 H16",
      [Icon.Code] = "M8.4 7 L3.4 12 L8.4 17 M15.6 7 L20.6 12 L15.6 17 M13.6 5 L10.4 19",
      [Icon.Table] = "R3.5 4.5 17 15 1.5 M3.5 9.4 H20.5 M3.5 14.4 H20.5 M9.2 4.5 V19.5",
      [Icon.Slides] = "R3.5 4 17 11.6 1.5 M12 15.6 V18 M8 20.4 L12 17.8 L16 20.4 M8.4 12 V9.8 M12 12 V7.4 M15.6 12 V8.8",
      [Icon.Letter] = "M5 19.5 L11 4.5 H12.6 L19 19.5 M7.2 14.2 H16.7 M3.4 19.5 H7 M16.6 19.5 H20.6",
      [Icon.Disc] = "O12 12 8.5 O12 12 2.4 M6.4 12 C6.4 8.9 8.9 6.4 12 6.4",
      [Icon.Link] = "M10 14 C8.4 12.4 8.4 10.8 10 9.2 L13.4 5.8 C15 4.2 16.8 4.2 18.3 5.7 C19.8 7.2 19.8 9 18.2 10.6 L16.4 12.4 M14 10 C15.6 11.6 15.6 13.2 14 14.8 L10.6 18.2 C9 19.8 7.2 19.8 5.7 18.3 C4.2 16.8 4.2 15 5.8 13.4 L7.6 11.6",
      [Icon.Cloud] = "M7.4 18.5 C4.9 18.5 3.3 16.9 3.3 14.8 C3.3 12.8 4.7 11.3 6.7 11.1 C7.1 8 9.3 6 12.1 6 C14.8 6 16.8 7.8 17.3 10.4 C19.4 10.6 20.8 12.1 20.8 14.3 C20.8 16.8 19.1 18.5 16.8 18.5 Z",
      [Icon.Lock] = "R5 10.5 14 9.5 1.5 M8 10.5 V8 C8 5.6 9.7 4 12 4 C14.3 4 16 5.6 16 8 V10.5 M12 14 V16.6",
      [Icon.Warning] = "M12 4 L21 19.5 H3 Z M12 10 V14 D12 16.8",
      [Icon.Drive] = "M3.5 13.5 L6.2 6 C6.4 5.3 6.9 5 7.6 5 H16.4 C17.1 5 17.6 5.3 17.8 6 L20.5 13.5 M3.5 13.5 H20.5 V18 C20.5 18.7 20 19 19.4 19 H4.6 C4 19 3.5 18.7 3.5 18 Z M6.8 16.3 H11 D17.2 16.3",
      [Icon.Usb] = "M12 20.5 V5 M9.7 6.6 L12 3.6 L14.3 6.6 M12 17 L6.6 13.6 V11.4 M12 14.4 L17.4 11.4 V8.4 O6.6 9.9 1.5 R16 5.6 2.8 2.8 0.3 O12 19.6 1.3",
      [Icon.Network] = "R9 3.5 6 4.6 0.8 R3 15.8 6 4.6 0.8 R15 15.8 6 4.6 0.8 M12 8.1 V12 M6 15.8 V12 H18 V15.8",
      [Icon.Share] = "M3.5 14.5 V5.6 C3.5 4.8 4 4.4 4.8 4.4 H8.6 L10.4 6.6 H19.2 C20 6.6 20.5 7 20.5 7.8 V14.5 Z M12 14.5 V18.6 M4 19.4 H9.6 M14.4 19.4 H20 O12 19.4 1.7",
      [Icon.Star] = "M12 3.6 L14.6 9 L20.5 9.8 L16.2 13.9 L17.3 19.8 L12 17 L6.7 19.8 L7.8 13.9 L3.5 9.8 L9.4 9 Z",
      [Icon.StarFull] = "M12 3.6 L14.6 9 L20.5 9.8 L16.2 13.9 L17.3 19.8 L12 17 L6.7 19.8 L7.8 13.9 L3.5 9.8 L9.4 9 Z M12 5.8 L13.8 10 L18.4 10.6 L15 13.6 L15.9 18 L12 15.7 L8.1 18 L9 13.6 L5.6 10.6 L10.2 10 Z M12 8.4 L13 11.2 L15.8 11.7 L13.7 13.4 L14.2 15.9 L12 14.4 L9.8 15.9 L10.3 13.4 L8.2 11.7 L11 11.2 Z O12 12.6 0.9",
      [Icon.Search] = "O10.4 10.4 6.4 M15.2 15.2 L20.4 20.4",
      [Icon.Bag] = "R3.5 8 17 11.5 1.8 M8.6 8 V6 C8.6 5 9.2 4.5 10.1 4.5 H13.9 C14.8 4.5 15.4 5 15.4 6 V8 M3.5 13 H9.8 M14.2 13 H20.5 R9.8 11.6 4.4 3 0.6",
      [Icon.Trash] = "M4 6.5 H20 M9 6.5 V4.6 C9 4 9.4 3.6 10 3.6 H14 C14.6 3.6 15 4 15 4.6 V6.5 M5.8 6.5 L6.7 19.2 C6.8 20 7.2 20.4 8 20.4 H16 C16.8 20.4 17.2 20 17.3 19.2 L18.2 6.5 M10 10.4 V16.4 M14 10.4 V16.4",
      [Icon.Gear] = "O12 12 2.9 M10.6 3.6 H13.4 L14 6.2 L16 7.3 L18.5 6.5 L19.9 8.9 L18 10.8 V13.2 L19.9 15.1 L18.5 17.5 L16 16.7 L14 17.8 L13.4 20.4 H10.6 L10 17.8 L8 16.7 L5.5 17.5 L4.1 15.1 L6 13.2 V10.8 L4.1 8.9 L5.5 6.5 L8 7.3 L10 6.2 Z",
      [Icon.Atlas] = "R9.4 3.4 5.2 4.4 0.6 R3.4 16 4.6 4.4 0.6 R9.7 16 4.6 4.4 0.6 R16 16 4.6 4.4 0.6 M12 7.8 V16 M5.7 16 V12 H18.3 V16",
      [Icon.Left] = "M14.8 5 L7.8 12 L14.8 19",
      [Icon.Right] = "M9.2 5 L16.2 12 L9.2 19",
      [Icon.Up] = "M5 14.8 L12 7.8 L19 14.8",
      [Icon.Down] = "M5 9.2 L12 16.2 L19 9.2",
      [Icon.Back] = "M10 5 L3.8 11 L10 17 M3.8 11 H14.5 C18 11 20.2 13 20.2 16 V19",
      [Icon.Home] = "M3.4 11.8 L12 4 L20.6 11.8 M5.8 9.8 V20 H18.2 V9.8 M10 20 V14.4 H14 V20",
      [Icon.Copy] = "R8.6 8.6 11.6 11.8 1.4 M5.8 15.4 H5 C4.2 15.4 3.8 15 3.8 14.2 V5 C3.8 4.2 4.2 3.8 5 3.8 H13.6 C14.4 3.8 14.8 4.2 14.8 5 V5.8",
      [Icon.Move] = "M3.6 18.6 V16 C3.6 12.6 5.8 10.6 9.2 10.6 H19.6 M14.4 5 L20.2 10.6 L14.4 16.2",
      [Icon.Rename] = "M4.2 19.8 L5.3 15.3 L15.6 5 C16.4 4.2 17.4 4.2 18.2 5 L19 5.8 C19.8 6.6 19.8 7.6 19 8.4 L8.7 18.7 Z M13.6 7 L17 10.4",
      [Icon.Info] = "O12 12 8.4 M12 11 V16.4 D12 7.8",
      [Icon.Check] = "M4.6 12.6 L9.8 17.8 L19.6 6.8",
      [Icon.Cross] = "M6 6 L18 18 M18 6 L6 18",
      [Icon.Plus] = "M12 5 V19 M5 12 H19",
      [Icon.Minus] = "M5 12 H19",
      [Icon.Undo] = "M8.6 4.4 L4 9 L8.6 13.6 M4 9 H14 C17.6 9 20 11.2 20 14.2 C20 17.2 17.6 19.4 14 19.4 H8",
      [Icon.Refresh] = "M19.6 5 V10 H14.6 M19.2 10 C18.2 6.6 15.4 4.4 12 4.4 C7.8 4.4 4.4 7.8 4.4 12 C4.4 16.2 7.8 19.6 12 19.6 C15.2 19.6 17.9 17.7 19 14.8",
      [Icon.Sort] = "M7 4.4 V19.4 M3.6 16 L7 19.4 L10.4 16 M12.6 6 H20.4 M12.6 10.4 H18.6 M12.6 14.8 H16.8 M12.6 19 H15",
      [Icon.Group] = "R3.6 4 7 7 0.8 R13.4 4 7 7 0.8 R3.6 13.6 7 6.8 0.8 M14 14.4 H20.4 M14 17 H20.4 M14 19.6 H18",
      [Icon.Compact] = "R3.8 3.8 4 4 0.5 R10 3.8 4 4 0.5 R16.2 3.8 4 4 0.5 R3.8 10 4 4 0.5 R10 10 4 4 0.5 R16.2 10 4 4 0.5 R3.8 16.2 4 4 0.5 R10 16.2 4 4 0.5 R16.2 16.2 4 4 0.5",
      [Icon.Eye] = "M2.8 12 C5 7.8 8.2 5.8 12 5.8 C15.8 5.8 19 7.8 21.2 12 C19 16.2 15.8 18.2 12 18.2 C8.2 18.2 5 16.2 2.8 12 Z O12 12 2.9",
      [Icon.EyeOff] = "M2.8 12 C5 7.8 8.2 5.8 12 5.8 C15.8 5.8 19 7.8 21.2 12 C19 16.2 15.8 18.2 12 18.2 C8.2 18.2 5 16.2 2.8 12 Z O12 12 2.9 M4.6 4 L19.4 20",
      [Icon.Play] = "M7.4 4.6 L18.8 12 L7.4 19.4 Z",
      [Icon.Pause] = "M8.4 5 V19 M15.6 5 V19",
      [Icon.Stop] = "R5.6 5.6 12.8 12.8 1",
      [Icon.Clock] = "O12 12 8.4 M12 6.8 V12 L15.6 14.4",
      [Icon.Speed] = "M5.4 18.4 C4 16.9 3.4 15 3.4 13 C3.4 8.4 7.2 4.8 12 4.8 C16.8 4.8 20.6 8.4 20.6 13 C20.6 15 20 16.9 18.6 18.4 M12 13.4 L16.2 9.2 O12 13.6 1.4 M6.8 12.6 H7.2 M9 8.6 L9.3 8.9",
      [Icon.Storage] = "M4.6 6.4 C4.6 4.6 7.9 3.6 12 3.6 C16.1 3.6 19.4 4.6 19.4 6.4 C19.4 8.2 16.1 9.2 12 9.2 C7.9 9.2 4.6 8.2 4.6 6.4 Z M4.6 6.4 V17.6 C4.6 19.4 7.9 20.4 12 20.4 C16.1 20.4 19.4 19.4 19.4 17.6 V6.4 M4.6 10.2 C4.6 12 7.9 13 12 13 C16.1 13 19.4 12 19.4 10.2 M4.6 14 C4.6 15.8 7.9 16.8 12 16.8 C16.1 16.8 19.4 15.8 19.4 14",
      [Icon.Select] = "R3.8 3.8 16.4 16.4 2 M7.8 12.2 L10.8 15.2 L16.4 9",
      [Icon.SelectAll] = "M3.8 7 V5 C3.8 4.2 4.2 3.8 5 3.8 H7 M10.4 3.8 H13.6 M17 3.8 H19 C19.8 3.8 20.2 4.2 20.2 5 V7 M20.2 10.4 V13.6 M20.2 17 V19 C20.2 19.8 19.8 20.2 19 20.2 H17 M13.6 20.2 H10.4 M7 20.2 H5 C4.2 20.2 3.8 19.8 3.8 19 V17 M3.8 13.6 V10.4 M7.8 12.2 L10.8 15.2 L16.4 9",
      [Icon.Deselect] = "M3.8 7 V5 C3.8 4.2 4.2 3.8 5 3.8 H7 M10.4 3.8 H13.6 M17 3.8 H19 C19.8 3.8 20.2 4.2 20.2 5 V7 M20.2 10.4 V13.6 M20.2 17 V19 C20.2 19.8 19.8 20.2 19 20.2 H17 M13.6 20.2 H10.4 M7 20.2 H5 C4.2 20.2 3.8 19.8 3.8 19 V17 M3.8 13.6 V10.4 M9 9 L15 15 M15 9 L9 15",
      [Icon.Warp] = "O12 12 8.4 M12 3.6 C9.4 5.8 8.2 8.6 8.2 12 C8.2 15.4 9.4 18.2 12 20.4 C14.6 18.2 15.8 15.4 15.8 12 C15.8 8.6 14.6 5.8 12 3.6 Z M4.6 8.6 H19.4 M4.6 15.4 H19.4",
      [Icon.Power] = "M12 3.6 V11.4 M7.4 6.4 C5.2 7.8 4 9.9 4 12.4 C4 16.9 7.5 20.4 12 20.4 C16.5 20.4 20 16.9 20 12.4 C20 9.9 18.8 7.8 16.6 6.4",
      [Icon.Keyboard] = "R2.8 6 18.4 12 1.5 D6.2 9.6 D9.1 9.6 D12 9.6 D14.9 9.6 D17.8 9.6 D7.6 12.2 D10.5 12.2 D13.5 12.2 D16.4 12.2 M8 15 H16",
      [Icon.Backspace] = "M8.6 5.6 H20.4 V18.4 H8.6 L3.2 12 Z M11.6 9.2 L17 14.8 M17 9.2 L11.6 14.8",
      [Icon.Enter] = "M19.6 5 V11 C19.6 12.6 18.8 13.4 17.2 13.4 H4.6 M9.4 8.6 L4.6 13.4 L9.4 18.2",
      [Icon.Shift] = "M12 4 L20 12.2 H15.6 V19.6 H8.4 V12.2 H4 Z",
      [Icon.More] = "O5.4 12 0.8 O12 12 0.8 O18.6 12 0.8",
      [Icon.Menu] = "M4 6.6 H20 M4 12 H20 M4 17.4 H20",
      [Icon.Hand] = "M8 12.6 V6 C8 4.4 10.4 4.4 10.4 6 V11 V4.8 C10.4 3.2 12.9 3.2 12.9 4.8 V11 V5.8 C12.9 4.2 15.3 4.2 15.3 5.8 V12 V8.4 C15.3 6.9 17.7 6.9 17.7 8.4 V14.8 C17.7 18.4 15.6 20.6 12.4 20.6 C9.8 20.6 8.4 19.4 7 17 L4.6 12.8 C3.9 11.4 5.8 10.4 6.7 11.6 Z",
      [Icon.Pin] = "M12 20.6 C8 15.8 5.8 12.6 5.8 9.8 C5.8 6.2 8.5 3.6 12 3.6 C15.5 3.6 18.2 6.2 18.2 9.8 C18.2 12.6 16 15.8 12 20.6 Z O12 9.8 2.3",
      [Icon.Flow] = "R3 8.6 5 6.8 0.8 R16 8.6 5 6.8 0.8 M10 12 H10.4 M12.2 12 H12.6 M10.6 7.6 L14.6 12 L10.6 16.4",
      [Icon.Unzip] = "M5.2 10.4 V20 H18.8 V10.4 M5.2 10.4 L3.4 13 M18.8 10.4 L20.6 13 M12 14.6 V4 M8.4 7.6 L12 4 L15.6 7.6",
      [Icon.Help] = "O12 12 8.4 M9.4 9.8 C9.4 8 10.5 7 12.1 7 C13.7 7 14.8 8 14.8 9.5 C14.8 11.4 12.1 11.6 12.1 13.8 D12.1 16.8",
      [Icon.Mute] = "M4 9.4 V14.6 H7.4 L12 18.8 V5.2 L7.4 9.4 Z M15.4 9.6 L20.2 14.4 M20.2 9.6 L15.4 14.4",
      [Icon.Crate] = "M4 8 L12 4 L20 8 V16.4 L12 20.6 L4 16.4 Z M4 8 L12 12.2 L20 8 M12 12.2 V20.6",
      [Icon.Shelf] = "M4 3.8 V20.4 M20 3.8 V20.4 M4 9.6 H20 M4 17.4 H20 M7 9.6 V6 H10 V9.6 M12 9.6 V6 H15 V9.6 M9 17.4 V13.6 H12 V17.4 M14 17.4 V13.6 H17 V17.4",
      [Icon.Reset] = "M4.4 5 V10 H9.4 M4.8 10 C5.8 6.6 8.6 4.4 12 4.4 C16.2 4.4 19.6 7.8 19.6 12 C19.6 16.2 16.2 19.6 12 19.6 C8.8 19.6 6.1 17.7 5 14.8 O12 12 1.6",
      [Icon.Person] = "O12 7.6 3.8 M4.6 20.4 C4.9 16.2 7.8 14 12 14 C16.2 14 19.1 16.2 19.4 20.4",
      [Icon.Filter] = "M3.8 5 H20.2 L14 12.4 V18 L10 20.4 V12.4 Z",
      [Icon.Model] = "M12 3.6 L19.6 7.8 V16.2 L12 20.4 L4.4 16.2 V7.8 Z M12 12 L19.6 7.8 M12 12 L4.4 7.8 M12 12 V20.4 M8.2 5.7 L15.8 9.9 V14",
      [Icon.Paste] = "M8.4 5.6 H6.4 C5.6 5.6 5.2 6 5.2 6.8 V19.2 C5.2 20 5.6 20.4 6.4 20.4 H17.6 C18.4 20.4 18.8 20 18.8 19.2 V6.8 C18.8 6 18.4 5.6 17.6 5.6 H15.6 R8.4 3.6 7.2 3.8 0.8 M12 10.4 V16.8 M9.2 14 L12 16.8 L14.8 14",
      [Icon.Rise] = "M4 18 H8 V14 H12.4 V10 H16.6 V6 H20.4",
      [Icon.Fall] = "M4 6 H8 V10 H12.4 V14 H16.6 V18 H20.4",
      [Icon.Unknown] = "M6 3.5 H14 L18.5 8 V20.5 H6 Z M14 3.5 V8 H18.5 M10.2 12.4 C10.2 11 11 10.3 12.2 10.3 C13.4 10.3 14.2 11 14.2 12.1 C14.2 13.5 12.2 13.6 12.2 15.2 D12.2 17.6",
      [Icon.Download] = "M12 3.8 V14.4 M7.4 10 L12 14.6 L16.6 10 M4 15.4 V19 C4 19.8 4.4 20.2 5.2 20.2 H18.8 C19.6 20.2 20 19.8 20 19 V15.4",
    };

    /// <summary>Must match NeuroGrid.hlsl.</summary>
    const int Columns = 16, Rows = 8, Cell = 128;
    const float Units = 24, Spread = 3;

    static Texture2D atlas;
    public static Texture2D Atlas => atlas != null ? atlas : atlas = Draw();

    static readonly Dictionary<string, Icon> kinds = Kinds();

    static Dictionary<string, Icon> Kinds() {
      var all = new Dictionary<string, Icon>(StringComparer.OrdinalIgnoreCase);
      void Add(Icon icon, string endings) { foreach (var ending in endings.Split(' ')) all[ending] = icon; }
      Add(Icon.Image, "jpg jpeg jpe jfif png gif bmp tif tiff webp heic heif avif ico svg psd ai eps raw cr2 cr3 nef arw dng orf rw2 xcf kra jxl tga dds exr hdr");
      Add(Icon.Film, "mp4 m4v mov avi mkv webm wmv mpg mpeg flv 3gp ts mts m2ts vob ogv");
      Add(Icon.Sound, "mp3 wav flac ogg oga opus m4a aac wma aif aiff mid midi m3u m3u8 ape");
      Add(Icon.Text, "txt md rtf doc docx odt log pages tex epub mobi srt nfo me");
      Add(Icon.Pdf, "pdf xps ps");
      Add(Icon.Archive, "zip rar 7z tar gz bz2 xz zst tgz cab jar apk");
      Add(Icon.Program, "exe msi bat cmd com ps1 vbs scr msix appx dll sys");
      Add(Icon.Code, "js ts jsx tsx mjs cjs py cs c h cpp hpp java kt go rs rb php html htm css scss json xml yaml yml toml ini cfg conf sh sql swift lua pl r m shader hlsl glsl vue svelte ipynb csproj sln gradle reg");
      Add(Icon.Table, "xls xlsx xlsm ods csv tsv numbers db sqlite accdb mdb");
      Add(Icon.Slides, "ppt pptx pps ppsx odp key");
      Add(Icon.Letter, "ttf otf woff woff2 ttc fon");
      Add(Icon.Disc, "iso img vhd vhdx bin cue nrg dmg vmdk");
      Add(Icon.Link, "lnk url website");
      Add(Icon.Model, "obj fbx stl gltf glb blend 3ds dae step stp 3mf ply usd usdz");
      return all;
    }

    /// <summary>What a file is, told by the end of its name alone.</summary>
    public static Icon For(Entry entry) => entry.IsFolder ? Icon.Folder : For(entry.Name);
    public static Icon For(string name) => kinds.TryGetValue(Path.GetExtension(name).TrimStart('.'), out var icon) ? icon : Icon.File;

    public static Icon For(HostKind kind) => kind switch {
      HostKind.Removable => Icon.Usb, HostKind.Network => Icon.Network, HostKind.Share => Icon.Share, HostKind.Optical => Icon.Disc, _ => Icon.Drive,
    };

    /// <summary>Colour of the symbol. Files stay golden as a whole, only what is drawn on them differs a little.</summary>
    public static Color Ink(Icon icon) => icon switch {
      Icon.Image => new Color(1, 0.84f, 0.52f), Icon.Film => new Color(1, 0.62f, 0.46f), Icon.Sound => new Color(0.83f, 0.68f, 1), Icon.Pdf => new Color(1, 0.55f, 0.5f),
      Icon.Program => new Color(0.62f, 0.93f, 1), Icon.Code => new Color(0.6f, 1, 0.86f), Icon.Table => new Color(0.68f, 1, 0.66f), Icon.Slides => new Color(1, 0.7f, 0.85f),
      Icon.Archive => new Color(0.95f, 0.76f, 0.4f), Icon.Text => new Color(1, 0.95f, 0.84f), _ => Look.Gold,
    };

    // --- Drawing ---

    static Texture2D Draw() {
      var pixels = new byte[Columns * Cell * Rows * Cell];
      Parallel.ForEach(lines, one => Fill(pixels, (int)one.Key, Parse(one.Value)));
      var texture = new Texture2D(Columns * Cell, Rows * Cell, TextureFormat.R8, true, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4, name = "Symbole" };
      texture.SetPixelData(pixels, 0);
      texture.Apply(true, true);
      return texture;
    }

    static void Fill(byte[] pixels, int index, List<Vector4> lines) {
      var (left, bottom) = (index % Columns * Cell, index / Columns * Cell);
      for (var y = 0; y < Cell; y++) {
        for (var x = 0; x < Cell; x++) {
          // The pictures are described from the upper left corner.
          var (px, py) = ((x + 0.5f) * Units / Cell, Units - (y + 0.5f) * Units / Cell);
          var nearest = Spread * Spread;
          foreach (var line in lines) {
            var (dx, dy, ax, ay) = (line.z - line.x, line.w - line.y, px - line.x, py - line.y);
            var length = dx * dx + dy * dy;
            var t = length > 0 ? (ax * dx + ay * dy) / length : 0;
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            var (ox, oy) = (ax - t * dx, ay - t * dy);
            var away = ox * ox + oy * oy;
            if (away < nearest) nearest = away;
          }
          pixels[(bottom + y) * Columns * Cell + left + x] = (byte)(255 * (1 - Math.Sqrt(nearest) / Spread) + 0.5);
        }
      }
    }

    static List<Vector4> Parse(string path) {
      var found = new List<Vector4>();
      var at = 0;
      float x = 0, y = 0, startX = 0, startY = 0;
      float Number() {
        while (path[at] == ' ') at++;
        var from = at;
        while (at < path.Length && (path[at] == '-' && at == from || path[at] == '.' || char.IsDigit(path[at]))) at++;
        return float.Parse(path.Substring(from, at - from), CultureInfo.InvariantCulture);
      }
      void To(float nx, float ny) {
        found.Add(new Vector4(x, y, nx, ny));
        (x, y) = (nx, ny);
      }
      void Curve(float ax, float ay, float bx, float by, float ex, float ey) {
        var (sx, sy) = (x, y);
        const int steps = 10;
        for (var i = 1; i <= steps; i++) {
          var t = i / (float)steps;
          var u = 1 - t;
          To(u * u * u * sx + 3 * u * u * t * ax + 3 * u * t * t * bx + t * t * t * ex, u * u * u * sy + 3 * u * u * t * ay + 3 * u * t * t * by + t * t * t * ey);
        }
      }
      // A quarter of a circle as a curve.
      const float round = 0.5523f;
      while (at < path.Length) {
        var command = path[at++];
        switch (command) {
          case ' ': break;
          case 'M': (x, y) = (Number(), Number()); (startX, startY) = (x, y); break;
          case 'L': To(Number(), Number()); break;
          case 'H': To(Number(), y); break;
          case 'V': To(x, Number()); break;
          case 'C': Curve(Number(), Number(), Number(), Number(), Number(), Number()); break;
          case 'Z': To(startX, startY); break;
          case 'D': (x, y) = (Number(), Number()); To(x, y); break;
          case 'O': {
            var (cx, cy, r) = (Number(), Number(), Number());
            (x, y) = (cx + r, cy);
            Curve(cx + r, cy + r * round, cx + r * round, cy + r, cx, cy + r);
            Curve(cx - r * round, cy + r, cx - r, cy + r * round, cx - r, cy);
            Curve(cx - r, cy - r * round, cx - r * round, cy - r, cx, cy - r);
            Curve(cx + r * round, cy - r, cx + r, cy - r * round, cx + r, cy);
            break;
          }
          case 'R': {
            var (l, t, w, h, r) = (Number(), Number(), Number(), Number(), Number());
            var k = r * (1 - round);
            var (right, low) = (l + w, t + h);
            (x, y) = (l + r, t);
            To(right - r, t);
            Curve(right - k, t, right, t + k, right, t + r);
            To(right, low - r);
            Curve(right, low - k, right - k, low, right - r, low);
            To(l + r, low);
            Curve(l + k, low, l, low - k, l, low - r);
            To(l, t + r);
            Curve(l, t + k, l + k, t, l + r, t);
            break;
          }
          default: throw new FormatException(command + " in " + path);
        }
      }
      return found;
    }
  }
}
