# NeuroGrid – Räumliche Verzeichnis- und Interaktionskonzepte

**Status:** konzeptionell mit dem Projektverantwortlichen abgestimmt; **nicht implementiert**.  
**Stand:** 22. November 2026.  
**Geltungsbereich:** zukünftige Ausbaustufen gemäß [ROADMAP](archiv/ROADMAP.md), besonders Phase 2 (Fractal Rooms), Phase 5 (DataBag/Mehrfachauswahl), Phase 7 (Sortierung/Navigation) und Phase 10 (UI/Spatial Memory).

Dieses Dokument präzisiert bestehende NG-Tickets, **ohne Ticketnummern, Phasengrenzen oder Releaseziele zu ändern**. Die aktuelle Phase 1B (NG-008/009) und deren Hardwareabnahme bleiben davon unberührt. Die Details zu Interaktionsschwellen, Renderingbudgets und UI-Geometrie sind bei der Implementierung durch Tests festzulegen.

## 1. Leitbild: geordnete Data Gallery

Ein betretenes Verzeichnis ist ein übersichtlich geordneter, begehbarer Datenraum statt einer frei verteilten Datenwolke.

- **Unterverzeichnisse** erscheinen als halbtransparente **cyanfarbene Verzeichniskisten** in einem gut erkennbaren eigenen Bereich.
- **Dateien** liegen als goldene Datenobjekte in **niedrigen holografischen Regalmodulen** auf sinnvoll erreichbarer Höhe. Keine unübersichtlichen Hochregale, endlosen Gänge oder frei herumfliegenden Einträge.
- Ein zentraler Gang sowie eindeutige Gruppenkennzeichen unterstützen die Orientierung; die wichtigsten Bedienelemente bleiben sowohl im Sitzen als auch im Stehen erreichbar.
- Der Raum skaliert **nicht** linear mit der Anzahl der Einträge. Viele Einträge werden in nachladbare Abschnitte/Sektoren gegliedert; auch bei Tausenden Einträgen ist eine direkte Bereichswahl möglich.
- **Normalansicht**: größere, einzeln erkennbare Datenobjekte. **Kompaktmodus**: dichtere Regalbelegung mit kleineren Symbolen und Detailanzeige erst bei Auswahl/Annäherung.
- Beide Ansichten sind dasselbe Verzeichnis; Umschalten verändert keine Dateireferenzen oder Auswahlzustände.

### AlphaShelves

Im Standardlayout erhält **jeder vorhandene Anfangsbuchstabe** ein eigenes Dateiregal. Die Bezeichnung A–Z ist gut sichtbar, dazu Bereiche für **0–9** und **Sonderzeichen**. Unicode-Namen und deutsche Umlaute werden sprachsensibel zugeordnet; Sortier- und Gruppierungsregeln müssen explizit und testbar sein.

- Leere Buchstabengruppen benötigen kein Regal.
- Sehr große Buchstabengruppen werden in nummerierte **Regalmodule/Sektoren** unterteilt, nicht zu einem überlangen Regal ausgedehnt.
- Eine Größenordnung von etwa **30–50 gleichzeitig präsentierten Dateiobjekten pro Sektor** ist ein erster **unverbindlicher Richtwert**, kein hartes Limit; Profiling und Ergonomie entscheiden.
- Ein Buchstabe/Sektor muss direkt über Regalübersicht, Laserpointer oder Hand-HUD anwählbar sein; keine erzwungenen Fußwege.
- **Gruppierung** (z. B. Anfangsbuchstabe, später Dateityp/Zeitraum) und **Sortierung innerhalb der Gruppe** (Name, Datum, Größe, Typ; jeweils auf-/absteigend) sind verschiedene Einstellungen. „Verzeichnisse zuerst“ ist eine eigene Option, soweit ein gemischtes Layout angeboten wird.
- Standard ist die automatische Anordnung. Eine spätere **manuelle räumliche Anordnung** ist ein separater Modus und darf nicht durch eine gewöhnliche Sortieraktion unbemerkt verloren gehen.
- Ein Wechsel der Sortierung verändert Positionen und Darstellung, **nie** Dateien oder Verzeichnisinhalte. Reorganisation ohne Kamerabewegung, mit ruhiger bzw. deaktivierbarer Animation.

## 2. Intelligente Verzeichniskisten

### Außenbeschriftung

Eine Kiste zeigt dauerhaft einen **lesbaren Verzeichnisnamen**. Bei Annäherung/Auswahl erscheinen kontextuell:

- Pfad bzw. Host/Hierarchiezugehörigkeit;
- Anzahl **direkter** Unterverzeichnisse und Dateien, falls bekannt;
- bekannte Metadaten wie Änderungszeit, Status, Zugriffsprobleme;
- aktuelle Ansicht/Gruppierung/Sortierung und der Aufruf zu deren Änderung.

**Keine rekursive Größen- oder Zählberechnung für die erste Darstellung**. Unbekannte Werte ausdrücklich als unbekannt/nicht verfügbar kennzeichnen. Außer Reichweite bleibt die Beschriftung reduziert, damit nicht der ganze Raum mit Text überfüllt wird.

### Progressive DataExpand: drei Zustände

1. **Geschlossen:** die kompakte Kiste trägt Name und Grundinformationen.
2. **Miniatur geöffnet:** mit beiden Händen zunächst auseinanderziehen. Eine vereinfachte **Bigger-on-the-Inside-Vorschau** erscheint: grobe Anordnung bzw. Anzahl der direkten Unterverzeichniskisten und der **AlphaShelves-Regale**. **Keine einzelnen Dateidetails, keine rekursiv erzeugten Unterwelten**. Die kleine Welt lässt sich aus verschiedenen Blickwinkeln betrachten.
3. **Betreten:** nach erneutem Greifen und **bewusstem weiterem Aufziehen** über eine zweite Interaktionsschwelle wird der Zielraum vorbereitet und komfortabel betreten. Die Miniatur wird nicht durch reale Skalierung der Persona, des XR Origin oder der Kopfpose in einen Raum verwandelt.

**Verbindliche Loslassregel:** Beim Loslassen in Zustand 2 **bleibt die Miniatur geöffnet** und raumfest an ihrer Position. Mehrere Kisten dürfen gleichzeitig in diesem Zustand sein; die Darstellung unterliegt einer begrenzten Detail-/Renderbudgetierung. Sie können bewusst wieder geschlossen, erneut gegriffen, vergrößert oder räumlich verschoben werden. Ein bloßes Loslassen oder eine versehentliche kleine Bewegung darf **keine Navigation auslösen**.

Der alte Raum bleibt während der Vorbereitung bedienbar. Nur ein bereitstehender Zielraum wird bestätigt; bei Fehler/Abbruch bleibt der Benutzer im bisherigen Raum. Eine **einhändige Laserpointer-/Menü-Alternative** ist Pflicht. Keine künstliche Kamerafahrt, kein „Einsaugen“, keine Skalierung der Person.

### DataCollapse

Beim bewussten Verlassen wird der Elternraum wiederhergestellt; die gerade verlassene Datenwelt kann als Miniatur zwischen den Händen erscheinen und zur Kiste zusammengeführt werden. Dieselben Komfort-, Abbruch- und Rückkehrregeln gelten. Genaue Animation/Gestenschwellen sind bei NG-017 zu prototypisieren.

## 3. Spatial Reset und Spatial Memory

Drei ausdrücklich getrennte Reset-Umfänge:

| Umfang | Wirkung |
| --- | --- |
| **Kiste zurücksetzen** | Diese Kiste schließen, Originalgröße und automatisch vorgesehenen Platz wiederherstellen; übrige Objekte unangetastet. |
| **Raum zurücksetzen** | Geöffnete Miniaturen des **aktuellen** Datenraums schließen; Kisten und AlphaShelves anhand der aktuellen Gruppierungs-/Sortiereinstellungen an ihre Standardplätze zurückstellen. |
| **Alle Ansichten zurücksetzen** | Gespeicherte persönliche Layouts und Öffnungszustände über alle Datenräume hinweg auf Standard setzen; **explizite Bestätigung** erforderlich. |

- **Raum-Reset aus dem Hand-HUD mit maximal zwei Bedienhandlungen** erreichbar, zusätzlich als kontextuelle Aktion an Kisten.
- Letzten Raum-Reset **innerhalb der laufenden Sitzung rückgängig** machen können, soweit sein vorheriger Darstellungszustand noch vorliegt.
- Gewählte Sortierung/Gruppierung und **DataSelect-Markierungen bleiben bei Spatial Reset erhalten**; ein eigener Befehl kann Sortiereinstellungen zurücksetzen.
- Reset bewegt weder Kamera noch Persona. **Keine Dateisystemoperationen**.
- Wiedererkennbare persönliche Platzierung und Öffnungszustände bei Rückkehr gehören zum Spatial Memory; dauerhafte Speicherung und globaler Reset werden in der späteren Ausbaustufe ausgearbeitet.

## 4. DataSelect: Auswahl ist keine Dateioperation

**DataSelect** ist ein eigener, temporärer Auswahlzustand, getrennt von **DataBag** und vom tatsächlich schreibenden Provider.

- **Einzelauswahl:** eindeutige Markierung per Laserpointer/Controller; Öffnen, Greifen und Markieren bleiben unterschiedliche Absichten.
- **Mehrfachauswahl:** expliziter Auswahlmodus; Einträge nacheinander markieren oder bei gehaltenem Trigger über sichtbare Objekte streichen. Keine Kollision mit DataExpand-Gesten.
- **Gruppenauswahl:** ein Buchstabenregal, einen Sektor oder später eine gefilterte Gruppe auswählen – **auch wenn nicht alle Objekte gerendert sind**. Der Geltungsbereich muss klar ersichtlich und bei großen Mengen eindeutig bestätigt sein.
- Auswahl wird über **stabile Provider-/Host-/Eintragsreferenzen**, nicht über die aktuelle Objektposition, gehalten. Daher bleibt sie bei Sortierung, Wechsel Normal/Kompakt, Regalwechsel und Spatial Reset bestehen.
- Beim Verlassen eines Verzeichnisses bleibt die lokal gewählte Auswahl für eine Rückkehr **innerhalb der Sitzung** verfügbar. Ein „Auswahl aufheben“ ändert nur Markierungen.
- Das **DataSelect-Hand-HUD** zeigt Anzahl der ausgewählten Dateien/Verzeichnisse und passende Aktionen. Eine Aktion wie „Kopieren“/„Verschieben“ überträgt erst ausdrücklich Quellreferenzen und Absicht in den **DataBag**; die echte Operation beginnt erst nach Zielwahl, erneuter Validierung und vorgesehener Bestätigung.
- Eine spätere Gruppen-/Filterauswahl muss auch bei vielen Tausend Einträgen asynchron, kontrollierbar und ohne unnötige Unity-Objekte funktionieren. Veraltete oder ungültige Referenzen werden vor Dateioperationen erneut geprüft.
- **Grundregel: Markieren ist niemals Ausführen.** Keine automatischen Dateiänderungen beim Anvisieren, Greifen oder Aufnehmen in den Auswahlkorb.

NG-010 legt nur die **Interaktions- und Auswahlgrundlage** an; vollständige Mehrfachauswahl und DataBag-Operationen bleiben in ihren späteren Tickets.

## 5. Action Wheel und Hand-HUD

Ein optionales **kontextabhängiges Radialmenü** ergänzt das Hand-HUD. Es wird bewusst über eine frei belegbare Controller-/HUD-Aktion geöffnet, per Thumbstick bzw. Pointer bedient und bestätigt. Keine SteamVR-/Quest-Systemtaste überschreiben.

Mögliche Aktionen je Kontext: Markieren, Eigenschaften, Vorschau, Sortieren, DataExpand, Zurück, Spatial Reset. Aktionen für Dateien und Verzeichnisse sind unterscheidbar. Gefährliche Aktionen erhalten eigene Bestätigung und erscheinen nicht als unbeabsichtigte Standard-Geste.

Das Wheel ist für schnelle Bedienung nützlich; das **Hand-HUD bleibt die vollständige, barrierearme Alternative**. Keine dauerhafte Sichtfeldblockade und keine alleinige Gestenpflicht. Grundlegende Kontextaktionen können in NG-010 vorbereitet werden; die ausgereifte HUD-/Wheel-Darstellung gehört zu NG-083.

## 6. Spatial Atlas und Hierarchieübersicht

Der **Spatial Atlas** ist eine optional einblendbare holografische **3D-Karte des aktuellen Verzeichniszweigs**:

- Elternverzeichnis, aktueller Raum und direkte Unterverzeichnisse klar gekennzeichnet; bei Bedarf begrenzte zusätzliche Ebenen.
- Aktueller Standort, Pfad und Rückkehrmöglichkeiten sichtbar. Wiedererkennbare Raum-/Farborientierung unterstützt Spatial Memory.
- Auswahl eines bekannten Ziels kann eine **direkte Navigation anfragen**, aber nur nach denselben Vorbereitungs-, Abbruch- und Verfügbarkeitsprüfungen wie normales DataExpand.
- Keine vollständige rekursive Materialisierung großer Verzeichnisbäume. Nur benötigte Knoten/Details laden.
- Die aus historischen 3D-Dateibrowsern angeregte **gestapelte Hierarchie-/Etagenansicht** ist eine **optionale Darstellungsform**, nicht die Hauptnavigation und keine Pflicht zu langen Fußwegen.
- Atlas und Miniaturansicht dürfen nicht verwechselt werden: Miniatur = **direkter Inhalt einer Kiste**; Atlas = **Orientierung innerhalb der Hierarchie**.
- Kein Eingriff in XR-Kopfpose, keine erzwungene Rotation/Translation; einblendbar und ausblendbar.

## 7. Leistung, Komfort, Sicherheit

- Zielhardware: i5-11400F, RTX 3060 12 GB, Quest 3 über SteamVR; langfristiges Ziel 90 Hz / 90 FPS, **nicht bereits nachgewiesen**.
- Begrenzte sichtbare Objekte, Nachladen, Wiederverwendung/Pooling und geeignete LOD-/Textstrategien. Für Vorschauen ausschließlich aggregierte Daten statt vollständiger Unterwelten verwenden.
- Regal- und Menüinhalte in komfortabler Greif- und Lesereichweite; sitzende und stehende Nutzung. Laserpointer-/einhandfähige Alternativen.
- Texte immer mit ausreichendem Kontrast und nicht nur Farbe als Unterscheidungsmerkmal.
- Datenwerte nur anzeigen, wenn sie tatsächlich bekannt sind. Keine automatischen rekursiven Scans, kein Blockieren des Unity-Main-Threads.
- **Alle Visualisierungsaktionen** (Sortieren, Gruppieren, Anordnen, Reset, Miniatur, Atlas, Markieren) sind von Dateiänderungen strikt getrennt.
- Keine fremden Film-/Konzeptgrafiken, Marken-UI oder sonstigen Assets übernehmen; externe Arbeiten sind **Inspiration**, keine Lizenz.

## 8. Zuordnung zur unveränderten Roadmap

| Ticket | Geplante Konkretisierung |
| --- | --- |
| NG-010 | Laserpointer, Greifen, saubere Interaktionsabsichten; Grundlage für DataSelect und kontextuelle Aktionen |
| NG-015 | Verzeichniskisten, Außeninformation und Miniaturvorschau |
| NG-016 | Progressive DataExpand mit Vorschau- und Betretenschwelle; beim Loslassen offen lassen |
| NG-017 | Komfortables DataCollapse mit umgekehrter Miniatur-/Kistenbewegung |
| NG-019 | Data Gallery, AlphaShelves, Kompaktmodus, dynamische Sektoren und automatische Grundanordnung |
| NG-020 | Spatial Memory, Kisten-/Raum-Reset und grundlegende räumliche Orientierung |
| NG-021 | Alternative einhändige Navigation und schneller Bereichszugriff |
| NG-038 / NG-041 | DataBag und vollständige Mehrfach-/Gruppenauswahl |
| NG-057 / NG-061 / NG-064 | Suche, vollständige Sortier-/Filterbedienung und Hierarchienavigation/Atlas |
| NG-065–NG-070 | Räumliche Datei- und Medienvorschauen |
| NG-083 / NG-084 | Ausgereiftes Action Wheel/Hand-HUD sowie persistente Spatial-Memory-Layouts und globaler Reset |

**Zeitliche Abgrenzung:** Für die Geometrie in Phase 2 wird eine einfache **alphabetische Standardgruppierung/-anordnung** benötigt. Die **vollständige fachliche Sortierung/Filterung** bleibt NG-061. Diese Spezifikation zieht keine späteren Dateioperationen oder vollständigen Funktionen ungefragt in Phase 1 oder 2 vor.

## 9. Noch durch Prototypen festzulegen

- Schwellen/Hysterese und visuelle Rückmeldung für Miniaturöffnung, Betreten und Schließen;
- Zahl gleichzeitig offener Miniaturen und deren Darstellungsbudget;
- Skalierung, Sitz-/Steh-Reichweiten, Standardabstände und Sektorkapazität;
- genaue Thumbstick-/Controllerbelegung und barrierearme HUD-Navigation;
- Auswahlregeln bei währenddessen extern geänderten Verzeichnissen;
- Atlas-Tiefe, Direktsprungverhalten und persistente Layoutdaten;
- Profilergebnisse für große Verzeichnisse sowie Textlesbarkeit/Komfort im Headset.

Diese Punkte sind **offene Implementierungsentscheidungen**, keine bereits abgenommenen Funktionen.

## 10. Inspirationsquellen

- [DSGN Clinic – File Browser VR Concept](https://dsgnclinic.com/file-browser-vr-concept/): Radialmenü, schwebende Vorschauen und Hierarchievisualisierung als Anregungen.
- [Sci-Fi Interfaces – Browsing Files in 3D](https://scifiinterfaces.com/category/meta/topics/browsing-files-in-3d/): Beispiele und Kritik historischer 3D-Dateiverwaltung.

NeuroGrid entwickelt eine eigenständige Bedien- und Designsprache; keine geschützten Elemente oder fremden Assets übernehmen.
