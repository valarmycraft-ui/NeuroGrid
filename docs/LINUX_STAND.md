# Linux-Portierung – Stand

Letzte Aktualisierung: 2026-12-27  
Branch: `Linux-Port` (abgezweigt von `Claude-hats-fertig-gemacht`, Ausgangscommit `e2aa7ef`)

## Aktuelle Stufe

**Stufe 0 – Einrichtung (blockiert für Übersetzen/Tests/AppImage: Unity 6000.7.1f1 fehlt)**

Solange Unity 6000.7.1f1 nicht installiert und lizenziert ist, werden alle Arbeiten vorbereitet, die ohne laufendes Unity möglich sind (`tools/*.sh`, `Core/Linux.*.cs`, Anpassungen in `Core/`, `App/`, `Editor/`, `Tests/`). Sämtlicher dabei erzeugter Code gilt bis zur ersten Übersetzung und Testausführung ausdrücklich als **nicht übersetzt und nicht geprüft**.

## Umgebung (geprüft)

- Betriebssystem: CachyOS Linux (rolling, Arch-basiert), Wayland (`WAYLAND_DISPLAY=wayland-1`, `DISPLAY=:0`)
- Dateisysteme:
  - `/` (`@`), `/home` (`@home`, device `52`), `/srv`, `/root`, `/var/cache`, `/var/log`, `/var/tmp` auf Btrfs `/dev/sdb2` (`0:25`)
  - `/tmp` ist `tmpfs` (device `62`), `/dev/shm` ist `tmpfs` (device `28`) → verschiedene Geräte zu `/home` ohne root nutzbar
  - `/boot/efi` ist `vfat` `/dev/sdb1`
  - `/run/user/1000/doc` ist `fuse.portal`
- Vorhandene Werkzeuge: `ffmpeg`, `ffprobe`, `pdftoppm`, `curl`, `wget`, `sha256sum`, `python3`, `xdg-open`, `spectacle`, `import`, `jq`, `file`, `stat`, `fusermount`, `fusermount3`
- Vorhandene Pakete (Auswahl): `libxml2 2.15.4-1.1`, `fuse2 2.9.9-6`, `fuse3 3.18.3-1.1`, `gtk3 1:3.24.52-2.1`, `libx11 1.8.14-1.1`, `vulkan-icd-loader 1.4.370.0-1.1`, `mesa 3:26.3.3-1`, `xdg-user-dirs 0.20-1.1`
- Schriften: u. a. `Liberation Sans`, `Noto Sans` (und weitere Noto-Familien), `DejaVu Sans`
- **Fehlt:**
  - Unity **6000.7.1f1** (`d6f3d73be958`) inkl. Modul `LinuxStandaloneSupport` (nicht unter `~/Unity`, `/opt`, `/usr/local`, kein `unityhub`)
  - `dotnet` / `mono` / `csc` / `mcs` (daher auch keine Syntaxprüfung außerhalb von Unity)
  - `libxml2-legacy` (nicht installiert und nicht in den aktiven pacman-Repos gefunden; erst relevant, falls Unity 6000.7.1f1 nach `libxml2.so.2` fragt)
  - `grim`, `scrot`, `xdotool`, `wtype` (für Bildschirmfotos ist `spectacle` bzw. `import` vorhanden)
  - `appimagetool` (darf laut Auftrag von GitHub-Releases geladen werden)

## Entscheidungen und Gründe

1. **Branch-Name `Linux-Port`:** Vom Nutzer ausdrücklich angefordert (abgezweigt von `Claude-hats-fertig-gemacht`, Commit `e2aa7ef`, nicht von `main`).
2. **`AGENTS.md` ersetzt:** Im ersten Commit durch kurzen Verweis auf `docs/LINUX_AUFTRAG.md` und `docs/LINUX_STAND.md` ersetzt, gemäß Abschnitt 4 des Auftrags.
3. **Auftragsteilung trotz fehlendem Unity:** Laut Abschnitt 3 soll an allem weitergearbeitet werden, was nicht von der fehlenden Installation abhängt. Deshalb werden die Skripte und der Linux-Code vollständig und sorgfältig gegen den Bestand und die System-Header (`/usr/include`) erarbeitet und anschließend der Nutzer einmalig gebeten, Unity 6000.7.1f1 + Lizenz bereitzustellen.

## Offene Punkte

- [ ] Unity **6000.7.1f1** (`d6f3d73be958`) inkl. `LinuxStandaloneSupport` installieren und Lizenz aktivieren
- [ ] Prüfen, ob Unity 6000.7.1f1 unter CachyOS `libxml2-legacy` oder weitere Bibliotheken benötigt
- [ ] Stufe 1: Übersetzen & erster Start mit `Player.log` und Bildschirmfoto
- [ ] Stufe 2: Lesen (inkl. 10.000 Dateien, gesperrte Ordner, Schleifen, Sonderzeichen, ungültiges UTF-8)
- [ ] Stufe 3: Oberfläche und Vorschau (Schrift, Shader, Texte, Bilder, PDF, Ton, Film, Öffnen, Vergleich mit `docs/design-reference.png`)
- [ ] Stufe 4: Schreiben (inkl. aller 12 Pflichtfälle, dann Schreibsperre aufheben)
- [ ] Stufe 5: AppImage (`tools/pack.sh`)
- [ ] Stufe 6: Abschlussprüfung aus frischem lokalem Klon, 10-Minuten-Lauf, Diff- & Sicherheitsreview, README-Linux-Abschnitt

## Letzte Testzahlen

- Noch keine Tests ausgeführt (Unity 6000.7.1f1 fehlt).
