# NeuroGrid – Entwicklungsroadmap

Stand: 22. November 2026. Verbindliche Planung aus dem ursprünglichen Masterprompt (NG-001 bis NG-100). Änderungen der Nummern, Zuordnung oder Meilensteine bedürfen einer ausdrücklichen Freigabe. Tatsächlicher Fortschritt: [DEVELOPMENT_STATUS.md](DEVELOPMENT_STATUS.md).

## Arbeitsweise und Modellstrategie

Die Modellnamen Astra, Sol, Terra und Luna bezeichnen die ursprünglich vereinbarten Codex-Modellrollen (GPT-6.2 Astra/Sol, GPT-6.1 Terra, GPT-6 Luna). Tatsächlich verfügbare Modelle und Reasoning-Stufen vor jedem Auftrag in Codex prüfen; bei Abweichungen ein geeignetes verfügbares Modell wählen und dokumentieren. Kein garantiertes Kontingent oder feste Laufzeit ableiten.

Phasen sind keine einzelnen Sitzungen. Pakete auf einen klaren überprüfbaren Zwischenstand begrenzen. Bei etwa 25 % verbleibendem angezeigten Kontingent keine größeren neuen Aufgaben beginnen; Tests, Dokumentation und Übergabe priorisieren. Keine parallelen Subagenten ohne Freigabe. Modellwechsel setzen ein gemeinsames Kontingent nicht zurück. Paketanzahlen sind Schätzungen, keine Zeitvorgaben.

## Beschlossene räumliche Bedienkonzepte (Planung)

Die mit dem Projektverantwortlichen abgestimmten Konzepte **Data Gallery**, **AlphaShelves und Kompaktmodus**, **Progressive DataExpand** (dauerhaft geöffnete Miniatur nach Loslassen), **DataCollapse**, **Spatial Reset**, **DataSelect**, **Action Wheel** und **Spatial Atlas** sind in [docs/SPATIAL_INTERACTION_SPEC.md](docs/SPATIAL_INTERACTION_SPEC.md) konkretisiert. Sie sind **noch nicht implementiert** und ändern **keine Ticketnummern, Phasen oder Freigaben**.

Geplante Zuordnung: NG-010 (Interaktions- und Auswahlgrundlage); NG-015–NG-021 (Kisten, Miniaturen, geordnete Regalräume, Reset, Spatial Memory, alternative Navigation); NG-038/041 (DataBag/Mehrfachauswahl); NG-057/061/064 (Suche, vollständige Sortierung, Navigation/Atlas); NG-083/084 (HUD/Action Wheel, persistente Layouts/globaler Reset). Die einfache alphabetische Anordnung in Phase 2 greift der vollständigen Sortierfunktion NG-061 nicht vor. Datenoperationen bleiben ihren späteren Sicherheitsphasen vorbehalten.

## Phase 0 – Arbeitspakete

| Paket | Tickets | Modellrolle | Umfang |
| --- | --- | --- | --- |
| 0A | NG-001 (lokal), NG-003 (Konzept), NG-005 | Astra High; Recovery Sol Medium | Bestandsprüfung, Architektur, Dokumentation, lokales Git. |
| 0B | NG-002, NG-004 | Sol Medium | Unity-Grundkonfiguration, Core und simulierter Provider, EditMode-Vertragstests. |
| 0C | NG-006 | Sol High | Build, Tests, Qualitätsprüfung und Abschluss der Foundation. |

Das private GitHub-Repository und die erste Synchronisierung gehören zu NG-001. Pushes und Veröffentlichungen erfordern Freigabe.

## Phase 0 – Foundation · 0.0.1

**Modellstrategie:** Astra High für Architektur; Sol Medium für Umsetzung; Sol High für QA. **Arbeitspakete:** 2–3.

| Ticket | Aufgabe |
| --- | --- |
| NG-001 | GitHub-Repository und Projektstruktur · Abgeschlossen |
| NG-002 | Unity und URP · Abgeschlossen |
| NG-003 | Modulare Softwarearchitektur |
| NG-004 | Testumgebung und simuliertes Dateisystem · Abgeschlossen |
| NG-005 | Entwicklungsdokumentation und Codex-Regeln |
| NG-006 | Versionsverwaltung und automatisierte Builds · Abgeschlossen |

**Abnahme:** Projektfundament dokumentiert; simulierter Provider und Windows-Build nachweislich geprüft.

## Phase 1 – Jack In · 0.1.0

**Modellstrategie:** Sol High; Terra Medium für visuelle Kontrolle. **Arbeitspakete:** 3–4.

| Ticket | Aufgabe |
| --- | --- |
| NG-007 | OpenXR und SteamVR · Abgeschlossen |
| NG-008 | Quest-3-Controller und Input Actions · In Abnahme |
| NG-009 | Digitale Persona und Cyberhandschuhe · In Abnahme |
| NG-010 | Greifen und Laserpointer |
| NG-011 | Teleportation, Sitzmodus und Snap Turn |
| NG-012 | VR-Komfort- und Grafikeinstellungen |
| NG-013 | Matrix Hub mit simulierten Hosts |

**Abnahme:** Quest 3 kann Matrix Hub betreten und Datenobjekte greifen; Sitzmodus und komfortable Navigation funktionieren.

## Phase 2 – Fractal Rooms · 0.2.0

**Modellstrategie:** Astra High für Architektur; Sol High für Umsetzung. **Arbeitspakete:** 4–5.

| Ticket | Aufgabe |
| --- | --- |
| NG-014 | Prozedurale Generierung von Datenräumen |
| NG-015 | Interaktive Verzeichniskisten |
| NG-016 | DataExpand |
| NG-017 | DataCollapse |
| NG-018 | Verschachtelte Verzeichnisnavigation |
| NG-019 | Dynamische Raumgröße und Objektanordnung |
| NG-020 | Spatial Memory – Grundsystem |
| NG-021 | Alternative Navigation ohne Gesten |

**Abnahme:** Verschachtelte Räume lassen sich zweihändig betreten und verlassen; alternative Navigation und stabile Kopfpose sind geprüft.

## Phase 3 – Matrix Warp · 0.3.0

**Modellstrategie:** Sol High; Terra Medium für visuelle Kontrolle. **Arbeitspakete:** 3–4.

| Ticket | Aufgabe |
| --- | --- |
| NG-022 | Host Manager |
| NG-023 | MatrixTransitionSystem |
| NG-024 | Dematerialisierung und Materialisierung |
| NG-025 | Warp-Portale und Datenkanäle |
| NG-026 | Komfortstufen |
| NG-027 | Sounddesign für Hostwechsel |
| NG-028 | Stabile Persona während des Warps |

**Abnahme:** Hostwechsel mit simulierten Daten und abschaltbaren Effekten; keine künstliche Kamerafahrt.

## Phase 4 – Real Data · 0.4.0

**Modellstrategie:** Astra High für Architektur; Sol High für Umsetzung. **Arbeitspakete:** 4–5.

| Ticket | Aufgabe |
| --- | --- |
| NG-029 | Windows File System Provider |
| NG-030 | Lokale Laufwerke und USB |
| NG-031 | Asynchrones Einlesen von Verzeichnissen |
| NG-032 | Dateitypen, Symbole und Geometrien |
| NG-033 | Dateieigenschaften |
| NG-034 | Zugriffsrechte und Fehlerbehandlung |
| NG-035 | Große Verzeichnisse |
| NG-036 | Dateisystemüberwachung |
| NG-037 | Öffnen mit Windows-Anwendungen |

**Abnahme:** Lesender Zugriff auf echte lokale Daten, asynchron und mit Fehlerbehandlung. Keine schreibende Dateiverwaltung.

## Phase 5 – DataBag & DataFlow · 0.5.0

**Modellstrategie:** Astra High für Architektur; Sol High für Umsetzung; Astra Extra High für Sicherheitsreview. **Arbeitspakete:** 6–8.

| Ticket | Aufgabe |
| --- | --- |
| NG-038 | DataBag |
| NG-039 | Kopieren |
| NG-040 | Verschieben |
| NG-041 | Mehrfachauswahl |
| NG-042 | Erstellen und Umbenennen |
| NG-043 | Konfliktbehandlung |
| NG-044 | Transferwarteschlange |
| NG-045 | DataFlow-Miniaturwelt |
| NG-046 | Räumlicher rot-grüner Transferpfad |
| NG-047 | Transferstatistiken |
| NG-048 | Abbruch und Fehlerbehandlung |
| NG-049 | Sicherheitstests |

**Abnahme:** Kopieren, Verschieben, Erstellen und Umbenennen an isolierten Testdaten sicher geprüft; DataFlow zeigt echte Messwerte.

## Phase 6 – DataRecycler · 0.6.0

**Modellstrategie:** Astra High; Sol High. **Arbeitspakete:** 3–4.

| Ticket | Aufgabe |
| --- | --- |
| NG-050 | Windows-Papierkorb |
| NG-051 | Virtueller DataRecycler |
| NG-052 | Wiederherstellen |
| NG-053 | Endgültiges Löschen |
| NG-054 | Operationshistorie |
| NG-055 | Rückgängig |
| NG-056 | Schutz vor unbeabsichtigten Aktionen |

**Abnahme:** Papierkorb, Wiederherstellung und unterstütztes Rückgängig sind geprüft; kein stilles endgültiges Löschen.

## Phase 7 – DataScan · 0.7.0

**Modellstrategie:** Sol Medium bis High. **Arbeitspakete:** 3–4.

| Ticket | Aufgabe |
| --- | --- |
| NG-057 | Dateisuche |
| NG-058 | Scan-Animation |
| NG-059 | Suchergebnisse |
| NG-060 | Filter |
| NG-061 | Sortierung |
| NG-062 | Favoriten |
| NG-063 | Virtuelle Tastatur |
| NG-064 | Navigationshistorie |

**Abnahme:** Suche, Filter, Sortierung und Navigation zu Treffern funktionieren auch bei großen Verzeichnissen.

## Phase 8 – DataInspect & DataCompressor · 0.8.0

**Modellstrategie:** Sol High; Terra Medium für visuelle Kontrolle. **Arbeitspakete:** 5–6.

| Ticket | Aufgabe |
| --- | --- |
| NG-065 | Bildvorschau |
| NG-066 | Videoplayer |
| NG-067 | Audioplayer |
| NG-068 | Textbetrachter |
| NG-069 | PDF-Betrachter |
| NG-070 | Holografische Dateieigenschaften |
| NG-071 | ZIP erstellen |
| NG-072 | ZIP entpacken und durchsuchen |
| NG-073 | Speicherplatzanalyse |

**Abnahme:** Medien- und Dokumentenvorschau funktionieren; Archive werden sicher erstellt und verarbeitet.

## Phase 9 – Remote Hosts · 0.9.0

**Modellstrategie:** Astra High; Sol High. **Arbeitspakete:** 4–5.

| Ticket | Aufgabe |
| --- | --- |
| NG-074 | SMB und UNC |
| NG-075 | NAS-Hosts |
| NG-076 | Remote Warp |
| NG-077 | Verbindungsstatus und Timeouts |
| NG-078 | Hostübergreifende DataBag-Operationen |
| NG-079 | Netzwerk-DataFlow |
| NG-080 | Wiederverbindung und Fehlerbehandlung |

**Abnahme:** SMB/UNC-Hosts und Transfers funktionieren; Verbindungsabbrüche blockieren nicht VR und verursachen keinen Datenverlust.

## Phase 10 – Polish & Performance · 1.0.0-beta

**Modellstrategie:** Sol High; Astra High für Optimierung; Terra Medium für Designkontrolle. **Arbeitspakete:** 5–7.

| Ticket | Aufgabe |
| --- | --- |
| NG-081 | Material- und Shaderdesign |
| NG-082 | Beleuchtung und Partikel |
| NG-083 | Holografisches UI |
| NG-084 | Spatial Memory erweitern |
| NG-085 | Sound und Musik |
| NG-086 | GPU-Instancing und Object Pooling |
| NG-087 | Profiling |
| NG-088 | Grafikeinstellungen |
| NG-089 | Deutsch und Englisch |
| NG-090 | VR-Tutorial |
| NG-091 | Barrierefreiheit und VR-Komfort |

**Abnahme:** Designreferenz, Lesbarkeit, Komfort, Lokalisierung und Performance auf Zielhardware geprüft.

## Phase 11 – Public Release · 1.0.0

**Modellstrategie:** Astra High für Review; Sol Medium für Release; Luna Medium für Dokumentation. **Arbeitspakete:** 4–5.

| Ticket | Aufgabe |
| --- | --- |
| NG-092 | Code- und Sicherheitsreview |
| NG-093 | Regressionstests |
| NG-094 | Release Candidates |
| NG-095 | Windows-Installer |
| NG-096 | Freeware- und Drittanbieter-Lizenzen |
| NG-097 | Benutzerhandbuch |
| NG-098 | Projektwebseite |
| NG-099 | Marketingmaterialien und Trailer |
| NG-100 | Veröffentlichung |

**Abnahme:** Sicherheitsreview, Regressionstests, Lizenz- und Namensprüfung sowie Installations- und Freigabeprozess abgeschlossen.

## Release- und Git-Strategie

`main` für stabile Stände, `develop` für integrierte Entwicklung, `feature/ng-xxx-description` und `fix/ng-xxx-description` für freigegebene Aufgaben. Zusammengehörige Änderungen per Pull Request, sobald ein Remote freigegeben wurde. Versionsnummern nur bei tatsächlichen Meilensteinen erhöhen. Vorabversionen als `0.1.0-alpha.1`, `1.0.0-beta.1`, `1.0.0-rc.1`; Produktrelease `1.0.0`.

Bis einschließlich 0.3.0 werden simulierte Daten verwendet. Version 0.4.0 führt die lesende Dateisystemnavigation ein; externes Öffnen ist eine ausdrücklich ausgelöste Aktion und darf nicht als Garantie für schreibgeschütztes Verhalten der externen Anwendung gelten. Schreibzugriffe erst nach den Sicherheitsprüfungen und entsprechender Freigabe. Remote-Integration in Phase 9.
