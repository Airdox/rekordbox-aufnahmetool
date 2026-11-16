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

- **Kopfzeile:** Auswahl von Audioquelle, Windows-Stummschaltung, Format und Schnellzugriff auf Speicherort und Mini-Editor.
- **Aufnahmedauer & Transportleiste:** Großanzeige der Aufnahmezeit (HH:MM:SS), freier Festplattenspeicher sowie Start-, Pause- und Stop-Buttons.
- **Echtzeit-Wellenform & Spitzenpegel (Dominante Großanzeige):**
  - **Zweikanal-Wellenformstreifen (180 Pixel Höhe):** Hochauflösende visuelle Echtzeit-Darstellung mit adaptiver 22 Pixel Zeitleiste (Time-Ruler). Kanal Links in Cyan, Kanal Rechts in Smaragdgrün.
  - **Interaktive Zoom-Modi:** Schnelle Umschaltung zwischen **15 s**, **30 s**, **60 s**, **3 min** und **Alles** (Vollständiger Set-Verlauf mit verlustfreier Min/Max-Hüllkurven-Aggregation, die selbst einzelne Transienten und Übersteuerungs-Spitzen sichtbar hält).
  - **Deckenreferenz & Hilfslinien:** Subtile 0 dBFS Decken- und Bodenlinien sowie -3 dBFS / -6 dBFS Leitlinien und Nulldurchgangs-Mitte zur präzisen visuellen Pegelkontrolle.
  - **Echtes ITU-R BS.1770-4 True Peak Metering:** 4-fach überabgetasteter Polyphasen-FIR-Filter zur Erkennung verdeckter Inter-Sample Peaks (ISP), angezeigt in dBFS-TP (`L: -X.X dBFS-TP | R: -X.X dBFS-TP`) neben den Sample-Spitzenwerten.
  - **Clipping-Warnindikator:** Leuchtet bei digitalem Clipping oder Inter-Sample-Peaks (≥ 0.0 dBFS) sofort rot auf (`⚠ CLIPPING`) mit 2 Sekunden Haltezeit (Latch).
- **Controller- & Hörbarkeits-Monitor:** Präzise Anzeige von Kanal-Fader 1, Crossfader und Kanal-Fader 2 in Prozent sowie der aktuelle Hörbarkeitsstatus (Deck 1 / Deck 2 / Übergang).
- **Automatische Trackliste:** Live-Tabelle aller bestätigten Songs mit Startzeit, Deck-Nummer, Titel, Interpret und Status.
- **Nachträglicher Export-Button:** Nach Beenden der Aufnahme steht in der Kopfleiste jederzeit die Schaltfläche **💾 Aufnahme exportieren...** bereit, um den Exportdialog erneut zu öffnen.

### Aufnahme-Workflow:

1. **Audioquelle & Format wählen:**
   - Wählen Sie Ihren PC MASTER OUT Endpunkt mit dem Zusatz **Loopback** (z. B. `Lautsprecher (Synaptics SmartAudio HD) (Loopback)`) oder einen angeschlossenen Stereo-Eingang mit dem Zusatz **Eingang**.
   - **Tipp (Stumme Laptop-Lautsprecher):** Setzen Sie den Haken bei **Windows-Ausgabe stummschalten**. Dadurch bleibt der Master am DDJ-FLX4 aktiv und hörbar, die integrierten Laptop-Lautsprecher bleiben jedoch stumm, während der Loopback-Stream das Audiosignal sauber aufzeichnet.
   - Wählen Sie Ihr gewünschtes Zielformat:
     - `MP3 · 320 kbit/s`: Höchste MP3-Qualität mit ID3v2.3 Tags (Standard).
     - `MP3 · 192 kbit/s`: Kompakte MP3-Größe für Web-Uploads.
     - `FLAC · 24-bit`: Verlustfreie Archivierung bei reduzierter Dateigröße.
     - `WAV · 24-bit`: Unkomprimiertes Studio-Mastering-Format.
2. **Aufnahme starten:**
   - Klicken Sie auf den roten Button **● AUFNAHME**.
   - Die Statusanzeige schaltet auf **Aufnahme läuft**, der Timer zählt hoch und die Wellenform visualisiert das eingehende Signal live.
3. **Aufnahme beenden & Metadaten eingeben (Prio 2 – Nach Rekordbox-Vorbild):**
   - Klicken Sie auf **■ STOP**.
   - Die Audioaufnahme stoppt sofort; die Rohdaten sind sicher als temporäre WAV-Datei auf dem Datenträger abgelegt.
   - Es öffnet sich automatisch das **Metadaten- & Exportfenster**:
     - **Mix-Titel & DJ / Interpret:** Frei editierbar, wird automatisch vorbefüllt.
     - **Album / Event, Genre, Jahr, Datum & Kommentar:** Vollständige ID3v2.3 (MP3), Vorbis- (FLAC) oder INFO-Tags (WAV).
     - **Dateiname:** Wird automatisch passend vorgeschlagen (z. B. `DJ - Mix-Titel_Zeitstempel`) und kann individuell angepasst werden.
     - **Zielordner:** Frei wählbar mit Ordner-Browser.
   - **Speichern & Exportieren:**
     - Kodiert den Mix mit allen eingegebenen Metadaten.
     - Erzeugt standardkonforme **CUE-Sheet-** (`.cue`) und **Tracklisten-Textdateien** (`_tracklist.txt`) im selben Ordner.
     - **One Final Audio File Rule (Prio 1):** Nach erfolgreichem Export verbleibt ausschließlich die fertige Audiodatei (z. B. `.mp3`) sowie die CUE/TXT-Dateien im Zielordner. Die temporäre Arbeitsdatei (`_temp.wav`) und alle Staging-Dateien werden automatisch und rückstandslos bereinigt!
     - *Fehlerschutz:* Sollte ein Export fehlschlagen, bleibt die temporäre WAV-Datei unberührt erhalten, damit kein Set verloren gehen kann.
   - **Nur WAV behalten & Nachträglicher Export:**
     - Bricht den Export ab und behält die unkomprimierte Original-WAV-Aufnahme ohne Neukodierung.
     - **Nachträglicher Export:** Der Export kann jederzeit über die Schaltfläche **💾 Aufnahme exportieren...** in der Titelleiste der Hauptanwendung erneut aufgerufen werden.

---

## 5. Automatische Tracklisten & 5-Minuten-Deduplizierung

Das DJ Recording Studio verfügt über eine hochpräzise **80/50/10-Hörbarkeits-Engine** mit Duplikat-Schutz:

1. **Hörbarkeitskriterien:**
   - Für einen Track muss die Wiedergabe laufen, der Kanal-Fader mindestens **80 %** erreichen und der Crossfader das Deck freigeben.
2. **Bestätigungsfenster (10 Sekunden):**
   - Bleibt der Track mindestens 10 Sekunden lang stabil hörbar, wird er automatisch als offizieller Track mit seinem exakten Einblend-Zeitstempel im Set registriert. Kurzes Antesten oder Fader-Zucken unter 10 Sekunden wird verworfen.
3. **5-Minuten-Deduplizierungsregel (Prio 4):**
   - Ein einmal bestätigter Track kann innerhalb von **300 Sekunden (5 Minuten)** nicht versehentlich als Duplikat neu hinzugefügt werden, selbst wenn zwischenzeitlich andere Tracks laufen oder der Fader mehrfach hochgezogen wird.
   - Erst nach Ablauf der 5-Minuten-Sperrfrist kann derselbe Song regulär als neuer Track-Eintrag bestätigt werden.
4. **Re-Transition-Schutz (15 Sekunden):**
   - Schnelle Cuts oder Scratches unter 15 Sekunden unterbrechen die Tracklist nicht.
5. **CUE-Sheet & Tracklist-Export (Prio 3):**
   - Zusammen mit der Audiodatei wird automatisch eine standardkonforme `.cue`-Datei mit vollständigen Mix-Headern (PERFORMER, TITLE, REM GENRE, REM DATE) und Dateireferenz erzeugt:
     ```text
     PERFORMER "DJ Antigravity"
     TITLE "Friday Night Session"
     REM GENRE "Techno"
     REM DATE "2026-11-16"
     FILE "DJ Antigravity - Friday Night Session.mp3" MP3
       TRACK 01 AUDIO
         TITLE "Seven Cities"
         PERFORMER "Solarstone"
         INDEX 01 00:00:00
       TRACK 02 AUDIO
         TITLE "Strobe"
         PERFORMER "deadmau5"
         INDEX 01 04:12:35
     ```
   - **Kumulative CUE-Zeitstempel bei langen Sets:** Bei Sets über 60 Minuten werden CUE-Minuten normkonform kumulativ fortgeführt (z. B. `INDEX 01 75:30:37` statt eines Überlaufs auf `15:30:37`), sodass auch mehrstündige Sets fehlerfrei von Medienplayern und Schnittsoftware gelesen werden.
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

### Mein zuvor genutzter Zielordner / USB-Stick ist nicht verbunden
- **Verhalten:** Das DJ Recording Studio speichert Ihren zuletzt gewählten Zielordner persistent in `%APPDATA%\DJRecordingStudio\settings.json`.
- **Lösung:** Ist das Laufwerk beim Programmstart nicht erreichbar (z. B. USB-Stick abgesteckt), fragt das Tool interaktiv, ob ein alternativer Ordner gewählt werden soll. Ohne Bestätigung greift es transparent auf das sichere Standardverzeichnis `artifacts/recordings` zurück, ohne abzustürzen.
