# Änderungsprotokoll

## 0.2.0 · Entwicklung

- NeuroGrid läuft nativ unter Linux (x86_64, ohne VR) und wird als AppImage weitergegeben: eigener Zugriff auf Dateien, freedesktop-Papierkorb, Vorschauen über `ffmpeg` und `pdftoppm`.
- Die Tests der Dateilogik laufen auf Windows und Linux aus derselben Quelle.

- `tools/pack.ps1` macht eine einzige Datei zum Weitergeben, mit eigenem Programmsymbol.
- Unity sendet keine Statistik mehr über den Computer.
- Erster Start ohne Brille: verständlicher Hinweis, passende Fenstergröße, Sprache wie in Windows, Einführung besser zu finden und zu lesen.
- Ein zweiter Start holt das offene Fenster nach vorn, statt Einstellungen zu überschreiben.
- Kurze Klicks gehen auf langsamen Computern nicht mehr verloren.

- Bedienkonzept als eigenständiges Programm umgesetzt: Matrix Hub, Räume mit AlphaShelves, DataExpand und DataCollapse, Aktionsrad, Hand-HUD, DataBag, DataFlow, DataScan, DataInspect, DataRecycler, DataCompressor, Spatial Atlas und Spatial Reset.
- Die Dateilogik stammt aus dem Projekt Filewalker, von TypeScript nach C# übertragen.
- Unity 6000.7.1f1 mit Built-in Render Pipeline statt URP. Vorlagenreste, simulierter Provider und XR-Testszene sind auf diesem Zweig entfernt, die Cyberhandschuhe übernommen.

## 0.1.0-alpha.2 · Entwicklung

- Phase 1B auf Windows 11 mit Quest 3 und SteamVR/OpenXR funktional abgenommen. NG-007 startet wiederholt mit raumfester Welt ohne F8. NG-008 und NG-009 sind für Controllersteuerung, korrekt ausgerichtete Cyberhandschuhe und Fingeranimationen praktisch bestätigt.

- NG-007 sichert beim Erststart die XR-Kamerasteuerung beim Display- und Stereo-Start. Die Welt erscheint nach einer im selben Input-Update geprüften Kamerapose. Der Testbuild liefert begrenzte Startdiagnostik für die Quest-3-Nachprüfung.
- NG-009 korrigiert die lokale Grip-Ausrichtung beider Handschuhinstanzen. Ein separater Testbuild dient der anatomischen Nachprüfung auf der Quest 3.
- Separater Testbuild für den Kopftracking-Blocker. HMD-Pose und Übergabe verwenden dieselben Input Actions. Freie Kopfbewegung und räumliche Umschau sind auf Quest 3 über SteamVR/OpenXR praktisch bestätigt. Die XR-Diagnose zeigt Display, Pose Driver, Stereo und Trackingverlust.
- NG-008 ergänzt getrennte Quest-Controller-Eingaben, zwei Grip-Pose-Anker und eine einblendbare Diagnose in der XR-Testszene. Standalone verwendet Oculus Touch und bei Runtime-Unterstützung das optionale Touch-Plus-Profil.
- NG-009 ergänzt modulare Cyberhandschuh-Prefabs, analog animierte Finger und dezentes Eingabefeedback.

## 0.1.0-alpha.1 · Entwicklung

- NG-007 abgeschlossen. Quest 3 mit SteamVR und der korrigierte Desktop-Fallback ohne Headset wurden manuell abgenommen. Raster-Aliasing bleibt NG-013 zugeordnet.

- NG-007 ergänzt OpenXR für Windows x86-64 und SteamVR, eine eigenständige statische XR-Testszene und einen bodenbezogenen XR Origin.
- Die Build-Automatisierung akzeptiert Vorabversionen und prüft die XR-Testszene als Einstieg des Entwicklungsbuilds.

## 0.0.1 · Foundation

- Interner technischer Meilenstein freigegeben. Editor- und Batchlauf bestätigten jeweils 18 bestandene EditMode-Tests und einen erfolgreichen Windows-x86-64-Build. Beide Builds zeigten 186 bekannte Warnungen. MXC unterstützt den lokalen Git- und Editor-Workflow. Der erfolgreiche Batchlauf nutzte wegen des Lizenz-IPC-Timeouts eine separate Freigabe.
- Personenbezogene lokale Pfade aus dem archivierten Phase-0B-Testbericht entfernt.
- NG-001 abgeschlossen. Die Erstübertragung von `main` und `develop` in das private GitHub-Repository wurde anhand der Remote-Referenzen verifiziert.

- Phase 0C · NG-006 abgeschlossen. 18 EditMode-Tests im Batchmode bestanden, Windows-x86-64-Build 0.0.1 erfolgreich verifiziert, SampleScene im Editor-Build manuell abgenommen und Build-Warnungen dokumentiert.
- Phase 0C · NG-006: PowerShell-Automatisierung für EditMode-Tests und Windows-x86-64-Builds im laufenden Editor oder im Batchmode ergänzt. MXC- und Feature-Branch-Workflow dokumentiert.
- Phase 0C · NG-002 und NG-004: Windows-, URP- und Player-Konfiguration im Editor geprüft. Alle 18 EditMode-Tests in Unity bestanden.

- Phase 0B · NG-002: Unity- und Paketkonfiguration geprüft. Die Produktversion in den Player Settings von 0.1.0 auf die Foundation-Zielversion 0.0.1 gesetzt.
- Phase 0B · NG-004: Unity-freie Core-Verträge, einen lesenden simulierten Dateisystem-Provider und 18 EditMode-Testfälle hinzugefügt. Die C#-Kompilierung und alle Testfälle wurden separat unter .NET geprüft.

- Phase 0A · Projektbestand, festgelegte Unity-Versionen und Status der CLI-Verbindung dokumentiert.
- Phase 0A · Architektur, Modul- und Assembly-Grenzen sowie Anforderungen für Navigation, DataBag und DataFlow beschrieben.
- Phase 0A · Gestaltungsregeln, VR-Komfort, Dateisicherheit und Testplan ergänzt.
- Phase 0A · Git-Regeln für Unity-Quellen und lokale Generatorausgaben ergänzt. Schritte für die spätere GitHub-Einrichtung dokumentiert.

- Phase 0A · Lokaler Initialcommit `6cce7e4` auf `main`, Branch `develop` angelegt (vom Projektverantwortlichen ausgeführt).
- Phase 0A · Dokumentationsreview: vollständige ursprüngliche Roadmap NG-001 bis NG-100 wiederhergestellt; Produktkonzept, Architektur, Designvorgaben, Sicherheit, VR-Komfort und Testkriterien präzisiert. Noch keine funktionale Implementierung und keine Release-Freigabe.
