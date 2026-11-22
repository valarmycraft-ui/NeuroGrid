# Entwicklungsstand

Stand 22. November 2026 · Phase 0A · Dokumentationsreview nach lokalem Initialcommit

## Projektbasis

- Projekt `C:\Unity\NeuroGrid` mit `Assets/`, `Packages/`, `ProjectSettings/` und `docs/`. Unity 6000.0.62f1, Revision `f99f05b3e950`.
- Festgelegte Pakete laut Projektdateien sind URP 17.0.4, Input System 1.14.2, Unity Test Framework 1.6.0 und Unity Pipeline 1.0.1. Projektversion und Paketkonfiguration wurden erhalten.
- Das Windows-Buildprofil ist durch den Projektverantwortlichen bestätigt. `Assets/Scenes/SampleScene.unity` ist in den Projektdateien als aktivierte Build-Szene belegt.
- Die freigegebene [Designreferenz](docs/design-reference.png) blieb unverändert. Das Zielsystem ist Windows 11 x86-64 mit SteamVR und Meta Quest 3 im PCVR-Betrieb.
- Phase 0B wurde nicht begonnen. Freeware ist bestätigt. Open-Source-Status und Lizenzbedingungen sind offen.

## Tickets und Freigaben

| Ticket | Stand | Nachweis / offen |
| --- | --- | --- |
| NG-001 | Teilweise abgeschlossen | Lokaler Erstcommit und develop vorhanden. GitHub-Repository, Remote und Push noch nicht freigegeben. |
| NG-002 | Vorprüfung erfolgt | Unity/URP-Versionen nachgewiesen; Implementierungs- und Buildprüfung offen. |
| NG-003 | Konzeption abgeschlossen | Architektur dokumentiert und im Chat geprüft; technische Implementierung folgt separat. |
| NG-004 | Offen | Simulierter Provider und Tests folgen in 0B. |
| NG-005 | Dokumentation erstellt und inhaltlich geprüft | Ursprüngliche 100 Tickets und fehlende Konzeptentscheidungen durch dieses Review wiederhergestellt. Übernahme und Commit des Reviews lokal noch zu bestätigen. |
| NG-006 | Offen | Automatisierte Builds und Abschlussprüfung folgen in 0C. |

Codex hatte beim Recovery 2 keinen vollständigen ursprünglichen Masterprompt. Das anschließende Review im Chat gleicht die exportierten elf Markdown-Dateien mit der ursprünglichen Planung ab. Phase 0B ist noch nicht begonnen oder freigegeben.

## Unity-CLI

Der Projektverantwortliche hat außerhalb der Sandbox die CLI **1.0.1**, ihren absoluten Pfad und die Verbindung zum laufenden NeuroGrid-Editor bestätigt.

```powershell
Test-Path 'C:\Users\grego\AppData\Local\Unity\bin\unity.exe'
& 'C:\Users\grego\AppData\Local\Unity\bin\unity.exe' --version
& 'C:\Users\grego\AppData\Local\Unity\bin\unity.exe' command --project-path='C:\Unity\NeuroGrid'
```

Der Verbindungsaufruf listete unter anderem `build`, `build.target`, `diagnostics`, `editor`, `pipeline`, `scene`, `settings` und `test`. Der einmalige Verbindungsversuch innerhalb der Sandbox endete mit `CommandNotFoundException` für den absoluten CLI-Pfad. Das blockierte die Dokumentation nicht. Es wurde kein Build, Testlauf oder Editorstart ausgelöst.

## Lokales Git

- Der ursprüngliche Sandbox-Setupfehler (`helper_unknown_error: setup refresh had errors`) wurde durch Korrektur des `.git`-Besitzers behoben. Lese- und Schreibzugriff auf Projektdateien ist bestätigt.
- Git-Lesezugriff bei `dubious ownership`: `git -c safe.directory=C:/Unity/NeuroGrid …` pro Aufruf. Keine globale Ausnahme. Git-Schreiben innerhalb der Sandbox scheiterte an `.git/index.lock`; keine weiteren Rechteänderungen ohne separaten Auftrag. Git-Commits und Branchwechsel vorerst in normaler PowerShell außerhalb der Sandbox durchführen.
- Lokaler Initialcommit bestätigt: `6cce7e4` – `chore: establish NeuroGrid project foundation` (76 Dateien). `main` und `develop` zeigten auf denselben Commit; `develop` war aktiv.
- Die letzte übermittelte Statusausgabe enthielt eine unversionierte Datei `tablish NeuroGrid project foundation…`; ihr Inhalt wurde als versehentlich gespeicherte Git-Pager-Hilfe identifiziert. Entfernung und sauberer Arbeitsbaum sind noch vom Projektverantwortlichen zu bestätigen. Nicht in den nächsten Commit aufnehmen.
- Dieses Review liefert ausschließlich elf Markdown-Dateien als ZIP mit korrekter Projektstruktur. Übernahme, Prüfung und Review-Commit auf `develop` stehen noch aus. Keine Änderungen an `Assets`, `Packages`, `ProjectSettings`, Git-Konfiguration oder Designreferenz durch das Review.
- GitHub-Einrichtung gemäß [README.md](README.md) bleibt separat freizugeben.

## Verifikation

Vorhandensein der 13 Dateien, interne Markdown-Links, Paketversionen in Manifest und Lockdatei sowie Git-Aufnahme und -Ignore-Regeln wurden geprüft. Der SHA-256-Wert der Designreferenz blieb `161BD443BEFB704D66527DBC299766B741DDCA15BA7758C1BD74113A173D7E9D`. Build-, EditMode-, PlayMode- und Headset-Tests stehen für die späteren Implementierungsphasen im [Testplan](docs/TEST_PLAN.md).

## Nächster Auftrag (nach lokaler Übernahme und Freigabe)

Phase 0B, NG-002 und NG-004, Sol Medium bzw. ein geeignetes verfügbares Codex-Modell. Unity-Version und Pakete unverändert lassen, Core- und Simulated-Provider-Assemblies sowie erste EditMode-Vertragstests anlegen. Windows/URP-Basis prüfen. Keine XR-Pakete oder echten Dateizugriffe. Falls Tests innerhalb der Sandbox nicht gestartet werden können, genaue manuelle Befehle und offene Nachweise liefern. Phase 0C nicht vorziehen.
