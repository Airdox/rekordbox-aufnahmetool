# WASAPI-Aufnahmeprobe

PowerShell 7 x64 unter Windows baut den C#-Prototyp im Prozess. Der Probezugriff ist Shared Mode. Die Quelle wird in ihrer Richtung mit exaktem Gerätenamen oder Endpunkt-ID gewählt. `Render` misst per Loopback, `Capture` liest das Aufnahmegerät. Ausgabeordner vorher anlegen. Die WAV- und CSV-Dateien erhalten jeweils einen neuen Namen pro Lauf.

```powershell
pwsh -NoProfile -File ./prototypes/audio/Measure-Wasapi.ps1
pwsh -NoProfile -File ./prototypes/audio/Measure-Wasapi.ps1 -InspectOnly -Flow Capture -Endpoint 'Line (4- DDJ-FLX4)'
pwsh -NoProfile -File ./prototypes/audio/Measure-Wasapi.ps1 -TestTone -Endpoint 'Lautsprecher (Synaptics SmartAudio HD)' -Output ./artifacts/p1/control-repeat.wav
pwsh -NoProfile -File ./prototypes/audio/Measure-Wasapi.ps1 -Flow Render -Endpoint 'Line (4- DDJ-FLX4)' -Output ./artifacts/p1/flx4-repeat.wav -Seconds 15
python -B prototypes/fixtures/analyze.py artifacts/p1/control-repeat.wav --expect C --forbid A --forbid B --channels 2 --min-duration 2
```

`-InspectOnly` initialisiert den gewählten Endpunkt und gibt das WASAPI-Format aus. Dabei wird kein Stream gestartet und kein Sample gelesen. `-TestTone` gibt auf dem ausgewählten Rendergerät drei Sekunden lang einen leisen Stereoton aus. Die Marker entsprechen C-L und C-R mit 347 Hz und 997 Hz. Aufzeichnung und Testton laufen unabhängig voneinander. Die CSV enthält Datei- und Geräteposition, QPC in 100-ns-Einheiten und in Roh-Ticks sowie WASAPI-Flags je Paket. Die WAV enthält die gelieferten Pakete. Abschnitte ohne Pakete werden über die Zeitstempel sichtbar und derzeit nicht als WAV-Stille aufgefüllt. Ein exklusiv belegter Endpunkt kann bereits bei der Initialisierung fehlschlagen.

Die Probe schreibt auf demselben Thread nach Freigabe des WASAPI-Pakets. Parallelisierung, Lauf-/Dateizeit-Abgleich über Lücken, Produkt-Recovery und Langzeittests gehören in spätere Versuche. Prozess-Loopback ist hier noch nicht enthalten.
