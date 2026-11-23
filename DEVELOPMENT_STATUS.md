# Entwicklungsstand

Phase 1B · Quest-3-Abnahme abgeschlossen

## Projektbasis

- Projekt `C:\Unity\NeuroGrid` mit `Assets/`, `Packages/`, `ProjectSettings/` und `docs/`. Unity 6000.0.62f1, Revision `f99f05b3e950`.
- URP 17.0.4, Input System 1.14.2, Unity Test Framework 1.6.0 und Unity Pipeline 1.0.1 stimmen in Manifest und Lockdatei überein. In den Player Settings ist das Input System aktiv und der Produktname lautet `NeuroGrid`. `bundleVersion` wurde von 0.1.0 auf die Foundation-Zielversion 0.0.1 gesetzt.
- Der Entwicklungsbuild `0.1.0-alpha.1` verwendet `StandaloneWindows64`, Player-Subtarget, die Qualitätsstufe `PC`, `PC_RPAsset` mit `PC_Renderer` und `Assets/NeuroGrid/Scenes/XRTestScene.unity` als einzige Build-Szene. Der Foundation-Stand mit `SampleScene` und Version `0.0.1` ist über `v0.0.1` verfügbar.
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
| NG-007 | Abgeschlossen | Stabil bestätigt. Mehrere vollständige Starts auf Quest 3 über SteamVR/OpenXR mit raumfester Welt ohne F8. |
| NG-008 | Abgenommen | Die getrennte Controllersteuerung wurde auf Quest 3 über SteamVR/OpenXR praktisch bestätigt. |
| NG-009 | Abgenommen | Korrigierte Handschuhausrichtung und Fingeranimationen wurden auf Quest 3 praktisch bestätigt. |

## Implementierung

Unter `Assets/NeuroGrid` liegen `NeuroGrid.Core`, `NeuroGrid.FileSystem.Simulated` und `NeuroGrid.Tests.EditMode` mit Unity-Metadateien. Der simulierte Provider referenziert Core. Die EditMode-Assembly referenziert beide sowie das Unity Test Framework und NUnit. Die [Architektur](docs/ARCHITECTURE.md) beschreibt Modelle, Schnittstelle und Ergebniszustände. Eine Präsentationsassembly wird angelegt, sobald Präsentationscode benötigt wird.

Die Simulation umfasst die lokalen Hosts C: und D:, ein erreichbares NAS und ein Offline-NAS. D: enthält den Pfad `D:\Projekte\NeuroGrid\Assets\Portale` mit vier Verzeichnisebenen unterhalb des Stamms, die beiden `Portal.png` in verschiedenen Ordnern, `Grüße_日本語.txt` mit null Byte sowie das leere Verzeichnis `Leer`. Das Systemlaufwerk enthält `Geschützt`, dessen direkte Abfragen `AccessDenied` liefern. Auf dem erreichbaren NAS liegt `Übersicht.pdf` mit unbekannter Größe und Änderungszeit. Alle Daten bleiben im Speicher.

## Entwicklungsumgebung und Git

- MXC ist aktiv. Das Berechtigungsprofil `neurogrid` ermöglicht lokale Git-Lese- und Schreibzugriffe aus Codex sowie die lokale Unity-CLI-Kommunikation. Staging, Commit und Branchoperationen sind bestätigt. Git benötigt hier keine `safe.directory`-Ausnahme.
- Die Unity-CLI **1.0.1** erreicht den laufenden Editor. `unity status` kann beim Erfassen anderer lokaler Editorprozesse unvollständig sein. Aufrufe und Ausgabeorte stehen im [Build-Leitfaden](docs/BUILD_GUIDE.md).
- Lokale Aufträge beginnen auf einem Feature-Branch von `develop`. Phase 0C wurde per Fast-Forward in `develop` integriert. Merges, Pushes und Release-Freigaben erfolgen nach ausdrücklicher Zustimmung. Der GitHub-Workflow steht in der [README](README.md).

## Verifikation Phase 1B

- NG-008 wurde im laufenden Unity-Editor kompiliert und mit 28 bestandenen EditMode-Tests gesichert. Die fünf neuen Fälle prüfen Mapping und Trennung auf synthetischen Touch- und Touch-Plus-Geräten, unvollständige Pose, Trackingverlust, Wiederverbindung und lokale Ankertransformation.
- NG-009 ergänzt vier EditMode-Tests für Ruhepose und Zeigegeste, analoge Fingerkrümmung und Faust, zeitabhängige Glättung sowie die Ausrichtung und getrennte Animation der Szenen-Prefabs. Die Unity-Vorschau zeigt beide Modelle mit den erwarteten Cyan- und Gold-Akzenten.
- Die Standalone-OpenXR-Validation meldet 0 Fehler und die zwei bisherigen optionalen Hinweise zu PoseControl und StickControl. Die Controller verwenden getrennte Pose-Controls und lesen den Stick als Vector2. Unity bietet beide Migrationen über die Project Validation an. Die bestehende Projektkonfiguration bleibt für diese Hinweise bestehen.
- SteamVR/OpenXR 2.19.4 meldete lokal keine Unterstützung für `XR_META_touch_controller_plus`. Das optionale Plus-Profil ist in Unity aktiviert. Das Oculus-Touch-Profil ist als kompatibler Pfad verfügbar. Die Controllerfunktion wurde praktisch bestätigt. Das verwendete Eingabelayout wurde im Abnahmebericht nicht festgehalten.
- Der Windows-Player zeigte beim Desktop-Start die horizontal ausgerichtete Kamera und die XR-Testszene ohne sichtbare Handschuhe. SteamVR meldete beim XR-Start ohne HMD nativ `XR_ERROR_FORM_FACTOR_UNAVAILABLE`. Im Player-Log erschienen keine verwalteten Exceptions der Controller- oder Handschuh-Komponenten. Die Diagnose ließ sich mit synthetischen Tastaturereignissen im laufenden Editor ein- und ausblenden.
- Der vollständige Editor-Build von `0.1.0-alpha.2` meldete 0 Fehler und 188 Warnungen. Anzahl und Kategorien entsprechen `alpha.1` mit 185 Sentis-Shaderwarnungen, einer App-UI-Warnung und zwei optionalen OpenXR-Hinweisen. Der abschließende inkrementelle Lauf nach einer Korrektur der Diagnosebeschriftung meldete 32 von 32 bestandene EditMode-Tests, 0 Build-Fehler und die 3 bekannten App-UI-/OpenXR-Warnungen. Unity meldete 13,993 Sekunden Buildzeit.
- `Builds/Windows/0.1.0-alpha.2/NeuroGrid.exe` startet die `XRTestScene`. Die 197 BuildReport-Dateien stimmen in Anzahl und Größe. EXE, UnityPlayer, OpenXR-Loader und UnityOpenXR sind AMD64. Der Ausgabeordner enthält insgesamt 112.070.186 Byte. Die Logs und EditMode-Einzelergebnisse liegen unter `BuildLogs/0.1.0-alpha.2/cd666cc1ac9d4330b5c3b523325b69e7/` und `TestResults/0.1.0-alpha.2/cd666cc1ac9d4330b5c3b523325b69e7/`. Die [Controller-Dokumentation](docs/CONTROLLER_INPUT.md) enthält die Headset-Prüfschritte.

### Frühere Nachprüfung des Kopftrackings

- Der Projektverantwortliche hat den korrigierten Stand mit Meta Quest 3 über SteamVR/OpenXR praktisch geprüft. Freie Kopfbewegung und normale räumliche Umschau funktionieren wieder. Damit ist der Kopftracking-Blocker behoben. Die abschließende Phase-1B-Abnahme ist unten dokumentiert.
- Vor der Sicherung auf GitHub bestand ein erneuter EditMode-Lauf alle 33 Tests. Lauf-ID `07a601b821e64c3d949eb4e0800d1a6d` unter `TestResults/0.1.0-alpha.2/`.

- Der physische Test von `alpha.2` meldete eine mit dem Kopf wandernde Welt. Das Player-Log belegt eine fokussierte SteamVR/OpenXR-Sitzung in Meta-Kompatibilitätsmodus. Später protokollierte SteamVR nativ `xrEndFrame: XR_ERROR_HANDLE_INVALID`. Die Logdaten enthalten weder die Kopfpose noch die Aktivierung des Pose Drivers und belegen keinen ursächlichen Zusammenhang zwischen beiden Beobachtungen.
- Das unveränderte Kamera-Rig aus `alpha.1` hat die statische Welt in einem eigenen Szenen-Root. Kamera und beide Controller-Anker sind Geschwister unter `Camera Floor Offset`. Neue Controller- und Persona-Skripte schreiben nur ihre eigenen Transforms. Der alte Startpfad verlangte eine Pose über `UnityEngine.XR.InputDevices`, während der alleinige XR-Pose-Writer seine Daten aus drei Input-System-Actions las. Bei uneinheitlich verfügbaren Posen konnte die Übergabe ausbleiben. Ob dies im Headset der Auslöser war, ist noch offen.
- Die Kamera prüft nun die tatsächlich gebundenen Input-System-Controls des Pose Drivers. Der Desktop-Anker wird einmal beim Start angewendet. Eine begonnene XR-Sitzung blendet die Welt bis zur übernommenen Pose bzw. bei ungültigem Tracking aus und zeigt stattdessen die Diagnose. Das Tracking der Controller und ihre Animation bleiben unabhängig.
- Der laufende Editor kompilierte erfolgreich. Der finale EditMode-Lauf bestand 33 von 33 Tests. In Play Mode folgte der echte `TrackedPoseDriver` zwei synthetischen HMD-Posen. Die Transforms von Welt, Origin und Controller-Anker blieben fest. Die Desktop-Pose vor Beginn und die sichtbare Meldung bei simuliertem Trackingverlust wurden geprüft. OpenXR Project Validation meldete 0 Fehler und die 2 bekannten optionalen Hinweise.
- Windows x86-64, Build `build_feca9347ae9e`, 0 Fehler. Im ersten Lauf entsprachen die Warnungen den 188 der Referenz. Der finale inkrementelle Lauf meldete 3 bekannte Warnungen. 197 Artefakte und AMD64-Header von EXE und XR-DLLs sind geprüft. Der SHA-256-Wert der ursprünglichen `alpha.2`-EXE blieb gleich. Bericht unter `BuildLogs/0.1.0-alpha.2/xr-tracking-test/`, EditMode-Lauf-ID `a2f7f2460843416bb952e99008bf87b5`.
- Der separate Build unter `Builds/Windows/0.1.0-alpha.2-xr-tracking-test/` behält dieselbe technische Version. Der ursprüngliche `alpha.2` bleibt als Vergleich erhalten. Die physische Wiederholungsprüfung für das Kopftracking ist bestanden. Die spätere Phase-1B-Abnahme ist unten dokumentiert. [Prüfschritte](docs/CONTROLLER_INPUT.md#nachprüfung-kopftracking)

### Kopftracking beim vollständigen Erststart · Stabil bestätigt

- Der Projektverantwortliche meldete beim vollständigen Start eine mit dem Kopf mitwandernde Welt. Das einmalige Öffnen der Diagnose mit F8 stellte die räumliche Stabilität wieder her. Die zuvor bestätigte Umschau im laufenden Player deckte diesen Startfall nicht ab.
- Im Anwendungscode schaltet F8 das Canvas, ohne die Kamerasteuerung zu verändern. Der bisherige Startpfad konnte die native XR-Nachführung in Unitys `TrackedPoseDriver.Awake` überspringen, wenn Stereo noch nicht aktiv war. Der neue Pfad sichert den Pose Driver beim Display- und Stereo-Start als alleinigen Kameranachführer ab. Ein geladener Windows-OpenXR-Player läuft beim Wechsel des Spiegelbild-Fokus weiter.
- Bei aktivem OpenXR im Editor wurde eine gültige HMD-Rotation im ersten Render-Input-Update beobachtet, während die Kamera nur die neue Position übernommen hatte. In diesem Frame blieb die Welt ausgeblendet. Im nächsten Input-Update wurden Position und Rotation übernommen und die Welt automatisch freigegeben. Der Vergleich erfolgt im gleichen Input-Update nach dem Driver. Die konkrete Ursache des F8-Effekts im alten Windows-Build ist weiterhin offen.
- Die 36 EditMode-Tests bestanden, darunter der Start mit sofort gültiger Pose, verzögerte Pose, Verlust und Wiederkehr, Desktop-Haltung, unveränderte Szenenhierarchie und Canvas-Umschaltung ohne Kameraeffekt. OpenXR Project Validation meldete 0 Fehler und 2 bekannte optionale Hinweise. Lauf-ID `a4307e4621544772a7781bd5c43b2460`.
- Windows-x86-64-Testbuild `build_884876359b01` unter `Builds/Windows/0.1.0-alpha.2-xr-startup-test/` mit 0 Fehlern, 3 bekannten Warnungen und 197 geprüften BuildReport-Dateien. Die AMD64-Header von Player und XR-Bibliotheken wurden geprüft. Der erste vollständige Build hatte dieselben 188 Warnungen wie die vorherige Referenz. Der Projektverantwortliche bestätigte am 23. November 2026 auf Windows 11 mit Quest 3 und SteamVR/OpenXR mehrere vollständige Player-Starts ohne F8, eine raumfeste Welt sowie die unabhängige Diagnoseumschaltung. Der getestete Funktionsstand enthält den Startup-Fix `5bbe4ae` und die Handschuhausrichtung `9c07ef1`. [Prüfschritte und Player-Log](docs/CONTROLLER_INPUT.md#erststart-ohne-f8-prüfen)

### Lokale Handschuh-Ausrichtung für NG-009

- Im Quest-3-Test folgten die Handschuhe den Controllern, die Finger zeigten zum Benutzer. Die Rotation der Modellinstanzen wurde um 180° um die lokale Grip-Z-Achse korrigiert. Die Controller-Anker und die Kopftracking-Architektur bleiben unverändert. Die frühere und die neue Rotation sind dokumentiert. [Ausrichtung und Kalibrierung](docs/CONTROLLER_INPUT.md#handschuhe-und-fingerpose)
- 35 von 35 EditMode-Tests bestanden. Die neuen Fälle prüfen die Zeigegeste an beiden gedrehten Ankern und das Ausblenden bei Trackingverlust. OpenXR Project Validation meldete 0 Fehler und 2 bekannte optionale Hinweise. Testlauf `798ca6c008c24943b666bbde487a656d`.
- Der separate Windows-x86-64-Testbuild `build_b83091a822c7` meldete 0 Fehler und 188 Warnungen, entsprechend dem letzten vollständigen Build. Die 197 BuildReport-Dateien und die AMD64-Header wurden geprüft. Ausgabe unter `Builds/Windows/0.1.0-alpha.2-glove-orientation-test/`. Der Projektverantwortliche bestätigte in der abschließenden Quest-3-Abnahme die korrigierte Ausrichtung und die Fingeranimationen.

## Verifikation von NG-007

- Der Editor meldete erfolgreiche Skriptkompilierung. Unity bestätigte Direct3D 11, Single Pass Instanced, `PC_RPAsset` und OpenXR als einzigen Standalone-Loader mit Initialisierung beim Start. Die OpenXR Project Validation fand 0 Fehler und 2 optionale Hinweise zu PoseControl und StickControl. Windows meldete SteamVR als aktive x64-OpenXR-Runtime.
- Die geladene Testszene hat einen unskalierten XR Origin mit Floor-Tracking und genau eine aktive Kamera für beide Augen. Position, Rotation und Trackingzustand sind an das HMD gebunden. Post-Processing ist aus. Der Desktop-Render im Editor zeigte das Raster, Referenzkörper und den NEUROGRID-Schriftzug. [PCVR-Einrichtung](docs/PCVR_SETUP.md)
- Die 18 bestehenden EditMode-Tests bestanden. Der kombinierte Editor-Lauf endete mit Exit-Code 0. Der Windows-Build für `StandaloneWindows64` dauerte 96,210 Sekunden und meldete 0 Fehler sowie 188 Warnungen. 185 Sentis-Shaderwarnungen und eine App-UI-Warnung entsprechen der Foundation. Hinzu kommen die zwei optionalen OpenXR-Eingabehinweise.
- `Builds/Windows/0.1.0-alpha.1/NeuroGrid.exe` und `UnityPlayer.dll` sind AMD64. Alle 196 Dateien aus dem BuildReport wurden auf Vorhandensein und Größe geprüft, einschließlich `openxr_loader.dll` und `UnityOpenXR.dll`. Der gesamte Ausgabeordner umfasst 111.910.188 Byte. Lauf-ID `681d8d76d04548c484802979a3ff4530` unter `BuildLogs/0.1.0-alpha.1/` und `TestResults/0.1.0-alpha.1/`.

### Desktop-Fallback und physische Rückmeldung

- Die manuelle Nachprüfung des korrigierten Builds `0.1.0-alpha.1` war erfolgreich. Mit Quest 3 und SteamVR funktionieren Headset-Tracking und räumliche Darstellung. Ohne HMD startet der Desktop-Fallback mit horizontal ausgerichteter Kamera.

- Der Projektverantwortliche bestätigte beim vorherigen Build mit Quest 3 und SteamVR Tracking, Raumgefühl, Maßstab und subjektive Flüssigkeit. Quantitative Messungen stehen aus. Beim Start ohne HMD war die Kamera stark geneigt. Der alte Startpfad hatte keine eigene Übergabesperre für Pose und XR-Ausgabe. Das Player-Log enthält keine Pose-Samples, daher bleibt die genaue Quelle der Kameraneigung offen.
- Die einzige Kamera verwendet bis zur gültigen Kopfpose einen Szenenanker auf 1,65 m Höhe mit horizontalem Blick auf den Schriftzug. Ein laufendes XR-Display und eine getrackte, vollständige und numerisch gültige Kopfpose sind Voraussetzung für die einmalige Übergabe an den Tracked Pose Driver. Kurzer Trackingverlust löst keinen Wechsel zurück zur Desktop-Ansicht aus.
- Beim erneuten Editor-Lauf bestanden 18 bestehende und 5 neue EditMode-Testfälle. Die OpenXR Project Validation meldete 0 Fehler und die 2 bekannten optionalen Eingabehinweise. Windows x86-64 wurde mit Exit-Code 0 gebaut. Unity meldete 19,273 Sekunden, 0 Build-Fehler und dieselben 188 Warnungen. Alle 197 Dateien aus dem BuildReport wurden in der neuen Ausgabe geprüft. Lauf-ID `9630c29a751b40e8a651eca47a96b642` unter `BuildLogs/0.1.0-alpha.1/` und `TestResults/0.1.0-alpha.1/`.
- In der Quest 3 wirkten entfernte cyanfarbene Rasterlinien unterbrochen und pixelig. Vermutet wird Subpixel-Aliasing. Die Rasterdarstellung bleibt unverändert. Distanzabhängigkeit, Antialiasing und sanftes Ausblenden mit Blick auf VR-Performance gehören zu NG-013.

## Verifikation der Foundation 0.0.1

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

Die funktionale Quest-3-Abnahme ist abgeschlossen. Quantitative Messungen von Framezeiten und Reprojektion stehen aus. Der Feature-Branch wird für den bestehenden PR #2 bereitgestellt. NG-010 beginnt erst nach eigenem Auftrag.
