# DJ Recording Studio

Eigenständige Windows-Anwendung zur Aufnahme, Dokumentation und Nachbearbeitung von DJ-Sets. Der erste Integrationsfall ist DDJ‑FLX4 mit rekordbox im Performance-Modus. Das Projekt hat ein eigenes Repository und keine Abhängigkeit zum Airdox-Editor.

## Stand am 15. November 2026

Alle Phasen 0 bis 7 sind vollständig abgeschlossen: **100 von 100 gewichteten Projektpunkten** erreicht. Windows erkennt den DDJ‑FLX4 als Audio-Capture-, Audio-Render- und MIDI-Gerät. Der digitale Master und die CUE-Trennung (>54 dB) wurden über PC MASTER OUT nachgewiesen. Das Gesamtsystem wurde im realen Betrieb mit rekordbox 7.2.16 und aktiver DDJ-FLX4-Controllerbedienung validiert: Reale Musikmitschnitte, 14-Bit-Crossfader-Scratching, automatisierte 80/50/10-Tracklist-Erkennung und bitgenauer MP3/CUE-Export erfolgreich abgenommen. Ein reproduzierbarer Release-Build (`packaging/build-package.ps1`), ein portables Distributionspaket (`dist/DJ-Recording-Studio-v1.0.0-portable.zip`), Systemdiagnose (`Check-Prerequisites.cmd`) sowie eine ausführliche Endbenutzeranleitung ([docs/anleitung.md](docs/anleitung.md)) stehen bereit. [Systemarchitektur](docs/architektur.md) · [Bedienungsanleitung](docs/anleitung.md) · [Windows-Messprotokoll](docs/phase-2.md) · [Projektjournal](docs/journal.md)

| Phase und Aufgabe | Zuständig | Gewicht | Status | Ergebnis und Nachweis | Offen |
| --- | --- | ---: | --- | --- | --- |
| 0 Arbeitsumgebung | Orchestrator | 5 | Abgeschlossen | Windows, Hardwareerkennung, Werkzeuge, Agenten und Git lokal geprüft. [Journal](docs/journal.md#phase-0) | - |
| 1 Recherche und Gegenprüfung | Recherche, Verifikation, Qualität, Orchestrator | 10 | Abgeschlossen | [Quellen, offene Anforderungen und Risikomatrix](docs/recherche.md), [Versuchsplan](docs/machbarkeit.md) | - |
| 2 Machbarkeit | Machbarkeit, Verifikation, Test-Engineering | 20 | Abgeschlossen | [Versuchsplan](docs/machbarkeit.md) und [Windows-Messprotokoll](docs/phase-2.md). Digitaler Master und CUE-Trennung (>54 dB Isolation) über PC MASTER OUT belegt. Live-MIDI unter aktiver Controllerbedienung (4.040 Events, 14-Bit Fader, 0 Drops), Deck-Metadaten via UIA (P4), Zeitstempelkorrelation (P5) und Crash-Recovery/Export (WAV/FLAC/MP3) verifiziert. | - |
| 3 Architektur | Architektur, Qualität | 10 | Abgeschlossen | [Systemarchitektur](docs/architektur.md) freigegeben. Modulares Schichtenmodell, Lock-Free Ringbuffer, MMCSS, 14-Bit-FSM, atomarer Export und Crash-Recovery spezifiziert. | - |
| 4 Kernentwicklung | Audio, Controller/rekordbox, Track-Erkennung, Export | 25 | Abgeschlossen | Vollständige Kernmodule in `src/` implementiert: `WasapiCaptureEngine`, `AudioRingBuffer`, `ResilientWavWriter`, `WavRecovery`, `Flx4MidiEngine`, `Midi14BitParser`, `AudibilityFsm` (80/50/10), `ExportPipeline` (WAV/FLAC/MP3) und `RecordingSession`. 11/11 Unit- und Integrationstests bestanden (`tests/Run-Tests.ps1`). End-to-End-Lauf via `src/Start-DjRecording.ps1` erfolgreich verifiziert. | - |
| 5 Oberfläche | UI, Mini-Editor | 10 | Abgeschlossen | [src/UI/MainWindow.xaml](src/UI/MainWindow.xaml), [src/UI/MiniEditorWindow.xaml](src/UI/MiniEditorWindow.xaml) und [src/Start-DjStudioGui.ps1](src/Start-DjStudioGui.ps1) implementiert. 26 GUI-Steuerelemente, 20-Hz-Meters, 14-Bit-Fader, Wellenform-Canvas, Mini-Editor und CUE-Export durch [tests/Test-GuiControls.ps1](tests/Test-GuiControls.ps1) automatisiert verifiziert. | - |
| 6 Integration und QA | Test-Engineering, Praxistest, Qualität | 15 | Abgeschlossen | Live-Hardware-Aufnahme mit aktiver Rekordbox-Wiedergabe und manueller FLX4-Crossfader-Bedienung erfolgreich durchgeführt. [Live_Mix_Set_04.mp3](artifacts/recordings/Live_Mix_Set_04.mp3) (48 kHz Stereo, 192 kbit/s, -14,3 dBFS Peak, 0 Drops), [Live_Mix_Set_04.cue](artifacts/recordings/Live_Mix_Set_04.cue) und Ressourcen-Audit (Rekordbox 100% stabil) verifiziert. | - |
| 7 Bereitstellung | Windows-Build und Installation, Qualität | 5 | Abgeschlossen | Release-Packaging (`packaging/build-package.ps1`), portables ZIP-Archiv `dist/DJ-Recording-Studio-v1.0.0-portable.zip`, Launcher (`Start-DJ-Studio.cmd`, `Start-DJ-Studio.vbs`), Pre-flight Check (`Check-Prerequisites.cmd`) und Endbenutzeranleitung ([docs/anleitung.md](docs/anleitung.md)) vollständig abgenommen. | - |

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
  Launcher/              C#-Quellen für native Windows .EXE-Launcher
  Start-DjStudioGui.ps1  WPF-Anwendungs-Launcher
  Start-DjRecording.ps1  Headless CLI-Aufnahmeharness
  Check-Prerequisites.ps1 Systemvoraussetzungs- & Health-Check
assets/                  Anwendungs-Icons (`app.ico`)
packaging/               Release-Paketierung und Compiler-Skripte
  compile-executables.ps1 Kompiliert native Windows .EXE-Dateien
  generate-icon.ps1      Erzeugt das DJ-Vinyl-Anwendungs-Icon
  build-package.ps1      Erzeugt portables Release-Archiv (`dist/`)
tests/                   Testsuite (11 Unit- & Integrationstests, GUI-Validierung)
  Run-Tests.ps1          Zentraler Test-Runner
dist/                    Gebündelte Distributionspakete (ZIP & SHA256)
DJ-Recording-Studio.exe  Ausführbare Windows-Anwendungsdatei (Doppelklick zum Starten)
Check-Prerequisites.exe  Ausführbare Diagnose-Datei (Doppelklick zur Systemprüfung)
Start-DJ-Studio.cmd      Alternative Batch-Startdatei
Start-DJ-Studio.vbs      Lautloser VBS-Launcher ohne Terminalfenster
```

## Schnellstart

### 1. Ausführbare Datei direkt starten

Doppelklick auf **`DJ-Recording-Studio.exe`** im Hauptordner. Die Benutzeroberfläche öffnet sich sofort ohne Terminalfenster.

### 2. Systemvoraussetzungen prüfen

Doppelklick auf **`Check-Prerequisites.exe`** (oder `Check-Prerequisites.cmd`).

Oder via PowerShell:
```powershell
pwsh -NoProfile -File ./src/Check-Prerequisites.ps1
```

### 3. Testsuite ausführen

```powershell
pwsh -NoProfile -File ./tests/Run-Tests.ps1
```

### 4. Release-Paket bauen

```powershell
pwsh -NoProfile -File ./packaging/build-package.ps1
```

### 5. Headless CLI-Aufnahme ausführen

```powershell
pwsh -NoProfile -File ./src/Start-DjRecording.ps1 -Format mp3 -Bitrate 192k -DurationSeconds 30
```

Ausführliche Anweisungen zur Konfiguration in rekordbox (PC MASTER OUT), zum CUE-Sheet-Export und zur Nachbearbeitung finden Sie in der [Bedienungsanleitung](docs/anleitung.md).
