# Entwicklungsstand

Stand 22. November 2026 · Phase 0C · Foundation-Abnahme abgeschlossen

## Projektbasis

- Projekt `C:\Unity\NeuroGrid` mit `Assets/`, `Packages/`, `ProjectSettings/` und `docs/`. Unity 6000.0.62f1, Revision `f99f05b3e950`.
- URP 17.0.4, Input System 1.14.2, Unity Test Framework 1.6.0 und Unity Pipeline 1.0.1 stimmen in Manifest und Lockdatei überein. In den Player Settings ist das Input System aktiv und der Produktname lautet `NeuroGrid`. `bundleVersion` wurde von 0.1.0 auf die Foundation-Zielversion 0.0.1 gesetzt.
- Der laufende Editor meldet das Windows-Plattformprofil mit `StandaloneWindows64` und Player-Subtarget, die Qualitätsstufe `PC`, `PC_RPAsset` und die aktivierte `Assets/Scenes/SampleScene.unity`. `PC_RPAsset` referenziert `PC_Renderer`. Die CLI meldet keine Compilerfehler. Das Projekt verwendet das eingebaute Plattformprofil ohne zusätzliches Profil-Asset.
- Die freigegebene [Designreferenz](docs/design-reference.png) blieb unverändert. Das Zielsystem ist Windows 11 x86-64 mit SteamVR und Meta Quest 3 im PCVR-Betrieb.
- Freeware ist bestätigt. Open-Source-Status und Lizenzbedingungen sind offen.

## Tickets und Freigaben

| Ticket | Stand | Nachweis / offen |
| --- | --- | --- |
| NG-001 | Abgeschlossen | Privates GitHub-Repository als `origin` eingerichtet. Die erste Synchronisierung von `main` und `develop` wurde per Remote-Referenzprüfung bestätigt. |
| NG-002 | Abgeschlossen | Windows x86-64, PC-URP, Produktname, Version 0.0.1, aktivierte SampleScene und erfolgreiche Skriptkompilierung im laufenden Editor geprüft. |
| NG-003 | Konzeption abgeschlossen | Architektur dokumentiert und geprüft. |
| NG-004 | Abgeschlossen | 18 von 18 EditMode-Tests im Unity-Editor bestanden. Der Provider arbeitet mit einer In-Memory-Fixture. |
| NG-005 | Abgeschlossen | Überarbeitetes Konzept und vollständige Roadmap in `9ac8eb4` übernommen. |
| NG-006 | Abgeschlossen | Editor- und Batch-Automatisierung erfolgreich. Windows-x86-64-Player verifiziert und SampleScene im Editor-Build manuell abgenommen. |

## Implementierung

Unter `Assets/NeuroGrid` liegen `NeuroGrid.Core`, `NeuroGrid.FileSystem.Simulated` und `NeuroGrid.Tests.EditMode` mit Unity-Metadateien. Der simulierte Provider referenziert Core. Die EditMode-Assembly referenziert beide sowie das Unity Test Framework und NUnit. Die [Architektur](docs/ARCHITECTURE.md) beschreibt Modelle, Schnittstelle und Ergebniszustände. Eine Präsentationsassembly wird angelegt, sobald Präsentationscode benötigt wird.

Die Simulation umfasst die lokalen Hosts C: und D:, ein erreichbares NAS und ein Offline-NAS. D: enthält den Pfad `D:\Projekte\NeuroGrid\Assets\Portale` mit vier Verzeichnisebenen unterhalb des Stamms, die beiden `Portal.png` in verschiedenen Ordnern, `Grüße_日本語.txt` mit null Byte sowie das leere Verzeichnis `Leer`. Das Systemlaufwerk enthält `Geschützt`, dessen direkte Abfragen `AccessDenied` liefern. Auf dem erreichbaren NAS liegt `Übersicht.pdf` mit unbekannter Größe und Änderungszeit. Alle Daten bleiben im Speicher.

## Entwicklungsumgebung und Git

- MXC ist aktiv. Das Berechtigungsprofil `neurogrid` ermöglicht lokale Git-Lese- und Schreibzugriffe aus Codex sowie die lokale Unity-CLI-Kommunikation. Staging, Commit und Branchoperationen sind bestätigt. Git benötigt hier keine `safe.directory`-Ausnahme.
- Die Unity-CLI **1.0.1** erreicht den laufenden Editor auf Port 7801. `unity status` kann beim Erfassen anderer lokaler Editorprozesse unvollständig sein. Aufrufe und Ausgabeorte stehen im [Build-Leitfaden](docs/BUILD_GUIDE.md).
- Lokale Aufträge beginnen auf einem Feature-Branch von `develop`. Phase 0C wurde per Fast-Forward in `develop` integriert. Merges, Pushes und Release-Freigaben erfolgen nach ausdrücklicher Zustimmung. Der GitHub-Workflow steht in der [README](README.md).

## Verifikation

- Der bestehende [NUnit-XML-Bericht aus Phase 0B](docs/test-results/phase-0b-editmode.xml) enthält 18 bestandene, 0 fehlgeschlagene und 0 übersprungene EditMode-Tests. Der MXC-Funktionstest und der neue Phase-0C-Lauf über das PowerShell-Skript lieferten jeweils 18 bestandene Tests. Die lokalen Einzelergebnisse des neuen Laufs stehen unter `TestResults/0.0.1/`.
- Der kombinierte Editor-Lauf endete mit Exit-Code 0. Unity meldete für Build `build_552b5c04ac35` das Ergebnis `Succeeded` für `StandaloneWindows64` nach 201,393 Sekunden mit 0 Fehlern und 186 Warnungen (185 Shaderwarnungen und eine App-UI-Warnung). Der Bericht nennt 107.125.328 Byte. Alle 182 darin aufgeführten Dateien sind in der berichteten Größe vorhanden. Der Ausgabeordner einschließlich zusätzlicher Dateien umfasst 107.708.258 Byte. `NeuroGrid.exe` und `UnityPlayer.dll` haben PE-Header für AMD64.
- Der erfolgreiche Batchlauf `60c232b2ec0849a985029a7e8e090d67` mit Unity 6000.0.62f1 meldete 18 bestandene, 0 fehlgeschlagene und 0 übersprungene EditMode-Tests. Testprozess, Buildprozess und PowerShell-Skript endeten jeweils mit Exit-Code 0. NUnit-XML und Unity-Logs liegen in `TestResults/0.0.1/<Lauf-ID>/` und `BuildLogs/0.0.1/<Lauf-ID>/`.
- Unity meldete im Batchlog `Build Finished, Result: Success`. Der Player-Build-Schritt dauerte laut Unity 11,776 Sekunden. Die 182 Dateien unter `Builds/Windows/0.0.1/` umfassen 107.121.392 Byte. EXE und UnityPlayer-DLL sind AMD64, das Log bestätigt die SampleScene, und die benötigten Laufzeit- und Szenendateien sind vorhanden.
- Beim Vergleich fehlen im Batch-Build ausschließlich die 582.930 Byte großen Burst-Debuginformationen aus dem Editor-Build. Von den 182 gemeinsamen Dateien stimmen 179 SHA-256-Hashes überein. `boot.config` enthält eine neue Build-GUID. Die Unity-Datendateien `globalgamemanagers` und `unity_builtin_extra` unterscheiden sich ebenfalls. Beide Builds zeigen dieselben fünf Warnungskategorien mit insgesamt 186 Build-Warnungen. [Build-Leitfaden](docs/BUILD_GUIDE.md)
- Der erste native Batchversuch in MXC blieb nach einem Timeout der Lizenz-IPC hängen und wurde gezielt beendet (Exit-Code −1). Der vollständige Wiederholungslauf wurde für diesen Aufruf außerhalb der Sandbox freigegeben. Die Sandbox-Konfiguration blieb unverändert.
- Der Projektverantwortliche hat den Editor-Build manuell gestartet und die sichtbare SampleScene bestätigt. Dieser geprüfte Build liegt für den Vergleich unter `Builds/Windows/0.0.1-editor-reference/`.
- Paketdateien, SampleScene, Core, simulierter Provider und Designreferenz entsprechen dem Ausgangscommit. Die Unity-Metadateien sind vollständig. Der Assembly-Graph ist azyklisch, Core ist Unity-frei und der simulierte Provider greift auf seine Daten im Speicher zu.
- Unity schrieb während des Builds URP- und Player-Serialisierungen. Die rein buildbedingten Änderungen wurden auf den Ausgangsstand zurückgesetzt.

## Nächster Schritt

Die Foundation-Tickets NG-001 bis NG-006 sind abgeschlossen. 0.0.1 ist technisch abgenommen und als interner Meilenstein freigegeben. Phase 1A erfordert einen eigenen Auftrag.
