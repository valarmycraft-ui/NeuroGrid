# Testplan

## Phase 0A · Bestands- und Dokumentationsprüfung

- Projektversion und Revision aus `ProjectSettings/ProjectVersion.txt`, Paketversionen aus Manifest und Lockdatei sowie die aktivierte Build-Szene prüfen.
- Die 13 angeforderten Dateien und ihre internen Verweise prüfen. Den Hash der vorhandenen visuellen Referenz vor und nach der Bearbeitung vergleichen.
- Mit Git prüfen, dass Quell- und Projektdateien einschließlich `.meta`, Lockdatei und Designreferenz aufgenommen werden können und generierte Ordner sowie IDE-Projektdateien ausgenommen sind. Commit und Branch anhand von Git-Referenzen verifizieren oder die Blockade protokollieren.
- Den vom Projektverantwortlichen bestätigten Unity-CLI-Zugang und das Ergebnis des höchstens einmaligen Sandbox-Versuchs getrennt erfassen. Für diese Dokumentationsphase sind Build-, EditMode-, PlayMode- und Headset-Tests nicht vorgesehen.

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
