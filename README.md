# DJ Recording Studio

Eigenständige Windows-Anwendung zur Aufnahme, Dokumentation und Nachbearbeitung von DJ-Sets. Der erste Integrationsfall ist DDJ‑FLX4 mit rekordbox im Performance-Modus. Das Projekt hat ein eigenes Repository und keine Abhängigkeit zum Airdox-Editor.

## Stand am 15. November 2026

Phase 0 und 1 umfassen **15 von 100 gewichteten Projektpunkten**. Windows erkennt den DDJ‑FLX4 als Audio-Capture-, Audio-Render- und MIDI-Gerät. Installiert ist rekordbox 7.2.16.0342. Der digitale Master wurde in Phase 2 über PC MASTER OUT am separaten Synaptics-Ausgang aufgenommen und anhand eines Stereo-Testtracks geprüft. CUE-Trennung, physischer Master und störungsfreier Parallelbetrieb unter Last sind noch offen. Für die Live-Tracklist bleibt der belastbare Zugriff auf Trackidentität und Wiedergabestatus je Deck der kritischste offene Punkt. [Windows-Messprotokoll](docs/phase-2.md) · [AlphaTheta OBS-Anleitung für Windows](https://rekordbox.com/en/support/faq/operation-hints-6/#faq-q600186)

| Phase und Aufgabe | Zuständig | Gewicht | Status | Ergebnis und Nachweis | Offen |
|---|---|---:|---|---|---|
| 0 Arbeitsumgebung | Orchestrator | 5 | Abgeschlossen | Windows, Hardwareerkennung, Werkzeuge, Agenten und Git lokal geprüft. [Journal](docs/journal.md#phase-0) | Praktische Audioprüfung in Phase 2. |
| 1 Recherche und Gegenprüfung | Recherche, Verifikation, Qualität, Orchestrator | 10 | Abgeschlossen | [Quellen, offene Anforderungen und Risikomatrix](docs/recherche.md), [Versuchsplan](docs/machbarkeit.md) | Kritische Aussagen als Hypothesen für Phase 2 erfasst. |
| 2 Machbarkeit | Machbarkeit, Verifikation, Test-Engineering | 20 | In Bearbeitung | [Versuchsplan](docs/machbarkeit.md) und [Windows-Messprotokoll](docs/phase-2.md). Rekordbox-Master am gespiegelten PC-Ausgang erfasst. MIDI-Leerlauf und Datei-Fehlerfälle geprüft. | CUE- und Fremdtontrennung, Abgleich mit physischem FLX4-Ausgang, Lasttests, Trackdaten und vollständige Wiederherstellung. |
| 3 Architektur | Architektur, Qualität | 10 | Offen | Entscheidungen nach Machbarkeitsnachweisen | Schnittstellen, Technologie, Fehler- und Datenmodell. |
| 4 Kernentwicklung | Audio, Controller/rekordbox, Track-Erkennung, Export | 25 | Offen | Geplante Unit- und Integrationstests | Aufnahme, Wiederherstellung, Export und Tracklist. |
| 5 Oberfläche | UI, Mini-Editor | 10 | Offen | Geplanter Windows-GUI-Workflow | Aufnahmebedienung, Pegel, Waveform, Korrektur und Schnitt. |
| 6 Integration und QA | Test-Engineering, Praxistest, Qualität | 15 | Offen | Geplante Windows- und FLX4-Abnahme | A/B-Messungen, Fehlerszenarien, Coverage und Regression. |
| 7 Bereitstellung | Windows-Build und Installation, Qualität | 5 | Offen | Geplanter Installer- und Starttest | Reproduzierbarer Release-Build, Installer und Versionsbericht. |

Die Gewichte sind eine Aufwandsschätzung des Orchestrators. Der Fortschritt summiert ausschließlich die Gewichte abgeschlossener Phasen. Dokumentation und Journal führt der Orchestrator mit den Ergebnissen der jeweils zuständigen Agenten fort.

## Projektstruktur

```text
README.md                 Projektübersicht und gewichteter Fortschritt
docs/recherche.md        Quellen, Gegenprüfung, offene Anforderungen und Risiken
docs/machbarkeit.md      Versuchsreihenfolge, Abnahme, Eskalation
docs/phase-2.md          Gemessene Ergebnisse und offene Hardwareabnahme
docs/journal.md          Arbeitsumgebung, Entscheidungen, Befunde und Versionshistorie
prototypes/              Isolierte Windows-Machbarkeitsproben
```

Für spätere Phasen sind `src/`, `tests/` und `packaging/` vorgesehen. Rohaufnahmen, Screenshots und Logs bleiben lokal in `artifacts/`. Nachweise im Repository verwenden bereinigte Messwerte, synthetische Fixtures und Verweise ohne private Dateipfade oder Zugangsdaten.
