# NeuroGrid lokal testen und bauen

## Voraussetzungen

- Windows x86-64 mit Unity **6000.0.62f1** (Revision `f99f05b3e950`), aktivierter Unity-Lizenz und Windows-Standalone-Build-Unterstützung.
- Die Paketversionen aus `Packages/manifest.json` und `Packages/packages-lock.json`. Für den laufenden Editor sind Unity Pipeline **1.0.1** und Unity-CLI **1.0.1** erforderlich.
- Windows PowerShell 5.1 oder PowerShell 7. Das Skript ermittelt den Projektordner relativ zu seiner eigenen Datei. Pfade zu Programmen mit Leerzeichen in Anführungszeichen setzen.

## Laufender Editor

NeuroGrid in Unity öffnen und den Import abwarten. Das Windows-Plattformprofil für den x86-64-Player muss aktiv sein. `-CliPath` kann entfallen, wenn `NEUROGRID_UNITY_CLI` gesetzt ist oder `unity` über den bestehenden PATH gefunden wird.

```powershell
$cli = 'C:\Pfad mit Leerzeichen\unity.exe'
& $cli --version
& $cli status
& $cli command --project-path $PWD.Path pipeline list_commands --group test
& $cli command --project-path $PWD.Path pipeline list_commands --group build

.\scripts\Invoke-NeuroGridBuild.ps1 -Mode Editor -Action Test -CliPath $cli
.\scripts\Invoke-NeuroGridBuild.ps1 -Mode Editor -Action Build -CliPath $cli
.\scripts\Invoke-NeuroGridBuild.ps1 -Mode Editor -Action Validate -CliPath $cli
```

Die direkten CLI-Beispiele gehen vom Projektstamm aus. `Test` startet die Assembly `NeuroGrid.Tests.EditMode`. `Build` baut Windows x86-64. `Validate` führt zuerst die Tests aus und startet den Build nach einem vollständig bestandenen Lauf. Die Skriptausgabe nennt die Protokollpfade. Ein laufender oder zuletzt abgeschlossener Auftrag kann im Projektstamm mit `& $cli command --project-path $PWD.Path build status` abgefragt werden. Für einen synchronen EditMode-Lauf enthält das Skriptprotokoll die Einzelergebnisse.

## Geschlossenes Projekt im Batchmode

Für den Batchlauf das Projekt zuerst regulär schließen. Das Skript prüft vor dem Start die Unity-Projektsperre `Temp/UnityLockfile`. Bei belegtem Projekt den Editor-Modus verwenden. Unity selbst sichert das Projekt zusätzlich gegen gleichzeitiges Öffnen. Mit `-UnityPath` oder `NEUROGRID_UNITY_EDITOR` den Pfad zur passenden Editorinstallation angeben.

```powershell
$editor = 'C:\Pfad mit Leerzeichen\6000.0.62f1\Editor\Unity.exe'
.\scripts\Invoke-NeuroGridBuild.ps1 -Mode Batch -Action Test -UnityPath $editor
.\scripts\Invoke-NeuroGridBuild.ps1 -Mode Batch -Action Build -UnityPath $editor
.\scripts\Invoke-NeuroGridBuild.ps1 -Mode Batch -Action Validate -UnityPath $editor
```

Batchmode verwendet die nativen Unity-Argumente `-runTests` beziehungsweise `-buildWindows64Player` mit `-buildTarget win64` und Player-Subtarget. Eine eigene Build-Assembly oder ein zusätzliches Paket wird dafür nicht benötigt. Siehe [Unity-6.0-Editorargumente](https://docs.unity.com/en-us/engine/6000.0/manual/unity-editor/command-line-arguments/editor) und `Documentation~/reference-command-line.md` im installierten Unity Test Framework.

Falls die lokale PowerShell-Richtlinie eine direkt aufgerufene Skriptdatei blockiert, kann der Aufruf in einem eigenen, einmaligen PowerShell-Prozess ausgeführt werden. Globale und benutzerweite Richtlinien bleiben unverändert.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Invoke-NeuroGridBuild.ps1 -Mode Editor -Action Validate -CliPath $cli
```

## Ausgaben und Fehler

| Pfad | Inhalt |
| --- | --- |
| `TestResults/<Version>/<Lauf-ID>/` | Echte Einzelergebnisse der Editor-CLI als NDJSON oder der NUnit-Bericht aus dem Batch-Testlauf als XML |
| `BuildLogs/<Version>/<Lauf-ID>/` | CLI-Fehlerausgabe, Build-Anfrage und Build-Status mit abschließendem Unity-BuildReport oder die Unity-Editorlogs aus dem Batchmode |
| `Builds/Windows/<Version>/` | Fertiger Player mit `NeuroGrid.exe`, Unity-Laufzeit und Datenordner |

Der Editor-Modus prüft die tatsächlich vorgesehenen Szenen vor dem Build und wartet auf den Bericht der angeforderten Build-ID. Nach erfolgreichen Prüfungen benennt das Skript den neuen Ausgabebuild in den Versionsordner um. Ein vorhandener Versionsordner wird geschützt. Für einen Wiederholungsbuild den bisherigen Ordner zuerst umbenennen oder verschieben. Fehlgeschlagene oder noch laufende Builds können einen Ordner `.pending-…` hinterlassen. Der Unity-Bericht nennt den ursprünglichen Ausgabepfad vor der Umbenennung.

Der Exit-Code ist `0` bei Erfolg. Native Fehlercodes werden durchgereicht. Skripteigene Validierungsfehler liefern `1`, etwa bei fehlenden Ergebnissen, bereits vorhandener Ausgabe oder belegtem Projekt im Batchmode. Beim Überschreiten der Editor-Build-Wartezeit (`-BuildTimeoutMinutes`, Standard 30) den Unity-Status prüfen. Der Editor-Build kann noch laufen.

## Manueller Alternativablauf

1. Im geöffneten Projekt unter **Window > General > Test Runner > EditMode** die Assembly `NeuroGrid.Tests.EditMode` ausführen.
2. Unter **File > Build Profiles** das Windows-Plattformprofil für **Intel 64-bit** verwenden. Als aktivierte Szene muss `Assets/Scenes/SampleScene.unity` eingetragen sein. Produktname und Version unter **Edit > Project Settings > Player** kontrollieren.
3. **Build** auswählen und als Zieldatei `Builds/Windows/0.0.1/NeuroGrid.exe` in einem leeren Ausgabeordner angeben. Den gesamten Player-Ordner für die Abnahme aufbewahren.
4. Der Projektverantwortliche startet den Windows-Player manuell und hält Start, sichtbare SampleScene und eventuelle Fehler fest. Version 0.0.1 ist ein technischer Meilenstein ohne VR-Oberfläche.
