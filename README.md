# NeuroGrid

**Immersive File System** · *Don't browse your files. Enter your data.*

NeuroGrid ist ein räumlicher Dateimanager für Windows 11 und PCVR. Laufwerke sind Tore, Ordner sind Räume, Unterordner stehen darin als Kisten und Dateien als goldene Karten in alphabetischen Regalen. Ohne Brille läuft dasselbe Programm am Bildschirm mit Maus und Tastatur.

## Starten

```powershell
.\Builds\NeuroGrid\NeuroGrid.exe
```

1. Quest über Virtual Desktop, Quest Link oder Steam Link mit dem PC verbinden und aufsetzen.
2. NeuroGrid starten. Es nimmt Virtual Desktop direkt, wenn SteamVR nicht läuft, sonst die in Windows eingestellte VR-Laufzeit.
3. Findet es keine Brille, geht es am Bildschirm weiter. Unter **Einstellungen** lässt sie sich später noch suchen.

| Angabe beim Start | Wirkung |
| --- | --- |
| `--desktop` | sucht keine Brille |
| `--vr` | bezieht SteamVR immer mit ein und startet es, wenn nötig |
| `"D:\Fotos"` | beginnt in diesem Ordner |

Ist NeuroGrid schon offen, holt ein weiterer Start ohne Angaben das offene Fenster nach vorn.

Beim ersten Start führt eine kurze Einführung durch die Handgriffe. Sie lässt sich überspringen und mit F1 oder im Menü unter „Mehr“ wiederholen.

## Bedienung

| Was | Brille | Bildschirm |
| --- | --- | --- |
| Etwas meinen | zeigen, einmal Trigger | Klick |
| Betreten, ansehen | zweimal Trigger | Doppelklick |
| Gehen | Stick nach vorn, zielen, loslassen | W A S D |
| Drehen, umsehen | Stick zur Seite | rechte Maustaste ziehen |
| Aktionsrad | A (am linken Controller X) halten, Feld wählen, loslassen | Rechtsklick, Leertaste |
| Menü | in die andere Handfläche sehen oder X | Tab |
| Schließen, eine Ebene hoch | B | Esc, Rücktaste |
| DataBag | Y | F9 |
| Matrix Hub | Menütaste | Alt+Pos1 |
| Kiste als Miniatur | mit beiden Händen aufziehen oder Stick drücken | F6 |
| Kiste betreten | Miniatur weiter aufziehen | Doppelklick |

Die Buchstaben gelten für Rechtshänder. Hand, Taste des Aktionsrads, Komfort, Effekte, Ton und Sprache stehen in den **Einstellungen** (F10).

Weitere Tasten: F2 umbenennen, F4 Spatial Atlas, F5 neu laden, F7 Regalübersicht, F8 DataFlow, Entf Papierkorb, Strg+C / X / V, Strg+Z rückgängig, Strg+F DataScan, Strg+M Auswahlmodus, Strg+A alles, Strg+L Pfad eingeben, Strg+Umschalt+N neue Kiste.

**Kopieren und verschieben:** „Kopieren“ oder „Verschieben“ legt Gemeintes in die **DataBag**. Im Zielraum „Hier ablegen“ wählen. Erst dort wird gefragt und gearbeitet, **DataFlow** zeigt den Fortschritt.

## So bleiben Dateien sicher

- Überschrieben wird nie. Ist ein Name vergeben, wird gefragt.
- Gelöscht wird nur in den Windows-Papierkorb. Wo es keinen gibt, etwa auf Netzwerkordnern, löscht NeuroGrid nicht.
- Beim Verschieben auf ein anderes Laufwerk verschwindet das Original erst, wenn die Kopie vollständig ist und sich am Original nichts geändert hat.
- Rückgängig nennt, was sich an einer Kopie seither geändert hat, und lässt es ohne Zustimmung liegen.
- Räume zurücksetzen ändert nur die Anordnung, nie Dateien.

Einstellungen und die Anordnung der Räume liegen in `%APPDATA%\NeuroGrid`. Es gibt keine Übertragung ins Internet.

## Grenzen

- ZIP ist das einzige Archivformat. MKV-Filme und Dateien, die nur online in OneDrive liegen, haben keine Vorschau.
- DataScan zeigt höchstens 5000 Treffer.
- Lesbarkeit, Greifgefühl und Bildrate sind in der Brille noch nicht geprüft, ebenso echte USB-Sticks und fremde Netzwerkordner.

## Weitergeben

```powershell
.\tools\pack.ps1
```

Das macht aus dem gebauten Programm eine einzige Datei: `Release\NeuroGrid-Setup.exe`. Sie richtet NeuroGrid mit einem Doppelklick und ohne Administratorrechte ein, startet es und legt ein Symbol auf den Desktop. Eine neue Fassung wird einfach darüber installiert. Entfernen geht über die Windows-Einstellungen unter Apps, die eigenen Einstellungen in `%APPDATA%\NeuroGrid` bleiben dabei stehen. Zum Packen wird NSIS gebraucht (`winget install NSIS.NSIS`).

Die Datei ist nicht signiert. Windows warnt deshalb beim Öffnen: „Weitere Informationen“, dann „Trotzdem ausführen“. Ist die Intelligente App-Steuerung von Windows 11 eingeschaltet, blockiert sie das Programm womöglich ganz.

## Entwickeln

Unity **6000.7.1f1**, Built-in Render Pipeline, OpenXR. Unity darf das Projekt dabei nicht geöffnet haben.

```powershell
.\tools\build.ps1
```

```powershell
.\tools\build.ps1 -Test
```

| Ordner | Inhalt |
| --- | --- |
| `Assets/NeuroGrid/Core` | Dateilogik ohne Unity: Lesen, Aufträge, Papierkorb, Suche, Anordnung |
| `Assets/NeuroGrid/App` | Räume, Kisten, Hände, Tafeln, VR |
| `Assets/NeuroGrid/Tests` | Tests der Dateilogik |
| `Assets/NeuroGrid/Editor` | Vorbereitung und Bau |

`App/Simulation.cs` spielt das Programm ohne Brille nach Skript (`NEUROGRID_SCRIPT`), mit eigenem Datenordner (`NEUROGRID_DATA`).

Für die Bedienung maßgeblich sind [Bedienkonzept](docs/SPATIAL_INTERACTION_SPEC.md), [Produktkonzept](docs/CONCEPT.md), [Gestaltung](docs/DESIGN_GUIDELINES.md), [VR-Komfort](docs/VR_COMFORT.md) und [Dateisicherheit](docs/FILE_SAFETY.md). AGENTS.md, ROADMAP.md, DEVELOPMENT_STATUS.md und die übrigen Dateien in `docs/` beschreiben den früheren Entwicklungsweg bis Phase 1B.

## Linux (AppImage, ohne VR)

NeuroGrid läuft nativ auf Linux (x86_64, Wayland oder X11) am Bildschirm mit Maus und Tastatur. VR (OpenXR) ist unter Linux nicht enthalten.

### Starten

```bash
chmod +x Release/NeuroGrid-x86_64.AppImage
./Release/NeuroGrid-x86_64.AppImage
```

Ohne FUSE (oder falls das Einhängen blockiert ist):

```bash
./Release/NeuroGrid-x86_64.AppImage --appimage-extract-and-run
```

Optional lässt sich ein Startordner übergeben (relative Pfade beziehen sich auf das aktuelle Verzeichnis `$OWD`):

```bash
./Release/NeuroGrid-x86_64.AppImage ~/Bilder
```

Ein zweiter Start ohne Startordner öffnet kein weiteres Fenster, sondern meldet sich im offenen Programm. Mit Startordner oder Option geht ein eigenes Fenster auf.

Weitere Optionen: `-force-glcore` (OpenGL Core 4.5 als Rückfall statt Vulkan, vor oder nach dem Startordner), `SDL_VIDEODRIVER=wayland` (falls XWayland auf NVIDIA/KDE hängt). Unter Wayland mit NVIDIA setzt `AppRun` automatisch `__NV_DISABLE_EXPLICIT_SYNC=1`, um den bekannten Explicit-Sync-Fehler zu umgehen.

### Sicherheit und Speicherorte unter Linux

- Überschreiben wird nie: Verschieben/Umbenennen nutzt `renameat2(..., RENAME_NOREPLACE)`, neue Dateien `O_CREAT | O_EXCL | O_NOFOLLOW`.
- Gelöscht wird ausschließlich in den freedesktop-Papierkorb (`$XDG_DATA_HOME/Trash`, sonst `.Trash/$uid` mit Sticky-Bit oder `.Trash-$uid` am Einhängepunkt). Wo kein Papierkorb existiert oder ein anderes Gerät beteiligt wäre, bleibt die Datei liegen.
- Endgültig entfernt werden nur eigene Zwischendateien und nach einem Cross-Device-Move (auch zwischen Btrfs-Teilvolumes) die geprüften Originale (Umbenennen → Prüfen → `/proc/*/fd`-Schreibcheck → `unlinkat`, mit Crash-Recovery beim nächsten Start).
- Systemordner (`/`, `/usr`, `/etc`, `/boot`, `/dev`, `/proc`, `/sys`, `/run`, `/var`, `/opt`, `/root`, `/bin`, `/sbin`, `/lib`, `/lib64`, `/srv`, `/home`), Home, `~/.config`, `~/.local`, `~/.ssh`, `~/.gnupg`, Benutzerordner und Einhängepunkte sind geschützt. Bei Start als `root` (UID 0) bleiben Schreibzugriffe dauerhaft gesperrt.
- Einstellungen liegen in `$XDG_CONFIG_HOME/NeuroGrid` (Standard: `~/.config/NeuroGrid`) bzw. in `$NEUROGRID_DATA`. Keine Verbindung ins Internet.

### Vorschauen und externe Programme

PNG und JPG werden direkt dekodiert. Für weitere Bildformate, PDF, Ton und Film nutzt NeuroGrid installierte Systemprogramme ohne Shell und ohne Netzzugriff (`-protocol_whitelist file,pipe`):

- `ffmpeg` und `ffprobe` (Bilder, Ton, Film)
- `pdftoppm` aus `poppler` (erste Seite von PDF-Dokumenten)
- `xdg-open` (Öffnen im Standardprogramm)

Diese Programme werden nicht ins AppImage gepackt. Fehlen sie, erscheint ein Hinweis.

### Selbst bauen und packen

Benötigt Unity **6000.7.1f1** (`LinuxStandaloneSupport`):

```bash
./tools/build.sh
./tools/test.sh
./tools/pack.sh
```

Stand, Testzahlen und bekannte Einschränkungen stehen in [docs/LINUX_STAND.md](docs/LINUX_STAND.md).
