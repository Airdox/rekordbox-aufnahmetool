# Systemarchitektur · DJ Recording Studio

**Dokumentenversion:** 1.0.0  
**Datum:** 15. November 2026  
**Status:** Freigegeben für Phase 3  
**Grundlage:** Empirische Machbarkeitsnachweise P1 bis P6 aus [phase-2.md](phase-2.md)

---

## 1. Architekturprinzipien & Entwurfsziele

1. **Absolute Störungsfreiheit für den DJ-Betrieb („Audio First“):**  
   Rekordbox und der DDJ-FLX4 dürfen durch die Anwendung unter keinen Umständen blockiert oder beeinträchtigt werden. Audio-Capture und MIDI-Lauschen erfolgen rein passiv im Shared Mode ohne exklusive Gerätesperren.
2. **Keine unbestätigten Annahmen:**  
   Jedes Subsystem basiert ausschließlich auf den in Phase 2 praktisch nachgewiesenen Windows-APIs und Hardware-Eigenschaften (gespiegelter digitaler Master via `PC MASTER OUT`, 14-Bit-MIDI via WinMM, bitgenaue Crash-Recovery).
3. **Strikte Thread- und I/O-Entkopplung:**  
   Echtzeit-Audio-I/O läuft auf einem hochpriorisierten MMCSS-Thread (`Pro Audio`). Dateischreiben, Signalanalysen, Konvertierungen und UI-Rendering sind über lock-free Datenstrukturen vollständig entkoppelt.
4. **Höchste Datensicherheit vor Speicherplatzersparnis:**  
   Die temporäre Rohaufnahme wird vor dem Dateisystemcrash geschützt (periodische Header-Checkpoints, Frame-Alignierung). Die Quell-WAV wird erst gelöscht, nachdem die Ziel-Datei (WAV, FLAC, MP3) vollständig generiert, bit-/markergenau validiert und atomar veröffentlicht wurde.
5. **Deterministische Tracklist-Logik:**  
   Hörbarkeit wird über einen Zustandsautomaten aus den exakt kalibrierten 14-Bit-Faderwerten und Zeitschwellen (80 % Channel, 50 % Crossfader, 10 s Hysterese, 15 s Zusammenführungsfenster) ermittelt.

---

## 2. Systemübersicht & Schichtenmodell

```mermaid
flowchart TD
    subgraph Hardware_and_Host ["Windows 11 Host & Hardware"]
        FLX4["DDJ-FLX4 (USB)"]
        RB["rekordbox 7.x (Performance Mode)"]
        PC_OUT["PC MASTER OUT (WASAPI Render Endpoint)"]
        FLX4 -->|USB MIDI| RB
        FLX4 -->|Audio Master| PC_OUT
    end

    subgraph Audio_Layer ["Audio Engine (High Priority MMCSS)"]
        WASAPI["WASAPI Loopback Capture Client"]
        PC_OUT -.->|Shared Loopback| WASAPI
        RING["Lock-Free SPSC Ring Buffer"]
        WASAPI -->|Float32 Audio Frames| RING
    end

    subgraph Controller_Layer ["Controller Engine (Passive In)"]
        MIDI_IN["WinMM MIDI In Listener"]
        FLX4 -.->|Parallel WinMM Stream| MIDI_IN
        PARSER["14-Bit Fader & Note Parser"]
        MIDI_IN -->|Raw Events| PARSER
    end

    subgraph Processing_Layer ["Core Processing & Storage"]
        WRITER["Resilient WAV Writer (Header Checkpoint)"]
        RING -->|PCM Frames| WRITER
        TEMP_WAV[("Temp Recording (.wav)")]
        WRITER --> TEMP_WAV
        
        TRACK_FSM["Tracklist & Audibility FSM (80/50/10)"]
        PARSER -->|Fader Positionen & QPC| TRACK_FSM
        
        UIA["UIA Metadata Provider (rekordbox)"]
        RB -.->|UIA Read-Only| UIA
        UIA -->|Track-Titel / Deck| TRACK_FSM
    end

    subgraph Export_Layer ["Export & Verification Pipeline"]
        STOP["Stop Event"]
        ENCODER["Encoder (WAV / FLAC / MP3)"]
        VALIDATOR["Stream & Marker Validator"]
        PUBLISHER["Atomic Publisher (MoveFileEx)"]
        
        STOP --> ENCODER
        TEMP_WAV --> ENCODER
        ENCODER -->|export.partial| VALIDATOR
        VALIDATOR -->|Validiert OK| PUBLISHER
        PUBLISHER --> FINAL_FILE[("Final Audio File")]
        PUBLISHER -.->|Erst nach Prüfung| DELETE["Delete Temp WAV"]
    end

    subgraph UI_Layer ["User Interface & Mini-Editor (WPF / MVVM)"]
        METER["Asynchrones Metering & Waveform"]
        TL_VIEW["Live Tracklist & Unsicherheits-Marker"]
        EDITOR["Mini-Editor (Korrektur & Schnitt)"]
        RING -.->|Subsampled| METER
        TRACK_FSM --> TL_VIEW
        FINAL_FILE --> EDITOR
    end
```

---

## 3. Komponentenspezifikation

### 3.1 Audio-Engine
- **Schnittstelle:** Windows Core Audio (WASAPI) im Shared Loopback Mode (`AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK`).
- **Endpunkt-Auswahl:** Automatische Erkennung des Standard-PC-Render-Endpunkts (z. B. `Lautsprecher (Synaptics SmartAudio HD)`) mit Ausweichmöglichkeit im UI.
- **Audioformat:** Natives Stream-Format der Audio-Engine (in der Regel IEEE Float32, 48 kHz, Stereo, 8 Byte pro Frame).
- **Thread-Scheduling:** Registrierung via `AvSetMmThreadCharacteristicsW("Pro Audio", ...)` zur Priorisierung im Multimedia Class Scheduler Service (MMCSS).
- **Pufferung:** Single-Producer-Single-Consumer (SPSC) Lock-Free Ringbuffer mit einer Pufferkapazität von mindestens 2,0 Sekunden (`96.000` Frames bei 48 kHz).
- **Diskontinuitätsüberwachung:** Auswertung von `AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY` in jedem Paket. Protokollierung von Geräte-Frameposition, geschriebener Datei-Frameposition und `QPC`-Ticks zur Erkennung von Audioaussetzern.

### 3.2 Dateisicherheit & WAV-Writer
- **Format:** Linear PCM im RIFF-WAV-Container (PCM32 Float oder PCM24/16 Integer). Bei Überschreiten von 3,5 GiB (Grenze ca. 3 Stunden bei 48 kHz Float32) automatischer Übergang zu RF64 oder segmentierten WAV-Dateien.
- **Header-Checkpointing:**
  - Der WAV-Header (`RIFF`- und `data`-Chunk-Längen) wird fortlaufend alle $N$ Frames (z. B. alle 5 Sekunden) auf die tatsächlich geschriebene Bytezahl aktualisiert.
  - Erzwingung des physischen Schreibens via `FlushFileBuffers` im Writer-Thread, ohne den Capture-Thread zu blockieren.
- **Crash-Resilienz (Process-Kill / Stromausfall):**
  - Sollte der Prozess unvorhergesehen terminieren, enthält die Datei gültige PCM-Audiodaten.
  - Das integrierte Wiederherstellungswerkzeug liest die reale Dateigröße, berechnet die vollständigen Frames modulo `Alignment` und schließt den Header bitgenau ab.

### 3.3 Controller- & MIDI-Engine
- **Schnittstelle:** Windows Multimedia API (`WinMM` / `wdmaud.drv`) am DDJ-FLX4 Input-Port.
- **Koexistenz:** Passives Abhören via `midiInOpen` und Callback-Funktion (`MIM_DATA`). Rekordbox behält die primäre Steuerung.
- **14-Bit-Dekodierung:**
  - Channel 1 Fader: Status `0xB0`, MSB CC `0x13`, LSB CC `0x33` $\rightarrow \text{Value}_{14} \in [0, 16.383]$.
  - Channel 2 Fader: Status `0xB1`, MSB CC `0x13`, LSB CC `0x33` $\rightarrow \text{Value}_{14} \in [0, 16.383]$.
  - Crossfader: Status `0xB6`, MSB CC `0x1F`, LSB CC `0x3F` $\rightarrow \text{Value}_{14} \in [0, 16.383]$.
- **Entprellung:** Hysteresefilter ($1\,\%$ Toleranzband), um Jitter im Grenzbereich zu eliminieren.
- **Zeitstempel:** Erfassung von `Stopwatch.GetTimestamp()` (`QPC`) direkt im `MIM_DATA`-Callback zur synchronen Zuordnung zum Audiostream.

### 3.4 Tracklist- & Hörbarkeits-Engine
- **Hörbarkeitsregel (80/50/10):**
  - Ein Deck gilt als hörbar aktiv, wenn:
    1. $\text{Channel-Fader} \ge 80\,\% \iff \text{Value}_{14} \ge 13.106$
    2. UND $\text{Crossfader-Durchlass} \ge 50\,\% \iff \text{Value}_{14} \ge 8.192$ (ausgerichtet auf das jeweilige Deck)
    3. UND diese Bedingung kontinuierlich für mindestens $10\,\text{Sekunden}$ anhält.
- **Zustandsautomat (FSM):**
  - `IDLE`: Deck geschlossen / nicht hörbar.
  - `CANDIDATE`: Schwellen überschritten, Timer läuft ($t < 10\,\text{s}$).
  - `ACTIVE_PLAYING`: Mindestdauer erreicht $\rightarrow$ Rückwirkender Eintrag des Startzeitpunkts in die Tracklist.
  - `GAP_PENDING`: Fader kurzzeitig unter Schwelle ($t < 15\,\text{s}$) $\rightarrow$ Deck bleibt aktiv (Zusammenführung).
  - `TERMINATED`: Fader länger als $15\,\text{s}$ geschlossen $\rightarrow$ Track-Wiedergabe beendet.
- **Track-Identifikation:**
  - Primär: UI Automation (UIA) Provider liest Titel, Interpret und Deck-Zuweisung aus den rekordbox-Steuerelementen.
  - Fallback / Ergänzung: History-Log / SQLite oder manuelles Editieren im Mini-Editor.
  - Unsicherheits-Flagging: Kann ein Titel während einer aktiven Wiedergabephase nicht eindeutig ermittelt werden, wird der Eintrag als `Unbekannter Track (Prüfen)` mit exaktem Zeitstempel angelegt.

### 3.5 Export- und Validierungs-Pipeline
Nach Betätigen von `STOP` greift der automatische 5-Stufen-Workflow:
1. **Finalize WAV:** Audio-Writer abschließen, Header mit finaler Frame- und Bytezahl schreiben, Datei schreibgeschützt setzen.
2. **Encode to Partial:** Asynchrones Encoding in das vom Benutzer gewählte Zielformat (`.wav`, `.flac`, `.mp3`) als Teildatei `<Zielname>.partial` im Zielverzeichnis.
3. **Deep Validation:**
   - Container- und Codec-Konsistenzprüfung via `ffprobe`/Decoder.
   - Vollständiger Decode und Framevergleich modulo Sample-Rate (bei WAV/FLAC bitidentisch, bei MP3 Xing-Gapless-Head/Tail-Korrelation $\ge 0,95$).
   - Plausibilitätsprüfung der Gesamtlaufzeit (Toleranz $\le 100\,\text{ms}$).
4. **Atomic Publish:** Umbenennung von `<Zielname>.partial` in `<Zielname>` über Win32 `MoveFileExW` mit Flag `MOVEFILE_WRITE_THROUGH` (0x8). Kein stillschweigendes Überschreiben (bei Kollision: WinError 183/80, Erhalt beider Dateien).
5. **Safe Cleanup:** Erst nach erfolgreicher Veröffentlichung und Re-Validierung des Ziels wird die temporäre Roh-WAV sicher gelöscht. Schlägt die Konvertierung oder Validierung fehl, **bleibt die WAV-Datei unberührt erhalten**.

### 3.6 Benutzeroberfläche & Mini-Editor
- **Technologie:** WPF (.NET 10 LTS) mit MVVM (Model-View-ViewModel) und starker Bindung.
- **Performance:** Asynchrones Subsampling des Ringbuffers für Waveform und Metering; Peak-Messungen laufen auf separatem UI-Dispatcher-Timer (60 Hz), entkoppelt vom Audiostream.
- **Mini-Editor:**
  - Nicht-destruktive Visualisierung der exportierten Datei.
  - Zeitachsen-Navigation mit interaktiven Track-Markern.
  - Einfaches Verschieben von Start-/Endpunkten, Teilen oder Zusammenführen von Tracklist-Einträgen.
  - Export von CUE-Sheet (`.cue`), Tracklist (`.txt`, `.json`, `.csv`) und M3U-Playlist.

---

## 4. Zeitmodell & Synchronisation

Alle Ereignisse (Audio-Frames, MIDI-Fader, Deck-Wechsel) werden auf eine einheitliche, hardwarenahe Zeitbasis referenziert:
$$\text{Zeit}_{\text{monoton}} = \frac{\text{QPC-Ticks}}{\text{QPC-Frequenz}} \quad [\text{Sekunden}]$$

- **Audio-Zeit:** $\text{Zeit}_{\text{audio}}(i) = \text{Start-QPC} + \frac{i \times 10^7}{\text{SampleRate}}$
- **MIDI-Zeit:** Ankunfts-QPC im `MIM_DATA`-Callback.
- **Maximaler Latenzversatz:** $P_{95} \le 20\,\text{ms}$, deutlich unter der Projektgrenze von $100\,\text{ms}$.

---

## 5. Fehlertoleranz- und Risikostrategie

| Fehlerszenario | Auswirkung | Automatische Schutzmaßnahme |
|---|---|---|
| **App-Absturz während Aufnahme** | Unfinalisierte Datei | WAV-Header-Checkpoints erhalten Audiodaten; Recovery repariert Header beim Neustart. |
| **Zielmedium voll** | Schreibabbruch | Vorprüfung via `GetDiskFreeSpaceExW` (mind. 15 % Reserve); rechtzeitige Warnung und geordneter STOP. |
| **Zieldatei existiert bereits** | Kollision | `MoveFileExW` ohne Replace verweigert Überschreiben (WinError 183); Dateiname erhält automatischen Zähler `_01`. |
| **Abgeschnittene MP3/FLAC** | Defekter Export | Deep Validation erkennt Framedifferenz vor Veröffentlichung; Quell-WAV bleibt für erneuten Export erhalten. |
| **FLX4 wird im Set getrennt** | USB-Disconnect | Audio-Capture via PC MASTER OUT läuft unterbrechungsfrei weiter; MIDI-Ausfall wird geloggt, Tracklist auf Fallback umgeschaltet. |

---

## 6. Technologie- und Komponentenentscheidung

1. **Plattform:** Windows 11 x64 (ab Build 22000, primär 25H2/Build 26200).
2. **Framework & Sprache:** C# / .NET 10 LTS mit WPF für native Windows-Integration, hohe Wartbarkeit und exzellente Win32-/COM-Interoperabilität.
3. **Audiokomponenten:** Native Win32 WASAPI Core Audio Interop (angelehnt an die geprüfte `WasapiProbe.cs`) zur strikten Vermeidung von Drittanbieter-Overhead.
4. **MIDI:** Win32 WinMM API (`mmeapi.h` / `wdmaud.drv`), in Phase 2 mit 4.040 Events und 0 Drops praktisch validiert.
5. **Codecs:** Lokale Einbindung von GPL-isolierten FFmpeg-Binaries / LAME für MP3/FLAC oder native Windows Media Foundation Encoder (keine unzulässigen Lizenzkonflikte im Core-Modul).

---

## 7. Test- und Qualitätssicherungs-Architektur

Zur Einhaltung der verbindlichen Testziele:
- **Unit-Tests mit Mock-Streams:** Synthetische PCM- und MIDI-Ereignisströme zur Verifikation der FSM-Logik (80/50/10) und WAV-Header-Reparatur.
- **Mutationstests:** Gezielte Mutation von Schwellwerten ($79\,\%$ vs. $81\,\%$, $9\,\text{s}$ vs. $11\,\text{s}$) zur Sicherstellung der Testschärfe.
- **Automatisierte CI-Gates:**
  - Aufnahme & Dateisicherheit: $\ge 95\,\%$ Line Coverage.
  - Track-Erkennung & FSM: $\ge 95\,\%$ Line Coverage.
  - Export & Validierung: $\ge 90\,\%$ Line Coverage.
  - Controller-Parser: $\ge 90\,\%$ Line Coverage.
  - Gesamtprojekt: $\ge 85\,\%$ Line Coverage.
