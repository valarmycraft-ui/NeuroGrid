# Entwicklungsstand

Stand 22. November 2026 · Phase 0A Recovery 2

## Projektbasis

- Projekt `C:\Unity\NeuroGrid` mit `Assets/`, `Packages/`, `ProjectSettings/` und `docs/`. Unity 6000.0.62f1, Revision `f99f05b3e950`.
- Festgelegte Pakete laut Projektdateien sind URP 17.0.4, Input System 1.14.2, Unity Test Framework 1.6.0 und Unity Pipeline 1.0.1. Projektversion und Paketkonfiguration wurden erhalten.
- Das Windows-Buildprofil ist durch den Projektverantwortlichen bestätigt. `Assets/Scenes/SampleScene.unity` ist in den Projektdateien als aktivierte Build-Szene belegt.
- Die freigegebene [Designreferenz](docs/design-reference.png) blieb unverändert. Das Zielsystem ist Windows 11 x86-64 mit SteamVR und Meta Quest 3 im PCVR-Betrieb.
- Phase 0B wurde nicht begonnen. Freeware ist bestätigt. Open-Source-Status und Lizenzbedingungen sind offen.

## Tickets

| Ticket | Stand |
| --- | --- |
| NG-001 | Vorhandenen Unity- und Git-Bestand geprüft. Git-Regeln und spätere GitHub-Einrichtung dokumentiert. Lokaler Git-Stand siehe unten. |
| NG-003 | Freigegebene Architektur, Modulgrenzen, Abhängigkeiten, Assembly-Strategie und geplante Ablage dokumentiert. |
| NG-005 | Alle 13 vorgesehenen Dokumentations- und Git-Konfigurationsdateien erstellt. |

Der ursprüngliche Masterprompt und separate frühere Abschlussberichte lagen im geprüften Projektbestand nicht vor. Grundlage waren die in Recovery 2 bestätigten Ergebnisse und Freigaben sowie die vorhandenen Projektdateien.

## Unity-CLI

Der Projektverantwortliche hat außerhalb der Sandbox die CLI **1.0.1**, ihren absoluten Pfad und die Verbindung zum laufenden NeuroGrid-Editor bestätigt.

```powershell
Test-Path 'C:\Users\grego\AppData\Local\Unity\bin\unity.exe'
& 'C:\Users\grego\AppData\Local\Unity\bin\unity.exe' --version
& 'C:\Users\grego\AppData\Local\Unity\bin\unity.exe' command --project-path='C:\Unity\NeuroGrid'
```

Der Verbindungsaufruf listete unter anderem `build`, `build.target`, `diagnostics`, `editor`, `pipeline`, `scene`, `settings` und `test`. Der einmalige Verbindungsversuch innerhalb der Sandbox endete mit `CommandNotFoundException` für den absoluten CLI-Pfad. Das blockierte die Dokumentation nicht. Es wurde kein Build, Testlauf oder Editorstart ausgelöst.

## Lokales Git

Der Ausgangsstand war ein vorhandenes Repository mit ungeborenem Branch `main`, leerem Index und ohne Remote. Die Git-Ausnahme `-c safe.directory=C:/Unity/NeuroGrid` gilt pro Aufruf. Der frühere Sandbox-Fehler `helper_unknown_error: setup refresh had errors` war laut Projektverantwortlichem nach Korrektur des Besitzers von `.git` behoben. Projektdateien konnten in dieser Wiederaufnahme gelesen und geschrieben werden.

Der Versuch, die Dateien zu stagen, scheiterte in der Sandbox mit `Unable to create 'C:/Unity/NeuroGrid/.git/index.lock': Permission denied`. Der Erstcommit und `develop` sind damit noch offen. Die lokale Git-Einrichtung (NG-001) endet mit den folgenden Schritten außerhalb der Sandbox. Die Befehle nacheinander ausführen und bei einem Fehler vor dem nächsten Befehl anhalten.

```powershell
Set-Location 'C:\Unity\NeuroGrid'
git -c safe.directory=C:/Unity/NeuroGrid add -- .gitattributes .gitignore .vsconfig AGENTS.md README.md ROADMAP.md CHANGELOG.md DEVELOPMENT_STATUS.md Assets Packages ProjectSettings docs
git -c safe.directory=C:/Unity/NeuroGrid diff --cached --stat
git -c safe.directory=C:/Unity/NeuroGrid diff --cached --check
git -c safe.directory=C:/Unity/NeuroGrid commit -m "Initialize NeuroGrid project and Phase 0A documentation"
git -c safe.directory=C:/Unity/NeuroGrid branch develop
git -c safe.directory=C:/Unity/NeuroGrid branch -avv
git -c safe.directory=C:/Unity/NeuroGrid status --short --branch
```

`main` und `develop` sollen anschließend auf denselben Erstcommit zeigen. Die spätere GitHub-Einrichtung steht in [README.md](README.md).

## Verifikation

Vorhandensein der 13 Dateien, interne Markdown-Links, Paketversionen in Manifest und Lockdatei sowie Git-Aufnahme und -Ignore-Regeln wurden geprüft. Der SHA-256-Wert der Designreferenz blieb `161BD443BEFB704D66527DBC299766B741DDCA15BA7758C1BD74113A173D7E9D`. Build-, EditMode-, PlayMode- und Headset-Tests stehen für die späteren Implementierungsphasen im [Testplan](docs/TEST_PLAN.md).
