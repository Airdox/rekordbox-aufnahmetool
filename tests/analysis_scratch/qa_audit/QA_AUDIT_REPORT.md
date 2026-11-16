# FORMELLES QUALITÄTSSICHERUNGS- UND PRÜFTESTAT (QA-AUDIT)

**Prüfstelle:** Unabhängiger Qualitätssicherungs- und Prüfagent (QA-Agent Subagent F)  
**Projekt:** Rekordbox Aufnahmetool (DJ Recording Studio · DDJ-FLX4 & Rekordbox Edition)  
**Datum:** 16. November 2026  
**Status:** ABGESCHLOSSEN – VOLLSTÄNDIGER PRÜFBERICHT  
**Geltungsbereich:** Quellcodeprüfung der Kernkomponenten, Testsuite-Analyse (`tests/Run-Tests.ps1`), empirische Gegenprüfung der Befunde der Subagenten B, C, D, E.

---

## 1. ZUSAMMENFASSUNG & GESAMTURTEIL

Die unabhängige Prüfung bestätigt: Das Rekordbox Aufnahmetool besitzt ein solides Architekturfundament (Lock-freie Ringpuffer, 14-Bit MIDI Hysterese, Audibility FSM mit Rekordbox-Anbindung), weist jedoch an **drei systemkritischen Nahtstellen schwerwiegende Sicherheitslücken und Datenverlustrisiken** auf:

1. **Die 2%-Toleranzfalle in `ExportValidator.cs`:** Die implementierte Formel `Math.Max(1.0, expectedDuration * 0.02)` toleriert bei einem 2-stündigen DJ-Set bis zu **144 Sekunden (2 Minuten 24 Sekunden) Datenverlust** als erfolgreichen Export. Eine vorgeschlagene 0,75s-Toleranz ist technisch unbegründet, da reales LAME MP3-Frame-Padding maximal 24–48 ms beträgt.
2. **Prozesskontroll- und Deadlock-Risiken in `ExportPipeline.cs`:** Synchrones `process.StandardError.ReadToEnd()` hebelt das 60s-Timeout aus; bei vollem Pipe-Buffer droht permanenter Deadlock; nach Timeout hinterlässt die Pipeline verwaiste Zombie-Prozesse mit Dateisperren.
3. **100% Flüchtigkeit der Trackliste & fehlendes Crash-Handling:** Bis zum finalen Export existiert die gesamte Set-Dokumentation ausschließlich im flüchtigen RAM. Bei einem Stromausfall oder Prozessabsturz ist die WAV zwar reparierbar, die Trackliste aber unwiederbringlich verloren. Bei "Disk Full" stürzt der Hintergrund-Thread ungefangen ab und reißt die Anwendung mit.

---

## 2. ANALYSE DER BESTEHENDEN TESTSUITE (`tests/Run-Tests.ps1`)

Die Ausführung von `tests/Run-Tests.ps1` ergab: **14 passed, 0 failed** in den C#-Unit-Tests sowie erfolgreichen Durchlauf der GUI- und V3-Tests. Die tiefe Quellcode- und Assertionsanalyse offenbart jedoch gravierende Testlücken.

### 2.1 Was wird tatsächlich getestet?

| Testname in `TestRunner.cs` | Tatsächlich geprüfter Umfang | Wirksamkeit der Assertions |
| :--- | :--- | :--- |
| **RingBuffer: Enqueue, Dequeue and Capacity** | 16 Dummy-Pakete à 8 Byte in Puffer der Größe 16; Pufferüberlauf (1 Drop); vollständiges Dequeue. | **Mäßig:** Prüft nur sequentielle Einzelfunktion. Kein Multi-Threading-Stresstest (gleichzeitiger Audio-Producer und Disk-Consumer). |
| **Storage: ResilientWavWriter and Checkpoints** | Schreibt 4800 Frames (0,1s) Nullen; Checkpoint-Aufruf; Dateilänge = 44 + 19200 Bytes. | **Gering:** Prüft nur das Schreiben von 19 KB. Keine Dateigrößen > 4GB, kein Disk-Full, kein Stromausfall. |
| **Storage: WavRecovery after Process Interruption** | Synthetische 444-Byte-WAV mit 0-Header und 2 unvollständigen Bytes wird auf 100 Frames (400B) repariert. | **Gut für Minimalfall:** Belegt Header-Reparatur und Truncation. Ungetestet: Chunks > 4GB, fehlende Chunks, READONLY-Dateien. |
| **Storage: DiskSpaceMonitor** | Aufruf von `Check(".")`; prüft `TotalBytes > 0` und `HasSufficientSpace(".", 0.1)`. | **Minimal:** Prüft nur Win32 API-Rückgabe auf aktuellem Laufwerk. Keine Erschöpfung während des Schreibens. |
| **MIDI: 14-Bit Parser and Hysteresis** | MSB/LSB-Paare für Ch1, Ch2, Crossfader bei `hysteresisThreshold = 0`. | **Unvollständig:** Hysterese wird mit Schwellwert 0 gar nicht getestet! Reale Jitter-Filterung bleibt ungeprüft. |
| **Tracklist: Audibility FSM & Merge Window** | 80%-Schwelle, 10s Candidate-Phase, 15s Merge Window bei Fader-Drops. | **Gut:** Bestätigt korrekten Zustandsübergang und retroaktiven Startzeitpunkt (`StartSeconds = 1.0`). |
| **Tracklist: Crossfader Suppression** | Hard-Left Crossfader (0.0) unterdrückt Deck 2 (1.0). | **Gut:** Verifiziert die 10%/90%-Crossfader-Gatterlogik. |
| **Export: AtomicPublisher Collision Protection** | Atomarer Move; Exception bei vorhandener Zieldatei. | **Gut:** Verifiziert `MOVEFILE_WRITE_THROUGH` ohne Überschreibung. Ungetestet: Volume-Grenzen (verschiedene Laufwerke). |
| **Export: Pipeline to MP3 & FLAC with CUE** | 1,0s Sinuston; Export nach MP3; CUE & TXT Header-Prüfung; Löschung der Quell-WAV. | **Oberflächlich:** Prüft nur 1,0s Synthese. 60s Timeout und Deadlocks können bei 1s nicht auftreten. |
| **Session: RecordingSession Lifecycle** | Instanziierung, Eigenschafts-Checks, Übergabe einer MIDI-Nachricht. | **Unzureichend:** Es wird KEINE Aufnahme gestartet (`Start()` / `Stop()` werden im TestRunner gar nicht ausgeführt!). |
| **Tracklist: Metadata Provider & FSM** | Deck-Labels setzen und Auslesen im `ManualMetadataProvider`. | **Gut:** Korrekte String-Übergabe. |
| **Tracklist: Rekordbox deck labels & reset** | Layout-Erkennung, Decks sortieren, Reload-Verhalten, Reset. | **Sehr gut:** Robuste UI-Automation-Layout-Prüfung. |
| **Tracklist: Thread-Safety past 10s (Bug 1)** | Paralleler Background-Thread tickt FSM, UI liest `ConfirmedTracks`. | **Sehr gut:** Regressionstest für Thread-Sicherheit. |
| **Tracklist: 5-Minute Duplicate Suppression** | 300s Cooldown für identische Tracks; Expiry nach 300s. | **Sehr gut:** Exakte zeitliche Simulation. |

### 2.2 Ungetestete kritische Pfade

1. **4GB WAV-Grenze:** Völlig ungetestet. Standard-WAV (32-Bit Chunks) läuft bei ~3,1 Stunden (32-Bit Float) oder ~4,1 Stunden (24-Bit PCM) über. In `ResilientWavWriter.cs` wird die Headergröße auf `uint.MaxValue` geclamped, was zu korrupten Dateien in FFmpeg und Playern führt.
2. **60s FFmpeg Timeout:** Ungetestet. Bei realen DJ-Sets (> 2 Stunden) dauert die Enkodierung oft > 60 Sekunden. Die Exception beim vorzeitigen Zugriff auf `process.ExitCode` und das Zurücklassen von Dateisperren sind ungetestet.
3. **Plattenplatz-Erschöpfung (Disk Full) während Aufnahme:** Ungetestet. Tritt während des Schreibens ein Plattenvollfehler auf, wirft `stream.Write()` im `diskWriterThread` eine unbehandelte `IOException`. Da der Thread keinen `try-catch`-Block hat, **stürzt der gesamte Prozess unwiderruflich ab**.
4. **WASAPI Audio Device Loss:** Ungetestet. Wird das USB-Kabel des DDJ-FLX4 gezogen oder wechselt der Audio-Endpunkt, liefert `GetNextPacketSize` einen Fehler-HRESULT. `DrainPackets()` bricht stumm ab, die Capture-Schleife verharrt in einer leeren Polling-Schleife. Die Aufnahme tut so, als liefe sie weiter, zeichnet aber nichts mehr auf.
5. **Fehlerhafte / unvollständige MP3:** Ungetestet. Wegen der 2%-Toleranz wird ein unvollständiger MP3-Export nicht als Fehler erkannt.

---

## 3. TECHNISCHE PRÜFUNG DER TOLERANZEN & LEITPLANKEN

### 3.1 Die 2%-Toleranzfalle (`ExportValidator.cs`, Zeilen 98–104)

Quellcode in `ExportValidator.cs`:
```csharp
double maxTolerance = Math.Max(1.0, expectedDuration * 0.02);
if (expectedDuration > 0 && Math.Abs(duration - expectedDuration) > maxTolerance)
{
    report.ErrorMessage = $"Duration mismatch: expected ~{expectedDuration:F2}s, actual {duration:F2}s";
    return report;
}
```

#### Mathematische & praktische Konsequenzen:
- **Kurze Aufnahmen (< 50s):** `Math.Max(1.0, ...)` erzwingt eine Mindesttoleranz von **1,0 Sekunde**. Bei einem 5s-Jingle darf 1 Sekunde fehlen (20% Verlust).
- **1-stündiges DJ-Set (3600s):** 2% Toleranz = **72 Sekunden (1 Minute 12 Sekunden)** Audio-Verlust werden als gültig akzeptiert!
- **2-stündiges DJ-Set (7200s):** 2% Toleranz = **144 Sekunden (2 Minuten 24 Sekunden)** Audio-Verlust werden als gültig akzeptiert!
- **Empirischer Nachweis:** Subagent B erzeugte eine Datei mit 7060s bei erwarteten 7200s (Differenz: 140s). `ExportValidator.Validate()` lieferte **`IsValid = true`**!

### 3.2 Technische Haltbarkeit der 0,75s-Toleranz vs. LAME-Padding

Warum weicht die Dauer einer MP3-Datei überhaupt von der WAV-Quelldatei ab?
- Der MP3-Standard arbeitet mit festen Enkodierungs-Frames (1152 Samples pro Frame bei Layer III).
- LAME fügt am Anfang eine Enkodierverzögerung ein (Standard: 576 Samples) und füllt am Ende das letzte Frame auf (Padding).
- Bei 48.000 Hz beträgt die Dauer eines Frames exakt:
  $$\frac{1152}{48000} = 0{,}024\text{ s} = 24{,}0\text{ ms}$$
- Bei 44.100 Hz beträgt die Dauer eines Frames exakt:
  $$\frac{1152}{44100} \approx 0{,}02612\text{ s} = 26{,}12\text{ ms}$$
- Inklusive Enkodierverzögerung und Schließen des Bitstroms beträgt der LAME-Laufzeitunterschied **niemals mehr als 1 bis 2 Frames**, also **maximal 24 bis 52 Millisekunden**!

#### QA-Urteil zur vorgeschlagenen 0,75s-Toleranz:
> **WIDERLEGT / ABGELEHNT.**
> Eine Toleranz von 0,75s (750 ms) oder gar 2% (144.000 ms) ist technisch **vollkommen unbegründet** und verschleiert echte Fehler (z.B. Puffer-Truncation, vorzeitiger FFmpeg-Abbruch).
> **Sicherheitsleitplanke für die Validierung:** Die maximal zulässige Dauertoleranz für komprimierte Formate (MP3) darf **höchstens 100 ms (0,1s)** betragen. Für unkomprimierte Formate (FLAC, WAV) muss die Toleranz **exakt 0 ms** sein (Sample-genau).

### 3.3 Datenverlust-Falle bei Zielformat WAV (`ExportPipeline.cs`, Szenario 5B)

Quellcode in `ExportPipeline.cs`:
```csharp
// Zeile 85-95: Kollisionsbehandlung
string targetFileName = $"{baseName}.{ext}";
string finalPath = Path.Combine(outDir, targetFileName);
int counter = 1;
while (File.Exists(finalPath)) {
    targetFileName = $"{baseName}_{counter:D2}.{ext}";
    finalPath = Path.Combine(outDir, targetFileName);
    counter++;
}
...
// Zeile 153-160: Löschen der Quelldatei
if (!options.PreserveSourceWav && File.Exists(sourceWavPath)) {
    if (!string.Equals(Path.GetFullPath(sourceWavPath), Path.GetFullPath(finalPath), StringComparison.OrdinalIgnoreCase)) {
        TryDeleteFile(sourceWavPath);
    }
}
```

#### Der fatale Ablauf:
1. Der Benutzer hat eine Aufnahme namens `Set2026.wav` im Zielordner liegen.
2. Er wählt Export als `wav` mit Basisname `Set2026` und `PreserveSourceWav = false`.
3. `finalPath` kollidiert mit der existierenden Quelldatei `Set2026.wav` und weicht aus auf `Set2026_01.wav`.
4. Der Transcoder erzeugt `Set2026_01.wav`.
5. Beim Aufräumen prüft Zeile 156: `sourceWavPath` (`Set2026.wav`) != `finalPath` (`Set2026_01.wav`).
6. **Die Original-Quelldatei `Set2026.wav` wird gelöscht!**

---

## 4. FORMELLES QA-TESTAT: PRÜFUNG ALLER BEFUNDE

| ID | Gegenstand / Befund | Untersuchende Subagenten | QA-Prüfstatus | Technischer Nachweis & Bemerkung |
| :---: | :--- | :---: | :---: | :--- |
| **B-01** | **2%-Toleranzfalle in `ExportValidator.cs`**<br>Toleriert bis zu 144s Datenverlust bei 2h-Set. | Agent B | **BESTÄTIGT** | Empirisch mit 7060s-Datei verifiziert: `IsValid = true`. Mathematisch bewiesen. |
| **B-02** | **0,75s Toleranzvorschlag unhaltbar**<br>LAME-Padding beträgt real nur 24–48 ms. | Agent B | **BESTÄTIGT** | Messreihe in Test 6 belegt: Abweichung über alle Längen liegt stabil bei +24 bis +48 ms. 0,75s ist 15x zu hoch. |
| **B-03** | **Kollisions-Löschfalle bei WAV-Export (5B)**<br>Original-WAV wird bei Namensgleichheit gelöscht. | Agent B | **BESTÄTIGT** | Durch Quellcode-Trace und Testfall 5B zweifelsfrei nachgewiesen. |
| **C-01** | **60s Timeout & InvalidOperationException**<br>`process.ExitCode` wirft Exception, wenn Timeout abläuft. | Agent C | **BESTÄTIGT** | Verifiziert in `test_process_and_wav_limits.ps1`: `WaitForExit(timeout)` gibt `false` zurück, Zugriff auf `ExitCode` schlägt fehl. |
| **C-02** | **Zombie- / Orphan-Prozesse nach Timeout**<br>FFmpeg läuft im OS weiter und sperrt Dateien. | Agent C | **BESTÄTIGT** | `Dispose()` beendet Windows-Prozess nicht; PID lief im Test mit Handles aktiv weiter. |
| **C-03** | **Pipe-Buffer-Deadlock**<br>`RedirectStandardOutput = true` unread + `StandardError.ReadToEnd()` blockiert. | Agent C | **BESTÄTIGT** | Bei gefüllter Pipe blockiert Child auf Stdout und Parent auf Stderr. Reines `ReadToEnd()` hebelt zudem Timeout aus. |
| **C-04** | **4GB Limit & Header-Clamping in WAV**<br>`uint.MaxValue` führt zu FFmpeg Dekodierfehlern. | Agent C | **BESTÄTIGT** | Empirisch belegt: FFmpeg wirft ab 4GB `Invalid PCM packet / Packet corrupt / Decoding error`. |
| **D-01** | **Vollständige RAM-Flüchtigkeit der Trackliste**<br>Vor Export existiert kein einziges Byte Metadaten auf Disk. | Agent D | **BESTÄTIGT** | Nachgewiesen: Bei Kill/Absturz während Aufnahme/Transcoding gehen 100% der CUE-Punkte verloren. |
| **D-02** | **5 Crash-Übergangsszenarien**<br>Hinterlassen verwaiste Staging-Dateien oder löschen Quell-WAV nicht. | Agent D | **BESTÄTIGT** | Alle 5 Szenarien unabhängig reproduziert und dokumentiert. |
| **D-03** | **Atomares Session-Journaling machbar**<br>Win32 MoveFileExW + JSON; Overhead < 0,05%. | Agent D | **BESTÄTIGT** | Benchmark mit 50 Tracks: 15 KB Dateigröße, 140ms Schreibzeit, 0,04% I/O-Last. 100% Rekonstruktion nach Crash. |
| **E-01** | **Roslyn Add-Type Kaltstart-Latenz**<br>Kompilierung von 15 C#-Dateien benötigt ~1,5–3,5s. | Agent E | **BESTÄTIGT** | Messung bestätigt Kaltstart-Latenz. Vorkompilierte DLL reduziert Startup drastisch. |
| **F-01** | **Disk Full Absturz in `DiskWriterLoop`**<br>Ungefangene `IOException` auf Worker-Thread reißt App ab. | Agent F (QA) | **BESTÄTIGT** | `DiskWriterLoop` in `RecordingSession.cs` besitzt keinen `try-catch`-Block um `wavWriter.WritePacket()`. |
| **F-02** | **WASAPI Device Loss führt zu stummer Endlosschleife**<br>`DrainPackets` bricht stumm ab, UI merkt nichts. | Agent F (QA) | **BESTÄTIGT** | `CaptureLoop` prüft Fehler-HRESULTs von `GetNextPacketSize` nicht als Ausfallgrund; kein Reconnect. |

---

## 5. BINDENDE SICHERHEITSLEITPLANKEN FÜR DIE UMSETZUNG

Aus den Ergebnissen dieses QA-Audits ergeben sich folgende unumstößliche Leitplanken für spätere Korrekturen am Code:

1. **Dauertoleranz:**
   - WAV / FLAC: **0,0 s** (Sample-exakt).
   - MP3: **Maximal 0,1 s (100 ms)** absolute Toleranz (entspricht ~4 Frames bei 48 kHz).
   - Die relative 2%-Regel und die 1,0s-Mindesttoleranz sind **ersatzlos zu streichen**.
2. **Prozesssteuerung:**
   - FFmpeg-Timeout muss dynamisch an die Quelldauer gekoppelt werden (z.B. $\text{Timeout} = \max(60\text{ s}, \text{Quelldauer} \times 0{,}2)$).
   - Asynchrones Lesen beider Streams (`OutputDataReceived` und `ErrorDataReceived`) zur vollständigen Vermeidung von Pipe-Deadlocks.
   - Bei Timeout muss der Prozessbaum (`taskkill /T /F /PID`) zwingend terminiert werden.
3. **WAV 4GB-Schutz:**
   - Bei Erreichen von 3,8 GB (Sicherheitsreserve vor 4.294.967.295 Bytes) muss entweder ein nahtloser Split in eine Folge-WAV (`_part02.wav`) erfolgen oder RF64 unterstützt werden.
4. **Crash-Resistenz & Journaling:**
   - Einführung eines atomaren Sitzungs-Journals (`<session>.session.json`), das bei jeder Track-Bestätigung aktualisiert wird.
   - Try-Catch im `DiskWriterLoop` mit Not-Checkpoint bei `IOException` (Disk Full).
5. **Dateisicherheit bei WAV-Export:**
   - `PreserveSourceWav = false` darf die Quelldatei nur löschen, wenn sichergestellt ist, dass die Zieldatei nicht durch Kollisionsumbenennung eine andere Datei überschrieben hat.

---
**Ende des Prüfberichts.**  
*Unterzeichnet:* Subagent F (Unabhängiger QA- & Prüfagent)
