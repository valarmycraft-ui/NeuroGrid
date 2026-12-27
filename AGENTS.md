# NeuroGrid – Arbeitsregeln

NeuroGrid läuft unter Windows (Bildschirm und VR) und Linux (Bildschirm) aus derselben Quelle.

**Verbindlich** für Bedienung, Aussehen und Dateisicherheit sind `docs/SPATIAL_INTERACTION_SPEC.md`, `docs/CONCEPT.md`, `docs/DESIGN_GUIDELINES.md`, `docs/FILE_SAFETY.md` und der Abschnitt „So bleiben Dateien sicher“ in `README.md`.

- Beide Systeme müssen übersetzbar bleiben. Getrennt wird mit `UNITY_STANDALONE_WIN` und `UNITY_STANDALONE_LINUX`.
- Vor dem Zusammenführen laufen die Tests: `tools/test.sh` unter Linux, `tools\build.ps1 -Test` unter Windows. Tests werden nicht abgeschwächt.
- Tests und Probeläufe arbeiten nur in eigenen Testordnern, nie mit echten Dateien, dem echten Papierkorb oder den echten Einstellungen (`NEUROGRID_DATA`).
- Unity ändert beim Öffnen `Assets/XR/Settings/OpenXR Package Settings.asset`. Diese Änderung nicht einchecken.
- Es gibt nur `main` und kurzlebige Zweige, die nach dem Zusammenführen gelöscht werden.

Stand, Entscheidungen und offene Punkte der Linux-Fassung: [docs/LINUX_STAND.md](docs/LINUX_STAND.md). `docs/archiv/` enthält überholte Unterlagen und gilt nicht mehr.
