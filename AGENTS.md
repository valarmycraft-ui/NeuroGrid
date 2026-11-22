# Arbeitsregeln für NeuroGrid

- Lies vor Änderungen [DEVELOPMENT_STATUS.md](DEVELOPMENT_STATUS.md) und [ROADMAP.md](ROADMAP.md) sowie die für den Auftrag einschlägigen Dateien unter `docs/`.
- Bearbeite die freigegebene Phase und erhalte vorhandene Arbeit. Jede Folgephase erfordert einen eigenen Auftrag.
- Verwende Unity 6000.0.62f1 (Revision `f99f05b3e950`) und die festgelegte Paketkonfiguration. Paket-, Projektsetting- oder Szenenänderungen brauchen einen entsprechenden Auftrag. Erhalte Unity-`.meta`-Dateien und deren GUIDs beim Verschieben von Assets.
- Halte `NeuroGrid.Core` frei von Unity- und XR-Referenzen. Dateisystemzugriffe gehören in Provider, die Präsentation sendet Bedienabsichten. Neue Assemblies benötigen eine konkrete Abhängigkeits- oder Testgrenze.
- Nutze simulierte Daten für frühe Entwicklung. Tests mit einem späteren Windows-Provider laufen ausschließlich auf eigens erzeugten Testdaten in einem dedizierten temporären Verzeichnis. Beachte [FILE_SAFETY.md](docs/FILE_SAFETY.md).
- Erhalte `docs/design-reference.png` unverändert. Farben, räumliche Elemente und die visuelle Funktion von DataBag und DataFlow stehen in den [Gestaltungsrichtlinien](docs/DESIGN_GUIDELINES.md).
- Verwende das bestehende Repository mit aktiver MXC-Sandbox und dem Berechtigungsprofil `neurogrid`. Prüfe Branch, Ausgangscommit und Arbeitsbaum. Lege für das freigegebene Arbeitspaket einen Feature-Branch von `develop` an. Arbeite und sichere Änderungen lokal auf diesem Branch. Prüfe vor dem Commit Dateiliste, Diff, Zugangsdaten und generierte Artefakte. Merges, Remote-Einrichtung, Pushes und Release-Freigaben erfordern eine ausdrückliche Zustimmung. Globale Git- und Codex-Einstellungen sowie Windows-Berechtigungen bleiben unangetastet.
- Im Rahmen des freigegebenen Arbeitspakets darf Codex Projektdateien bearbeiten, die Unity-CLI verwenden, Szenen und Assets über Unity bearbeiten sowie Tests und Builds ausführen. Bevorzuge den laufenden Editor. Nutze Batchmode nur bei geschlossenem Projekt. Die Einrichtung und Aufrufe stehen im [Build-Leitfaden](docs/BUILD_GUIDE.md).
- Prüfe Änderungen mit den zur Aufgabe passenden Prüfungen und halte fest, welche erfolgreich waren und welche ausstehen. Vermeide Lizenzfestlegungen, bis der Projektverantwortliche die Bedingungen beschlossen hat.

## Dauerhafte Ergänzungen nach dem Review

- Die vollständige Roadmap NG-001 bis NG-100 ist verbindlich. Keine Folgephase ohne Freigabe beginnen. Lies nur die für das aktuelle Paket benötigte Dokumentation; keine wiederholten Vollanalysen oder parallelen Subagenten ohne Freigabe.
- Technische Dokumentation auf Deutsch, Quellcode und Bezeichner auf Englisch; UI später Deutsch und Englisch. Keine erfundenen Unity/OpenXR-APIs. Neue Abhängigkeiten, externe Assets und Kosten bedürfen des vorgesehenen Auftrags bzw. der Freigabe.
- Beachte [VR_COMFORT.md](docs/VR_COMFORT.md) in allen VR-Modulen; Komfort und Dateisicherheit haben Vorrang. Keine Cloudübertragung/Telemetrie als Standardfunktion, keine automatische Administratorausführung oder unaufgeforderte rekursive Laufwerksanalyse.
- Aktualisiere DEVELOPMENT_STATUS.md und bei relevanten Änderungen CHANGELOG.md. Berichte Tests, offene Risiken und nächste Aufgabe. Bei knappen Kontingenten einen sicheren Zwischenstand sichern.
- Die produktbezogenen Inspirationen sind keine Erlaubnis zur Übernahme geschützter Assets. Lizenz- und Namensprüfung vor Veröffentlichung.
