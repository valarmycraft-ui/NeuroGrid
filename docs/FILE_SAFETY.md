# Dateisicherheit

Diese Regeln gelten für die geplante Windows-Integration. Die frühe Entwicklung nutzt einen simulierten Verzeichnisbaum. Echte Schreibprüfungen verwenden ausschließlich eigens erzeugte Testdaten in einem dedizierten temporären Verzeichnis mit eigener Testwurzel.

## Zugriff und Validierung

1. Der Provider begrenzt Zugriffe auf ausdrücklich bereitgestellte Host-Wurzeln und prüft die erforderlichen Berechtigungen. Aufgelöste Pfade müssen im vorgesehenen Host liegen. Der Vergleich berücksichtigt Windows-Pfadregeln und Verzeichnisgrenzen.
2. Einsammeln im DataBag ändert weder Quelle noch Ziel. Beim Ablegen Quelle und Ziel erneut auflösen und auf Existenz, Typ, Erreichbarkeit und erforderliche Zugriffsrechte prüfen. Kritische Voraussetzungen direkt vor dem jeweiligen Schreib- oder Löschschritt erneut absichern.
3. Identische Quelle und Ziel, ein Ziel innerhalb des Quellverzeichnisses und Ausbrüche über relative Pfade, symbolische Links, Junctions oder andere Reparse Points werden abgelehnt. Solche Verknüpfungen werden beim rekursiven Transfer zunächst übersprungen oder als blockierter Eintrag gemeldet. Ein unvollständiger Verzeichnistransfer erlaubt keine anschließende Quellbereinigung.
4. Vor der Ausführung Quelle, Ziel und Operation eindeutig anzeigen. Namenskonflikte verlangen eine ausdrückliche Entscheidung, zum Beispiel Abbrechen oder einen anderen Namen. Überschreiben bleibt bis zur Einführung eines separat geprüften Ersatzverfahrens gesperrt.

## Ausführung und Wiederherstellung

- Kopien zunächst in einem eindeutig zugeordneten temporären Zielbereich schreiben. Vollständigkeit der Kopie vor der Veröffentlichung prüfen. Das fertige Ziel ohne unbeabsichtigtes Überschreiben veröffentlichen. Zielkonflikte, die nach der Vorprüfung entstehen, führen zu einem strukturierten Fehler.
- Für Verschieben über Datenträgergrenzen zuerst kopieren, prüfen und veröffentlichen. Die Quelle erst danach bereinigen und vorher auf zwischenzeitliche Änderungen prüfen. Eine direkte Verschiebung auf demselben Datenträger setzt eine geeignete Provider-Operation mit abgesichertem Ziel voraus.
- Bei einem Fehler vor dem erfolgreichen Veröffentlichen bleibt die Quelle erhalten. Ein bereits veröffentlichtes Ziel und ein Fehler beim Entfernen der Quelle werden als Teilergebnis gemeldet. Wiederholung prüft den aktuellen Zustand erneut.
- Abbruch stoppt an sicheren Stellen. Abbruch und Fehler bereinigen nur eindeutig dem Auftrag zugewiesene temporäre Daten. Ist eine Bereinigung unvollständig, meldet der Provider die betroffenen Reste und den tatsächlich erreichten Zustand.
- Parallele Schreibaufträge auf dieselben oder überlappende Ziele werden koordiniert, bevor mehrere Transfers freigegeben werden.

Provider melden nachvollziehbare Ergebnisse wie Erfolg, Konflikt, fehlende Berechtigung, Abbruch und Teilerfolg. Gemessene Bytes beschreiben den Fortschritt. Erst das bestätigte Ergebnis signalisiert Abschluss. Diagnosen verwenden korrelierbare Auftrags-IDs und beschränken Dateinamen und absolute Pfade auf den für den jeweiligen Zweck erforderlichen Umfang.
