# Testsignale für die Masteraufnahme

```powershell
python -B prototypes/fixtures/generate.py
```

Der Generator schreibt drei synthetische Stereo-WAVs mit jeweils 72 s, 48 kHz und PCM16 nach `artifacts/p1/fixtures/`. Die Sinustöne laufen mit konstanten Frequenzen und schwellen einmal pro Sekunde für 120 ms an, einschließlich 10 ms Anstieg und Abfall. Aufeinanderfolgende Sekunden sind identisch. Für einen eindeutigen Zeitbezug dient der Start der Testwiedergabe.

| Datei | Einsatz | links | rechts | Pulsbeginn innerhalb der Sekunde |
|---|---|---:|---:|---:|
| `A-master.wav` | Deck auf dem Master | 431 Hz | 683 Hz | 100 ms |
| `B-cue.wav` | Cue-Deck mit geschlossenem Kanal-Fader | 557 Hz | 839 Hz | 350 ms |
| `C-foreign.wav` | Wiedergabe in einer anderen Windows-App | 347 Hz | 997 Hz | 600 ms |

Für den Master/Cue-Vergleich Deck A auf dem Master und Deck B gleichzeitig ausschließlich im Kopfhörer abspielen. Für den Fremdtonvergleich C in einer separaten App abspielen. Alle Testwiedergaben auf Originaltempo ohne Key-Shift, Effekte oder Looping starten. Bei Mehrkanal-Captures zuerst alle Kanäle messen und das tatsächlich belegte Masterpaar ermitteln.

```powershell
python -B prototypes/fixtures/analyze.py 'Pfad/zur/Aufnahme.wav' --windows
python -B prototypes/fixtures/analyze.py 'Pfad/zur/Stereoaufnahme.wav' --expect A --forbid B --forbid C --channels 2 --min-duration 10
```

Der Analyzer benötigt `ffmpeg` und `ffprobe` im PATH. Er decodiert PCM- und Float-WAV kanalgetreu und meldet decodierte Frames, native Sample-Rate, Dauer sowie Markerpegel und Lage je Kanal. `--windows` ergänzt Pegel pro 250-ms-Fenster. Erste und letzte Fundstelle geben Fenstergrenzen an. `--expect A` verlangt beide A-Marker, deren L/R-Zuordnung im Bericht sichtbar bleibt. `--forbid B` meldet jeden B-Marker oberhalb der Schwelle als Fehler. Stille wird in dBFS-Feldern als `null` angegeben. Exitcode `0` bedeutet bestandene gewählte Prüfungen, `1` fehlgeschlagene Prüfung und `2` einen Eingabe- oder Decodierfehler.

Die Erkennung verwendet exakte Frequenzen und standardmäßig −45 dBFS. Ein fehlender Treffer bedeutet, dass der Marker unter der Messschwelle liegt. Ein fehlender Treffer belegt nur bei separat bestätigter B- beziehungsweise C-Wiedergabe die Trennung vom beobachteten Master. `--threshold-dbfs` ändert die Messschwelle für leisere Signale.
