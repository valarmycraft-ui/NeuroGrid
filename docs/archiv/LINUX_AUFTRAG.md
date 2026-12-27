# Auftrag: NeuroGrid nativ auf Linux, als AppImage

Du portierst NeuroGrid von Windows auf Linux. Du arbeitest auf CachyOS (Arch-basiert) in einem Klon dieses Repos. Du arbeitest selbstständig bis zum Ende und fragst nur in den Fällen aus Abschnitt 3.

## 1. Ziel

`Release/NeuroGrid-x86_64.AppImage`: eine einzelne Datei, die auf einem aktuellen Linux-Desktop (x86_64, X11 oder Wayland) per Doppelklick startet. Der Dateimanager läuft **am Bildschirm mit Maus und Tastatur**. VR gehört nicht dazu.

Fertig bist du, wenn alle Punkte aus Abschnitt 9 belegt sind. „Sollte funktionieren“ zählt nicht.

## 2. Was gilt

1. Dieser Auftrag geht vor. `AGENTS.md`, `ROADMAP.md`, `DEVELOPMENT_STATUS.md` und `docs/BUILD_GUIDE.md` beschreiben einen **früheren, überholten** Entwicklungsweg: falsche Unity-Version, Freigaben je Phase, Sandbox-Profil. Ignoriere diese Vorgaben.
2. Verbindlich bleiben Bedienung, Aussehen und Sicherheit: `docs/SPATIAL_INTERACTION_SPEC.md`, `docs/CONCEPT.md`, `docs/DESIGN_GUIDELINES.md`, `docs/FILE_SAFETY.md` und der Abschnitt „So bleiben Dateien sicher“ im `README.md`. Wo dort „Windows“ steht, gilt sinngemäß die Linux-Entsprechung aus diesem Auftrag.
3. Unity-Version: genau die aus `ProjectSettings/ProjectVersion.txt` (6000.7.1f1, Changeset d6f3d73be958). Kein Upgrade, kein Wechsel der Render-Pipeline.
4. Code und Bezeichner Englisch, Dokumentation Deutsch, Oberfläche Deutsch und Englisch über `L.T("deutsch", "english")`. Halte dich an den Stil der umgebenden Dateien.

## 3. Selbstständigkeit

**Ohne Rückfrage erlaubt:** alles im Repo ändern, Unity im Batchmode starten, bauen, testen, das Programm starten, lokal committen, `appimagetool` und die AppImage-Laufzeit von ihren offiziellen GitHub-Releases laden, Dokumentation im Netz lesen.

**Nicht erlaubt:**

- `git push`, Änderungen an anderen Branches, Umschreiben fremder Commits
- `sudo` oder Paketinstallation. Fehlt ein Paket, sammle alle fehlenden und nenne dem Nutzer **einen** Befehl.
- echte Dateien des Nutzers lesen, ändern oder löschen, seinen echten Papierkorb oder seine echten NeuroGrid-Einstellungen anfassen
- Tests löschen, abschwächen oder überspringen, damit sie grün werden
- Fremdes Material mit ungeklärter Lizenz ins Repo legen, insbesondere Microsoft-Schriften

**Frag nur, wenn** (a) Unity nicht angemeldet ist oder keine Lizenz hat, (b) ein Systempaket fehlt oder (c) es ohne eine Entscheidung mit Folgen für die Daten des Nutzers nicht weitergeht. Arbeite währenddessen an allem weiter, was davon nicht abhängt. In allen anderen Fällen entscheidest du selbst und hältst die Entscheidung fest.

**Gedächtnis:** Führe `docs/LINUX_STAND.md` mit aktueller Stufe, Entscheidungen samt Grund, offenen Punkten und den letzten Testzahlen. Aktualisiere sie bei jedem Commit. Lies nach jeder Unterbrechung oder Kontextkürzung zuerst diesen Auftrag und dann diese Datei.

**Ehrlichkeit:** Behaupte nur, was du in dieser Umgebung ausgeführt und gesehen hast. Nenne zu jeder Aussage „geht“ den Befehl und das Ergebnis. Was nicht geprüft ist, heißt „nicht geprüft“. Kommst du nach drei ernsthaften, verschiedenen Versuchen nicht weiter, notiere den Befund, wähle die einfachste sichere Rückfalllösung und mach weiter.

## 4. Einrichtung

```bash
git fetch origin
git switch --no-track -c linux-port origin/Claude-hats-fertig-gemacht
grep 6000.7.1f1 ProjectSettings/ProjectVersion.txt && ls tools/build.ps1 docs/LINUX_AUFTRAG.md
UNITY="$HOME/Unity/Hub/Editor/6000.7.1f1/Editor/Unity"; ls -l "$UNITY"
```

- Der Hauptzweig `main` enthält ein **älteres, anderes** Programm. Ausgangspunkt ist immer `Claude-hats-fertig-gemacht`. Meldet die dritte Zeile etwas als fehlend, bist du auf dem falschen Stand.
- Liegt Unity woanders, suche die Datei. Bauskripte lesen den Pfad aus der Umgebungsvariable `UNITY`, wie es `tools/build.ps1` schon tut.
- Prüfe zuerst, ob der Editor im Batchmode startet, eine Lizenz findet und Linux-Player bauen kann (`Editor/Data/PlaybackEngines/LinuxStandaloneSupport`). Unity unterstützt offiziell nur Ubuntu. Startet er auf CachyOS nicht, prüfe mit `ldd` auf fehlende Bibliotheken. Bekannter Kandidat: `libxml2-legacy`.
- Das Projekt nutzt das **Mono**-Backend. Bleib dabei, IL2CPP ist nicht nötig.
- Es darf immer nur eine Unity-Instanz das Projekt offen haben. Lange Läufe im Hintergrund, Ausgabe in `Logs/`.
- Ersetze im ersten Commit `AGENTS.md` durch einen kurzen Verweis auf diesen Auftrag und `docs/LINUX_STAND.md`.

## 5. Ausgangslage im Code

Rund 30.000 Zeilen C#, eigene Shader, Built-in Render Pipeline. `Core` ist frei von Unity (`noEngineReferences`), `App` ist die Oberfläche.

| Stelle | Heute | Unter Linux |
| --- | --- | --- |
| `Core/Win32.Read.cs`, `Win32.Write.cs`, `Win32.Shell.cs` | gesamte Windows-Schicht | eigene Linux-Schicht, siehe Abschnitt 6 |
| `Core/Paths.cs` | `C:\`, `\\server\share`, Vergleich ohne Groß/Klein | `/`, Vergleich mit Groß/Klein |
| `Core/Disk.cs`, `FolderReader.cs` | `FindFirstFileEx`, Laufwerksbuchstaben | Verzeichnis lesen, Einhängepunkte |
| `Core/FolderWatch.cs` | `ReadDirectoryChangesW` | inotify |
| `Core/RecycleBin.cs` (`IBin`) | Windows-Papierkorb | freedesktop-Papierkorb |
| `Core/Guard.cs` | schützt Windows- und Benutzerordner | schützt Linux-Systemordner und Home |
| `Core/DiskThreads.cs` | bricht hängende Zugriffe ab | Hintergrund-Threads, die das Beenden nicht aufhalten |
| `Core/JobLeftovers.cs` | benannte Mutexe, `FileShare` | Sperrdateien mit `flock`, auch für die Notizdateien |
| `Core/Transfer.cs`, `Conflicts.cs`, `Jobs.cs`, `JobMarks.cs`, `Archives.cs`, `Store.cs`, `Fail.cs`, `Previews.cs` | rufen `Win32` auf, setzen Pfade selbst mit `\` zusammen | gemeinsame Logik behalten, Aufrufe umleiten, Trennzeichen über `Paths` |
| `App/OnlyOne.cs`, `Main.cs`, `HubPlaces.cs`, `InspectDecoder.cs`, `Xr.cs` | direkte Windows-Aufrufe | siehe Abschnitt 6 |
| `App/Atlas.cs`, `Boot.cs`, `Flow.cs`, `Hub.cs`, `HubDesk.cs`, `Look.cs`, `Scan.cs`, `Transfers.cs` | Backslash oder Laufwerksbuchstabe im Code | über `Paths` lösen |
| `App/Look.cs` | lädt Bahnschrift und Segoe UI | freie Schrift, siehe Abschnitt 6 |
| `Editor/AppBuild.cs`, `tools/*.ps1` | baut für Windows, D3D11 | zusätzlich Linux-Ziel und Shell-Skripte |

Der Backslash steckt auch in `Core` in der Logik, etwa in `Transfer.cs`, `Archives.cs`, `Guard.cs`, `Selection.cs` und `Kinds.cs`. Suche ihn überall, statt dich auf diese Tabelle zu verlassen.

Tests: 315 im EditMode, unter Windows 313 bestanden und 2 übersprungen. Viele benutzen selbst Windows-Pfade und `kernel32` (`Tests/Core/TestFolder.cs`).

`App/Simulation.cs` steuert das Programm nach Skript, macht Bilder (`shot`) und schreibt seinen Zustand (`state`). Das ist dein wichtigstes Werkzeug, um die Oberfläche selbst zu prüfen. Der Kommentar am Anfang der Datei erklärt die Befehle. Zu beachten:

- Starte **jede** Simulation mit `--desktop` und `-logFile <Pfad>`. Ohne `--desktop` spielt sie VR-Hände, und du prüfst die falsche Betriebsart.
- `shot` zeichnet in ein eigenes Bild und zeigt nicht das echte Fenster. Fotografiere das Fenster je Grafikschnittstelle mindestens einmal mit einem Bildschirmfoto-Programm.
- Die Simulation schaltet echte Maus und Tastatur ab. Konntest du sie nicht selbst bedienen, stehen sie im Bericht unter „nicht geprüft“.

## 6. Technische Entscheidungen

Diese Punkte sind entschieden. Weiche nur ab, wenn sie sich nachweislich nicht umsetzen lassen, und begründe das in `docs/LINUX_STAND.md`.

### Aufbau

- **Windows bleibt heil.** Trenne mit `#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN` und dem Linux-Gegenstück oder mit einer schmalen Schnittstelle. Verhalten und Code des Windows-Zweigs ändern sich nicht. Du kannst Windows hier nicht testen, schreib das so in den Bericht.
- Eine eigene Schicht `Core/Linux.*.cs` mit P/Invoke auf `libc.so.6` und `SetLastError = true`. **Keine eigene native Bibliothek**, das hält das AppImage unabhängig von der glibc deines Rechners.
- Für Dateiinfos `statx` verwenden: Seine Struktur ist festgelegt. Die Struktur von `stat` nicht nachbauen. Fehlercodes (`ENOENT`, `EACCES`, `EEXIST`, `EXDEV`, `ENOSPC`, `EROFS`, `ENAMETOOLONG`, `ESTALE` …) auf die vorhandenen `Trouble`-Arten abbilden.

### Pfade und Namen

- Intern echte Linux-Pfade. Kein nachgemachtes `C:\`.
- Verboten in Namen sind nur `/` und das Nullzeichen, dazu `.` und `..`. Backslash, Doppelpunkt und Zeilenumbruch sind **gültige** Zeichen und dürfen nie umgedeutet werden.
- `Bild.jpg` und `bild.jpg` sind zwei Dateien. Auf FAT, exFAT und manchen Netzlaufwerken sind sie dieselbe. Ob ein Name frei ist, entscheidet deshalb immer das Dateisystem beim Anlegen, nie ein Textvergleich.
- Namen sind Bytes und nicht immer gültiges UTF-8. Lässt sich ein Name nicht verlustfrei hin- und zurückwandeln, zeige den Eintrag an, aber sperre jede Änderung daran.
- Sortierung wie heute: Zahlen nach Wert, ä neben a, nie 0 für verschiedene Namen.
- Diese Windows-Grenzen entfallen unter Linux: 260 Zeichen Pfadlänge, Punkt oder Leerzeichen am Ende, reservierte Namen wie `aux`, Papierkorb nur auf festen Laufwerken (`Guard.Trashable`, `Names`, `RecycleBin.IsOdd`, `RecycleBin.Capacity`). Dafür darf ein Name höchstens 255 **Bytes** lang sein.
- ZIP: Ein Backslash im Namen wird beim Packen nie zu `/`. Für alte ZIP-Namen eine eigene Tabelle für Codepage 850 mitliefern und **im fertigen Programm** testen, denn die Zeichensätze des Editors fehlen dort womöglich.
- Versteckt ist, was mit einem Punkt beginnt.

### Tore im Matrix Hub

- Quelle ist `/proc/self/mountinfo`. Zeige `/` und echte Datenträger, zum Beispiel unter `/run/media`, `/media` und `/mnt`, sowie eingehängte Netzwerkordner. Pseudo-Dateisysteme (proc, sysfs, tmpfs, overlay, squashfs, fuse.portal …) nicht.
- `Paths.RootOf` liefert das tiefste angezeigte Tor, unter dem ein Pfad liegt. Es arbeitet mit einer zwischengespeicherten Einhängetabelle und greift nie auf den Datenträger zu. `IsRoot` gilt für jedes Tor, von dort führt „hoch“ in den Hub. Daran hängen auch die Warteschlangen je Laufwerk in `Disk`, `FolderWatch`, `Sizes` und `Previews`. Lieferte es immer `/`, würde ein hängender Netzwerkordner alles blockieren. Für `rename` und Papierkorb zählt dagegen der echte Einhängepunkt.
- **Btrfs:** CachyOS legt meist mehrere Teilvolumes eines Datenträgers an (`/`, `/home`, `/var/log` …). Zeige denselben Datenträger nur einmal. Zwischen Teilvolumes schlägt `rename` trotzdem mit `EXDEV` fehl. Das muss in den sicheren Weg „kopieren, prüfen, dann Original entfernen“ münden.
- Suche und Größenmessung überspringen Pseudo-Dateisysteme und andere Tore, nehmen aber Btrfs-Teilvolumes desselben Datenträgers mit. Eine Suche ab `/` darf nie durch `/proc` oder `/sys` laufen.
- Ein Datenträger, der hängt oder abgezogen wird, darf die Oberfläche nie anhalten.
- Eingabe von Netzwerkordnern (`\\server\…`) unter Linux ausblenden.
- Benutzerordner (Schreibtisch, Dokumente, Downloads …) aus `~/.config/user-dirs.dirs`. OneDrive entfällt.

### Schreiben, der gefährliche Teil

- **Nie überschreiben.** Verschieben und Umbenennen nur mit `renameat2(…, RENAME_NOREPLACE)`. Meldet das Dateisystem, dass es das nicht kann, dann bei Dateien `link` und danach `unlink`. Bei Ordnern das Ziel mit `mkdir` neu anlegen (`EEXIST` heißt belegt) und dann mit `rename` ersetzen: Das gelingt nur, solange es leer ist. Schlägt es fehl, den eigenen leeren Ordner mit `rmdir` entfernen. Geht auch das nicht, mit klarer Meldung ablehnen. Niemals „erst prüfen, dann `rename`“.
- Neue Dateien nur mit `O_CREAT | O_EXCL | O_NOFOLLOW`.
- Verknüpfungen (Symlinks) nie folgen, wenn etwas geändert oder gelöscht wird. Beim rekursiven Arbeiten mit `openat`, `statx` (mit Verzeichnis-Deskriptor und `AT_SYMLINK_NOFOLLOW`) und `unlinkat` relativ zu offenen Verzeichnissen arbeiten. Relative Verknüpfungen behalten beim Kopieren ihren Text.
- **Einhängepunkte:** Kopieren, Verschieben, Löschen und ZIP überschreiten keinen. Ein Ordner, der irgendwo darunter einen Einhängepunkt enthält, lässt sich nicht verschieben, umbenennen oder löschen, sonst wandert ein ganzer Datenträger mit in den Papierkorb. Prüfe das jedes Mal frisch mit `mountinfo`.
- Kopieren: Rechte, Zeiten und erweiterte Attribute erhalten, `FICLONE` oder `copy_file_range` nutzen, wo möglich, danach `fsync` auf Datei und Ordner. Pipes, Sockets und Gerätedateien nie öffnen, sondern als nicht kopierbar melden. Lücken in großen Dateien nicht aufblähen.
- Endgültig entfernt werden nur eigene Zwischendateien und, beim Verschieben über Datenträgergrenzen, geprüfte Originale. `Win32.Delete(path, still)` hält die Datei dabei fest. Linux kann das nicht. Benenne sie deshalb erst auf einen eigenen eindeutigen Namen um, vergleiche dort Gerät, Inode, Größe, `mtime` und `ctime`, und entferne sie nur, wenn alles passt. Das Umbenennen ändert selbst die `ctime`, berücksichtige das. Passt etwas nicht, benenne ohne Überschreiben zurück. Dabei gilt:
  - Die `still`-Prüfungen in `Transfer.cs` (`RemoveOriginals`, `RemoveCopy`) lesen den **alten Pfad** noch einmal. Gib ihnen den Zwischennamen. Sonst melden sie `NotFound`, das gilt dort als „schon weg“, und das Original bliebe unter einem fremden Namen zurück, während der Auftrag Erfolg meldet.
  - Weil das Umbenennen die `ctime` ändert, lies sie direkt davor und entscheide `IsUntouched` mit diesem Wert.
  - Bei jeder Ausnahme und jedem Abbruch zurückbenennen.
  - Der Zwischenname sieht anders aus als der von unfertigen Kopien und wird vorher auf dem Datenträger notiert. Nach einem Absturz benennt der nächste Start ihn ohne Überschreiben zurück.
  - Hat ein anderer Prozess die Datei zum Schreiben offen (`/proc/*/fd`, soweit lesbar), bleibt sie liegen.
  - Leere Ordner direkt mit `unlinkat(…, AT_REMOVEDIR)` entfernen, das kann nichts mitreißen.
- Zur Identität einer Datei gehören Gerät, Inode und, wenn vorhanden, die Erstellungszeit, denn Inodes werden wiederverwendet.
- `NotesChanges` in `Transfer.cs` gilt unter Linux für ext4, btrfs, xfs, f2fs und tmpfs.
- **FAT, exFAT und FUSE:** Kann das Ziel Rechte, Besitzer oder ACLs nicht speichern, ist das kein Fehler. Gehen andere erweiterte Attribute verloren, gilt die vorhandene Regel für Zusatzdaten, ausgenommen `user.xdg.origin.url` und `user.xdg.referrer.url`. Inodes können dort wechseln: Behandle sie als unbekannt (`FileId.Known` ist falsch), dann entscheiden Pfad und Inhalt.
- **Zwei Programme gleichzeitig:** `FileShare` wirkt unter Mono nicht zwischen Prozessen. `JobLeftovers` erkennt lebende Programme deshalb nur über `flock`. Ordnernamen in den Notizen maskieren, weil sie Zeilenumbrüche enthalten können. Mit zwei echten Prozessen testen.
- `Guard`: `/`, `/usr`, `/etc`, `/boot`, `/efi`, `/dev`, `/proc`, `/sys`, `/run`, `/var`, `/opt`, `/root`, `/home`, das Home selbst, `~/.config`, `~/.local`, `~/.ssh`, `~/.gnupg`, die Benutzerordner und alle Einhängepunkte lassen sich nicht umbenennen, verschieben oder löschen. Unter `/run/media/<nutzer>/<datenträger>` ist Arbeiten erlaubt. Wird das Programm als root gestartet, bleibt Schreiben gesperrt.

### Papierkorb

- Nach der [freedesktop-Spezifikation 1.0](https://specifications.freedesktop.org/trash/1.0). Lies sie, bevor du anfängst. Papierkorb im Home für Dateien auf demselben Gerät, sonst `.Trash/$uid` (nur wenn echter Ordner mit Sticky-Bit) oder `.Trash-$uid` am Einhängepunkt.
- Zuerst die `.trashinfo` mit `O_EXCL` anlegen, dann mit `RENAME_NOREPLACE` verschieben. Schlägt das fehl, die eigene `.trashinfo` wieder entfernen.
- Geht es nicht ohne Kopieren oder gibt es keinen Papierkorb, bleibt die Datei liegen und der Nutzer erfährt es. Nie endgültig löschen.
- Wiederherstellen und Rückgängig erkennen einen inzwischen belegten Platz. Dolphin und Nautilus müssen den Inhalt lesen und wiederherstellen können.

### System

- **Öffnen:** `xdg-open` ohne Shell, der Pfad als eigenes Argument. Die Rückfrage vor riskanten Dateien (`Previews.IsRisky`) gilt für Dateien mit Ausführungsrecht, `.desktop`, `.sh`, `.run`, `.AppImage`, `.jar` und Ähnliches. Auf FAT, exFAT und NTFS hat oft jede Datei das Ausführungsrecht, dort entscheiden Endung, ELF-Kopf oder `#!`. Kindprozesse bekommen eine saubere Umgebung ohne die Variablen des AppImage.
- **Zweiter Start:** `flock` auf eine Datei in `$XDG_RUNTIME_DIR` und ein Unix-Socket, über den das offene Fenster Bescheid bekommt. Wayland erlaubt es nicht immer, ein Fenster nach vorn zu holen. Dann genügt ein Hinweis im offenen Programm.
- **Einstellungen:** `$XDG_CONFIG_HOME/NeuroGrid`, sonst `~/.config/NeuroGrid`. `NEUROGRID_DATA` gilt weiter.
- **VR:** Unitys OpenXR-Plugin hat für Linux keine native Bibliothek. Unter Linux wird kein Loader zugewiesen, keiner gestartet und keine Brille gesucht. Knöpfe und Texte zu VR entfallen. Das betrifft `Xr.cs`, `Sight.cs`, `Hand.cs` und `AppBuild.cs`. Die Pakete bleiben für Windows im Projekt. **Achtung:** Unity speichert die Loader-Zuweisung für Windows und Linux gemeinsam (`Standalone`), und mit ihr bricht der Linux-Bau voraussichtlich ab. Nimm den Loader nur während des Linux-Baus heraus und stelle ihn danach wieder her, auch nach einem Fehler. `Assets/XR` und die Windows-Werte in `ProjectSettings` bleiben im Commit unverändert.
- **Vorschau:** PNG und JPG direkt. Für andere Bilder, PDF, Ton und Film die installierten Programme `ffmpeg`, `ffprobe` und `pdftoppm` als Kindprozess nutzen, mit Zeitlimit, ohne Shell und ohne Netzzugriff (`-nostdin -protocol_whitelist file,pipe`). Fehlen sie, zeigt die Vorschau einen verständlichen Hinweis. Sie werden **nicht** ins AppImage gepackt. Unitys `VideoPlayer` kann unter Linux kein H.264. Filme kommen deshalb als Rohbilder über eine Pipe in eine Textur, höchstens 1280 Pixel breit. Klappt das nicht flüssig, zeige ein Standbild mit „Im Programm öffnen“.
- **Schrift:** Bahnschrift und Segoe UI gibt es nicht. Die mitgelieferte Liberation Sans ist der Rückfall. Suche zuerst nach passenden installierten Schriften, zum Beispiel Noto Sans. Umlaute, „…“, „–“ und die vorhandenen Symbole müssen erscheinen, und Texte dürfen nicht aus den Tafeln laufen.
- **Grafik:** Vulkan zuerst, OpenGL Core als Rückfall. Achte auf vertauschte Bildrichtung, Tiefenpuffer und `StructuredBuffer` in den Vertex-Shadern. Kein Magenta, keine fehlenden Kisten.
- **Texte:** „In Windows öffnen“, „Windows-Papierkorb“ und Ähnliches passend umformulieren, nur unter Linux.

## 7. Schutz beim Testen

- Alle Dateitests laufen in eigenen Ordnern mit eindeutigem Namen, zum Beispiel `~/.cache/neurogrid-test-<zufall>`. Entferne nur Ordner, die du selbst angelegt hast, und nie über Verknüpfungen hinweg.
- Testordner liegen **nicht** unter `/tmp`. `TestFolder.cs` und `StoreTests.cs` nehmen heute den temporären Ordner des Systems, lege den Ort dort selbst fest. Grund: Löschen in `/tmp` legt nach der Spezifikation einen Papierkorb in `/tmp` an, also außerhalb des Testordners.
- Setze bei **jedem** Programm- und Testlauf `XDG_DATA_HOME`, `XDG_CONFIG_HOME`, `NEUROGRID_DATA` und `NEUROGRID_OPEN` auf Pfade in diesem Testordner. So bleiben Papierkorb und Einstellungen des Nutzers unberührt, und nichts wird wirklich geöffnet. Achtung: Unity legt seine Lizenz unter `~/.config/unity3d` und `~/.local/share/unity3d` ab. Setze die Variablen für den Editor deshalb erst im Test selbst und nicht für den ganzen Prozess.
- Zwei echte Geräte bekommst du ohne root: `/tmp` ist unter CachyOS meist ein tmpfs und damit ein anderes Gerät als dein Home. Prüfe das mit `stat -c %d`. Gleiches gilt für `/dev/shm`. Lege dort für diese Fälle einen eigenen, eindeutig benannten Ordner an. Den Papierkorb eines zweiten Geräts testest du nur mit einem eingespeisten Stammordner innerhalb deines Testordners.
- Bis Stufe 4 bestanden ist, lehnt die Linux-Schicht jeden Schreibzugriff mit einer klaren Meldung ab. Ausgenommen sind die eigenen Einstellungen und ein interner Schalter, den nur Tests setzen und der nur Pfade innerhalb des Testordners freigibt.

## 8. Stufen

Arbeite sie der Reihe nach ab. Nach jeder Stufe: Tests laufen lassen, `docs/LINUX_STAND.md` aktualisieren, committen. Danach ohne Rückfrage weiter.

1. **Übersetzen.** `tools/build.sh` und `tools/test.sh` als Gegenstück zu `tools/build.ps1`. Das Projekt übersetzt fehlerfrei für `StandaloneLinux64`, das Programm startet, zeigt den Hub und beendet sich sauber. *Beleg:* Bildschirmfoto über die Simulation, `Player.log` ohne Ausnahmen.
2. **Lesen.** Pfade, Tore, Ordner, Suche, Größen, Live-Aktualisierung. *Beleg:* Lese-Tests grün, dazu ein Ordner mit 10.000 Dateien, gesperrte Ordner, Verknüpfungsschleifen, Namen mit Backslash, Zeilenumbruch und ungültigem UTF-8.
3. **Oberfläche und Vorschau.** Schrift, Shader, Texte, Bilder, PDF, Ton, Film, Öffnen. *Beleg:* Bilder von Hub, Raum, Miniatur, Regalen, Aktionsrad, Menü, DataBag, DataFlow, Atlas, DataScan, Einstellungen und Einführung. **Sieh dir jedes Bild selbst an** und vergleiche mit `docs/design-reference.png`.
4. **Schreiben, erst nur im Test.** Umbenennen, Kopieren, Verschieben, Papierkorb, ZIP, Rückgängig. *Beleg:* alle Schreibtests grün, dazu die Fälle unten. Erst danach die Sperre aus Abschnitt 7 aufheben.
5. **AppImage.** `tools/pack.sh` erzeugt es aus dem gebauten Programm.
6. **Abschluss.** Selbstprüfung nach Abschnitt 9, README um einen Linux-Teil ergänzen, Bericht.

**Pflichtfälle für Stufe 4**, jeweils als automatischer Test:

- Ziel entsteht genau zwischen Prüfung und Ausführung: nichts wird überschrieben.
- Verschieben zwischen zwei Geräten, während sich das Original ändert: Das Original bleibt.
- Abbruch und voller Datenträger mitten in der Kopie: Original heil, keine Reste.
- Eine Verknüpfung wird gelöscht oder verschoben: Ihr Ziel bleibt unberührt.
- Ein Ordner wird während des Löschens durch eine Verknüpfung ersetzt: Außerhalb passiert nichts.
- `A.txt` und `a.txt` im selben Ordner, beide kopieren, eine löschen, rückgängig.
- Ordner in sich selbst, auch auf dem Umweg über eine Verknüpfung: abgelehnt.
- Löschen ohne möglichen Papierkorb: Datei bleibt liegen.
- Ordner mit einem Einhängepunkt darin (eingespeiste Einhängetabelle): Verschieben und Löschen abgelehnt.
- `SIGKILL` zwischen Umbenennen und Entfernen eines Originals: Der nächste Start stellt den alten Namen wieder her.
- Umbenennen und Kopieren von Ordnern, wenn `RENAME_NOREPLACE` nicht unterstützt wird (Fehler eingespeist).
- Programm wird während einer Kopie mit `SIGKILL` beendet: Der nächste Start erkennt die Reste, das Original ist heil.

**Tests anpassen:** Ein Test, der nur Windows betrifft (kurze Namen, `Zone.Identifier`, Verwaltungsfreigaben …), wird mit `#if` auf Windows beschränkt und in `docs/LINUX_STAND.md` mit Grund aufgelistet. Gibt es ein Linux-Gegenstück, schreibst du es. Alle anderen Tests laufen auch unter Linux mit derselben Aussage.

**AppImage:**

- AppDir mit `AppRun`, `neurogrid.desktop` (`Categories=System;FileManager;`, `Terminal=false`), Symbol aus `Assets/NeuroGrid/App/AppIcon.png`, `.DirIcon`, dem Unity-Programm und einer Lizenzdatei. `tools/pack.ps1` zeigt, welche Lizenzen hineingehören.
- Aktuelles `appimagetool` mit der **statischen** Laufzeit aus `AppImage/type2-runtime`, damit kein `libfuse2` nötig ist. Version und Prüfsumme im Skript festschreiben.
- glibc, Grafiktreiber, Vulkan- und OpenGL-Bibliotheken nicht einpacken.
- Das AppImage ist schreibgeschützt eingehängt: Das Programm schreibt nie neben sich. Relative Pfade in Argumenten beziehen sich auf `$OWD`. Ein Ordner als Argument öffnet diesen Ordner.
- Das Programm meldet sich nicht im System als Standard-Dateimanager an.

## 9. Fertig heißt

Prüfe jeden Punkt am Ende noch einmal neu, aus einem frischen lokalen Klon des Branches in einem eigenen Ordner. Trage Befehl und Ergebnis in `docs/LINUX_STAND.md` ein.

- [ ] `tools/build.sh`, `tools/test.sh` und `tools/pack.sh` laufen im frischen Klon ohne Handarbeit durch.
- [ ] Alle Tests grün. Jeder übersprungene ist mit Grund aufgelistet.
- [ ] Alle Pflichtfälle aus Stufe 4 sind eigene Tests und bestehen.
- [ ] Das AppImage startet normal und mit `--appimage-extract-and-run`, auch aus einem Pfad mit Leerzeichen und Umlaut.
- [ ] Mit dem **fertigen AppImage** über `NEUROGRID_SCRIPT` durchgespielt: (mit `--desktop`) Hub → Ordner betreten → Vorschau → Suche → kopieren → umbenennen → löschen → rückgängig. Danach stimmt der Testordner Datei für Datei mit der Erwartung überein.
- [ ] Zehn Minuten Betrieb ohne Ausnahme im `Player.log` und ohne ständig wachsenden Speicher. Bildrate notiert.
- [ ] Keine Verbindung ins Internet.
- [ ] `git diff` gegen den Ausgangspunkt gelesen: Windows-Verhalten unverändert, keine persönlichen Pfade, keine Build-Ergebnisse, keine Reste.
- [ ] Der gesamte Schreib-, Lösch- und Papierkorb-Code wurde nach Abschluss noch einmal mit der Frage gelesen: „Wie verliere ich hier Daten?“ Falls du Unteragenten starten kannst, lass das einen unabhängigen tun. Funde behoben oder aufgeführt.

**Abschlussbericht** an den Nutzer, auf Deutsch und kurz: wo das AppImage liegt, wie man es startet, was geprüft ist, was **nicht** geprüft ist (mindestens: Windows-Fassung, andere Distributionen und Grafikkarten, VR), bekannte Einschränkungen und was er zuerst selbst ausprobieren soll, und zwar mit unwichtigen Dateien.

Fang jetzt mit Abschnitt 4 an.
