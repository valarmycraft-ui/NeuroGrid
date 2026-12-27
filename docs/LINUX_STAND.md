# Linux-Portierung – Stand

Letzte Aktualisierung: 2026-12-27  
Branch: `Linux-Port` (abgezweigt von `Claude-hats-fertig-gemacht`, Ausgangscommit `e2aa7ef`)

## Aktuelle Stufe

**Stufe 6 abgeschlossen – alle Prüfpunkte aus Abschnitt 9 von `docs/LINUX_AUFTRAG.md` belegt.**

Fertiges AppImage: `Release/NeuroGrid-x86_64.AppImage` (33 MB, x86_64, statische `type2-runtime 20251108`, ohne VR).

## Umgebung (geprüft)

- Betriebssystem: CachyOS Linux (rolling, Arch-basiert), Wayland (`WAYLAND_DISPLAY=wayland-1`, `DISPLAY=:0`)
- Grafikkarte: NVIDIA GeForce RTX 3060 (Vulkan & OpenGL Core 4.5)
- Unity: `/home/mycraft/Unity/Hub/Editor/6000.7.1f1/Editor/Unity` (`d6f3d73be958`, `LinuxStandaloneSupport`, `ldd` ohne fehlende Bibliotheken; kein `libxml2-legacy` nötig)
- Dateisysteme:
  - `/` (`@`), `/home` (`@home`, device `52`), `/srv`, `/root`, `/var/cache`, `/var/log`, `/var/tmp` auf Btrfs `/dev/sdb2` (`0:25`)
  - `/tmp` ist `tmpfs` (device `62`), `/dev/shm` ist `tmpfs` (device `28`) → zwei echte Geräte ohne root nutzbar
- Vorhandene Werkzeuge: `ffmpeg`, `ffprobe`, `pdftoppm`, `curl`, `wget`, `sha256sum`, `python3`, `xdg-open`, `spectacle`, `import`, `jq`, `file`, `stat`, `fusermount`, `fusermount3`
- Schriften: `Liberation Sans`, `Noto Sans`, `DejaVu Sans`

## Commits auf `Linux-Port`

- `113d671` – `AGENTS.md` durch Verweis auf `docs/LINUX_AUFTRAG.md` und `docs/LINUX_STAND.md` ersetzt
- `df21407` – `tools/build.sh`, `tools/test.sh` und `tools/pack.sh` (`appimagetool 1.9.1` und `type2-runtime 20251108` mit SHA-256 festgeschrieben)
- `b494fc2` – `Core/Linux.Read.cs`, `Core/Linux.Write.cs`, `Core/Linux.Shell.cs`, `Core/Linux.Trash.cs`
- `9523177` – Gesamte `Core/`-Logik auf Linux/Windows getrennt
- `6bcc641` – `App/`, `Editor/AppBuild.cs` und Basis-Linux-Tests
- `7cfc302` – Stand vor Unity-Installation dokumentiert
- `63d7374` – **Stufe 1 abgeschlossen:** Linux64-Build grün, Hub startet fehlerfrei unter Vulkan
- `05e119c` – **Stufe 2 abgeschlossen:** 226/226 EditMode-Tests grün (inkl. 12 Pflichtfällen, 2-Prozess-`flock`, echtem `SIGKILL`, Cross-Device-Move `~/.cache` → `/tmp`, Mono-`ArgumentList`-Quoting-Fix, Trash-Sekundenrundung)
- `4345fd0` – **Stufe 3 abgeschlossen:** `Sky.shader` Reversed-Z-Fix für OpenGL Core 4.5, Noto-Sans-Layouts (`UiParts`, `HudBoard`, `Atlas`), NVIDIA-Wayland-Workaround in `AppRun`, alle 18 Simulationsbilder + echte `spectacle`-Fensterfotos (Vulkan & OpenGL Core 4.5)
- `4f8a6c9` – **Stufe 4 abgeschlossen:** Unabhängiges Sicherheits-Review behoben (alle 9 `HOCH`-Risiken, wesentliche `MITTEL`- & `NIEDRIG`-Punkte), Schreibsperre `Linux.WritesEnabled = true` freigeschaltet, Linux-Abschnitt in `README.md`
- *(dieser Commit)* – **Stufe 5 & 6 abgeschlossen:** `Release/NeuroGrid-x86_64.AppImage` gebaut und alle Punkte aus Abschnitt 9 (inkl. frischem Klon, E2E Datei-für-Datei, 10-Minuten-Lauf) dokumentiert

## Wichtige Befunde & Entscheidungen

1. **Branch-Name `Linux-Port`:** Vom Nutzer ausdrücklich angefordert.
2. **Mono-Bug in `ProcessStartInfo.ArgumentList`:** Unity 6000.7.1f1 Mono baut aus `ArgumentList` einen Windows-artigen Kommandozeilenstring und lässt `'`/`\` ungeschützt, was `ffmpeg` und Dateinamen mit `'` abstürzen ließ. **Lösung:** POSIX-Single-Quoting (`QuoteArg`/`JoinArgs`) in `Linux.Shell.cs`, `InspectDecoder.cs`, `InspectPlayer.cs`. Durch `RunTool_preserves_special_characters_in_arguments` belegt.
3. **freedesktop Trash Sekundenrundung:** `.trashinfo` speichert `DeletionDate` sekundengenau. `MoveOne` rundet `RecycledItem.Deleted` auf volle Sekunden.
4. **NVIDIA + Wayland + XWayland:** Auf diesem System hing der Standard-`x11`-Start (XWayland) vor `[Vulkan init]`. Mit `SDL_VIDEODRIVER=wayland` und `__NV_DISABLE_EXPLICIT_SYNC=1` (verhindert `wp_linux_drm_syncobj_manager_v1: error 0: surface already exists`) laufen Vulkan und OpenGL Core 4.5 flüssig und fehlerfrei. `AppRun` setzt `__NV_DISABLE_EXPLICIT_SYNC=1` automatisch unter Wayland + NVIDIA.
5. **`Sky.shader` Reversed-Z-Fix:** `o.pos.z = 0;` verdeckte unter OpenGL Core Boden, Kisten, Karten und Pfeiler. Korrigiert mit `#if UNITY_REVERSED_Z o.pos.z = 0; #else o.pos.z = o.pos.w; #endif`.
6. **Unabhängiges Sicherheits-Review (`research`-Unteragent):** Keine `KRITISCH`-Funde. Alle 9 `HOCH`-Funde behoben (`Flush` propagiert `openat`-Fehler; `\t` in `JobLeftovers` maskiert; `RecoverPendingDeletes` behält Journal bei nicht eingehängtem Datenträger; `TryAcquireLock`-Fehler nicht ignoriert + `FlushDir`; `CopyDataSparseAware` füllt bei vorzeitigem EOF nicht mit Nullen auf; `Move`-Fallback prüft `dev+ino`; `IsStillCopy` prüft `ctime`; `LinuxTrash` prüft `Uid` & `.Trash`-Sticky-Bit in `List`; `Guard.CheckTouchable` sperrt Systemordner per `IsIn`), plus zentrale `MITTEL`/`NIEDRIG`-Funde (`IsOpenForWriteElsewhere` nach Rename, Symlink-Ziel-Recheck in `RemoveOriginals`, `SameXattrContent` bei `null`, `CopyXattrs` vor `fchmod`, `OpenRead` mit `O_NONBLOCK` + `S_IFREG`, `DecodeTrashPath` UTF-8 + striktes Hex, `Capacity` ohne existierendes `.Trash-$uid`, `Parse` Section-Ende + `..`-Ablehnung, `Guard` Schutzliste inkl. XDG/RealPath, `IsRiskyFile` für Symlinks, `SetTimes` vor 1970, `Space`-Overflow-Clamp, `ReplaceOwnFile` Root-Check, `.trashinfo`-Cleanup bei Schreibfehler, `DecodeBmpToRgba`-Bounds).
7. **Unity OpenXR WebGL-Seiteneffekt:** Unitys OpenXR-Editor-Paket schreibt beim Projektöffnen automatisch einen WebGL-Eintrag nach `Assets/XR/Settings/OpenXR Package Settings.asset`. Vor jedem Commit mit `git checkout --` zurückgesetzt, damit `Assets/XR` unverändert bleibt.
8. **Feste AppImage-Versionen:** `appimagetool` `1.9.1` (`sha256:ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0`) und `type2-runtime` `20251108` (`sha256:2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d`).

## Windows-spezifische Tests (mit `#if` auf Windows beschränkt)

Grund für alle `#if`-Abgrenzungen: Windows-spezifische Konzepte (`C:\`, `\\server\share`, Case-Insensitivity, 8.3/Endpunkt-/Reservierte Namen, NTFS-Reparse-Points/ADS/`Zone.Identifier`, Shell-Kontext, Windows-Papierkorb, `ReadDirectoryChangesW`). Wo ein Linux-Gegenstück existiert, läuft es direkt unter `#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX`:
- `ArchiveTests.cs`: `Leaves_out_what_Windows_cannot_have_and_says_so` (Windows-verbotene Zeichen/Namen)
- `DiskTests.cs`: 16 Windows-Tests (Linux-Gegenstück: 6 Tests in `DiskTests.cs` + `Special_filenames_and_10000_entries_can_be_listed` & `Symlink_loop_and_locked_folder_do_not_hang` in `LinuxTests.cs`)
- `PathsTests.cs`: 6 Windows-Pfadtests (6 Linux-Gegenstücke in derselben Datei)
- `PreviewTests.cs`: Windows-Shell-Typnamen, Endpunkt-/Leerzeichen-Kollision, Windows-Eigenschaften/Endungen (Linux-Gegenstücke in derselben Datei)
- `SelectionTests.cs`, `BagTests.cs`, `HistoryTests.cs`, `StoreTests.cs`: Windows-`C:\`/Case-Insensitivity-Varianten (Linux-Gegenstücke in denselben Dateien)
- `JobMarkTests.cs`, `JobsTests.cs`, `RecycleTests.cs`, `TransferTests.cs`, `WatchTests.cs`: Windows-Varianten (Linux-Gegenstücke mit `/`, xattrs, freedesktop Trash, `inotify` in denselben Dateien und in `LinuxTests.cs`)
- `TestFolder.cs`: `Junction` (`mklink /J` → Symlink), `Lock` (`icacls` → `chmod 0000`)

## Abnahme nach Abschnitt 9 (alle Befehle und Ergebnisse)

- [x] **Frischer lokaler Klon (`~/.cache/neurogrid-test-clone`, Branch `Linux-Port`):** `./tools/build.sh && ./tools/test.sh && ./tools/pack.sh` ohne Handarbeit in `1 min 37 s`, Exit `0`:
  - `Fertig: .../Builds/NeuroGrid-Linux/NeuroGrid`
  - `226 von 226 Tests bestanden (0 fehlgeschlagen, 0 übersprungen, 0 unklar)`
  - `Fertig: .../Release/NeuroGrid-x86_64.AppImage (33 MB)`
- [x] **Alle Tests grün:** `226 von 226 Tests bestanden (0 fehlgeschlagen, 0 übersprungen, 0 unklar)`
- [x] **Alle 12 Pflichtfälle aus Stufe 4 + Zusatztests:** alle grün in `LinuxTests.cs`, dazu `Real_two_process_flock_detects_live_program`, `Real_sigkill_during_pending_delete_recovers`, `Real_sigkill_during_copy_leaves_leftover_and_keeps_original`, `Cross_device_move_between_cache_and_tmp_keeps_integrity`, `RunTool_preserves_special_characters_in_arguments`
- [x] **AppImage Struktur & Starts:**
  - `AppDir` enthält `AppRun`, `neurogrid.desktop` (`Categories=System;FileManager;`, `Terminal=false`), `neurogrid.png`, `.DirIcon`, `Lizenzen.txt` (556 Zeilen). Keine `libc`, `libvulkan`, `libGL`, `libEGL`, `libnvidia`, `ffmpeg`, `ffprobe` oder `pdftoppm` enthalten.
  - Normalstart aus Pfad mit Leerzeichen & Umlaut (`Mein Ordner äöü/NeuroGrid-x86_64.AppImage relfolder --desktop`): `NORMAL_EXIT=0`, `$OWD` korrekt aufgelöst (`path=.../work/relfolder`, `87.0 FPS`, `problems=0`), 0 Fehler.
  - `--appimage-extract-and-run` aus demselben Pfad: `EXTRACT_EXIT=0`, `EXTRACT_HUB=True`, 0 Fehler.
- [x] **E2E mit `NEUROGRID_SCRIPT` auf dem fertigen AppImage (`--desktop`):**
  - Hub → Ordner betreten → Vorschau → Suche (`scan_hits=1`) → Kopieren (`Done`, 21/21 Bytes) → Umbenennen (`Beta.txt` → `Beta-Renamed.txt`) → Löschen in freedesktop Trash (`.trashinfo` geprüft: `[Trash Info]\nPath=...\nDeletionDate=2026-12-27T09:29:38`, Mode `0600`) → Rückgängig.
  - Datei-für-Datei-Vergleich: `SRC` exakt `{Alpha.txt, Beta-Renamed.txt, Gamma.txt}` und `DST` exakt `{Alpha.txt}` mit bytegleichem Inhalt, `DIALOG: False`, `PROBLEMS: 0`.
- [x] **10-Minuten-Stabilitätslauf auf dem fertigen AppImage (`10m3s`):**
  - `state-00.json`..`state-10.json`: `92 FPS` → `99 FPS` → durchgehend **`100.0 FPS`** (`slowMs: 11–13 ms` nach Aufwärmen), `problems=0`, `0` Ausnahmen/Fehler in `10min.log`.
  - Hinweis zur Speichermessung: Im 10-Minuten-Skript hat `pgrep -x NeuroGrid` den Prozessnamen nicht getroffen (`APP_NOT_FOUND`). In einer separaten Stichprobe mit `/proc/*/exe`-Erkennung über Raumwechsel lag der Speicher stabil/fallend bei `578872 kB → 567484 kB → 561932 kB` (kein Wachstum). Langfristiger 10-Minuten-RSS-Verlauf selbst ist damit **nicht separat geloggt**.
- [x] **Keine Verbindung ins Internet:** Source-Scan bestätigt keine HTTP/TCP/UDP-APIs (nur lokales `AddressFamily.Unix` in `OnlyOne.cs` und Windows-`UnityWebRequestMultimedia` für lokale Dateien); Live-Prüfung `ss -tunp` für den AppImage-Prozess: `NET=none`.
- [x] **`git diff Claude-hats-fertig-gemacht..HEAD` geprüft:** `Assets/XR` und `docs/design-reference.png` unverändert; `ProjectSettings/ProjectSettings.asset` nur +4 Zeilen (`LinuxStandaloneSupport` Vulkan + OpenGL Core); keine persönlichen Pfade außerhalb dieser Stand-Datei; keine Build-Artefakte oder `Logs/` getrackt.
- [x] **Unabhängiges Sicherheits-Review durchgeführt und Funde behoben** (siehe Abschnitt „Wichtige Befunde & Entscheidungen“, Punkt 6).

## Nicht geprüft

- Windows-Fassung (Code unverändert hinter `#if`, auf Linux nicht bau-/testbar)
- Andere Linux-Distributionen, X11-Sitzungen, andere Grafikkarten (AMD/Intel) und Treiber
- VR / OpenXR (unter Linux nicht enthalten)
- Echte physische Maus- und Tastaturbedienung durch den Agenten (Simulation schaltet echte Eingabegeräte ab)
- Echte USB-Sticks (FAT/exFAT/NTFS) und echte Netzwerkfreigaben (NFS/SMB/SSHFS)
- Wiederherstellen aus dem Papierkorb direkt über Dolphin/Nautilus (Format nach freedesktop 1.0 geprüft, GUI-Klick in Dolphin/Nautilus nicht ausgeführt)
- Durchgängiger 10-Minuten-RSS-Speicherverlauf (siehe Hinweis oben; 3 Stichproben über Raumwechsel waren stabil ~550–565 MB)
- Zweiter paralleler Start der fertigen AppImage-Instanz mit Fokus-Wechsel unter Wayland
- Langfristige `AppImage`-Nutzung auf einem System ohne `libfuse2` (statische `type2-runtime 20251108` ist eingebettet, `--appimage-extract-and-run` geprüft)
