# Linux-Portierung – Stand

Letzte Aktualisierung: 2026-12-27  
Branch: `Linux-Port` (abgezweigt von `Claude-hats-fertig-gemacht`, Ausgangscommit `e2aa7ef`)

## Aktuelle Stufe

**Vorbereitung abgeschlossen – blockiert ab Stufe 1 (Übersetzen/Tests/AppImage): Unity 6000.7.1f1 fehlt auf diesem System.**

Alle Arbeiten, die ohne laufendes Unity möglich sind, wurden auf `Linux-Port` umgesetzt und lokal committet. Da weder Unity **6000.7.1f1** noch `dotnet`/`mono`/`csc`/`mcs` installiert sind, ist sämtlicher neuer/geänderter C#-Code ausdrücklich **nicht übersetzt und nicht getestet**.

## Umgebung (geprüft)

- Betriebssystem: CachyOS Linux (rolling, Arch-basiert), Wayland (`WAYLAND_DISPLAY=wayland-1`, `DISPLAY=:0`)
- Dateisysteme:
  - `/` (`@`), `/home` (`@home`, device `52`), `/srv`, `/root`, `/var/cache`, `/var/log`, `/var/tmp` auf Btrfs `/dev/sdb2` (`0:25`)
  - `/tmp` ist `tmpfs` (device `62`), `/dev/shm` ist `tmpfs` (device `28`) → zwei echte Geräte ohne root nutzbar
  - `/boot/efi` ist `vfat` `/dev/sdb1`, `/run/user/1000/doc` ist `fuse.portal`
- Vorhandene Werkzeuge: `ffmpeg`, `ffprobe`, `pdftoppm`, `curl`, `wget`, `sha256sum`, `python3`, `xdg-open`, `spectacle`, `import`, `jq`, `file`, `stat`, `fusermount`, `fusermount3`
- Vorhandene Pakete (Auswahl): `libxml2 2.15.4-1.1`, `fuse2 2.9.9-6`, `fuse3 3.18.3-1.1`, `gtk3 1:3.24.52-2.1`, `libx11 1.8.14-1.1`, `vulkan-icd-loader 1.4.370.0-1.1`, `mesa 3:26.3.3-1`, `xdg-user-dirs 0.20-1.1`
- Schriften: `Liberation Sans`, `Noto Sans` (inkl. Noto-Familien), `DejaVu Sans`
- **Fehlt (Blocker für Stufe 1–6):**
  - Unity **6000.7.1f1** (`d6f3d73be958`) inkl. Modul `LinuxStandaloneSupport` und gültiger Lizenz
  - `dotnet` / `mono` / `csc` / `mcs` (keine Syntaxprüfung außerhalb von Unity möglich)
  - Optional/prüfen nach Installation: `libxml2-legacy` (nicht installiert und nicht in den aktiven pacman-Repos gefunden; erst nötig, falls Unity nach `libxml2.so.2` verlangt)

## Commits auf `Linux-Port`

- `113d671` – `AGENTS.md` durch Verweis auf `docs/LINUX_AUFTRAG.md` und `docs/LINUX_STAND.md` ersetzt
- `df21407` – `tools/build.sh`, `tools/test.sh` und `tools/pack.sh` (Syntaxprüfung mit `bash -n` bestanden; `appimagetool` `1.9.1` und `type2-runtime` `20251108` mit SHA-256 festgeschrieben)
- `b494fc2` – `Core/Linux.Read.cs`, `Core/Linux.Write.cs`, `Core/Linux.Shell.cs`, `Core/Linux.Trash.cs` (P/Invoke auf `libc.so.6`, `statx` 256-Byte-Layout aus `/usr/include/linux/stat.h`, CP850-Tabelle, PEP-383-Surrogate-Escape für ungültiges UTF-8, `mountinfo`-Parser mit Btrfs-Deduplizierung, `renameat2(RENAME_NOREPLACE)` + Fallbacks, `Delete`-Umbenennen-Prüfen-Unlink mit `/proc/*/fd`-Schreibcheck, `FICLONE` + `copy_file_range` + Sparse-Erhalt, freedesktop Trash 1.0, Schreibsperre bis Stufe 4 bestanden)
- `9523177` – Gesamte `Core/`-Logik über `#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN` / `#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX` getrennt (`Paths`, `Names`, `Fail`, `DiskThreads`, `FolderReader`, `FolderWatch` mit `inotify`+`pipe2`+`poll`, `Guard`, `Disk`, `RecycleBin`, `JobLeftovers` mit `flock` + Crash-Recovery, `Store`, `Previews`, `Conflicts`, `Archives`, `Transfer`, `Jobs`, `JobMarks`, `Kinds`, `Model`, `Selection`, `Searcher`, `Sizes`)
- `6bcc641` – `App/`, `Editor/AppBuild.cs` (`PrepareLinux`/`BuildLinux` mit Vulkan → OpenGL Core und temporärem Entfernen/Wiederherstellen des OpenXR-Loaders) und `Tests/Core/` (`TestFolder.cs` und `StoreTests.cs` auf `~/.cache/neurogrid-test-*`, `LinuxTests.cs` mit CP850, Mountinfo, Sonderzeichen, 10.000 Dateien, Schleifen, gesperrtem Ordner und allen 12 Pflichtfällen)

## Statische Prüfungen (ausgeführt)

- `bash -n tools/build.sh tools/test.sh tools/pack.sh` → OK
- Python-Prüfung aller 23 Oktal-zu-Hex-Konstanten (`O_*`, `S_IF*`, `S_ISVTX`, `S_IX*`, Rechte) gegen `/usr/include/` → alle 23 exakt
- Python-Scan auf ungeschützte `Win32.`/`kernel32`/`shell32`/`ole32`/`advapi32`-Aufrufe in `Core/` → 0 Treffer
- Python-Check auf `#if`/`#endif`-Balance in `Core/`, `App/`, `Editor/` → OK
- Statischer Sicherheitsscan auf `renameat`/`unlink`/Shell in `Core/Linux.*.cs` → `renameat` nur in `ReplaceOwnFile` und im leeren `mkdirat`-Ordner-Fallback; keine Shell-Aufrufe
- `git diff Claude-hats-fertig-gemacht..HEAD -- Assets/XR ProjectSettings docs/design-reference.png` → leer (unverändert)

## Entscheidungen und Gründe

1. **Branch-Name `Linux-Port`:** Vom Nutzer ausdrücklich angefordert.
2. **Konservative `#if`-Trennung:** Windows-Codepfade in `Win32.*.cs`, `Paths.cs`, `Names.cs`, `Guard.cs`, `Disk.cs`, `FolderReader.cs`, `FolderWatch.cs`, `RecycleBin.cs`, `JobLeftovers.cs`, `Transfer.cs`, `Jobs.cs`, `Archives.cs`, `Previews.cs`, `App/` bleiben unverändert.
3. **Schreibsperre aktiv:** `Linux.WritesEnabled` steht auf `false`; nur `Linux.TestWriteRoot` (in `TestFolder`) und eigene Einstellungen sind freigegeben, bis Stufe 4 alle Tests besteht. Bei `geteuid() == 0` bleiben Schreibzugriffe dauerhaft gesperrt.
4. **Feste AppImage-Versionen:** `appimagetool` Tag `1.9.1` (`sha256:ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0`) und `type2-runtime` Tag `20251108` (`sha256:2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d`) statt mutablem `continuous`-Tag.

## Offene Punkte (sobald Unity 6000.7.1f1 verfügbar ist)

- [ ] **Blocker:** Unity **6000.7.1f1** (`d6f3d73be958`) inkl. `LinuxStandaloneSupport` installieren und Lizenz aktivieren
- [ ] Prüfen, ob Unity auf CachyOS `libxml2-legacy` benötigt (mit `ldd` prüfen)
- [ ] Stufe 1: `tools/build.sh` laufen lassen, eventuelle Compilerfehler beheben, Programm mit `--desktop` starten (`Player.log` + Bildschirmfoto)
- [ ] Stufe 2: Bestehende 16 Testdateien mit Windows-Pfaden/`Win32` sauber auf `#if` bzw. Linux portieren (`ArchiveTests`, `BagTests`, `DiskTests`, `GalleryTests`, `GroupingTests`, `HistoryTests`, `JobMarkTests`, `JobsTests`, `PathsTests`, `PreviewTests`, `RecycleTests`, `SelectionTests`, `SizesTests`, `StoreTests`, `TransferTests`, `WatchTests`), `tools/test.sh` grün machen
- [ ] Stufe 3: Oberfläche & Vorschauen prüfen (inkl. `spectacle`-Fensterfotos je Grafik-API Vulkan/OpenGL Core, Schrift, Shader, Vergleich mit `docs/design-reference.png`)
- [ ] Stufe 4: Alle 12 Pflichtfälle in `LinuxTests.cs` sowie echten Zwei-Prozess-`flock`-Test und echten `SIGKILL`-Test ausführen; erst nach Bestehen `Linux.WritesEnabled = true` setzen
- [ ] Stufe 5: `tools/pack.sh` ausführen (`Release/NeuroGrid-x86_64.AppImage`)
- [ ] Stufe 6: Alle Punkte aus Abschnitt 9 aus einem frischen lokalen Klon des Branches prüfen, 10-Minuten-Lauf, `README.md` um Linux-Teil ergänzen, unabhängiges Review des Schreib-/Lösch-/Papierkorb-Codes

## Letzte Testzahlen

- **Nicht ausgeführt:** Unity 6000.7.1f1 fehlt.
