# Linux-Portierung – Stand

Letzte Aktualisierung: 2026-12-27  
Branch: `Linux-Port` (abgezweigt von `Claude-hats-fertig-gemacht`, Ausgangscommit `e2aa7ef`)

## Aktuelle Stufe

**Stufe 3 abgeschlossen – weiter mit Stufe 4 (Schreibsperre aufheben, neu bauen & testen) und Stufe 5 (AppImage).**

Alle 12 geforderten Ansichten + Vorschauen (PNG, JPG, PDF, Audio, Video, Text inkl. Apostroph-Dateiname und `NEUROGRID_OPEN`) sowie echte Fensterfotos via `spectacle -b -n -a` unter **Vulkan** und **OpenGL Core 4.5** wurden visuell geprüft. Ein echter OpenGL-Core-Shader-Bug in `Sky.shader` (`o.pos.z = 0;` statt `UNITY_REVERSED_Z`-Unterscheidung) sowie drei Noto-Sans-Abschneidefehler (`UiParts`, `HudBoard`, `Atlas`) wurden gefunden und behoben.

## Umgebung (geprüft)

- Betriebssystem: CachyOS Linux (rolling, Arch-basiert), Wayland (`WAYLAND_DISPLAY=wayland-1`, `DISPLAY=:0`)
- Grafikkarte: NVIDIA GeForce RTX 3060 (Vulkan & OpenGL Core)
- Unity: `/home/mycraft/Unity/Hub/Editor/6000.7.1f1/Editor/Unity` (`LinuxStandaloneSupport` vorhanden, `ldd` ohne fehlende Bibliotheken; kein `libxml2-legacy` nötig)
- Dateisysteme:
  - `/` (`@`), `/home` (`@home`, device `52`), `/srv`, `/root`, `/var/cache`, `/var/log`, `/var/tmp` auf Btrfs `/dev/sdb2` (`0:25`)
  - `/tmp` ist `tmpfs` (device `62`), `/dev/shm` ist `tmpfs` (device `28`) → zwei echte Geräte ohne root nutzbar
  - `/boot/efi` ist `vfat` `/dev/sdb1`, `/run/user/1000/doc` ist `fuse.portal`
- Vorhandene Werkzeuge: `ffmpeg`, `ffprobe`, `pdftoppm`, `curl`, `wget`, `sha256sum`, `python3`, `xdg-open`, `spectacle`, `import`, `jq`, `file`, `stat`, `fusermount`, `fusermount3`
- Schriften: `Liberation Sans`, `Noto Sans` (inkl. Noto-Familien), `DejaVu Sans`

## Commits auf `Linux-Port`

- `113d671` – `AGENTS.md` durch Verweis auf `docs/LINUX_AUFTRAG.md` und `docs/LINUX_STAND.md` ersetzt
- `df21407` – `tools/build.sh`, `tools/test.sh` und `tools/pack.sh` (`appimagetool` `1.9.1` und `type2-runtime` `20251108` mit SHA-256 festgeschrieben)
- `b494fc2` – `Core/Linux.Read.cs`, `Core/Linux.Write.cs`, `Core/Linux.Shell.cs`, `Core/Linux.Trash.cs`
- `9523177` – Gesamte `Core/`-Logik auf Linux/Windows getrennt
- `6bcc641` – `App/`, `Editor/AppBuild.cs` und Basis-Linux-Tests
- `7cfc302` – Stand vor Unity-Installation dokumentiert
- `63d7374` – **Stufe 1 abgeschlossen:** `tools/build.sh` baut fehlerfrei (`Builds/NeuroGrid-Linux/NeuroGrid`), Simulation unter `--desktop` zeigt den Hub fehlerfrei unter Vulkan (`~/.cache/neurogrid-test-sim1/hub.png`, 0 Ausnahmen in `Player.log`)
- *(Stufe 2)* `05e119c` – **Stufe 2 abgeschlossen:** Alle 226 EditMode-Tests grün (inkl. 12 Pflichtfällen, 2-Prozess-`flock`, echtem `SIGKILL` für Pending-Delete und Kopie, Cross-Device-Move `~/.cache` → `/tmp`, Mono-`ArgumentList`-Quoting-Fix, Explorer-Sortierung, Vorschau-Filter, freedesktop-Trash-Sekundenrundung)
- *(dieser Commit)* – **Stufe 3 abgeschlossen:** `Sky.shader` Reversed-Z-Fix für OpenGL Core, Noto-Sans-Layouts in `UiParts.cs`/`HudBoard.cs`/`Atlas.cs`, NVIDIA-Wayland-Workaround in `tools/pack.sh` (`AppRun`); alle 18 Simulationsbilder + echte `spectacle`-Fensterfotos (Vulkan & OpenGL Core 4.5) ohne Ausnahmen und ohne Magenta geprüft

## Wichtige Befunde & Entscheidungen

1. **Branch-Name `Linux-Port`:** Vom Nutzer ausdrücklich angefordert.
2. **Mono-Bug in `ProcessStartInfo.ArgumentList`:** Unity 6000.7.1f1 Mono baut aus `ArgumentList` einen Windows-artigen Kommandozeilenstring und lässt einfache Anführungszeichen/Backslashes ungeschützt, was `ffmpeg` (`scale='min(256,iw)'`) und Dateinamen mit `'` abstürzen ließ. **Lösung:** POSIX-Single-Quoting (`QuoteArg`/`JoinArgs`) über `info.Arguments` in `Linux.Shell.cs`, `InspectDecoder.cs` und `InspectPlayer.cs`. Durch `LinuxTests.RunTool_preserves_special_characters_in_arguments` mit Leerzeichen, `'`, `"`, `\`, Umlauten, `,`, `\n` und `$HOME` belegt.
3. **freedesktop Trash Sekundenrundung:** `.trashinfo` speichert `DeletionDate` sekundengenau (`yyyy-MM-ddTHH:mm:ss`). `MoveOne` rundet `RecycledItem.Deleted` nun auf volle Sekunden, damit `Jobs.Undo()` exakt übereinstimmt.
4. **Test-Sandbox-Trennung:** `TestFolder` legt `.xdg-data`/`.xdg-config`/`.xdg-data/Trash` als Geschwisterordner `<Path>.xdg` außerhalb von `TestFolder.Path` an und schreibt Dateien BOM-frei (`new UTF8Encoding(false)`). `Linux.EnsureWriteAllowed` erlaubt bei gesetztem `LinuxTrash.TestHomeTrash` auch diesen Sandbox-Papierkorb, solange `WritesEnabled == false`.
5. **Unity OpenXR WebGL-Seiteneffekt:** Unitys OpenXR-Editor-Paket schreibt beim Projektöffnen automatisch einen WebGL-Eintrag nach `Assets/XR/Settings/OpenXR Package Settings.asset`. Vor jedem Commit wird diese Datei mit `git checkout --` zurückgesetzt, damit `Assets/XR` im Repo unverändert bleibt.
6. **Feste AppImage-Versionen:** `appimagetool` Tag `1.9.1` (`sha256:ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0`) und `type2-runtime` Tag `20251108` (`sha256:2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d`).
7. **NVIDIA + Wayland + XWayland (Stufe 3):** Auf diesem System hing der Standard-`x11`-Backend-Start (XWayland) vor `[Vulkan init]`. Mit `SDL_VIDEODRIVER=wayland` + `__NV_DISABLE_EXPLICIT_SYNC=1` (verhindert `wp_linux_drm_syncobj_manager_v1: error 0: surface already exists`) laufen sowohl Vulkan als auch OpenGL Core 4.5 flüssig und fehlerfrei. `AppRun` setzt `__NV_DISABLE_EXPLICIT_SYNC=1` automatisch unter Wayland + NVIDIA.
8. **`Sky.shader` Reversed-Z-Fix:** `o.pos.z = 0;` verdeckte unter OpenGL Core (nicht-invertierter Tiefenpuffer) Boden, Kisten, Karten und Pfeiler. Jetzt `#if UNITY_REVERSED_Z o.pos.z = 0; #else o.pos.z = o.pos.w; #endif`.
9. **Schreibsperre noch aktiv:** `Linux.WritesEnabled` wird im nächsten Schritt (Stufe 4) freigeschaltet.

## Windows-spezifische Tests (mit `#if` auf Windows beschränkt)

Grund für alle `#if`-Abgrenzungen: Windows-spezifische Konzepte (Laufwerksbuchstaben `C:\`, UNC-Freigaben `\\server\share`, Case-Insensitivity, 8.3/Endpunkt-/Reservierte Namen, NTFS-Reparse-Points/Alternate Data Streams/`Zone.Identifier`, Shell-Kontext, Windows-Papierkorb, `ReadDirectoryChangesW`). Wo ein Linux-Gegenstück existiert, läuft es direkt unter `#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX`.

- `ArchiveTests.cs`: `Leaves_out_what_Windows_cannot_have_and_says_so` (Windows-verbotene Zeichen/Namen) – Linux-ZIP-Tests inkl. CP850 in `ArchiveTests.cs` & `LinuxTests.cs`.
- `DiskTests.cs`: Windows-Variante (16 Tests mit `C:\`, Junctions, OneDrive, `icacls`, Verwaltungsfreigabe) – Linux-Gegenstück: 6 Tests in `DiskTests.cs` + `Special_filenames_and_10000_entries_can_be_listed` & `Symlink_loop_and_locked_folder_do_not_hang` in `LinuxTests.cs`.
- `PathsTests.cs`: `MakesPathsNormal`, `RefusesRelativeAndDevicePaths`, `TakesPathsApart`, `KnowsWhatIsInside`, `TellsNamesApartLikeWindows`, `KnowsWhichNamesWindowsAccepts` – Linux-Gegenstücke für alle 6 Tests direkt in `PathsTests.cs`.
- `PreviewTests.cs`: `Names_types_in_the_language_of_the_surface` (Windows-Shell-Typnamen), `Does_not_open_what_Windows_takes_for_another_file` (Endpunkt-/Leerzeichen-Kollision), `Lists_properties`/`Knows_what_runs_code` (Windows-Eigenschaften/Endungen) – Linux-Gegenstücke direkt in `PreviewTests.cs`.
- `SelectionTests.cs`: Windows-`C:\`-Pfadtests – vollständige Linux-Gegenstücke mit `/` und Groß/Klein-Unterscheidung direkt in `SelectionTests.cs`.
- `JobMarkTests.cs`, `JobsTests.cs`, `RecycleTests.cs`, `TransferTests.cs`, `WatchTests.cs`: Windows-Variante jeweils mit `C:\`/ADS/`Zone.Identifier`/Windows-Papierkorb/`ReadDirectoryChangesW` – Linux-Gegenstücke mit `/` / xattrs / freedesktop Trash / `inotify` laufen in denselben Dateien und in `LinuxTests.cs`.
- `TestFolder.cs`: `Junction` (`mklink /J` → Symlink), `Lock` (`icacls` → `chmod 0000`).

## Offene Punkte

- [x] Unity **6000.7.1f1** (`d6f3d73be958`) inkl. `LinuxStandaloneSupport` und Lizenz
- [x] Stufe 1: `tools/build.sh` grün, Hub startet fehlerfrei unter Vulkan
- [x] Stufe 2: Alle 226 EditMode-Tests grün (`0 fehlgeschlagen, 0 übersprungen`)
- [x] Stufe 3: Neubau mit Stufe-2/3-Fixes, alle 18 Simulationsbilder + Vorschauen (PNG/JPG/PDF/Audio/Video/Text/`NEUROGRID_OPEN`) geprüft, echte `spectacle`-Fensterfotos für Vulkan **und** OpenGL Core 4.5 (`Sky.shader`-Fix)
- [ ] Stufe 4: Schreibsperre `Linux.WritesEnabled = true` setzen, neu bauen & testen
- [ ] Stufe 5: `tools/pack.sh` ausführen (`Release/NeuroGrid-x86_64.AppImage`), Struktur, Normalstart und `--appimage-extract-and-run` (inkl. Pfad mit Leerzeichen & Umlaut, `$OWD`) testen
- [ ] Stufe 6: Alle Punkte aus Abschnitt 9 aus frischem lokalen Klon des Branches prüfen, 10-Minuten-Stabilitätslauf, `README.md` um Linux-Teil ergänzen, unabhängiges Sicherheits-Review, Abschlussbericht

## Letzte Testzahlen

- **`./tools/test.sh`** (37 s): **226 von 226 Tests bestanden (0 fehlgeschlagen, 0 übersprungen, 0 unklar)**
- **`./tools/build.sh`**: `Fertig: Builds/NeuroGrid-Linux/NeuroGrid` (0 Fehler, Vulkan + OpenGL Core 4.5)
- **Stufe-3-Simulation (`SDL_VIDEODRIVER=wayland __NV_DISABLE_EXPLICIT_SYNC=1`)**: alle 18 Bilder (`01-hub`..`18-preview-txt`) + `opened.log` (`John's Datei.txt`), 0 Ausnahmen in `Player.log`
- **Echte Fensterfotos (`spectacle -b -n -a`)**: Vulkan (`real-active-vk.png`, 793 KB) & OpenGL Core 4.5 (`real-active-gl.png`, 482 KB) fehlerfrei
