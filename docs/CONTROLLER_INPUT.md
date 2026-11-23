# Controller und Cyberhandschuhe

NG-008 und NG-009 · Windows x86-64 · Quest 3 über SteamVR/OpenXR

## Interaktionsprofile

In den Standalone-OpenXR-Einstellungen sind **Oculus Touch Controller Profile** (`/interaction_profiles/oculus/touch_controller`) und **Meta Quest Touch Plus Controller Profile** (`/interaction_profiles/meta/touch_controller_plus`) aktiviert. Das Touch-Plus-Profil von Unity OpenXR 1.16.1 verlangt die optionale Erweiterung `XR_META_touch_controller_plus`. Bei der lokalen Abfrage aus der Entwicklungsumgebung meldete der SteamVR-Loader diese Erweiterung nicht. Die Paketimplementierung überspringt in diesem Fall die Initialisierung des optionalen Profils. Bei kompatibler Runtime-Zuordnung funktionieren dieselben Bindings mit dem Oculus-Touch-Layout. Das tatsächlich benutzte Layout und die Ausgabe der Menütaste werden im Headset geprüft.

## Eingabe und Tracking

`QuestControllers.inputactions` enthält die Maps `LeftHand` und `RightHand`. Die Bindings folgen dem Muster `<XRController>{LeftHand}/…` bzw. `<XRController>{RightHand}/…`. Beide Profile stellen die folgenden Controls bereit.

| Action | Control | Wert |
| --- | --- | --- |
| Position | `devicePosition` | Grip-Position in Metern |
| Rotation | `deviceRotation` | Grip-Rotation als Quaternion |
| TrackingState | `trackingState` | Position- und Rotationsflags |
| IsTracked | `isTracked` | Getrackt |
| Trigger, Grip | `trigger`, `grip` | Analogwert 0–1 |
| Thumbstick, ThumbstickClick | `thumbstick`, `thumbstickClicked` | Vector2 und Klick |
| PrimaryButton, SecondaryButton | `primaryButton`, `secondaryButton` | Links X/Y, rechts A/B |
| Menu | `menu` | Nur links, falls vom Laufzeitsystem geliefert |

Jeder Anker aktiviert seine eigene Map und liest Pose und Tasten aus demselben durch die Bindings aufgelösten Gerät. Bei fehlender oder nur teilweiser Pose, nicht endlichen Werten oder ungültiger Rotation verschwindet der sichtbare Teil der Hand. Die nächste vollständige Pose wird vor dem Einblenden angewendet. Die Anker sitzen unter `XR Origin/Camera Floor Offset` als Geschwister der Kamera. Ein laufendes XR-Display ist Voraussetzung für die Sichtbarkeit. Im Desktop-Modus bleibt die vorhandene Kamerakonfiguration zuständig.

Die Diagnose erscheint mit der linken Menütaste, sofern verfügbar, oder **F8** im fokussierten Spielfenster. Dieselbe Eingabe blendet sie vollständig aus. Sie steht rund 1,6 m entfernt rechts unterhalb der Blickmitte und bleibt an ihrer Position, bis sie erneut eingeblendet wird. Angezeigt werden je Hand **verbunden**, **Tracking gültig/ungültig**, **Trigger und Grip (0–1)**, **Stick X/Y**, **Stick-Klick** und **Primär-/Sekundärtaste**. »Verbunden« bezeichnet ein aktives, vom Input System aufgelöstes Gerät. SteamVR kann ein Gerät während einer Trackingunterbrechung weiterhin melden. Die Werte werden nur in der Ansicht angezeigt.

## Handschuhe und Fingerpose

Unter `Assets/NeuroGrid/XR/Persona` liegen austauschbare linke und rechte Prefabs mit `HandRoot / Palm / Thumb, Index, Middle, Ring, Pinky`. Der Daumen hat zwei, die übrigen Finger haben je drei Gelenke. Die leichten, texturlosen Meshes nutzen gefaste Graphit- und Metallplatten über mattschwarzen Gelenken, cyanfarbene Leiterbahnen und einen kleinen violetten Akzent an der Manschette.

Die Modellachsen zeigen mit +Z zu den Fingerspitzen und mit +Y zum Handrücken. Im bisher verwendeten Offset zeigte das Modell-+Z zu Grip-+Y. Im Quest-3-Test wiesen die Finger dadurch zum Benutzer. Die Korrektur dreht beide Modelle um 180° um die lokale Grip-Z-Achse. Damit zeigt Modell-+Z zu Grip-−Y. Die Richtung vom kleinen Finger zum Daumen behält ihre positive Grip-Z-Komponente. Der Handrücken zeigt links zu Grip-−X und rechts zu Grip-+X. Die Handflächen weisen jeweils in die Gegenrichtung. [OpenXR-Spezifikation zur Grip-Pose](https://registry.khronos.org/OpenXR/specs/1.1/html/xrspec.html#semantic-paths-grip-pose)

| Exemplar in der XRTestScene | Bisherige Rotation X / Y / Z | Korrigierte Rotation X / Y / Z |
| --- | --- | --- |
| Left Cyberglove | 270° / 270° / 0° | 90° / 270° / 0° |
| Right Cyberglove | 270° / 90° / 0° | 90° / 90° / 0° |

Die Winkel sind die lokalen Euler-Winkel im Unity-Inspector. Zur Feinjustierung unter `XR Origin / Camera Floor Offset / Left Controller` bzw. `Right Controller / Tracked Content` das jeweilige Handschuh-Exemplar wählen und dessen **Transform > Rotation** ändern. Die Korrekturen sind separate Szenen-Overrides. Unity kann dieselbe Rotation mit äquivalenten Euler-Winkeln darstellen.

Der separate Testbuild liegt unter `Builds/Windows/0.1.0-alpha.2-glove-orientation-test/NeuroGrid.exe`. In der Quest 3 beide Controller natürlich halten und auch nach innen und außen drehen. Fingerrichtung, Handrücken, Handfläche und Daumenseite mit der realen Hand vergleichen. Anschließend Point, Trigger, Grip und beide Lichtreaktionen prüfen. Bei einem verdeckten Controller soll der Handschuh bis zur Rückkehr gültigen Trackings verschwinden.

- **Relaxed** hält bei neutralen Eingaben eine leichte Fingerkrümmung.
- **Point** über X bzw. A streckt den Zeigefinger bei offenem Trigger. Die anderen Finger bleiben leicht gekrümmt.
- **Grip** schließt Mittel-, Ring- und kleinen Finger mit dem analogen Gripwert.
- **Trigger** krümmt den Zeigefinger mit dem analogen Triggerwert und färbt seinen Cyanstreifen dezent gold.
- **Fist** ergibt sich aus weitgehend gedrücktem Trigger und Grip. Der Daumen folgt einer modellierten Ruhe- und Kontaktpose. Der Druck auf Grip verstärkt den Cyanstreifen am Handrücken.

Die Winkelübergänge und das Lichtfeedback werden zeitabhängig geglättet. Die Hand wird unterhalb von 23 cm Abstand zwischen Kameraposition und Grip-Pivot ausgeblendet und erscheint ab 27 cm wieder. Die Handpose ist aus Controllereingaben abgeleitet. Touch-Sensorik, Fingertracking, Haptik und Objektgreifen sind für diese Umsetzung nicht erforderlich.

## Physische Abnahme

Der Projektverantwortliche hat Phase 1B am 23. November 2026 auf Windows 11 mit Meta Quest 3 über SteamVR/OpenXR abgenommen. NG-007 startete mehrfach vollständig mit stabilem Kopftracking und raumfester Welt ohne F8. Die F8-Diagnose ließ sich ohne Beeinträchtigung umschalten. Für NG-008 und NG-009 sind getrennte Controllersteuerung, korrigierte Handschuhausrichtung und die Fingeranimationen bestätigt. Quantitative Framezeiten und Reprojektion wurden im Abnahmebericht nicht angegeben. Die folgenden Schritte bleiben als Referenz für Wiederholungsprüfungen erhalten.

1. SteamVR als aktive OpenXR-Runtime prüfen und Quest 3 mit beiden Touch Plus Controllern verbinden. `Builds/Windows/0.1.0-alpha.2/NeuroGrid.exe` starten.
2. Kopf und Hände unabhängig bewegen. Prüfen, ob beide Hände ihrer jeweiligen Controller-Pose folgen. Hände drehen und die Lage von Handrücken, Handflächen und Daumen in mehreren realen Griffpositionen vergleichen. Eine nötige Kalibrierung je Hand festhalten. Das Schild, das Raster und die Stereoansicht im Sitzen und Stehen prüfen.
3. Diagnose einblenden. Jeweils einen Controller bedienen. Trigger und Grip langsam von 0 bis 1 bewegen, den Stick in beide Achsrichtungen bewegen und klicken. X/Y links und A/B rechts drücken. Nur die Zeile der verwendeten Hand soll reagieren. Linke Menütaste prüfen, falls SteamVR sie weitergibt, und anschließend die Diagnose ausblenden.
4. Beide Hände entspannt halten, mit X/A zeigen, Trigger und Grip zunächst getrennt und dann gemeinsam drücken. Zeigefinger, übrige Finger, Daumen, Faust und ruhige Farbübergänge prüfen. Eine Hand langsam ans Gesicht führen und wieder entfernen.
5. Einen Controller kurz verdecken und anschließend aus- und wieder einschalten. Seine Hand soll bei ungültigem Tracking verschwinden und an der aktuellen Pose wieder sichtbar werden. Die andere Hand und das HMD sollen weiter reagieren. Die Diagnose unterscheidet »verbunden« und »Tracking gültig«.
6. In SteamVR Bildwiederholrate, Auflösung, GPU-Framezeiten und Reprojektion bei ruhenden und bewegten Händen erfassen. Nach dem regulären Schließen zusätzlich ohne verbundenes Headset starten und eine horizontale Desktop-Ansicht ohne Handschuhe prüfen. Bekannte Raster-Auffälligkeiten separat als NG-013 erfassen.

## Nachprüfung Kopftracking

Der Projektverantwortliche hat mit Meta Quest 3 über SteamVR/OpenXR bestätigt, dass freie Kopfbewegung und normale räumliche Umschau wieder möglich sind. Die abschließende Prüfung einschließlich Controller und Handschuhen ist im Abschnitt zur physischen Abnahme dokumentiert.

1. Quest 3 und SteamVR vollständig verbinden, bis die OpenXR-Umgebung bereit ist. `Builds/Windows/0.1.0-alpha.2-xr-tracking-test/NeuroGrid.exe` starten. Der frühere `alpha.2` liegt im ursprünglichen Ordner.
2. Vor dem NEUROGRID-Schild den Kopf langsam nach links und rechts drehen sowie seitlich verschieben. Schild, Raster und Referenzkörper müssen im Raum stehen bleiben und perspektivisch auf die Bewegung reagieren. Beide Handschuhe getrennt bewegen und Eingaben prüfen.
3. Mit F8 oder der linken Menütaste die Diagnose öffnen. Im stabilen Betrieb sollen **OpenXR**, **XR-Display**, **HMD erkannt**, **Tracking**, **Pose Driver**, **XR-Freigabe** und **Stereo** jeweils aktiv sein. **Kameras** soll 1 anzeigen. HMD-Lokalpose und Kameraweltpose folgen der Bewegung. Position und Rotation des Origin bleiben fest. Die Rotationen werden in Grad angezeigt.
4. Bei einer Trackingunterbrechung erscheint eine Statusanzeige, soweit SteamVR noch Frames annimmt. Sobald die Kamera wieder eine gültige Pose übernimmt, kehrt die Welt zurück. Bei wiederholter instabiler Ansicht den Versuch abbrechen. Zeitpunkt, angezeigte Statuswerte und den zugehörigen Player-Log-Abschnitt festhalten.
5. Ohne HMD separat starten. Die Kamera soll horizontal ausgerichtet sein. F8 soll den Desktop-Zustand anzeigen.

## Erststart ohne F8 prüfen

Der Projektverantwortliche meldete beim vollständigen Erststart eine mit dem Kopf mitwandernde Welt. Nach dem ersten F8-Druck blieb die Welt stabil, auch nachdem die Anzeige wieder ausgeblendet wurde. Dieser Befund betrifft den Startpfad. Die frühere physische Nachprüfung hatte die Umschau im laufenden Player bestätigt.

F8 schaltet im Anwendungscode ausschließlich das Diagnose-Canvas. Der installierte Input-System-Pose-Driver unterbindet Unitys automatische XR-Kameranachführung in `Awake` nur für eine Kamera mit aktivem Stereo. In dieser Szene beginnt die Kamera mit deaktivierter URP-XR-Freigabe. Der Startpfad sichert die exklusive Pose-Steuerung deshalb beim Start des Displays und erneut beim ersten verfügbaren Stereo ab. Die Pose wird nach dem Input-Update des Pose Drivers geprüft. Erst dann erscheint die Welt. Ein ungültiger Sample blendet die Welt aus. Der Driver bleibt bei laufendem Display gebunden und übernimmt die nächste gültige Pose. Ein Windows-Player mit geladenem OpenXR kann auch ohne Fokus auf das Spiegelbild weiter aktualisieren. Welcher dieser Zustände beim früheren F8-Druck konkret wechselte, bleibt offen. Der korrigierte Erststart wurde im Headset bestätigt.

Den Testbuild `Builds/Windows/0.1.0-alpha.2-xr-startup-test/NeuroGrid.exe` verwenden und den Player zwischen den Versuchen vollständig schließen.

1. **A · Normaler Start.** Quest 3 und SteamVR vollständig verbinden. Die Anwendung mehrmals starten und sofort langsam den Kopf drehen und seitlich bewegen, ohne F8 zu drücken. Das Schild und die Referenzkörper sollen ab ihrer ersten Darstellung räumlich fest stehen.
2. **B · Verzögerter Start.** Mit noch nicht bereitem Headset starten. Wenn das XR-Display läuft, soll eine fehlende Pose zur Warteanzeige führen. Sobald eine gültige Pose übernommen wird, soll die Welt ohne Tastendruck erscheinen. Ohne initialisierten OpenXR-Loader bleibt der Desktop-Start verfügbar. Falls OpenXR Management den Loader beim Start nicht initialisieren kann, mit verbundenem Headset erneut starten.
3. **C · Diagnose und Fensterfokus.** F8 mehrfach ein- und ausschalten und den Kopf dabei langsam bewegen. Wenn möglich einmal den Fokus des Windows-Spiegelfensters wechseln und zum Player zurückkehren. Kopftracking und Kamerapose sollen ihre Funktion beibehalten. Bei erneutem Mitwandern Zeitpunkt vor und nach F8 festhalten.
4. **D · Cyberhandschuhe.** Beide Controller unabhängig bewegen. Ausrichtung, Eingaben, Fingeranimationen und Ausblenden bei Trackingverlust prüfen. Den Desktop-Start ohne Headset separat wiederholen.

Im Player-Log unter `%USERPROFILE%/AppData/LocalLow/DefaultCompany/NeuroGrid/Player.log` nach `[NeuroGrid XR Startup]` suchen und die Datei vor dem nächsten Start sichern. Die Einträge enthalten Zeit, Frame, Windows-Fokus, Loader, Display, HMD-Pose, Pose Driver, tatsächlich geprüfte Kamerapose, XR-Freigabe, Stereo und Culling-Maske. Automatische Einträge sind auf die ersten 20 Sekunden und höchstens 64 Zeilen begrenzt. Die ersten manuellen Diagnoseereignisse haben ein separates Limit und bleiben auch später verfügbar. Die früheren nativen OpenXR-Zeilen zum Sitzungszustand können zum Vergleich herangezogen werden.
