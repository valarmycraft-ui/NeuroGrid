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
