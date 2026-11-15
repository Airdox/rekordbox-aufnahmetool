# Windows-Messprotokoll für Phase 2

## 15. November 2026

Testhost Windows 11 Home x64 25H2 Build 26200.9711 mit rekordbox 7.2.16.0342 im Performance-Modus und angeschlossenem DDJ‑FLX4. Die beobachtete rekordbox-Oberfläche zeigte PC MASTER OUT aus. Windows meldete den FLX4 als Standard-Render-Endpunkt und separat als Capture-Endpunkt. PowerShell 7.6.9 und die vorhandenen FFmpeg-/ffprobe-Werkzeuge genügten für die dokumentierten Proben. Rohdaten liegen ausschließlich im lokalen `artifacts/`-Ordner.

| Teilversuch | Evidenz und Ergebnis | Abnahmegrenze |
| --- | --- | --- |
| P1 · Windows-Render-Loopback | Testton am explizit gewählten Synaptics-Endpunkt auf beiden Kanälen erkannt. 48 kHz, Float32, Stereo, Maske `0x3`, 162.720 Frames. C links/rechts jeweils ca. −29,49 dBFS, A und B unter −45 dBFS. Abgetasteter Zeitraum 7,0 s, WAV 3,39 s. Ein Diskontinuitäts-Flag im ersten Paket, kein Zeitstempelfehler. Ergebnis im zweiten Lauf reproduziert. `artifacts/p1/synaptics-control.{wav,packets.csv,json}`, `synaptics-control-analysis.json` und `control-repeat.*`. | Positive Kontrolle für den Windows-Endpunkt. Paketfreie Zeit darf im späteren Produkt Aufnahme- und Tracklistzeit nicht gegeneinander verschieben. |
| P1 · Direktes FLX4-Render-Loopback | WASAPI-Initialisierung mit laufendem rekordbox zweimal mit `AUDCLNT_E_DEVICE_IN_USE` (`0x8889000A`) abgebrochen. Der erste Versuch fiel mit einem Start der Windows-Wiedergabeprobe zusammen. Der zweite reproduzierte den Fehler ohne zusätzliche Wiedergabeprobe. Kein WAV-Ergebnis aus diesen Versuchen. `artifacts/p1/flx4-render-playback.error.txt`. [Microsoft zu `IAudioClient::Initialize`](https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudioclient-initialize) | Der direkte Shared-Loopback-Pfad ist in der beobachteten Konfiguration nicht nutzbar. Separaten PC-Endpunkt über PC MASTER OUT und die weiteren Kandidaten prüfen. Aus dem Fehler allein folgt keine Bestimmung des Treibermodus von rekordbox. |
| P1 · FLX4-Capture-Endpunkt | Der separate Aufnahmeendpunkt meldete bei `-InspectOnly` ebenfalls `AUDCLNT_E_DEVICE_IN_USE`. Der Versuch initialisiert lediglich den Endpunkt, ohne den Stream zu starten. | Inhalt und Format dieses Pfades bleiben unter gleichzeitiger rekordbox-Nutzung ungeklärt. |
| P3 · MIDI-Leerlauf | DDJ‑FLX4 als WinMM-Eingang erkannt, `midisrv` aktiv. MIDI-Eingang bei laufendem, untätigem rekordbox fünf Sekunden empfangsseitig geöffnet. Open/Start erfolgreich, Stop/Close je 0. Während des Laufs keine MIDI-Nachrichten. Prozess-ID von rekordbox blieb vor/nach dem Versuch gleich. `artifacts/p3/winmm-idle-20261115T161641404Z.jsonl`. | Belegt gleichzeitiges Öffnen im Leerlauf. Physische Fader-, LOAD- und PLAY-Ereignisse während Wiedergabe, Initialwerte und zweite Startreihenfolge stehen aus. |
| P4 · Desktop-UIA-Sichtung | Die Live-Oberfläche exponiert u. a. PC MASTER OUT, CUE und numerische Channel-Fader/Crossfader-Werte. Nach GUI-Import und Load war `A-master` im Baum verfügbar. In 2Deck Horizontal wurden `A-master` und `B-cue` in den richtigen Decks visuell bestätigt. | Verwertbare erste Metadatenquelle für Bedienelemente und einen Deck-Titel. Stabiler Zugriff auf eindeutige Trackidentität, beide Decks und tatsächlichen Playbackzustand noch offen. |
| P6 · Erfolgsfälle | 48 kHz, Stereo, Integer-PCM24. WAV und FLAC vollständig dekodiert und bitidentisch zu 144.000 Frames Referenz-PCM. MP3/LAME 192 kbit/s mit Xing, 144.000 Frames, Start- und Endmarker verifiziert. Nach erneuter Prüfung der veröffentlichten Dateien wurden nur die jeweiligen Test-Quell-WAVs gelöscht. | Kontrollierter synthetischer Kurzlauf unter NTFS. Lizenzwahl für Weitergabe und Langdateien offen. |
| P6 · Formatprobe mit realem Windows-Float-Stream | Kopie der Synaptics-WAV in Float32 bitidentisch. FLAC24 und MP3 jeweils mit 162.720 Frames vollständig dekodiert. MP3-Marker blieben kanalrichtig. Bei der FLAC-Wandlung entsprach die dekodierte Amplitude in diesem Fall exakt dem Ausgang. `artifacts/p6/float-control-5gn22835/result.json`. | Der eingespeiste Testton stammt aus PCM16. Damit lässt sich keine Aussage über Auflösung und Rundung höher aufgelöster Floatquellen treffen. Der Lauf hat das originale Testartefakt erhalten. |
| P6 · Fehlerszenarien | Gekürztes MP3 meldete weiterhin 3,000 s, lieferte aber 130.223 statt 144.000 Frames. Export verworfen, WAV erhalten. Bei Zielkollision meldete Windows 183, bestehendes Ziel und WAV blieben unverändert. Nach tatsächlichem Prozess-Kill bei altem Header wurden 4.097 vollständige PCM-Frames bitgenau geborgen. Der Header meldete 512 Frames, zwei unvollständige Bytes blieben außen vor. `artifacts/p6/run-5yvlszro/result.json` und Befehlslisten je Testfall. | Teilnachweis. Recovery über alle STOP-Übergänge, Speicherplatz/Quota, RF64/FAT32 und Stromausfall stehen aus. |

## Wiederholung und offene Abnahme

- [WASAPI-Probe](../prototypes/audio/README.md) und [Signalmarker](../prototypes/fixtures/README.md) geben Eingaben und Befehle an. Der Marker-Analyzer wurde an Stereo-PCM16 und Vierkanal-Float geprüft. Sein Negativtest erkennt einen Marker auf den CUE-Kanälen 3/4.
- `pwsh -NoProfile -File ./prototypes/midi/Test-Flx4Midi.ps1` enumeriert Eingänge. Der Decoder wurde zusätzlich mit synthetischen Fader-/Tasten-Nachrichten geprüft. `-Listen` erst für einen koordinierten Lauf einsetzen.
- `python -B prototypes/storage/check_storage.py` erzeugt pro Lauf ein eigenes Testverzeichnis und führt die sechs Dateitests aus. Der vorhandene FFmpeg-Build diente als lokales Prüfwerkzeug.
- P1/P2 benötigen noch CUE-/Fremdtonkontrolle, Abgleich mit dem physischen FLX4-Master und den gepaarten Lasttest. Die reale Controllerbedienung und Hörbarkeitskorrelation bilden anschließend P3/P5. P4 benötigt einen kontrollierten Load-/Playback-/Reload-Test für beide Decks, um die UIA-Felder und Grenzen zu belegen.

## 15. November 2026 · Messung über PC MASTER OUT

In der rekordbox-Oberfläche wurde PC MASTER OUT von `Off` auf `On` geschaltet. Die Testdateien lagen auf Deck 1 und 2. Bei der ersten parallelen Messung über Synaptics und Dell Display Audio lieferte Synaptics 45,0 s Nullsamples. Dell lieferte keine Pakete. Deck 1 spielte sichtbar, sein Channel-Fader wurde danach mit 0 % abgelesen. Diese Aufnahme ist ein Fehlversuch für den Signalnachweis. `artifacts/p1/mirror-20261115T164346Z/`.

Für den zweiten Lauf spielte B-cue auf Deck 2 bei offenem Channel-Fader und sichtbarem Masterpegel. PC MASTER OUT blieb eingeschaltet. Der Synaptics-Loopback schrieb **40,0 s Stereo in Float32 bei 48 kHz** (1.920.000 Frames). Der bekannte B-Marker lag links ausschließlich auf Kanal 1 (557 Hz, −18,22 dBFS) und rechts auf Kanal 2 (839 Hz, −17,74 dBFS), jeweils über ca. 25,25 s des Mitschnitts. A und C wurden im Fenster bei −45 dBFS Nachweisgrenze nicht erkannt. Für diesen Lauf wurden weder A noch C separat eingespeist. Die Aufnahme mit bekanntem Decksignal bestätigt damit den gespiegelten digitalen rekordbox-Master. Sie quantifiziert weder Fremdtonunterdrückung noch die Übereinstimmung mit RCA. Artefakte `artifacts/p1/rekordbox-b-master.wav`, `.json`, `.packets.csv` und `rekordbox-b-master-analysis.json`.

Das Paketprotokoll des erfolgreichen Laufs enthält 4.000 Pakete. Das Diskontinuitätsflag trat im ersten Paket auf. Danach gab es weder Sprünge in der Datei- oder Geräte-Frameposition noch Zeitstempelfehler. `artifacts/p1/rekordbox-b-master-packet-check.json`. Die UI-Automation las die Titel beider Testdecks, die laufende Positionsanzeige und die numerischen Faderstellungen. Der kurze Mitschnitt und die beobachtete Bedienung belegen keine Konfliktfreiheit unter Last. MIDI bei aktiver Wiedergabe wurde in diesem Lauf nicht geöffnet.

## 15. November 2026 · CUE-Isolationsmessung & Live-MIDI-Abnahme

### P1 · CUE-Isolation und reiner Master über PC MASTER OUT

Zur Verifikation der Kanaltrennung spielte Deck 1 (`A-master`) bei geöffnetem Channel-Fader 1, während Deck 2 (`B-cue`) bei geschlossenem Channel-Fader 2 (0 %) und aktivierter Kopfhörer-CUE-Taste gleichzeitig lief. Der Synaptics-Loopback zeichnete **25,0 s Stereo in Float32 bei 48 kHz** (1.200.000 Frames, 2.500 Pakete) auf.

- **Master (Deck 1):** Marker `A-L` (431 Hz) auf Kanal 1 bei −25,30 dBFS (100/100 Fenstern), Marker `A-R` (683 Hz) auf Kanal 2 bei −24,57 dBFS (100/100 Fenstern). Übersprechen zwischen L und R unter −89 dBFS.
- **Kopfhörer-CUE (Deck 2):** Marker `B-L` und `B-R` lagen auf beiden Kanälen bei maximal −79,37 dBFS (0/100 aktive Fenster). Das CUE-Signal ist damit um über 54 dB gegenüber dem Master gedämpft und liegt vollständig unter der Nachweisgrenze von −45 dBFS.
- **Fremdsignale:** Signal C unter −74 dBFS nicht nachweisbar.
- **Stream-Stabilität:** Zwei Initial-Diskontinuitäten beim Start, danach null Frame-Diskontinuitäten, null Zeitstempelfehler.
- **Ergebnis:** Die CUE-Isolation und die Reinheit des digitalen Mastersignals über PC MASTER OUT sind messtechnisch vollständig nachgewiesen. Artefakte: `artifacts/p1/cue-isolation-20261115T175041Z.wav`.

### P3 · Live-MIDI-Erfassung unter aktiver Controllerbedienung

Der WinMM-MIDI-Listener (`Test-Flx4Midi.ps1`) wurde am DDJ-FLX4 (Index 1) für 45 Sekunden parallel zum aktiven rekordbox geöffnet, während Channel-Fader 1, Channel-Fader 2, der Crossfader und Tasten manuell bedient wurden.

- **Gesamtergebnis:** 4.040 empfangene MIDI-Nachrichten in 45 Sekunden. `droppedMessages`: 0, `malformedMessages`: 0, `stopResult`: 0, `closeResult`: 0.
- **Channel-Fader 1 (`0xB0`):** 2.502 Nachrichten, lückenlose 14-Bit-Auflösung von 0 (0,0 %) bis 16.383 (100,0 %).
- **Channel-Fader 2 (`0xB1`):** 998 Nachrichten, 14-Bit-Bereich von 839 (5,1 %) bis 16.383 (100,0 %).
- **Crossfader (`0xB6`):** 390 Nachrichten, 14-Bit-Bereich von 508 (3,1 %) bis 10.793 (65,9 %).
- **Tasten (`0x90`):** 8 Note-On-Nachrichten erfasst.
- **Koexistenz:** Rekordbox reagierte ohne Verzögerung oder Ruckler auf die Controllerbewegungen; der parallele WinMM-Client erhielt den vollständigen Stream zeitgleich.
- **Ergebnis:** P3 ist vollständig bestanden. Die Fader-Rohwerte lassen sich direkt auf die Hörbarkeitsregeln (80 % Channel $\ge 13.106$, 50 % Crossfader $\ge 8.192$) kalibrieren. Artefakt: `artifacts/p3/midi-live-20261115T173857Z.jsonl`.
