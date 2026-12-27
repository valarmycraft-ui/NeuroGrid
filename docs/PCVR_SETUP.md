# NeuroGrid PCVR einrichten und abnehmen

## Entwicklungsstand

`0.1.0-alpha.2` erweitert dieselbe Testszene um Controller und Cyberhandschuhe. Buildpfad, Diagnose und physische Abnahme für Phase 1B stehen in der [Controller-Anleitung](CONTROLLER_INPUT.md). Die dokumentierte Abnahme von NG-007 bezieht sich auf `0.1.0-alpha.1`.

`0.1.0-alpha.1` ist der Windows-x86-64-Entwicklungsbuild für NG-007. Unity 6000.0.62f1 und die PC-URP-Konfiguration aus der Foundation sind die Grundlage.

| Unity-Paket | Version | Verwendung |
| --- | --- | --- |
| `com.unity.xr.openxr` | 1.16.1 | OpenXR-Loader und Interaktionsprofil |
| `com.unity.xr.management` | 4.5.3 | Automatische XR-Initialisierung unter Standalone |
| `com.unity.xr.core-utils` | 2.5.3 | XR Origin und Bodenreferenz |
| `com.unity.xr.legacyinputhelpers` | 2.1.12 | Transitive Paketabhängigkeit |

Unity führt OpenXR 1.16.1 und XR Plugin Management 4.5.3 als freigegebene Versionen für Unity 6000.0. Der Package Manager hat die aufgeführten Versionen für dieses Projekt aufgelöst. [OpenXR in Unity 6000.0](https://docs.unity3d.com/6000.0/Documentation/Manual/com.unity.xr.openxr.html) · [XR Plug-in Management](https://docs.unity3d.com/6000.0/Documentation/Manual/com.unity.xr.management.html)

- **Project Settings > XR Plug-in Management > Standalone** verwendet `OpenXR` mit Initialisierung beim Start. Standalone verwendet das OpenXR-Profil **Oculus Touch Controller** und das optionale Profil **Meta Quest Touch Plus Controller** auf Runtimes mit geeigneter Erweiterung. Die Kopfpose bleibt an das HMD gebunden. Die Controller verwenden eigene Action Maps.
- **Project Settings > Player > Windows** verwendet Direct3D 11. **OpenXR > Render Mode** ist **Single Pass Instanced**. Die Kamera verwendet die vorhandene PC-URP-Pipeline mit deaktiviertem Post-Processing und Clipping bei 0,08 m und 35 m. [OpenXR-Projektkonfiguration](https://docs.unity3d.com/Packages/com.unity.xr.openxr@1.16/manual/project-configuration.html)
- `XRTestScene` startet mit einem unskalierten XR Origin, der Floor-Tracking anfordert, und einer einzigen Kamera. Der Boden liegt bei Y=0. Eine Unity-Einheit entspricht einem Meter. Beim Start zeigt dieselbe Kamera horizontal auf den NEUROGRID-Schriftzug. Der feste Szenenanker liegt auf 1,65 m Augenhöhe. Erst ein laufendes XR-Display und ein getracktes HMD mit gültiger Position und Rotation aktivieren den Tracked Pose Driver und Stereo-Rendering. Nach der Übergabe bleibt die Pose in Unitys Tracking-Verwaltung, auch bei kurzem Trackingverlust. Für eine erneute Desktop-Startprüfung den Player neu starten.
- Das cyanfarbene Bodenraster hat Meterabstände. Goldene und violette Referenzkörper, ein dunkler Hintergrund und der statische NEUROGRID-Schriftzug geben Bezugspunkte in verschiedenen Höhen und Entfernungen. Die Szene hat keine künstliche Kamerabewegung. Ab `alpha.2` animieren die Controllereingaben die Handschuhe.
- Die Project Validation ergab keine Fehler. Offen bleiben zwei optionale Hinweise zum PoseControl-Typ und zur StickControl-Layout-Option. Beide betreffen die Input-Migration und werden bei der Controller-Integration bewertet.

## Quest 3 und SteamVR

1. Quest 3 für PCVR mit Windows verbinden und SteamVR starten. SteamVR muss das HMD als verbunden melden.
2. In **SteamVR > Settings > OpenXR** prüfen, ob SteamVR die aktive OpenXR-Runtime ist. Die lokale Windows-Registrierung zeigte auf SteamVR. Die Einstellung wird vom Projektverantwortlichen verwaltet.
3. `Builds/Windows/0.1.0-alpha.1/NeuroGrid.exe` starten. Die Anwendung soll im Headset erscheinen. Beide Augen sollen das Bodenraster, die Referenzkörper und den Schriftzug ohne auffällige Darstellungsfehler sehen.
4. Den Kopf langsam drehen und sich seitlich sowie nach vorn bewegen. Rotation und Perspektive sollen der realen Kopfpose folgen. Bodenhöhe, der Ein-Meter-Würfel und die Rasterabstände sollen plausibel wirken. Die Szene soll bei ruhigem Kopf stabil bleiben. Wenn möglich im Sitzen und Stehen prüfen.
5. Bei der gewählten Bildwiederholrate Framezeiten und Reprojektion in SteamVR erfassen. Das langfristige 90-Hz-Ziel wird auf Referenzhardware geprüft. Den Player regulär über das Windows-Fenster beenden und das Ende der VR-Sitzung kontrollieren.
6. Zusätzlich ohne verbundenes Headset prüfen, ob die Desktop-Ansicht ruhig bleibt und sich der Player schließen lässt. Bei Darstellungsfehlern, Trackingverlust oder Unwohlsein den Versuch beenden und Aufbau sowie Beobachtung festhalten.

Der Projektverantwortliche hat den korrigierten Entwicklungsbuild `0.1.0-alpha.1` in beiden Startfällen abgenommen. Mit Quest 3 und SteamVR funktionieren Headset-Tracking und räumliche Darstellung. Ohne verbundenes Headset funktioniert der Desktop-Fallback mit horizontal ausgerichteter Kamera. NG-007 ist **abgeschlossen**. Quantitative Framezeit- und Reprojektionsmessungen stehen aus. Erstellung und Logs des Players beschreibt der [Build-Leitfaden](archiv/BUILD_GUIDE.md).

In größerer Entfernung erschienen cyanfarbene Rasterlinien im Headset unterbrochen und pixelig. Die vermutete Ursache ist Subpixel-Aliasing. Das Raster bleibt für NG-007 unverändert. Für NG-013 sind entfernungsabhängige Rasterdarstellung, Antialiasing und sanftes Ausblenden feiner Linien unter Berücksichtigung der VR-Performance vorgemerkt.
