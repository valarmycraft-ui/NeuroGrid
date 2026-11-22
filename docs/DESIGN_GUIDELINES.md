# Gestaltungsrichtlinien

[design-reference.png](design-reference.png) ist die freigegebene ästhetische Zielvorgabe. Maßstab, Layout und Interaktionsdetails werden für lesbare und komfortable VR-Bedienung ausgearbeitet. Die Bilddatei wird unverändert erhalten.

## Farbpalette

| Farbe | Hex | Einsatz |
| --- | --- | --- |
| Neon-Cyan | `#49DFFF` | Kanten von Verzeichniskisten, Kopierabsicht im DataBag |
| Datengold | `#FFC266` | Datenobjekte und Symbole |
| Matrix-Violett | `#A36AFF` | Akzente an Raumarchitektur und Übergängen |
| Cyberspace Black | `#040A12` | Dunkler Hintergrund |

Orange kennzeichnet die Verschiebeabsicht. Im DataFlow steht Rot für die noch zu übertragende und Grün für die bestätigt übertragene Strecke. Beschriftung, Symbol oder Linienmuster ergänzen Farbsignale.

## Raum, Objekte und Bedienung

- Der retrofuturistische Cyberspace setzt halbtransparente Kisten mit cyanfarbenen Kanten vor einem dunklen Hintergrund ein. Goldene Objekte und Symbole bleiben auch im geöffneten Verzeichnis als eigenständige Einträge erkennbar.
- Die räumlich verschachtelte Datenarchitektur wird durch Verzeichniskisten, größere Innenräume und Portalbögen lesbar. Warp-Effekte markieren Raumwechsel und folgen den Komfortregeln.
- Schwarze Cyberhandschuhe bilden die sichtbaren Hände der Persona. Holografische Beschriftungen zeigen Name und Zustand eines Eintrags. Text bleibt vor transparenten und bewegten Flächen lesbar.
- Der DataBag zeigt gespeicherte Einträge mit Kopier- oder Verschiebesymbol und der dazugehörigen Farbe. Quelle und Ziel einer bevorstehenden Operation müssen nachvollziehbar bleiben.
- Das seitliche DataFlow-Panel zeigt eine dreidimensionale holografische Miniatur neben der Persona. Der räumliche Transferpfad verbindet Quelle und Ziel symbolisch. Farbe und Längenanteile bilden nur gemessenen Bytefortschritt ab. Bei unbekannter Gesamtgröße zeigt ein eigenes Symbol Aktivität ohne proportionale Füllung.

Die Präsentation priorisiert Auswahl, Lesbarkeit und Feedback bei dicht belegten Räumen. Emission und Transparenz bleiben so dosiert, dass Kanten, Text und greifbare Flächen unterscheidbar sind.

## Markenidentität und räumliche Lesbarkeit

Produktname NeuroGrid, Untertitel Immersive File System, Hauptclaim **Don't browse your files. Enter your data.** Retrofuturistischer Cyberspace als eigenständige Designsprache, keine Übernahme geschützter Elemente aus den Inspirationswerken. Transparente cyanfarbene Ordnerkisten, goldene Dateiobjekte, violette Akzente, dunkles Raster, Portalbögen und schwarze Cyberhandschuhe gemäß Referenz. Deutscher und englischer Text muss im Headset gleich gut lesbar sein.

Dateitypen durch Form/Symbol und Farbe unterscheidbar machen. Größen können Datenmengen logarithmisch und begrenzt symbolisieren; unbekannte Größen neutral markieren. Keine rekursive Größenberechnung nur für die initiale Darstellung. Gesperrte Bereiche mit Warnsymbol und Beschriftung kennzeichnen. Holografische Pfadleiste, Kontextmenüs und Werkzeuge bleiben funktional und erfassen keine unbeabsichtigten Aktionen.

Warp nur bei Hostwechsel; lokale Ordnerwechsel per Expand/Collapse. Seitliches DataFlow-Diorama standardmäßig außerhalb des zentralen Sichtfelds, mit klaren Quell-/Zielbezeichnungen, messbarem Fortschritt und Transferstatistiken. Stabile räumliche Bezugspunkte, dosierte Bloom-/Partikeleffekte und lesbare Texte haben Vorrang vor dekorativer Komplexität. Die Referenz ist kein pixelgenauer UI-Entwurf; vereinfachte frühe Prototypen sind zulässig.

## Geordnete Data Gallery und Interaktionen (Konzept)

- **Verzeichniskisten** stehen in einem eigenen, gut sichtbaren Bereich. Ihre cyanfarbene Außenseite zeigt dauerhaft den Namen; weitere bekannte Metadaten und die aktuelle Ansicht erscheinen bei Annäherung oder Auswahl.
- **AlphaShelves** sind niedrige, holografische Datei-Regalmodule nach Anfangsbuchstaben, mit Direktzugriff und nachladbaren Sektoren. **Kompaktmodus** zeigt mehr Symbole, Detailinformationen erst bei Bedarf. Keine überlangen Hochregale und keine lineare Raumvergrößerung mit der Eintragszahl.
- **Progressive DataExpand** zeigt beim ersten Öffnen nur Kisten und Regalgruppen als vereinfachte Miniatur. Beim Loslassen bleibt sie geöffnet; bewusstes weiteres Aufziehen führt in den begehbaren Raum. Keine künstliche Skalierung/Kamerafahrt.
- **Spatial Reset** ordnet Objekte und offene Miniaturen zurück, verändert aber weder Sortierung noch markierte Einträge oder echte Dateisystemdaten. Der Raum-Reset ist über das Hand-HUD mit maximal zwei Aktionen erreichbar.
- **DataSelect** markiert Einzelobjekte, mehrere Einträge und Regalgruppen. Auswahlkennzeichen müssen auch im Kompaktmodus lesbar sein; Markieren löst keine Operation aus.
- Ein kontextuelles **Action Wheel** ergänzt das reguläre Hand-HUD, und ein einblendbarer **Spatial Atlas** zeigt den aktuellen Navigationszweig. Beide bleiben auch einhändig/mit Laserpointer bedienbar und verdecken nicht dauerhaft die Sicht.

Alle Details und Ticketzuordnungen: [Spatial Interaction Specification](SPATIAL_INTERACTION_SPEC.md). Dieser Abschnitt ist Planungsstand, nicht Implementierungs- oder Abnahmenachweis.
