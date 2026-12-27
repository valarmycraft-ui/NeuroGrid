# Produktkonzept

NeuroGrid – Immersive File System macht eine Dateihierarchie als räumliche Umgebung erfahrbar. Nutzer wählen einen Host, betreten Verzeichnisse und verwalten Kopier- und Verschiebeabsichten in VR. Ein Host ist ein vom Provider angebotener Einstiegspunkt mit eigenem Verzeichnisbaum, etwa eine simulierte Quelle oder später ein freigegebener Windows-Stamm. Zielplattform ist Windows 11 x86-64 mit SteamVR und Meta Quest 3 im PCVR-Betrieb.

## Ein Verzeichnis betreten

1. Der Nutzer wählt einen Host. Der Einstiegsraum zeigt die Einträge des aktuellen Verzeichnisses als Datenobjekte und greifbare Verzeichniskisten.
2. Eine Verzeichniskiste öffnet den Zugang zu einem Innenraum. Beim Bigger-on-the-Inside-Prinzip kann der Innenraum trotz kompakter Darstellung außen begehbar sein. Ein wechselnder Raumzustand bildet die Verschachtelung ab.
3. Host, Pfad und Rückkehrposition bleiben bei der Navigation nachvollziehbar. Der Übergang erfolgt erst bei bereitem Zielraum. Fehler oder Abbruch lassen den aktuellen Raum bedienbar. Zurück führt zum vorigen bestätigten Standort, bei ungültiger Pose zu einem sicheren Anker im Zielraum.

## Daten mitnehmen und ablegen

1. Der Nutzer sammelt einen Eintrag für eine Kopie oder Verschiebung im DataBag. Der Bag hält Quellreferenz und Absicht. Die Quelle bleibt beim Einsammeln unverändert.
2. Der Nutzer navigiert zu einem Zielverzeichnis. Beim Ablegen prüft der Anwendungsablauf Quelle, Ziel und Berechtigungen erneut und zeigt den beabsichtigten Vorgang an. Ein Konflikt verlangt eine ausdrückliche Entscheidung.
3. DataFlow erscheint seitlich neben der Persona. Die holografische Miniatur zeigt Quelle und Ziel mit einem symbolischen räumlichen Pfad. Bestätigt übertragene Anteile sind grün, die verbleibende Strecke rot. Bei unbekannter Gesamtgröße wird der Transfer ohne Prozentwert dargestellt.
4. Das Ergebnis zeigt bei einem Fehler oder Abbruch den tatsächlichen Zustand, insbesondere ob das Ziel angelegt wurde und die Quelle weiter existiert.

Die frühen Phasen nutzen simulierte Daten. Windows-Dateisystemintegration und mehrere gleichzeitige Transfers folgen als gesonderte Ausbauschritte. Das Produkt ist als Freeware geplant. Die Distributions- und Quellcodebedingungen bleiben offen.

## Produktidentität und Inspiration

NeuroGrid – Immersive File System. Offizieller Claim: **Don't browse your files. Enter your data.** Optional: Jack into your filesystem. NeuroGrid ist ein vollwertiger Dateimanager, keine Spielsimulation. Die vier konzeptionellen Inspirationsquellen sind Jurassic Park (SGI FSN, räumliches Dateisystem), Vernetzt / Johnny Mnemonic (retrofuturistische Cyberspace-Interaktion), Shadowrun (Hosts, Persona, digitale Räume) und Doctor Who / TARDIS (innen größer als außen). Keine geschützten Logos, Figuren, Modelle, Musik oder sonstigen fremden Assets übernehmen.

## Matrix Hub und Hosts

Beim Jack In erscheint eine zentrale Host-Übersicht mit lokalen Laufwerken, USB-Speichern, später eingebundenen SMB-/UNC-Netzwerkfreigaben und Favoriten. Hosts sind eigenständige Datenwelten. Der Matrix Hub ist jederzeit über das Hand-HUD erreichbar. Der aktuelle Host und Pfad sind eindeutig sichtbar. Jack Out beendet die Anwendung kontrolliert und behandelt laufende Operationen ausdrücklich.

## Fractal Rooms, DataExpand und DataCollapse

Fractal Rooms wenden das TARDIS-Prinzip auf jede Verzeichnisebene an: Eine kleine transparente Kiste kann einen großen begehbaren Datenraum enthalten, unabhängig von ihrer Außengröße. Im Inneren können weitere Kisten liegen. Die reale Hierarchie bestimmt die Tiefe; nur benötigte Ebenen werden geladen, nicht unendlich verschachtelte Unity-Szenen. Raumgröße und Objektanordnung bleiben komfortabel; große Ordner nutzen dynamische Gruppierung/Nachladen.

- Einhändiges Greifen: auswählen oder transportieren, ohne sofortige Dateisystemänderung.
- DataExpand: Kiste mit beiden Controllern greifen, Hände auseinanderziehen. Lokales Wachstum folgt der Geste; nach einer definierten Schwelle sanfte Überblendung in den vorbereiteten Innenraum. Loslassen/Abbrechen vor Bestätigung navigiert nicht.
- DataCollapse: zwei ausdrücklich aktivierte Raumgriffe erfassen und Hände zusammenführen. Zurück in den Elternraum; die gerade verlassene Kiste befindet sich vor bzw. zwischen den Händen und kann anschließend eingesammelt werden.
- Alternative via Controller/Laserpointer und Zurück-Funktion (auch einhändig); aktueller Pfad, Verlauf und Elternverzeichnis eindeutig unterscheiden. Keine erzwungene Kamerabewegung, kein Schrumpfen und kein Einsaugen.
- Spatial Memory: wiedererkennbare Positionen bei Rückkehr; optional persönliche räumliche Anordnung ohne Änderung der tatsächlichen Dateipfade.

## Matrix Warp

Hostwechsel erhält eine eigenständige Inszenierung: Portalaufbau, Dematerialisierung der bisherigen Welt, räumlich begrenzter Datenkanal, Materialisierung des Zielhosts. Sound unterstützt die Wirkung. Persona, Hände, DataBag, Orientierung und Bodenhöhe bleiben stabil. Ziel asynchron vorbereiten; bisheriger Raum bleibt bei Fehler oder Abbruch erhalten. Komfortmodus, Cinematic-Modus, optional intensivere Effekte und vollständige Deaktivierung; keine Kamerafahrt in irgendeiner Stufe. Normale Verzeichniswechsel sind kürzer und verwenden Expand/Collapse. Remote Warp zeigt später den realen Verbindungsstatus, keine endlose Warp-Schleife.

## DataBag und DataFlow – Ergänzungen

DataBag ist ein körperbezogenes virtuelles Inventar mit Einzel- und Mehrfachauswahl, Ordnertransport, gemischten Kopier-/Verschiebeaufträgen, Einzelentnahme, Alles ablegen und Verwerfen. Cyan = Kopieren, Orange = Verschieben; am Ursprung bleibt ein zum Verschieben vorgemerkter Eintrag sichtbar markiert. Die Tasche speichert Referenzen, keine Dateikopien. Sie bleibt über Raum- und Hostwechsel erhalten. Sitzungsübergreifende Wiederherstellung ist optional, nicht Voraussetzung für 0.5.0.

DataFlow schwebt seitlich neben der Persona, ist ausblendbar und bei Bedarf greifbar. Quelle und Ziel bilden einen logischen 3D-Pfad einschließlich optionaler Warp-Portale; anfangs rot, fortschreitend grün. Datenpakete, Prozent, Bytes, Geschwindigkeit, geschätzte Restdauer, Status und Fehler sind sichtbar. Keine erfundenen Messwerte; bei unbekannter Gesamtgröße unbestimmte Anzeige. Grün bis zum Ziel ist erst mit bestätigtem Erfolg abgeschlossen. Mehrere Transfers erhalten später separate Strecken; Pause/Fortsetzen nur soweit unterstützt. Abbruch und Teilergebnisse verständlich anzeigen.

## Persona und weitere Werkzeuge

| Modul | Funktion |
| --- | --- |
| Persona | Digitale Cyberhandschuhe und körperbezogene Werkzeuge, Sitz-/Stehmodus und Linkshänder-Unterstützung. |
| Hand-HUD | Aktueller Pfad, Navigation, Verlauf, Favoriten, Einstellungen und alternative Bedienung. |
| DataScan | Suche, Filter, Sortierung, visuelle Scan-Rückmeldung und Navigation zum Treffer. |
| DataInspect | Eigenschaften sowie Bild-, Audio-, Video-, Text- und PDF-Vorschau. Nicht unterstützte Formate ausdrücklich in Windows-Anwendung öffnen. |
| DataRecycler | Papierkorb, Wiederherstellen, Löschbestätigung und unterstützte Rückgängig-Funktionen. |
| DataCompressor | ZIP-Archive erstellen, durchsuchen und sicher entpacken. |
| Spatial Memory | Wiedererkennbare räumliche Anordnung und spätere individuelle Layouts. |

## Geordnete Datenräume und räumliche Bedienung – abgestimmtes Zielkonzept

Die zukünftige **Data Gallery** präsentiert Verzeichniskisten in einem eigenen Bereich und Dateien auf niedrigen holografischen Regalmodulen. **AlphaShelves** gruppieren Dateien alphabetisch nach Anfangsbuchstaben; der **Kompaktmodus** verdichtet die Darstellung für große Verzeichnisse. Sehr große Gruppen werden in direkt anwählbare, nachladbare Sektoren unterteilt. Gruppierung, Sortierung und persönliche räumliche Anordnung bleiben getrennte Funktionen.

**Progressive DataExpand** hat eine geschlossene Kiste, eine vereinfachte Miniatur-Innenansicht und einen bewussten zweiten Aufziehschritt zum Betreten. Die Miniatur **bleibt beim Loslassen geöffnet**; mehrere Miniaturen können nebeneinander betrachtet werden. **Spatial Reset** stellt eine Kiste, den aktuellen Raum oder nach Bestätigung alle gespeicherten Ansichten zurück, ohne Dateien oder Sortierung zu verändern. Der Raum-Reset ist im Hand-HUD mit maximal zwei Bedienhandlungen erreichbar.

**DataSelect** unterscheidet Einzelauswahl, Mehrfach-/Streichauswahl und Gruppen-/Regalauswahl. Markierungen bleiben bei Layout- und Sortierwechseln erhalten; **Markieren ist niemals Ausführen**. DataSelect ist getrennt vom DataBag und von tatsächlichen Dateioperationen. Ein kontextabhängiges **Action Wheel** ergänzt das Hand-HUD. Der **Spatial Atlas** bietet eine optionale, sparsam geladene 3D-Hierarchieübersicht mit Elternraum, aktuellem Raum und Unterverzeichnissen.

Alle genannten Punkte sind **abgestimmte zukünftige Anforderungen, noch keine implementierten Funktionen**. Details, Komfortregeln, Grenzen, Tests und Ticketzuordnung stehen in [Spatial Interaction Specification](SPATIAL_INTERACTION_SPEC.md). Die verbindlichen Phasen und Ticketnummern bleiben unverändert.

## Funktionsumfang bis 1.0.0

Verzeichnisse öffnen/erstellen/umbenennen; Dateien öffnen/umbenennen; Dateien und Ordner kopieren, verschieben und löschen; Papierkorb, Wiederherstellung, Mehrfachauswahl, Eigenschaften, Suche, Filter, Sortierung, Favoriten, Navigationshistorie und unterstütztes Rückgängig. ZIP-Erstellung und -Entpacken, Medien-/Dokumentenvorschau, Speicherplatzanalyse, USB-Datenträger und SMB-/UNC-Freigaben. Kontextmenüs und virtuelle Tastatur ergänzen die räumliche Bedienung. Keine automatische Ausführung von Anwendungen oder Dateien beim bloßen Betrachten; explizite Öffnungsaktion erforderlich. Die genaue Umsetzung folgt der [Roadmap](archiv/ROADMAP.md).

Die Anwendung nutzt Unity 6 LTS, URP, C#, OpenXR, XR Interaction Toolkit und Unity Input System auf Windows 11. Deutsch und Englisch als UI-Sprachen; Referenzhardware i5-11400F, RTX 3060 mit 12 GB und Quest 3. Angestrebt werden 90 FPS bei passender 90-Hz-Einstellung und Renderauflösung. Die freigegebene [Designreferenz](design-reference.png) ist ästhetische Leitlinie.
