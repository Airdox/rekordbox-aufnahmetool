# Bedienungsanleitung · DJ Recording Studio

**DJ Recording Studio** ist eine eigenständige, hochperformante Windows-Desktopanwendung zur verlustfreien Aufnahme, automatisierten Tracklist-Dokumentation und professionellen Nachbearbeitung von DJ-Sets. Entwickelt für das nahtlose Zusammenspiel mit dem **Pioneer DDJ-FLX4** und **rekordbox 6/7** im Performance-Modus.

---

## 1. Systemvoraussetzungen

- **Betriebssystem:** Windows 10 oder Windows 11 (64-Bit)
- **DJ-Hardware:** Pioneer DDJ-FLX4 (USB-C Verbindung)
- **DJ-Software:** rekordbox 6.x oder 7.x (im Performance-Modus)
- **Laufzeitumgebung:** PowerShell 7.x (`pwsh.exe`)
- **Export-Tools:** FFmpeg 6.0+ (auf der System-Variable `PATH` registriert)
- **Speicherplatz:** Mindestens 5 GB freier Festplattenspeicher empfohlen für unkomprimierte Sets.

---

## 2. Vorbereitung & Hardware-Verkabelung

1. Verbinden Sie den **Pioneer DDJ-FLX4** über das beiliegende USB-C-Kabel mit einem schnellen USB-Port Ihres PCs.
2. Schließen Sie Ihre Kopfhörer an den **PHONES**-Ausgang (3,5 mm Miniklinke) an der Vorderseite des DDJ-FLX4 an.
3. Schließen Sie Ihre Lautsprecher (Monitore) wahlweise an die **MASTER OUT**-Cinch-Buchsen des DDJ-FLX4 oder an Ihre normalen PC-Lautsprecher an.
4. Führen Sie vor dem ersten Start die Systemprüfung aus:
   Doppelklick auf **`Check-Prerequisites.exe`** (oder `Check-Prerequisites.cmd`).
   Alle Tests sollten grün mit `[OK]` bestätigt werden.

---

## 3. Konfiguration in rekordbox (Einmalig)

Damit das DJ Recording Studio den Master-Mix bitgenau und ohne Beeinträchtigung Ihres Kopfhörer-CUEs mitschneiden kann, wird die von AlphaTheta / Pioneer vorgesehene **PC MASTER OUT**-Funktion genutzt.

### Schritt-für-Schritt-Einrichtung:

1. Starten Sie **rekordbox** und wählen Sie oben links den **PERFORMANCE**-Modus.
2. Öffnen Sie die **Voreinstellungen** (Zahnrad-Symbol oben rechts) und wechseln Sie auf den Reiter **Audio**:
   - **Audio:** Wählen Sie `DDJ-FLX4 WASAPI`.
   - **Master Output:** `DDJ-FLX4 WASAPI : MASTER`
   - **Headphones Output:** `DDJ-FLX4 WASAPI : PHONES`
3. Schließen Sie die Voreinstellungen.
4. **WICHTIG – PC MASTER OUT aktivieren:**
   - In der oberen Kopfleiste von rekordbox befindet sich direkt links neben dem Zahnrad-Symbol ein kleines **Lautsprechersymbol** (**PC MASTER OUT**).
   - Klicken Sie dieses Symbol an, sodass es **aktiv / beleuchtet** ist.
   - Rekordbox gibt den Master am DDJ-FLX4 aus und spiegelt ihn an einen Windows-Wiedergabe-Endpunkt. Der Kopfhörer-CUE bleibt am DDJ-FLX4.

### Master über den FLX4 mit stummen Laptoplautsprechern

1. Lassen Sie **PC MASTER OUT** in rekordbox aktiv und behalten Sie den DDJ-FLX4 als Master-Ausgang bei.
2. Wählen Sie im Aufnahmetool den Windows-Endpunkt, auf den rekordbox den Master spiegelt, etwa **Lautsprecher (Synaptics SmartAudio HD) (Loopback)**.
3. Aktivieren Sie im Aufnahmetool **Windows-Ausgabe stummschalten** und prüfen Sie den Ausschlag der beiden Pegelanzeigen. Der Test am Synaptics-Endpunkt hat gezeigt, dass Windows ihn stummschalten kann, während die Aufnahme weiterhin das Signal erhält. Das Verhalten hängt vom Audiotreiber ab. Die App stellt den vorherigen Stummzustand beim normalen Schließen wieder her.

Bei **deaktiviertem PC MASTER OUT** braucht das Aufnahmetool einen eigenen Signalweg. Der direkte FLX4-WASAPI-Zugriff wurde bei laufendem rekordbox mit `0x8889000A` abgewiesen. Ein separater Stereo-Line-Eingang lässt sich als **Eingang** auswählen und mit dem FLX4-Master verbinden. Alternativ kann die interne Aufnahme in rekordbox den **Master Out** direkt aufnehmen.

---

## 4. Aufnahme durchführen

### Anwendung starten

Starten Sie die Anwendung wahlweise über:
- **`DJ-Recording-Studio.exe`**: **Empfohlen** – Native ausführbare Windows-Datei mit Anwendungs-Icon. Startet die Oberfläche direkt per Doppelklick ohne Konsolenfenster.
- **`Start-DJ-Studio.cmd`**: Alternative Startdatei mit Statusanzeige.
- **`Start-DJ-Studio.vbs`**: VBS-Starter für lautlosen Hintergrundaufruf.

### Bedienoberfläche (MainWindow):

```
+--------------------------------------------------------------------------+
|  DJ RECORDING STUDIO · DDJ-FLX4 & rekordbox Edition       [ - ] [ X ]    |
+--------------------------------------------------------------------------+
|  STATUS: Bereit   |   AUFNAHMEZEIT: 00:00:00   |   DROPS: 0 Frames       |
+--------------------------------------------------------------------------+
|  [L] [======================] -14.2 dBFS    CH 1 Fader: [=======   ] 72% |
|  [R] [======================] -14.2 dBFS    CH 2 Fader: [          ]  0% |
|                                             Crossfader: [====|=====] 50% |
+--------------------------------------------------------------------------+
|  Audio-Endpunkt: [Lautsprecher (Synaptics SmartAudio HD) (Loopback)   v] |
|  [X] Windows-Ausgabe stummschalten                                       |
|  Zielformat:     [MP3 · 192 kbit/s                                v]     |
|  Dateiname:      [Live_Set_20261115                                ]     |
+--------------------------------------------------------------------------+
|  [  AUFNAHME STARTEN  ]        [  PAUSE  ]        [  AUFNAHME STOPPEN  ] |
+--------------------------------------------------------------------------+
|  Freier Speicher: 57.1 GB (OK)                 [ Mini-Editor oeffnen ]   |
+--------------------------------------------------------------------------+
```

### Aufnahme-Workflow:

1. **Audioquelle & Format wählen:**
   - Wählen Sie Ihren PC MASTER OUT Endpunkt mit dem Zusatz **Loopback** (z. B. `Lautsprecher (Synaptics SmartAudio HD) (Loopback)`) oder einen angeschlossenen Stereo-Eingang mit dem Zusatz **Eingang**.
   - **Tipp (Stumme Laptop-Lautsprecher):** Setzen Sie den Haken bei **Windows-Ausgabe stummschalten**. Dadurch bleibt der Master am DDJ-FLX4 aktiv und hörbar, die integrierten Laptop-Lautsprecher bleiben jedoch stumm, während der Loopback-Stream das Audiosignal sauber aufzeichnet.
   - Wählen Sie Ihr gewünschtes Zielformat:
     - `MP3 · 192 kbit/s`: Ideal für Mixcloud / SoundCloud / Web-Upload.
     - `MP3 · 320 kbit/s`: Höchste MP3-Qualität.
     - `FLAC · 24-bit`: Verlustfreie Archivierung bei geringerer Dateigröße.
     - `WAV · 32-bit Float`: Unkomprimiertes Studio-Mastering-Format.
2. **Aufnahme starten:**
   - Klicken Sie auf den grünen Button **Aufnahme starten** (oder drücken Sie `F5` / `Leertaste`).
   - Die Statusanzeige schaltet auf **Aufnahme läuft**, der Timer beginnt zu zählen.
3. **Pegel & Fader überwachen:**
   - **Peak-Meters (L/R):** Zeigen mit 20 Hz Aktualisierungsrate den echten Audiopegel an. Idealerweise schlägt der Pegel zwischen **-18 dBFS und -6 dBFS** aus. Vermeiden Sie 0 dBFS (roter Bereich = Clipping).
   - **Fader-Balken:** Zeigen die 14-Bit-Präzision Ihrer DDJ-FLX4-Fader live an.
4. **Aufnahme beenden:**
   - Klicken Sie auf **Aufnahme stoppen**.
   - Das System schreibt final alle Header-Daten, konvertiert den temporären Stream atomar in Ihr Wunschformat und speichert die Datei im Ordner `artifacts/recordings/` (oder `recordings/`).
   - Die Original-Rohdaten werden erst gelöscht, nachdem die Zieldatei bitgenau validiert wurde.

---

## 5. Automatische Tracklisten & CUE-Sheet

Das DJ Recording Studio verfügt über eine hochpräzise **80/50/10-Hörbarkeits-Erkennungs-Engine**:

1. **Hörbarkeitskriterien:**
   - Wählen Sie in rekordbox die horizontale 2-Deck-Ansicht. Das Tool liest Titel, vorhandenen Interpreten und den laufenden Deck-Zeitgeber aus dieser Ansicht. Halten Sie das rekordbox-Fenster geöffnet.
   - Für einen Track muss die Wiedergabe laufen, der Kanal-Fader mindestens **80 %** erreichen und der Crossfader das Deck freigeben.
2. **Bestätigungsfenster (10 Sekunden):**
   - Bleibt der Track 10 Sekunden lang stabil hörbar, wird er automatisch als offizieller Track mit seinem exakten Einblend-Zeitstempel im Set registriert. Kurzes Vorhören oder Fader-Antesten wird verworfen.
3. **Re-Transition-Schutz (15 Sekunden):**
   - Schnelle Cuts oder Scratches unter 15 Sekunden unterbrechen die Tracklist nicht.
4. **CUE-Sheet & Tracklist-Export:**
   - Zusammen mit der Audiodatei wird automatisch eine standardkonforme `.cue`-Datei erzeugt:
     ```text
     FILE "Live_Mix_Set.mp3" MP3
       TRACK 01 AUDIO
         TITLE "gorgon city lick shot visualiser"
         INDEX 01 00:00:00
       TRACK 02 AUDIO
         TITLE "Dennis Cruz snatch"
         INDEX 01 04:12:35
     ```
   - Kompatibel mit **Mixcloud**, **SoundCloud**, **YouTube Kapitelmarken**, **rekordbox** und **CUETools**.

---

## 6. Mini-Editor

Klicken Sie auf **Mini-Editor öffnen**, um:
- Die erkannten Tracks und deren Startzeitpunkte zu überprüfen.
- Schreibfehler in Titeln oder Interpreten vor dem Export zu korrigieren.
- Zusätzliche manuelle Track-Marker einzufügen oder unerwünschte Marker zu löschen.
- Das finale CUE-Sheet oder eine formatierte Text-Trackliste (`_tracklist.txt`) neu zu generieren.

---

## 7. Crash-Sicherheit & Wiederherstellung

- **Kontinuierliches Checkpointing:** Während der Aufnahme werden alle 5 Sekunden die RIFF-Header-Größen auf dem Datenträger aktualisiert.
- **Schutz bei Stromausfall:** Sollte der Computer während eines Sets abstürzen, ist die Aufnahme **nicht** unbrauchbar.
- Zur manuellen Header-Reparatur einer beschädigten WAV-Datei steht das Modul `WavRecovery` bereit:
  ```powershell
  pwsh -Command "[DjStudio.Storage.WavRecovery]::RepairHeader('artifacts/recordings/MeinSet_temp.wav')"
  ```
  Danach kann die WAV-Datei in jedem Audioplayer sofort geöffnet und abgespielt werden.

---

## 8. Häufige Fragen & Fehlerbehebung (FAQ)

### Die Aufnahme bleibt stumm (Pegel schlägt nicht aus)
- **Ursache:** PC MASTER OUT in rekordbox ist nicht aktiv oder der Master-Lautstärkeregler am DDJ-FLX4 steht auf Null.
- **Lösung:** Klicken Sie auf das PC MASTER OUT Lautsprechersymbol in rekordbox (muss blau/aktiv sein) und drehen Sie den `MASTER LEVEL`-Knopf am Controller auf.

### Die Fader in der GUI bewegen sich nicht
- **Ursache:** Der DDJ-FLX4 ist nicht per USB verbunden oder ein anderes Programm beansprucht exklusiven Zugriff auf den MIDI-Port.
- **Lösung:** Starten Sie `Check-Prerequisites.cmd`. Stellen Sie sicher, dass der Controller im Geräte-Manager unter Audio-, Video- und Gamecontroller aufgeführt ist.

### Rekordbox erzeugt Knackser oder Audio-Aussetzer
- **Ursache:** Zu niedrige Puffergröße in rekordbox bei schwachen CPUs.
- **Lösung:** Das DJ Recording Studio greift passiv über das Windows-WASAPI-Loopback zu (0 zusätzliche Audio-Latenz auf Rekordbox). Erhöhen Sie in den rekordbox-Audioeinstellungen die Puffergröße von 128 auf 256 oder 512 Samples.

### CUE-Sheet enthält "Deck 1 Track" statt der echten Songnamen
- **Ursache:** Die Windows UI-Automation (UIA) konnte die Trackbeschriftungen aus rekordbox nicht abfragen (z.B. weil rekordbox minimiert war).
- **Lösung:** Öffnen Sie den **Mini-Editor** nach der Aufnahme, um die Songtitel bequem einzutragen, oder halten Sie das rekordbox-Fenster während des Sets sichtbar.
