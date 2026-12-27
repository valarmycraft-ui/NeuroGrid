using System;
using System.Collections.Generic;

namespace NeuroGrid.Core {
  /// <summary>What a file is, going by its name. In the order of the shelves.</summary>
  public enum FileKind { Folder, Picture, Film, Sound, Document, Pdf, Table, Text, Code, Archive, Program, Other }

  public static class Kinds {
    private static readonly Dictionary<string, FileKind> kinds = Read(
      (FileKind.Picture, "png apng jpg jpeg jpe jfif gif webp avif bmp dib ico tif tiff heic heif svg psd raw dng cr2 cr3 nef arw orf rw2 raf tga dds exr hdr jxl jxr wdp xcf ai eps emf wmf cur"),
      (FileKind.Film, "mp4 m4v mov mkv webm avi wmv mpg mpeg mpe m2ts mts vob ogv flv 3gp 3g2 divx asf"),
      (FileKind.Sound, "mp3 wav ogg oga opus flac m4a aac weba wma aif aiff mid midi ape alac amr mka m4b"),
      (FileKind.Document, "doc docx docm dot dotx rtf odt ott pages ppt pptx pptm pps ppsx potx odp key epub mobi azw3 xps oxps one pub vsd vsdx odg"),
      (FileKind.Pdf, "pdf"),
      (FileKind.Table, "xls xlsx xlsm xlsb xlt xltx ods csv tsv numbers mdb accdb"),
      (FileKind.Text, "txt text md markdown log nfo ini cfg conf config toml rst tex srt vtt sub diz me"),
      (FileKind.Code, "c h cc cpp cxx hpp hh cs vb fs java kt scala go rs swift m mm d py pyw rb php pl lua r jl dart ts tsx js jsx mjs cjs vue svelte html htm xhtml css scss sass less xml xsl xsd xaml json jsonc json5 yaml yml sql sh bash zsh fish " +
        "ps1 psm1 psd1 bat cmd vbs ahk asm s shader hlsl glsl cginc compute wgsl cmake gradle props targets sln csproj vcxproj fsproj diff patch ipynb unity prefab asmdef proto"),
      (FileKind.Archive, "zip 7z rar tar gz tgz bz2 tbz2 xz txz zst lz lzma lz4 cab arj z iso img vhd vhdx wim dmg jar war apk"),
      (FileKind.Program, "exe com msi msp msix msixbundle appx appxbundle appinstaller scr dll sys ocx cpl drv lnk url pif msc reg appref-ms application"));

    public static FileKind Of(Entry entry) => entry.IsFolder ? FileKind.Folder : Of(entry.Name);

    /// <summary>For the name of a file.</summary>
    public static FileKind Of(string name) => kinds.TryGetValue(Extension(name), out var kind) ? kind : FileKind.Other;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    /// <summary>What Windows goes by, without the dot. "" if there is none. Windows ignores dots and spaces at the end, so "a.exe." is a program, too.</summary>
#else
    /// <summary>Extension without the dot, or "" if there is none.</summary>
#endif
    public static string Extension(string name) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
      name = name.TrimEnd('.', ' ');
      return name.Substring(name.LastIndexOf('.') + 1) is string extension && extension.Length < name.Length && extension.IndexOf('\\') < 0 ? extension : "";
#else
      var dot = name.LastIndexOf('.');
      return dot > 0 && dot + 1 < name.Length && name.IndexOf('/', dot) < 0 ? name.Substring(dot + 1) : "";
#endif
    }

    /// <summary>Several of this kind, in the current language.</summary>
    public static string Title(FileKind kind) => kind switch {
      FileKind.Folder => L.T("Ordner", "Folders"),
      FileKind.Picture => L.T("Bilder", "Pictures"),
      FileKind.Film => L.T("Filme", "Films"),
      FileKind.Sound => L.T("Musik und Ton", "Music and sound"),
      FileKind.Document => L.T("Dokumente", "Documents"),
      FileKind.Pdf => "PDF",
      FileKind.Table => L.T("Tabellen", "Tables"),
      FileKind.Text => L.T("Texte", "Texts"),
      FileKind.Code => L.T("Programmcode", "Code"),
      FileKind.Archive => L.T("Archive", "Archives"),
      FileKind.Program => L.T("Programme", "Programs"),
      _ => L.T("Anderes", "Other"),
    };

    /// <summary>What one thing is, as in "Bild (PNG)", in the current language. "" if its type is not known here.</summary>
    public static string Name(Entry entry) {
      var one = Of(entry) switch {
        FileKind.Folder => L.T("Ordner", "Folder"),
        FileKind.Picture => L.T("Bild", "Picture"),
        FileKind.Film => L.T("Film", "Film"),
        FileKind.Sound => L.T("Tondatei", "Sound"),
        FileKind.Document => L.T("Dokument", "Document"),
        FileKind.Pdf => L.T("PDF-Dokument", "PDF document"),
        FileKind.Table => L.T("Tabelle", "Table"),
        FileKind.Text => L.T("Textdatei", "Text file"),
        FileKind.Code => L.T("Programmcode", "Code"),
        FileKind.Archive => L.T("Archiv", "Archive"),
        FileKind.Program => L.T("Programm", "Program"),
        _ => "",
      };
      var extension = Extension(entry.Name);
      if (one == "" && extension == "") return L.T("Datei", "File");
      return one == "" || entry.IsFolder || Of(entry) == FileKind.Pdf ? one : $"{one} ({extension.ToUpperInvariant()})";
    }

    private static Dictionary<string, FileKind> Read(params (FileKind Kind, string Extensions)[] table) {
      var all = new Dictionary<string, FileKind>(StringComparer.OrdinalIgnoreCase);
      foreach (var (kind, extensions) in table) foreach (var extension in extensions.Split(' ')) all[extension] = kind;
      return all;
    }
  }
}
