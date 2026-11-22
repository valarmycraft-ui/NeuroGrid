# Arbeitsregeln für NeuroGrid

- Lies vor Änderungen [DEVELOPMENT_STATUS.md](DEVELOPMENT_STATUS.md) und [ROADMAP.md](ROADMAP.md) sowie die für den Auftrag einschlägigen Dateien unter `docs/`.
- Bearbeite die freigegebene Phase und erhalte vorhandene Arbeit. Phase 0A umfasst die lokale Repository-Basis und die Konzeption. Phase 0B erfordert einen eigenen Auftrag.
- Verwende Unity 6000.0.62f1 (Revision `f99f05b3e950`) und die festgelegte Paketkonfiguration. Paket-, Projektsetting- oder Szenenänderungen brauchen einen entsprechenden Auftrag. Erhalte Unity-`.meta`-Dateien und deren GUIDs beim Verschieben von Assets.
- Halte `NeuroGrid.Core` frei von Unity- und XR-Referenzen. Dateisystemzugriffe gehören in Provider, die Präsentation sendet Bedienabsichten. Neue Assemblies benötigen eine konkrete Abhängigkeits- oder Testgrenze.
- Nutze simulierte Daten für frühe Entwicklung. Tests mit einem späteren Windows-Provider laufen ausschließlich auf eigens erzeugten Testdaten in einem dedizierten temporären Verzeichnis. Beachte [FILE_SAFETY.md](docs/FILE_SAFETY.md).
- Erhalte `docs/design-reference.png` unverändert. Farben, räumliche Elemente und die visuelle Funktion von DataBag und DataFlow stehen in den [Gestaltungsrichtlinien](docs/DESIGN_GUIDELINES.md).
- Verwende das bestehende Repository. Bei `dubious ownership` ist `git -c safe.directory=C:/Unity/NeuroGrid …` pro Aufruf freigegeben. Globale oder systemweite Ausnahmen, Wildcards, Änderungen an ACLs oder Besitzern, Sandbox-Deaktivierung, Löschen von Git-Daten und erneutes Initialisieren sind ausgeschlossen.
- Bei durch die Sandbox blockierten Git-Schreibvorgängen den Ist-Stand und die ausstehenden Befehle dokumentieren. Remote, Push und Sichtbarkeit gehören in einen eigenen Freigabeschritt.
- Bei Bedarf die Unity-CLI über `C:\Users\grego\AppData\Local\Unity\bin\unity.exe` ansprechen. Für die Phase-0A-Wiederaufnahme gilt höchstens ein Verbindungsversuch in der Sandbox. Bei Nichterreichbarkeit mit den übrigen Aufgaben fortfahren. CLI-Neuinstallation, PATH-Änderungen und eine zweite Editorinstanz sind ausgeschlossen.
- Prüfe Änderungen mit den zur Aufgabe passenden Prüfungen und halte fest, welche erfolgreich waren und welche ausstehen. Vermeide Lizenzfestlegungen, bis der Projektverantwortliche die Bedingungen beschlossen hat.
