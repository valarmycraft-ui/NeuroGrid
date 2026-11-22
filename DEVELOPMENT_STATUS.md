# Entwicklungsstand

Stand 22. November 2026 · Phase 0B · Implementierung geprüft, Unity-Abnahme offen

## Projektbasis

- Projekt `C:\Unity\NeuroGrid` mit `Assets/`, `Packages/`, `ProjectSettings/` und `docs/`. Unity 6000.0.62f1, Revision `f99f05b3e950`.
- URP 17.0.4, Input System 1.14.2, Unity Test Framework 1.6.0 und Unity Pipeline 1.0.1 stimmen in Manifest und Lockdatei überein. In den Player Settings ist das Input System aktiv und der Produktname lautet `NeuroGrid`. `bundleVersion` wurde von 0.1.0 auf die Foundation-Zielversion 0.0.1 gesetzt.
- Grafik- und Standalone-Qualitätseinstellungen verweisen auf `PC_RPAsset` mit `PC_Renderer`. Das Windows-x86-64-Profil wurde vom Projektverantwortlichen bestätigt. Lokale Unity-Generatordateien weisen das Windows-Profil und die Defines `UNITY_STANDALONE_WIN` und `UNITY_64` aus. `Assets/Scenes/SampleScene.unity` ist unverändert und in der Build-Szenenliste aktiviert. Die Live-Prüfung im Editor steht aus.
- Die freigegebene [Designreferenz](docs/design-reference.png) blieb unverändert. Das Zielsystem ist Windows 11 x86-64 mit SteamVR und Meta Quest 3 im PCVR-Betrieb.
- Freeware ist bestätigt. Open-Source-Status und Lizenzbedingungen sind offen.

## Tickets und Freigaben

| Ticket | Stand | Nachweis / offen |
| --- | --- | --- |
| NG-001 | Teilweise abgeschlossen | Lokaler Erstcommit und develop vorhanden. GitHub-Repository, Remote und Push noch nicht freigegeben. |
| NG-002 | Konfiguration geprüft, Unity-Editor-Abnahme offen | Unity- und Paketstände, PC-URP-Verweise, Input System, Projektname, Produktversion, Build-Szenenliste und lokale Windows-Konfigurationsbelege geprüft. Editorimport, Skriptkompilierung und Live-Profilprüfung stehen aus. |
| NG-003 | Konzeption abgeschlossen | Architektur dokumentiert und geprüft. |
| NG-004 | Implementiert, Unity-EditMode-Abnahme offen | Read-only-Vertrag, deterministische Simulation und 18 Testfälle. Separate Kompilierung und Testausführung unter .NET erfolgreich. Lauf im Unity Test Runner steht aus. |
| NG-005 | Abgeschlossen | Überarbeitetes Konzept und vollständige Roadmap in `9ac8eb4` übernommen. |
| NG-006 | Offen | Automatisierte Builds und Abschlussprüfung folgen in 0C. |

## Implementierung

Unter `Assets/NeuroGrid` liegen `NeuroGrid.Core`, `NeuroGrid.FileSystem.Simulated` und `NeuroGrid.Tests.EditMode` mit Unity-Metadateien. Der simulierte Provider referenziert Core. Die EditMode-Assembly referenziert beide sowie das Unity Test Framework und NUnit. Die [Architektur](docs/ARCHITECTURE.md) beschreibt Modelle, Schnittstelle und Ergebniszustände. Eine Präsentationsassembly wird angelegt, sobald Präsentationscode benötigt wird.

Die Simulation umfasst die lokalen Hosts C: und D:, ein erreichbares NAS und ein Offline-NAS. D: enthält den Pfad `D:\Projekte\NeuroGrid\Assets\Portale` mit vier Verzeichnisebenen unterhalb des Stamms, die beiden `Portal.png` in verschiedenen Ordnern, `Grüße_日本語.txt` mit null Byte sowie das leere Verzeichnis `Leer`. Das Systemlaufwerk enthält `Geschützt`, dessen direkte Abfragen `AccessDenied` liefern. Auf dem erreichbaren NAS liegt `Übersicht.pdf` mit unbekannter Größe und Änderungszeit. Alle Daten bleiben im Speicher.

## Unity-CLI

Der Projektverantwortliche hat außerhalb der Sandbox die CLI **1.0.1**, ihren absoluten Pfad und die Verbindung zum laufenden NeuroGrid-Editor bestätigt.

```powershell
Test-Path 'C:\Users\grego\AppData\Local\Unity\bin\unity.exe'
& 'C:\Users\grego\AppData\Local\Unity\bin\unity.exe' --version
& 'C:\Users\grego\AppData\Local\Unity\bin\unity.exe' command --project-path='C:\Unity\NeuroGrid'
```

Der erfolgreiche Verbindungsaufruf des Projektverantwortlichen listete unter anderem `build.target` und `test`. Der einmalige Verbindungsversuch für Phase 0B innerhalb der Sandbox endete mit `CommandNotFoundException`. Über die CLI wurde daher kein Unity-Testlauf ausgelöst.

## Lokales Git

- Git-Lesezugriff bei `dubious ownership`: `git -c safe.directory=C:/Unity/NeuroGrid …` pro Aufruf. Keine globale Ausnahme. Git-Schreiben innerhalb der Sandbox scheiterte an `.git/index.lock`; keine weiteren Rechteänderungen ohne separaten Auftrag. Git-Commits und Branchwechsel vorerst in normaler PowerShell außerhalb der Sandbox durchführen.
- Vor Beginn von Phase 0B war die Arbeitskopie auf `develop` bei `9ac8eb4` sauber. `main` steht auf `6cce7e4`. Die Änderungen aus Phase 0B liegen im Arbeitsbaum. Die lokale Sicherung per Commit übernimmt der Projektverantwortliche.
- GitHub-Einrichtung gemäß [README.md](README.md) bleibt separat freizugeben.

## Verifikation

- Roslyn aus dem vorhandenen .NET-SDK 7.0.203 kompilierte alle drei C#-Assemblies einzeln mit C# 9 gegen .NET Standard 2.1, mit Warnungen als Fehler. Ein temporäres .NET-7-Prüfprogramm führte mit der vorhandenen NUnit-Bibliothek alle 18 Testfälle aus. Ergebnis 18 bestanden, 0 fehlgeschlagen. Die Unity-Assembly-Auflösung und Testentdeckung sind noch zu prüfen.
- Die Paketdateien und die SampleScene einschließlich ihrer Metadatei entsprechen dem Ausgangscommit. Die Designreferenz hat weiterhin den SHA-256-Wert `161BD443BEFB704D66527DBC299766B741DDCA15BA7758C1BD74113A173D7E9D`.
- Ausstehend sind Editorimport, Unity-Skriptkompilierung, Live-Prüfung des Windows-Profils und Lauf im Unity Test Runner gemäß [Testplan](docs/TEST_PLAN.md). Die Simulation beantwortet Abfragen sofort. Der Abbruchtest prüft deshalb einen bereits abgebrochenen Token.

## Nächster Schritt

Die offenen Prüfungen im bereits laufenden Unity-Editor durchführen, Ergebnisse festhalten und die Änderungen aus Phase 0B lokal sichern. Nach ausdrücklicher Freigabe folgt Phase 0C mit NG-006, einschließlich Windows-x86-64-Build, Build-Automatisierung und Abschlussprüfung der Foundation.
