# Roadmap

## Phase 0A · Projektbasis

| Ticket | Ergebnis für diese Wiederaufnahme | Abnahme |
| --- | --- | --- |
| NG-001 | Lokalen Unity-Bestand prüfen, Git-Regeln anlegen, Erstcommit auf `main` vorbereiten, `develop` anlegen und spätere GitHub-Einrichtung beschreiben. | Projektdateien einschließlich `.meta` und Lockdatei sind für Git erfasst, lokale Generatorausgaben ausgeschlossen. Der Status von Commit und Branch ist belegt. |
| NG-003 | Fachliche Module, Provider-Verträge, Abhängigkeitsrichtung und erste Assembly-Grenzen dokumentieren. | Szenarien, Zustandsübergänge und Verantwortlichkeiten lassen sich der Architektur zuordnen. |
| NG-005 | Die 13 vorgesehenen Dokumentations- und Git-Konfigurationsdateien bereitstellen. | Dokumente sind vollständig, intern verlinkt und stimmen mit dem Unity-Bestand überein. |

Die bestätigten Unity-Versionen bleiben die Basis. Den tatsächlichen Abschlussstand hält [DEVELOPMENT_STATUS.md](DEVELOPMENT_STATUS.md) fest.

## Phase 0B · Ausstehende Freigabe

Der konkrete Umfang wird im nächsten Auftrag festgelegt. Grundlage für erste Implementierungsschritte sind die freigegebenen Assembly-Grenzen, ein simulierter Provider und die zugehörigen EditMode-Prüfungen.

## Spätere Meilensteine · Reihenfolge ohne Terminbindung

1. Navigation, Hosts und FractalRooms mit simulierten Verzeichnissen erproben. Sicherer Raumwechsel und Rückkehr bilden die Abnahme.
2. DataBag und DataFlow mit simulierten Kopier- und Verschiebeaufträgen prüfen. Fehler, Abbruch und unbekannte Gesamtgröße müssen sichtbar und nachvollziehbar sein.
3. PCVR-Bedienung und Rauminszenierung auf der Zielhardware prüfen. Komfort und Messwerte auf konkreten Geräten protokollieren.
4. Windows-Dateisystemintegration auf dedizierten Testdaten einführen. Schreibzugriffe erst nach Nachweis der Regeln aus [FILE_SAFETY.md](docs/FILE_SAFETY.md) für den vorgesehenen Einsatz freigeben.
5. Mehrere gleichzeitige Transfers nach Einführung separater Transferzustände, Konfliktkoordination und Lastprüfungen unterstützen.
6. Freeware-Veröffentlichung vorbereiten. Distributionsbedingungen, Open-Source-Status und GitHub-Sichtbarkeit vor Freigabe entscheiden.
