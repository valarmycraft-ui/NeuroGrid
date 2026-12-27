# Testplan

## Phase 0A · Bestands- und Dokumentationsprüfung

- Projektversion und Revision aus `ProjectSettings/ProjectVersion.txt`, Paketversionen aus Manifest und Lockdatei sowie die aktivierte Build-Szene prüfen.
- Die 13 angeforderten Dateien und ihre internen Verweise prüfen. Den Hash der vorhandenen visuellen Referenz vor und nach der Bearbeitung vergleichen.
- Mit Git prüfen, dass Quell- und Projektdateien einschließlich `.meta`, Lockdatei und Designreferenz aufgenommen werden können und generierte Ordner sowie IDE-Projektdateien ausgenommen sind. Commit und Branch anhand von Git-Referenzen verifizieren oder die Blockade protokollieren.
- In der Entwicklungsumgebung mit MXC-Profil `neurogrid` lokale Git-Zugriffe und die Unity-CLI-Verbindung prüfen. Für diese Dokumentationsphase sind Build-, EditMode-, PlayMode- und Headset-Tests nicht vorgesehen.

## Phase 0B · Unity-Grundkonfiguration und Provider-Vertrag

`SimulatedFileSystemProviderTests` enthält 18 EditMode-Testfälle. Sie prüfen Hostliste und Wurzeln, direkte Verzeichnisinhalte, vier verschachtelte Ebenen, Elternabfragen, leere Verzeichnisse, Eintragsarten, doppelte Dateinamen, Unicode und optionale Metadaten. Fehlerfälle prüfen, wie der Provider ungültige oder fremde Referenzen, verweigerten Zugriff, einen Offline-Host und einen bereits abgebrochenen Token behandelt. Die Fixture liegt vollständig im Arbeitsspeicher.

### Abnahme im laufenden Unity-Editor

Die automatisierten Aufrufe und Protokollpfade stehen im [Build-Leitfaden](archiv/BUILD_GUIDE.md). Der archivierte [Phase-0B-Bericht](test-results/phase-0b-editmode.xml) enthält 18 bestandene Tests. Im Rahmen von 0C zusätzlich die CLI-Verbindung, die erfolgreiche Kompilierung und die Live-Einstellungen für Windows x86-64, PC-URP, Produktname, Produktversion und SampleScene prüfen. Die folgenden Schritte sind die manuelle Alternative.

1. Im bereits geöffneten Projekt `C:\Unity\NeuroGrid` die Editorversion 6000.0.62f1 prüfen. Falls Änderungen noch nicht sichtbar sind, `Assets > Refresh` wählen. Den Import und die Skriptkompilierung abwarten und die Console auf Compiler- und Assembly-Fehler prüfen.
2. Unter `File > Build Profiles` das Windows-Profil und die x86-64-Architektur kontrollieren. In der Build-Szenenliste muss `Assets/Scenes/SampleScene.unity` aktiviert sein. Unter `Edit > Project Settings > Player` den Produktnamen `NeuroGrid` und die Version `0.0.1` kontrollieren. Für diese Prüfung genügt die Konfigurationsansicht.
3. `Window > General > Test Runner` öffnen und den Reiter `EditMode` wählen. Die Gruppe `NeuroGrid.Tests.EditMode` auswählen und `Run Selected` anklicken. Der erwartete Umfang sind 18 Tests in `SimulatedFileSystemProviderTests`.
4. Editorversion, Zielprofil, Ergebnis der Kompilierung sowie Anzahl bestandener, fehlgeschlagener und übersprungener Tests festhalten. Bei Fehlern Testname und erste zugehörige Konsolenmeldung protokollieren.

## Phase 1A · OpenXR und SteamVR

- Im Unity-Editor die Standalone-Project-Validation auswerten und Buildziel, Grafik-API, Stereo-Modus und einzigen aktiven Loader prüfen.
- Die gespeicherte `XRTestScene` auf genau eine aktive Kamera, einen unskalierten XR Origin, Floor-Tracking, HMD-Bindings und abgeschaltetes Post-Processing prüfen.
- Die 18 bestehenden EditMode-Tests ausführen. Den Windows-x86-64-Player der Vorabversion bauen, OpenXR-Laufzeitdateien und Einstiegsszene prüfen und Warnungen mit 0.0.1 vergleichen.
- Die physische Quest-3-Abnahme umfasst SteamVR-Verbindung, Stereo in beiden Augen, Kopfrotation und Positionsverfolgung, Bodenhöhe und Maßstab, ruhige Kamera und reguläres Beenden. Bildrate, Framezeiten und Reprojektion auf Referenzhardware erfassen. Die Schritte stehen in der [PCVR-Einrichtung](PCVR_SETUP.md).

## Phase 1B · Quest-Controller und Cyberhandschuhe

- Die Standalone-Validation im laufenden Editor auswerten. Beide OpenXR-Profile, separate Maps und unskalierte Controller-Anker unter dem Floor-Offset der XR-Testszene prüfen.
- Den bestehenden EditMode-Lauf um synthetische Geräte für beide Profil-Layouts ergänzen. Mapping von Trigger, Grip, Stick, Klick und Tasten, Handunabhängigkeit, Option für das linke Menü, gültige lokale Pose, Trackingverlust und Wiederverbindung prüfen.
- Analoge Fingerposen, unabhängige Animation und Grip-Ausrichtung der Prefabs ohne Hardware prüfen. Eine Vorschau mit unterschiedlichen Eingaben für beide Hände rendern. Die Diagnose ohne Gerät auf Ein- und Ausblenden sowie lesbare Statuswerte prüfen.
- Den x86-64-Player `0.1.0-alpha.2` mit der bestehenden Build-Automatisierung bauen. Artefaktgrößen, XR-Plugins, Startszene, Build-Warnungen und horizontalen Desktop-Start ohne sichtbare Hände prüfen.
- Die physische Abnahme mit Quest 3 und SteamVR gemäß [Controller-Checkliste](CONTROLLER_INPUT.md#physische-abnahme) durchführen. Das lokale Controller-Layout, die Menüverfügbarkeit, die Modellpassung und SteamVR-Framezeiten protokollieren.

## Geplante Implementierungsprüfungen

| Umgebung | Szenario | Erwartung |
| --- | --- | --- |
| EditMode | Simulierte Hosts, leeres und gefülltes Verzeichnis, fehlender Eintrag, verweigerter Zugriff, Abbruch | Einheitliche Ergebnisse, fehlerhafte Abfragen ändern den aktiven Standort nicht. |
| EditMode | Verzögerte und überholte Navigationsanfragen, Hostwechsel und Zurück | Nur das zuletzt gültige und bereitgestellte Ziel wird übernommen. Die Rückkehrhistorie enthält bestätigte Standorte. |
| EditMode | DataBag einsammeln, Quelle danach entfernen, Ziel ändern oder Konflikt erzeugen | Einsammeln ruft keine Operation auf. Ablegen prüft den Zustand erneut und führt nur gültige Aufträge aus. |
| EditMode | DataFlow mit bekannter oder unbekannter Gesamtgröße, Abbruch, Fehler und Teilergebnis | Prozentwert nur bei messbarem Verhältnis. Abschluss folgt dem bestätigten Ergebnis. |
| PlayMode | Greifen, Portalwechsel, Rückkehr, Fehler und Abbruch | Ansichten zeigen den aktiven Raum und nehmen Eingaben während der Vorbereitung an. Unity-Objekte werden auf dem Main-Thread aktualisiert. |
| Windows-Integration | Kopieren und Verschieben in eigener Testwurzel, gleiches Ziel, Ziel im Quellbaum, Konflikt, gesperrte Elemente, Reparse Points, Abbruch und Fehler beim Bereinigen | Schutzregeln greifen. Teilergebnisse stimmen mit dem Zustand von Quelle, Ziel und temporären Daten überein. |
| PCVR | Windows-Build mit SteamVR und Meta Quest 3, Eingabe, Komfortmodi, Lesbarkeit und dichte Räume | Szenarien aus [VR_COMFORT.md](VR_COMFORT.md) sind ausführbar. Messwerte und Auffälligkeiten werden je Testaufbau festgehalten. |

Simulationsprüfungen verwenden reproduzierbare Verzeichnisbäume und kontrollierte Verzögerungen. Windows-Tests nutzen gesonderte Fixtures und räumen nur ihre eigenen Daten auf. Simulierte Fehler ergänzen reproduzierbare reale Fehlerfälle. PlayMode- und PCVR-Prüfungen ergänzen die fachlichen Tests um Eingabefluss, visuelle Rückmeldung und Geräteverhalten.

Sobald Testassemblies vorhanden sind, Tests über den Unity Test Runner oder die bestätigte CLI-Verbindung des laufenden Editors ausführen. Je Lauf Editorversion, Prüfmodus, Szenario, Ergebnis und bei Fehlern die Reproduktionsschritte festhalten.

## Ergänzende Release-Abnahmen

- 0B: Core und simulierter Provider ohne Unity-Engine-Abhängigkeit; EditMode-Vertragstests für Hostliste, verschachtelte und leere Verzeichnisse, ungültige Referenzen, Fehler und Abbruch. Keine echten Dateizugriffe. 0C: Testresultate und Windows-x86-64-Build dokumentieren; fehlende Nachweise offen ausweisen.
- 0.1–0.3: Quest-3-Eingaben, ein- und zweihändiges Greifen, Expand/Collapse inklusive Abbruch, alternative Navigation, Warp-Komfortstufen einschließlich deaktiviertem Effekt und stabile Kopfpose testen. Wiederkehrende Anordnung prüfen. Keine Schreibzugriffe.
- 0.4: Read-only-Navigation an lokalen Daten, große Ordner, externe Änderungen und Berechtigungsfehler; externes Öffnen nur explizit.
- 0.5–0.6: Testwurzeln für Datei-/Ordneroperationen, erneute Quellvalidierung, Konflikte, Teilfehler, Abbruch, Papierkorb, Wiederherstellen und unterstütztes Undo. Ohne Papierkorb keine stille dauerhafte Löschung. Prüfen, dass DataFlow bei unbekannter Größe nicht fiktive Prozentwerte meldet und Erfolg erst nach Bestätigung zeigt.
- 0.7–0.9: Suche/Filter/Sortierung, Vorschau, sichere Archive (inklusive Pfadausbruch), Netzwerk-Timeouts, Verbindungsabbrüche und Wiederverbindung, getrennte Transferzustände; UI bleibt reaktionsfähig.
- Beta/Release: Regressionen, Installer, Drittanbieter-Lizenzen, Produktname, deutsche/englische Lesbarkeit, VR-Tutorial und Komfortprüfung. Ziel 90 FPS bei 90 Hz auf RTX 3060 12 GB / Quest 3; Frametimes, Reprojektion und Renderauflösung dokumentieren. Physische Tests führt der Projektverantwortliche durch. Keine Freigabe ohne tatsächliche Nachweise bzw. ausdrücklich dokumentierte Entscheidung.
