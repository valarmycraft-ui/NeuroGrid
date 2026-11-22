# NeuroGrid

**Immersive File System**

> Don't browse your files. Enter your data.

NeuroGrid ist ein geplantes immersives Dateisystem für PCVR. Verzeichnisse werden als greifbare Kisten und begehbare Räume erfahrbar. Im DataBag vorgemerkte Kopier- und Verschiebeaufträge werden beim Ablegen ausgelöst. DataFlow zeigt den messbaren Transferfortschritt als räumlichen Pfad.

Zielumgebung ist Windows 11 x86-64 mit SteamVR und Meta Quest 3 als PCVR-Headset. Das Vertriebsmodell ist Freeware. Open-Source-Status und Lizenzbedingungen sind offen.

## Projekt öffnen

1. In Unity Hub den vorhandenen Projektordner aufnehmen und mit Unity **6000.0.62f1** (Revision `f99f05b3e950`) öffnen.
2. Die Paketauflösung mit `Packages/manifest.json` und `Packages/packages-lock.json` abschließen lassen.
3. `Assets/Scenes/SampleScene.unity` öffnen. Sie ist im Windows-Plattformprofil als Build-Szene aktiviert.

| Bestandteil | Festgelegte Version |
| --- | --- |
| Universal Render Pipeline | 17.0.4 |
| Input System | 1.14.2 |
| Unity Test Framework | 1.6.0 |
| Unity Pipeline | 1.0.1 |
| Unity-CLI | 1.0.1 |

## Dokumentation

| Thema | Datei |
| --- | --- |
| Arbeitsregeln | [AGENTS.md](AGENTS.md) |
| Etappen und Freigaben | [ROADMAP.md](ROADMAP.md) |
| Änderungen | [CHANGELOG.md](CHANGELOG.md) |
| Ist-Stand, CLI und Git | [DEVELOPMENT_STATUS.md](DEVELOPMENT_STATUS.md) |
| Produktidee und Bedienabläufe | [CONCEPT.md](docs/CONCEPT.md) |
| Module, Daten und Abhängigkeiten | [ARCHITECTURE.md](docs/ARCHITECTURE.md) |
| Visuelle Gestaltung | [DESIGN_GUIDELINES.md](docs/DESIGN_GUIDELINES.md) |
| VR-Komfort | [VR_COMFORT.md](docs/VR_COMFORT.md) |
| Regeln für Dateioperationen | [FILE_SAFETY.md](docs/FILE_SAFETY.md) |
| Prüfszenarien | [TEST_PLAN.md](docs/TEST_PLAN.md) |
| Unity-Tests und Windows-Build | [BUILD_GUIDE.md](docs/BUILD_GUIDE.md) |

Lokale Entwicklungsaufträge laufen auf Feature-Branches von `develop`. Das MXC-Profil `neurogrid` unterstützt lokale Git-Commits und die Verbindung der Unity-CLI zum laufenden Editor.

## GitHub und Foundation 0.0.1

`origin` verweist auf das [private NeuroGrid-Repository](https://github.com/valarmycraft-ui/NeuroGrid). `main` enthält die freigegebenen Stände, `develop` den integrierten Entwicklungsstand. Änderungen für freigegebene Arbeitspakete entstehen auf Feature-Branches von `develop`. Für freigegebene Integrationen auf GitHub Pull Requests mit Review und den vorhandenen Prüfungen verwenden. Vor einem Push den Inhalt auf vertrauliche Dateien und generierte Ausgaben prüfen.

0.0.1 ist der interne technische Foundation-Meilenstein. Editor- und Batch-Build für Windows x86-64, 18 EditMode-Tests und der manuelle Start des Editor-Builds wurden erfolgreich abgenommen. Der [Build-Leitfaden](docs/BUILD_GUIDE.md) dokumentiert die 186 bekannten Build-Warnungen. Sichtbarkeit, endgültige Lizenz und Open-Source-Status bleiben Gegenstand einer gesonderten Entscheidung vor einer öffentlichen Freigabe.

## Zielbild und Referenzhardware

NeuroGrid ist ein vollwertiger immersiver VR-Dateimanager, keine Spielsimulation. Matrix Hub und Matrix Warp verbinden Hosts; DataExpand und DataCollapse machen Verzeichnisse durch zweihändige Gesten zu begehbaren Räumen nach dem Bigger-on-the-Inside-Prinzip. Weitere Werkzeuge ergänzen die klassische Dateiverwaltung. Siehe [Produktkonzept](docs/CONCEPT.md).

- Plattform: Windows 11 x86-64, PCVR, SteamVR als OpenXR-Runtime, Quest 3 mit Touch Plus Controllern; keine native Quest-Standalone-App.
- Geplant: OpenXR und XR Interaction Toolkit ab Phase 1, Unity Input System; aktuell noch keine XR-Implementierung.
- Referenz: Intel Core i5-11400F, NVIDIA RTX 3060 12 GB und Quest 3. Ziel: stabile 90 FPS bei 90 Hz und geeigneter Renderauflösung (noch nicht gemessen).
- Oberfläche: Deutsch und Englisch; technische Dokumentation Deutsch, Code Englisch.
- Sekundärer Claim: Jack into your filesystem.
- [Visuelle Designreferenz](docs/design-reference.png). Die Veröffentlichung als Freeware ist geplant; keine Lizenzentscheidung oder öffentliche Freigabe erfolgt.

## Räumliches Bedienkonzept (geplant)

Für die späteren Datenräume sind **AlphaShelves** mit Normal- und Kompaktansicht, **Progressive DataExpand** mit beim Loslassen dauerhaft geöffneter Miniatur, **Spatial Reset**, **DataSelect**, ein kontextuelles **Action Wheel** und der **Spatial Atlas** konzeptionell festgelegt. Die vollständige Spezifikation einschließlich Komfort- und Sicherheitsregeln sowie unveränderter NG-Ticketzuordnung steht in [docs/SPATIAL_INTERACTION_SPEC.md](docs/SPATIAL_INTERACTION_SPEC.md). Die Funktionen sind **nicht Bestandteil der bislang abgenommenen Builds**.
