# Linux-Portierung – Stand

Letzte Aktualisierung: 2026-12-27 (Nachprüfung)  
Die Portierung entstand auf dem Branch `Linux-Port` und ist in `main` enthalten. Der Windows-Stand davor (`e2aa7ef`) trägt den Tag `windows-vor-linux`. Der ursprüngliche Auftrag liegt in [archiv/LINUX_AUFTRAG.md](archiv/LINUX_AUFTRAG.md).

## Aktueller Stand

Alle Stufen sind umgesetzt. Eine unabhängige Nachprüfung hat danach 50 Mängel bestätigt; 49 sind behoben, einer (toter Netzwerkordner, siehe „Offen“) zum größten Teil.
Fertiges AppImage: `Release/NeuroGrid-x86_64.AppImage` (33 MB, x86_64, statische `type2-runtime 20251108`, ohne VR).

## Nachprüfung vom 27.12.2026

Die Angaben weiter unten unter „Abnahme“ stammen aus dem ersten Durchgang. Zwei davon waren zu günstig:

- **„226 von 226 Tests“:** Rund 100 der gemeinsamen Tests, vor allem die zur Dateisicherheit, waren auf Windows beschränkt und liefen unter Linux gar nicht. Sie laufen jetzt aus derselben Quelle auf beiden Systemen.
- **„Windows unverändert“:** Der Windows-Zweig ließ sich wegen einer überzähligen Klammer in `InspectPlayer.cs` nicht übersetzen. Behoben; Spieler, Editor und Tests wurden mit Unitys Compiler und den Windows-Symbolen übersetzt (nur übersetzt, nicht gestartet).

Behoben wurden unter anderem:

- **Papierkorb:** Auf anderen Datenträgern Gelöschtes ließ sich nicht zurückholen; Namen über 245 Bytes, große Dateien und Ordner mit Pipes ließen sich nicht löschen.
- **Verschieben zwischen Datenträgern:** Absolute Verknüpfungen zeigten auf das gelöschte Original; ACLs und Attribute schreibgeschützter Dateien gingen verloren; das Entfernen der Originale war sehr langsam und ist jetzt gebündelt (Notiz, Umbenennen, Prüfen, Entfernen).
- **Wiederherstellung nach Absturz:** Notizen gehen nicht mehr verloren, wenn der Datenträger fehlt; ohne geschriebene Notiz wird nichts umbenannt.
- **Ohne lesbare Einhängetabelle** wird nichts verändert.
- **Netzwerkordner:** Ein toter Netzwerkordner blockierte Hub, Nachbarordner, Papierkorb und das Programmende. Vor dem Zugriff fragt jetzt `Core/Linux.Reach.cs` mit einem Thread nach, den Mono nicht kennt.
- **Filme:** jetzt mit Ton, Springen und richtiger Geschwindigkeit, Hochkantfilme unverzerrt.
- **Start und Ende:** Der zweite Start erkennt auch ein Programm mit Argumenten und eines, das gerade endet. Beim Beenden bleibt das Fenster bedienbar, bis aufgeräumt ist. Beendet wird mit `_exit`, weil `Environment.Exit` in Mono hängen kann.

Belege am fertigen Programm (alles in eigenen Testordnern):

| Prüfung | Ergebnis |
| --- | --- |
| `tools/build.sh`, `tools/test.sh`, `tools/pack.sh` | Exit 0, **422 von 422 Tests** (0 übersprungen) |
| Kopieren, Löschen, DataRecycler, Rückgängig über die Dialoge | Prüfsummen der Originale unverändert, 0 Probleme |
| Beenden mitten im Kopieren von 3000 Dateien | nach 3 s Kopieren sauber beendet, kein Rest am Ziel, 3000 Originale vorhanden |
| Filme (hochkant, variable Rate, 120/s, zerstört, 10 min mit Springen) | Position läuft in Echtzeit, 97–100 Bilder/s, Speicher gleichbleibend etwa 714 MB, keine `ffmpeg`-Reste |
| Normaler Start 3 von 3, `-force-glcore`, `--appimage-extract-and-run` aus „Mein Ordner äöü“ | Exit 0, keine Ausnahmen |
| Zweiter Start, danach `SIGTERM` | zweiter endet nach 1 s, erster endet sauber |

### Offen

- Stirbt ein Netzwerkordner genau während eines Zugriffs, kann das Programm weiterhin stehen bleiben, bis der Server antwortet. Ganz verhindern ließe sich das nur mit einem eigenen Hilfsprozess.
- Kopieren vieler kleiner Dateien ist langsam (etwa 21 ms je Datei), weil jede einzeln auf den Datenträger gesichert wird.
- Auf Dateisystemen ohne `RENAME_NOREPLACE` und ohne harte Links bleiben Originale beim Verschieben liegen, mit Meldung.
- Ein Start mit Ordner als Argument öffnet wie unter Windows ein eigenes Fenster neben dem laufenden; beide schreiben dieselben Einstellungen.
- Nicht erneut gemacht: frischer Klon und der 10-Minuten-Lauf.

## Umgebung (geprüft)

- Betriebssystem: CachyOS Linux (rolling, Arch-basiert), Wayland (`WAYLAND_DISPLAY=wayland-1`, `DISPLAY=:0`)
- Grafikkarte: NVIDIA GeForce RTX 3060 (Vulkan & OpenGL Core 4.5)
- Unity: `/home/mycraft/Unity/Hub/Editor/6000.7.1f1/Editor/Unity` (`d6f3d73be958`, `LinuxStandaloneSupport`, `ldd` ohne fehlende Bibliotheken; kein `libxml2-legacy` nötig)
- Dateisysteme:
  - `/` (`@`), `/home` (`@home`, device `52`), `/srv`, `/root`, `/var/cache`, `/var/log`, `/var/tmp` auf Btrfs `/dev/sdb2` (`0:25`)
  - `/tmp` ist `tmpfs` (device `62`), `/dev/shm` ist `tmpfs` (device `28`) → zwei echte Geräte ohne root nutzbar
- Vorhandene Werkzeuge: `ffmpeg`, `ffprobe`, `pdftoppm`, `curl`, `wget`, `sha256sum`, `python3`, `xdg-open`, `spectacle`, `import`, `jq`, `file`, `stat`, `fusermount`, `fusermount3`
- Schriften: `Liberation Sans`, `Noto Sans`, `DejaVu Sans`

## Commits der Portierung

- `113d671` – `AGENTS.md` durch Verweis auf `docs/LINUX_AUFTRAG.md` (heute `docs/archiv/LINUX_AUFTRAG.md`) und `docs/LINUX_STAND.md` ersetzt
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
2. **Mono-Bug in `ProcessStartInfo.ArgumentList`:** Unity 6000.7.1f1 Mono baut aus `ArgumentList` einen Windows-artigen Kommandozeilenstring und lässt `'`/`\` ungeschützt, was `ffmpeg` und Dateinamen mit `'` abstürzen ließ. **Lösung:** POSIX-Single-Quoting (`QuoteArg`/`JoinArgs`) in `Linux.Shell.cs`. Durch `RunTool_preserves_special_characters_in_arguments` belegt.
3. **freedesktop Trash Sekundenrundung:** `.trashinfo` speichert `DeletionDate` sekundengenau. `MoveOne` rundet `RecycledItem.Deleted` auf volle Sekunden.
4. **NVIDIA + Wayland + XWayland:** Auf diesem System hing der Standard-`x11`-Start (XWayland) vor `[Vulkan init]`. Mit `SDL_VIDEODRIVER=wayland` und `__NV_DISABLE_EXPLICIT_SYNC=1` (verhindert `wp_linux_drm_syncobj_manager_v1: error 0: surface already exists`) laufen Vulkan und OpenGL Core 4.5 flüssig und fehlerfrei. `AppRun` setzt `__NV_DISABLE_EXPLICIT_SYNC=1` automatisch unter Wayland + NVIDIA.
5. **`Sky.shader` Reversed-Z-Fix:** `o.pos.z = 0;` verdeckte unter OpenGL Core Boden, Kisten, Karten und Pfeiler. Korrigiert mit `#if UNITY_REVERSED_Z o.pos.z = 0; #else o.pos.z = o.pos.w; #endif`.
6. **Unabhängiges Sicherheits-Review (`research`-Unteragent):** Keine `KRITISCH`-Funde. Alle 9 `HOCH`-Funde behoben (`Flush` propagiert `openat`-Fehler; `\t` in `JobLeftovers` maskiert; `RecoverPendingDeletes` behält Journal bei nicht eingehängtem Datenträger; `TryAcquireLock`-Fehler nicht ignoriert + `FlushDir`; `CopyDataSparseAware` füllt bei vorzeitigem EOF nicht mit Nullen auf; `Move`-Fallback prüft `dev+ino`; `IsStillCopy` prüft `ctime`; `LinuxTrash` prüft `Uid` & `.Trash`-Sticky-Bit in `List`; `Guard.CheckTouchable` sperrt Systemordner per `IsIn`), plus zentrale `MITTEL`/`NIEDRIG`-Funde (`IsOpenForWriteElsewhere` nach Rename, Symlink-Ziel-Recheck in `RemoveOriginals`, `SameXattrContent` bei `null`, `CopyXattrs` vor `fchmod`, `OpenRead` mit `O_NONBLOCK` + `S_IFREG`, `DecodeTrashPath` UTF-8 + striktes Hex, `Capacity` ohne existierendes `.Trash-$uid`, `Parse` Section-Ende + `..`-Ablehnung, `Guard` Schutzliste inkl. XDG/RealPath, `IsRiskyFile` für Symlinks, `SetTimes` vor 1970, `Space`-Overflow-Clamp, `ReplaceOwnFile` Root-Check, `.trashinfo`-Cleanup bei Schreibfehler, `DecodeBmpToRgba`-Bounds).
7. **Unity OpenXR WebGL-Seiteneffekt:** Unitys OpenXR-Editor-Paket schreibt beim Projektöffnen automatisch einen WebGL-Eintrag nach `Assets/XR/Settings/OpenXR Package Settings.asset`. Vor jedem Commit mit `git checkout --` zurückgesetzt, damit `Assets/XR` unverändert bleibt.
8. **Feste AppImage-Versionen:** `appimagetool` `1.9.1` (`sha256:ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0`) und `type2-runtime` `20251108` (`sha256:2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d`).

## Tests nur für Windows

Nur Tests, deren Gegenstand es unter Linux nicht gibt. Zu jedem gibt es ein Linux-Gegenstück, soweit sinnvoll:

- `ArchiveTests`: `Leaves_out_what_Windows_cannot_have_and_says_so` (verbotene Namen, Streams)
- `DiskTests`: `ReadsNetworkShares`, `ReadsSpecialFoldersOfWindows`, `TellsLinksFromPlaceholders` (Verwaltungsfreigabe, `C:\Users`, Reparse-Points)
- `WatchTests`: `LooksAtNetworkSharesByItself` (Verwaltungsfreigabe)
- `JobMarkTests`: `Calls_back_threads_that_wait_for_a_dead_computer` (`CancelSynchronousIo`)
- `PathsTests`: Laufwerksbuchstaben, UNC- und Gerätepfade, Vergleich ohne Groß/Klein, reservierte Namen
- `PreviewTests`: `Does_not_open_what_Windows_takes_for_another_file` (Punkt oder Leerzeichen am Ende), Programmsymbole
- `RecycleTests`: `Does_not_delete_what_Windows_would_mistake_for_something_else`, `Tells_which_name_Windows_cannot_move_to_the_bin`, `A_name_Windows_cannot_handle_does_not_keep_the_others_from_the_bin`, Größengrenze aus der Registry

## Abnahme nach Abschnitt 9 (erster Durchgang, vor der Nachprüfung)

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

- Windows-Fassung im Betrieb (nur übersetzt)
- Tonausgabe mit den Ohren (Tonuhr läuft, gehört hat es niemand)
- Andere Linux-Distributionen, X11-Sitzungen, andere Grafikkarten (AMD/Intel) und Treiber
- VR / OpenXR (unter Linux nicht enthalten)
- Echte physische Maus- und Tastaturbedienung durch den Agenten (Simulation schaltet echte Eingabegeräte ab)
- Echte USB-Sticks (FAT/exFAT/NTFS) und echte Netzwerkfreigaben (NFS/SMB/SSHFS)
- Wiederherstellen aus dem Papierkorb direkt über Dolphin/Nautilus (Format nach freedesktop 1.0 geprüft, GUI-Klick in Dolphin/Nautilus nicht ausgeführt)
- Durchgängiger 10-Minuten-RSS-Speicherverlauf (siehe Hinweis oben; 3 Stichproben über Raumwechsel waren stabil ~550–565 MB)
- Ob das offene Fenster beim zweiten Start unter Wayland nach vorn kommt
- Langfristige `AppImage`-Nutzung auf einem System ohne `libfuse2` (statische `type2-runtime 20251108` ist eingebettet, `--appimage-extract-and-run` geprüft)
