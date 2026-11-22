# Softwarearchitektur

## Verantwortlichkeiten

| Modul | Verantwortung |
| --- | --- |
| Core | Reine C#-Modelle, Provider-Schnittstellen, Host- und Eintragsreferenzen, Operationsaufträge, Transfermesswerte und Ergebniszustände. |
| FileSystem | Implementiert die Provider-Verträge. Der simulierte Provider liefert kontrollierte Hierarchien und Transferereignisse. Ein späterer Windows-Provider kapselt Betriebssystemzugriffe, Pfadauflösung und Schutzregeln. |
| Hosts | Wählt und verwaltet die vom Provider angebotenen Einstiegspunkte. |
| Navigation | Verwaltet aktiven Host, Pfad und Rückkehrhistorie. Bereitet das Ziel vor und übernimmt den Wechsel nach erfolgreicher Bereitschaftsmeldung. |
| FractalRooms | Ordnet Verzeichniseinträge der Raumdarstellung zu und bereitet Zielräume vor. Unity baut nur die benötigten Raumansichten auf. |
| DataBag | Hält Quellreferenzen und Kopier- oder Verschiebeabsichten. Ablegen erzeugt nach erneuter Validierung einen Operationsauftrag. |
| DataFlow | Leitet den Darstellungszustand aus den Transfermesswerten und Operationsergebnissen ab. |
| Interaction, Persona | Übersetzen Eingaben und Greifgesten in Bedienabsichten und liefern Referenzpunkte für die Darstellung. |
| Transitions, Rendering, UserInterface, Audio | Zeigen Raum-, Bedien- und Transferzustände und Rückmeldungen. Dateisystemzugriffe verbleiben bei den Providern. |

## Abhängigkeiten und Assembly-Grenzen

Der Projektaufbau in Unity verbindet Provider und Anwendungslogik am Einstiegspunkt. Der simulierte Provider und die Unity-Präsentation referenzieren Core. Die Präsentation arbeitet ansonsten über Core-Verträge und Anwendungszustände. Core kennt weder die Provider-Implementierungen noch Unity-Typen. Reine Anwendungslogik kann zunächst in Core liegen, während räumliches Layout und die Umsetzung in Unity-Objekte zur Präsentation gehören.

```mermaid
flowchart LR
    U[Unity-Präsentation und Einstiegspunkt] --> C[NeuroGrid.Core]
    U -->|Provider beim Start verbinden| S[Simulierter Provider]
    S --> C
    T[Separate Testassemblies] --> C
    T --> S
    P[PlayMode-Testassembly] --> U
```

- `NeuroGrid.Core` wird ohne Unity-Engine-Referenzen angelegt. Der Unity-freie simulierte Provider erhält eine eigene Assembly mit Abhängigkeit auf Core.
- Eine Unity-Präsentationsassembly bündelt Szenenanbindung, Eingabe, Ansichten und den Einstiegspunkt.
- EditMode-Tests referenzieren die benötigte Logik und den simulierten Provider. Eine separate PlayMode-Testassembly entsteht mit ersten Szenen- und Präsentationstests.
- Weitere Assemblies entstehen bei konkretem Bedarf. Die Abhängigkeiten bleiben azyklisch.

## Provider-Verträge

Eintragsreferenzen identifizieren Provider, Host und Eintrag. Anzeigenamen, normalisierte Pfade und Metadaten dienen der Darstellung und Prüfung. Der Provider löst Referenzen zum Zeitpunkt eines Zugriffs erneut auf. Ein Operationsauftrag enthält eine Korrelations-ID, Quellreferenz, Zielverzeichnis und Absicht. Er enthält bei Bedarf eine ausdrücklich gewählte Konfliktentscheidung.

Provider bieten asynchrone Host- und Verzeichnisabfragen sowie später die Ausführung von Operationen an. Abfragen und Transfers unterstützen Abbruch. Provider übersetzen erwartete Zugriffs-, Konflikt- und Verfügbarkeitsfehler in strukturierte Ergebnisse. Datei-I/O darf den Unity-Main-Thread nicht blockieren. Die Unity-Präsentation übernimmt Ergebnisse und verändert Unity-Objekte auf dem Main-Thread.

### Umsetzung in Phase 0B

| Assembly | Abhängigkeiten |
| --- | --- |
| NeuroGrid.Core | .NET-Basisbibliotheken. Unity-Engine- und automatische Plugin-Referenzen sind deaktiviert. |
| NeuroGrid.FileSystem.Simulated | NeuroGrid.Core und .NET-Basisbibliotheken. Unity-Engine- und automatische Plugin-Referenzen sind deaktiviert. |
| NeuroGrid.Tests.EditMode | NeuroGrid.Core, NeuroGrid.FileSystem.Simulated, UnityEngine.TestRunner, UnityEditor.TestRunner und die NUnit-Bibliothek des Test Frameworks. Auf den Editor beschränkt. |

`HostId` enthält die Provider- und Host-ID. `HostInfo` ergänzt Anzeigename und Verfügbarkeit. `EntryReference` ist die Basis für `DirectoryReference` und `FileReference`. Referenzen enthalten Host, Eintrags-ID und `FileSystemEntryKind`. `FileSystemEntry` ergänzt Anzeigename, logischen Pfad, Elternreferenz und optionale Metadaten. `null` steht bei Größe oder Änderungszeitpunkt für unbekannt oder nicht zutreffend. `0` steht bei der Dateigröße für eine bekannte Länge von null Byte. `DirectoryContents` liefert einen schreibgeschützten Schnappschuss der direkten Einträge.

`IFileSystemProvider` bietet `GetHostsAsync`, `GetRootAsync`, `GetDirectoryContentsAsync`, `GetEntryAsync` und `GetParentAsync`. Jede Methode akzeptiert einen `CancellationToken` und liefert `ProviderResult<T>` mit `ProviderStatus`. Ein bereits abgebrochener Token hat Vorrang und ergibt `Cancelled`. Die erfolgreiche Abfrage liefert einen Wert, beim leeren Verzeichnis eine leere Liste. Eine Elternabfrage am Stamm liefert `NoParent`. Unbekannte Hosts, fehlende Einträge oder eine unpassende Referenzart ergeben `NotFound`. Die Hostliste enthält auch nicht verfügbare Hosts. Abfragen für diese Hosts liefern `HostUnavailable`.

`SimulatedFileSystemProvider` greift über im Speicher aufgebaute Indizes auf `SimulatedFileSystemFixture` zu. Die Abfragen lösen Provider-, Host- und Eintrags-ID auf und liefern bereits abgeschlossene Tasks. Verzeichnisabfragen lesen ausschließlich den vorbereiteten Index der direkten Kinder. Logische Pfade sind Anzeigedaten. Das geschützte Verzeichnis erscheint in der Liste seines Elternverzeichnisses. Direkte Abfragen zu diesem Verzeichnis ergeben `AccessDenied`. Die Fixture lässt sich durch erneutes Erzeugen des Providers mit denselben IDs und Metadaten laden.

## Zustandsübergänge

- **Navigation.** Der bisherige Raum bleibt aktiv, während der Provider Einträge liefert und FractalRooms das Ziel vorbereitet. Nur die zuletzt gültige Anfrage darf den neuen Raum und die Rückkehrhistorie übernehmen. Fehler, Abbruch und verspätete Ergebnisse lassen den bestätigten Zustand intakt.
- **DataBag.** Einsammeln hält Quelle und Absicht fest. Ablegen startet die Validierung. Erst ein zulässiger Auftrag erreicht den Provider. Fehlgeschlagene Einträge bleiben mit ihrem Ergebnis für eine bewusste Wiederholung sichtbar.
- **DataFlow.** Jeder Auftrag erhält einen eigenen Zustand und Messwerte in übertragenen Bytes. Eine bekannte Gesamtgröße ermöglicht einen bestimmten Fortschritt. Bei unbekannter Gesamtgröße oder einer Operation ohne messbaren Bytefortschritt bleibt die Anzeige unbestimmt. Erfolg, Abbruch und Fehler folgen dem Provider-Ergebnis und berücksichtigen Teilergebnisse. Spätere Parallelität nutzt getrennte Zustände je Auftrag und koordiniert konkurrierende Ziele.

## Geplante Ablage

```text
Assets/
  Scenes/                         # vorhandene SampleScene
  Settings/                       # vorhandene Unity- und URP-Assets
  NeuroGrid/
    Core/
    FileSystem/Simulated/
    Presentation/                 # geplant
    Tests/EditMode/
    Tests/PlayMode/               # geplant
Packages/
ProjectSettings/
docs/
```

Fachliche Unterordner werden bei Implementierungsbedarf innerhalb dieser Grenzen angelegt. Die Phase-0A-Wiederaufnahme legt die Unity-Ordner und Assemblies konzeptionell fest.

## Ergänzende fachliche Module und Grenzen

| Modul | Verantwortung / Einordnung |
| --- | --- |
| Matrix Hub | Präsentation der vom Host-Manager angebotenen Einstiegspunkte; keine direkte Laufwerksabfrage aus der Szene. |
| DataExpand / DataCollapse | Gesten in Navigationsabsichten umwandeln; zustandsbasierter Übergang nach Zielbereitschaft, Abbruch ohne Commit des Navigationszustands. |
| MatrixTransitionSystem | Komfortable Hostübergänge; Render-/Audioeffekte getrennt von Lade- und Verbindungsvorgängen. |
| WindowsIntegration | Spätere Plattformadapter für Windows Shell, Papierkorb und externes Öffnen; ACLs und Plattformfehler über Provider/Anwendungsdienste. |
| DataScan | Asynchrone Suche, Filter, Sortierung und Ergebnisnavigation über Provider-Verträge. |
| DataInspect | Metadaten und Vorschauadapter; Ressourcen begrenzen, keine automatische Ausführung. |
| DataRecycler | Lösch- und Wiederherstellungsaufträge, Operationshistorie und explizit unterstützte Undo-Aktionen. |
| DataCompressor | Archivoperationen als validierte Aufträge; sichere Extraktion innerhalb der Zielwurzel. |
| Spatial Memory | Stabile Layout-Schlüssel je Host/Verzeichnis/Eintrag und persönliche Layoutdaten, unabhängig von Dateioperationen. |
| Settings | Komfort, Eingabe, Darstellung, Lokalisierung; keine geheimen Daten oder persönliche Pfade in versionierter Konfiguration. |

Transferwarteschlange und Operationskoordination sind Anwendungslogik: Quelle/Ziel validieren, Konflikte auflösen, Fortschritt und Ergebnis trennen. Operationen dürfen auch bei Raumwechsel weiterlaufen. Die Unity-Präsentation hält keine exklusiven Dateihandles und löscht keine Quelldaten. Lebensdauer von Aufträgen ist unabhängig von der aktuellen Raumansicht.

Phase 0B benötigt lediglich Core, simulierten Provider und passende EditMode-Tests; keine leeren Assemblies für sämtliche späteren Module. Provider-Verträge zuerst für Host- und Verzeichnisabfragen definieren und testen; Operationsverträge entsprechend konkretem Bedarf ergänzen. IDs, Fehlerfälle und Abbruch dürfen in der Simulation reproduzierbar sein. Die UI-/XR-Implementierung folgt ab Phase 1.

## PCVR-Einstieg in NG-007

`Assets/NeuroGrid/Scenes/XRTestScene.unity` enthält einen XR Origin aus XR Core Utilities, einen Bodenoffset und eine Kamera mit dem Tracked Pose Driver aus dem Input System. Die Input-Bindings beziehen Position, Rotation und Trackingzustand direkt vom HMD. `NeuroGrid.XR` kapselt den Desktop-Start und die einmalige Übergabe der Kamera an Unitys Tracking. Core und Dateisystem-Provider bleiben davon unabhängig. XR Plug-in Management startet den OpenXR-Loader für Windows. SteamVR stellt die Laufzeit systemseitig bereit. Die technischen Einstellungen stehen in der [PCVR-Einrichtung](PCVR_SETUP.md).

## Controller und Persona in Phase 1B

`NeuroGrid.XR` enthält die Unity-Adapter für Eingabe und Darstellung. `ControllerInput` löst die Controls aus der zugehörigen Input Action Map auf und liefert einen unveränderlichen `ControllerState` je Hand. `ControllerAnchor` aktualisiert die lokale Grip-Pose im Trackingraum und schaltet den getrackten Teil der Hierarchie abhängig von der Trackingqualität frei. `ControllerDiagnostics` liest denselben Zustand für ein ausblendbares World-Space-Panel.

`CybergloveDriver` übergibt die analogen Werte und die Zeigegeste an die separat testbare Poseberechnung `HandPose`. `CybergloveVisual` setzt die Pose an den Gelenken und Leuchtflächen des jeweiligen Prefabs um. Die Darstellung kann durch ein für dieselbe Grip-Pose ausgerichtetes Modell mit passenden Gelenkbindungen ausgetauscht werden. `NeuroGrid.Core` und der simulierte Provider kennen weiterhin keine XR-Typen. Die [Controller-Dokumentation](CONTROLLER_INPUT.md) beschreibt die Bindings und Modellachsen.
