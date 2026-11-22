# VR-Komfort

Die folgenden Vorgaben gelten für die spätere PCVR-Implementierung und die Abnahme auf Windows 11 mit SteamVR und Meta Quest 3.

## Bewegung und Orientierung

- Biete Teleportation und schrittweise Drehung als Komfortvorgabe an. Kontinuierliche Bewegung oder Drehung wird bewusst gewählt und getrennt eingestellt.
- Respektiere die getrackte Kopfpose. Verzichte auf erzwungene Kamerafahrten, Drehungen, Neigung, Zittern und Zoom. Platziere Ankunftspunkte auf freier Fläche mit nachvollziehbarer Blickrichtung.
- Zeige, welchem Verzeichnis ein Portal zugeordnet ist. Halte den aktuellen Raum während des Ladens verfügbar und zeige bei einem Fehler den Status im bisherigen Raum an.
- Biete für Raumwechsel eine kurze Überblendung und einen reduzierten Effektmodus. Warp bleibt am Portal oder in der Umgebung verankert. Unterdrücke stroboskopische Effekte und großflächige schnelle Bewegung.

## Lesbarkeit und Reichweite

- Unterstütze sitzende und stehende Nutzung. Greifziele, DataBag und DataFlow müssen ohne starkes Verdrehen, Überstrecken oder dauerhaft angehobene Arme nutzbar sein.
- Platziere das DataFlow-Panel seitlich in einem stabilen, leicht auffindbaren Bezug zur Persona. Es bleibt außerhalb der zentralen Sicht und kann aus dem Blickfeld genommen werden.
- Ergänze Farben durch Form, Beschriftung oder Muster. Audio und Haptik dürfen Hinweise verstärken. Bestätigung, Fehler und Abbruch müssen visuell erkennbar bleiben.

## Abnahme im Headset

Prüfe wiederholtes Betreten und Verlassen von Räumen, Abbruch eines Wechsels, Neuzentrierung, Griffreichweite und Panel-Lesbarkeit im Sitzen und Stehen. Prüfe die reduzierte Variante der Portal- und Warp-Effekte. Protokolliere Headset, Verbindung, Bildwiederholrate, Framezeiten sowie auffällige Aussetzer in ruhigen und dichten Räumen und während eines Transfers. Die Leistungsabnahme richtet sich nach dem gewählten Bildwiederholmodus der Zielhardware. Testpersonen können bei Unwohlsein jederzeit abbrechen. Siehe [TEST_PLAN.md](TEST_PLAN.md).
