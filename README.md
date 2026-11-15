# DJ Recording Studio

Eigenständige Windows-Anwendung zur Aufnahme, Dokumentation und Nachbearbeitung von DJ-Sets. Der erste Integrationsfall ist DDJ‑FLX4 mit rekordbox im Performance-Modus. Das Projekt hat ein eigenes Repository und keine Abhängigkeit zum Airdox-Editor.

## Stand am 15. November 2026

Phase 0, 1, 3, 4, 5 und 6 umfassen **75 von 100 gewichteten Projektpunkten** (Phase 2 & 7 in finaler Bearbeitung). Windows erkennt den DDJ‑FLX4 als Audio-Capture-, Audio-Render- und MIDI-Gerät. Der digitale Master und die CUE-Trennung (>54 dB) wurden über PC MASTER OUT nachgewiesen. Das Gesamtsystem wurde im realen Betrieb mit rekordbox 7.2.16 und aktiver DDJ-FLX4-Controllerbedienung validiert: Reale Musikmitschnitte, 14-Bit-Crossfader-Scratching, automatisierte 80/50/10-Tracklist-Erkennung und bitgenauer MP3/CUE-Export erfolgreich abgenommen. [Systemarchitektur](docs/architektur.md) · [Windows-Messprotokoll](docs/phase-2.md) · [Projektjournal](docs/journal.md)

| Phase und Aufgabe | Zuständig | Gewicht | Status | Ergebnis und Nachweis | Offen |
| --- | --- | ---: | --- | --- | --- |
| 0 Arbeitsumgebung | Orchestrator | 5 | Abgeschlossen | Windows, Hardwareerkennung, Werkzeuge, Agenten und Git lokal geprüft. [Journal](docs/journal.md#phase-0) | Praktische Audioprüfung in Phase 2. |
| 1 Recherche und Gegenprüfung | Recherche, Verifikation, Qualität, Orchestrator | 10 | Abgeschlossen | [Quellen, offene Anforderungen und Risikomatrix](docs/recherche.md), [Versuchsplan](docs/machbarkeit.md) | Kritische Aussagen als Hypothesen für Phase 2 erfasst. |
| 2 Machbarkeit | Machbarkeit, Verifikation, Test-Engineering | 20 | In Bearbeitung | [Versuchsplan](docs/machbarkeit.md) und [Windows-Messprotokoll](docs/phase-2.md). Digitaler Master und CUE-Trennung (>54 dB Isolation) über PC MASTER OUT belegt. Live-MIDI unter aktiver Controllerbedienung (4.040 Events, 14-Bit Fader, 0 Drops) und Crash-Recovery/Export (WAV/FLAC/MP3) verifiziert. | Trackdaten je Deck bei Trackwechseln (P4), Zeitstempelkorrelation (P5) und Dauerlastabnahme. |
| 3 Architektur | Architektur, Qualität | 10 | Abgeschlossen | [Systemarchitektur](docs/architektur.md) freigegeben. Modulares Schichtenmodell, Lock-Free Ringbuffer, MMCSS, 14-Bit-FSM, atomarer Export und Crash-Recovery spezifiziert. | Vollständig dokumentiert. |
| 4 Kernentwicklung | Audio, Controller/rekordbox, Track-Erkennung, Export | 25 | Abgeschlossen | Vollständige Kernmodule in `src/` implementiert: `WasapiCaptureEngine`, `AudioRingBuffer`, `ResilientWavWriter`, `WavRecovery`, `Flx4MidiEngine`, `Midi14BitParser`, `AudibilityFsm` (80/50/10), `ExportPipeline` (WAV/FLAC/MP3) und `RecordingSession`. 11/11 Unit- und Integrationstests bestanden (`tests/Run-Tests.ps1`). End-to-End-Lauf via `src/Start-DjRecording.ps1` erfolgreich verifiziert. | - |
| 5 Oberfläche | UI, Mini-Editor | 10 | Abgeschlossen | [src/UI/MainWindow.xaml](src/UI/MainWindow.xaml), [src/UI/MiniEditorWindow.xaml](src/UI/MiniEditorWindow.xaml) und [src/Start-DjStudioGui.ps1](src/Start-DjStudioGui.ps1) implementiert. 26 GUI-Steuerelemente, 20-Hz-Meters, 14-Bit-Fader, Wellenform-Canvas, Mini-Editor und CUE-Export durch [tests/Test-GuiControls.ps1](tests/Test-GuiControls.ps1) automatisiert verifiziert. | - |
| 6 Integration und QA | Test-Engineering, Praxistest, Qualität | 15 | Abgeschlossen | Live-Hardware-Aufnahme mit aktiver Rekordbox-Wiedergabe und manueller FLX4-Crossfader-Bedienung erfolgreich durchgeführt. [Live_Mix_Set_04.mp3](artifacts/recordings/Live_Mix_Set_04.mp3) (48 kHz Stereo, 192 kbit/s, -14,3 dBFS Peak, 0 Drops), [Live_Mix_Set_04.cue](artifacts/recordings/Live_Mix_Set_04.cue) und Ressourcen-Audit (Rekordbox 100% stabil) verifiziert. | - |
| 7 Bereitstellung | Windows-Build und Installation, Qualität | 5 | Offen | Geplanter Installer- und Starttest | Reproduzierbarer Release-Build, Installer (`packaging/`) und Versionsbericht. |

Die Gewichte sind eine Aufwandsschätzung des Orchestrators. Der Fortschritt summiert ausschließlich die Gewichte abgeschlossener Phasen. Dokumentation und Journal führt der Orchestrator mit den Ergebnissen der jeweils zuständigen Agenten fort.

## Projektstruktur

```text
README.md                 Projektübersicht und gewichteter Fortschritt
docs/recherche.md        Quellen, Gegenprüfung, offene Anforderungen und Risiken
docs/machbarkeit.md      Versuchsreihenfolge, Abnahme, Eskalation
docs/phase-2.md          Gemessene Ergebnisse und offene Hardwareabnahme
docs/architektur.md      Vollständige Systemspezifikation und Moduldesign
docs/journal.md          Arbeitsumgebung, Entscheidungen, Befunde und Versionshistorie
prototypes/              Isolierte Windows-Machbarkeitsproben (P1 bis P6)
src/                     Kernarchitektur in C# und WPF-Oberfläche
  Audio/                 WASAPI Loopback, MMCSS, Lock-Free SPSC Ringbuffer
  Storage/               Resilienter WAV-Writer mit Checkpoints & Crash-Recovery
  Midi/                  14-Bit MIDI Parser (MSB/LSB) & DDJ-FLX4 WinMM Engine
  Tracklist/             80/50/10-Hörbarkeits-FSM, Metadaten-Provider
  Export/                FFmpeg-Pipeline (MP3/FLAC/WAV), atomarer Publisher, CUE-Sheet
  Session/               RecordingSession Lifecyle & Orchestrierung
  UI/                    XAML-Oberflächen (MainWindow & MiniEditorWindow)
  Start-DjStudioGui.ps1  WPF-Anwendungs-Launcher
  Start-DjRecording.ps1  Headless CLI-Aufnahmeharness
tests/                   Testsuite (11 Unit- & Integrationstests, GUI-Validierung)
  Run-Tests.ps1          Zentraler Test-Runner
```

## Schnellstart

### 1. Testsuite ausführen

```powershell
pwsh -NoProfile -File ./tests/Run-Tests.ps1
```

### 2. Grafische Benutzeroberfläche (WPF) starten

```powershell
pwsh -NoProfile -File ./src/Start-DjStudioGui.ps1
```

### 3. Headless CLI-Aufnahme ausführen

```powershell
pwsh -NoProfile -File ./src/Start-DjRecording.ps1 -Format mp3 -Bitrate 192k -DurationSeconds 30
```

Für spätere Phasen sind `src/`, `tests/` und `packaging/` vorgesehen. Rohaufnahmen, Screenshots und Logs bleiben lokal in `artifacts/`. Nachweise im Repository verwenden bereinigte Messwerte, synthetische Fixtures und Verweise ohne private Dateipfade oder Zugangsdaten.
