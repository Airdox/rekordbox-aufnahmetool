# Entwicklungsjournal

## 2026-11-15

### Phase 0

| Prüfung | Beobachtung |
|---|---|
| Projektgrenze und Git | `E:\rekordbox aufnahmetool` war leer. `git status` meldete zunächst kein Repository. `git init --initial-branch=main` legte ein lokales Repository in genau diesem Ordner an. |
| Windows und Datenträger | Windows 11 Home x64 25H2, Build 26200.9711. Projektlaufwerk NTFS, beim Abruf ca. 57,3 GiB frei. Das ist eine Momentaufnahme für die Planung, die Aufnahme muss die tatsächlichen Ziel- und Temporärlaufwerke separat prüfen. |
| Audio | `Get-PnpDevice -Class AudioEndpoint -PresentOnly` meldete einen FLX4-Capture- und einen FLX4-Render-Endpunkt mit identischem Anzeigenamen. Richtung aus Windows-Endpunktkennungen abgelesen. FLX4-Medieneintrag mit Microsoft-USB-Treiber `wdma_usb.inf`, Version `10.0.26100.9457`, erkannt. Die Endpunkte wurden nicht geöffnet. |
| Controller | `Get-PnpDevice -PresentOnly` meldete `MidiEndpoint DDJ-FLX4` mit Status `OK`. `midisrv` lief. Zustand der WinMM-/WinRT-Weiterleitung und echter Multi-Client-Zugriff bleiben ungeprüft. |
| rekordbox | Uninstall-Registrierung meldete `7.2.16.0342` x64. Während der Prozessabfrage lief kein rekordbox-Prozess. Firmware, Audioeinstellungen, Lizenzplan, tatsächlich nutzbare Eingänge und analoges Referenzequipment sind ungeklärt. |
| Werkzeuge | Git 2.53.0.windows.1, PowerShell, `rg`, Python 3.14.7, Node 22.23.2, FFmpeg und ffprobe 8.1 Essentials vorhanden. FFmpeg-Buildflags enthalten `--enable-gpl`, `--enable-version3` und `--enable-libmp3lame`. Bei der Suche war weder `dotnet` noch `cl`/`msbuild` im PATH auffindbar. Auch ein SDK am üblichen .NET-/Windows-Kits-Pfad und eine von `vswhere` erkannte VS-Instanz waren nicht nachweisbar. |
| Testmöglichkeiten | Windows-Shell und Internetzugriff wurden genutzt. Computer Use für native Windows-Oberflächen steht als Werkzeug zur Verfügung. Sein Einsatz mit DJ-Software steht aus. Phase 2 braucht ein kleines Capture-Programm oder ein bekanntes Referenzwerkzeug, lokale Testtracks und Zugriff auf die Bedienelemente am FLX4. |
| Delegation | `list_agents` zeigte zunächst nur den Orchestrator. Die Umgebung bietet vier gleichzeitige Teilnehmer inklusive Orchestrator, mit Nachrichten, Wartefunktion, Unterbrechung und Folgeaufträgen. Drei fachliche Subagenten wurden gestartet und lieferten Befunde. Gemeinsamer Workspace, ein Schreiber in Phase 1. Die tatsächlich genutzte Delegation ist der lokale Nachweis. Die OpenAI-Produktdokumentation beschreibt parallel laufende Agenten im Desktop-Kontext. [OpenAI Developers](https://developers.openai.com/blog/building-frontend-uis-with-codex-and-figma) |

### Phase 1

1. Recherche und Verifikation bestätigten unabhängig den Herstellerpfad über PC MASTER OUT sowie die Grenzen von Endpunkt- und Prozess-Loopback. Der FLX4-Treibereintrag und das Handbuch stützen einen treiberarmen ersten Versuch. Das Handbuch liefert mit dem Low-Latency-MIC einen konkreten Fall, in dem physischer und digitaler Master abweichen können.
2. Die Suche nach unterstützten Live-Track- und Deckdaten ergab XML, History und Partnerfunktionen mit jeweils engeren Einsatzgrenzen. Eine zwischenzeitliche Vermutung zu einem CUE-Sidecar des rekordbox-Recorders ließ sich im überprüften Handbuch nicht belegen. Für den Abnahmeplan ist deshalb nur der dokumentierte WAV-Recorder als Vergleich vorgesehen. Die History-Grenze aus dem Handbuch und die abweichende Angabe eines Drittprodukts bleiben getrennt erfasst.
3. Die Qualitätssichtung bestätigte die technische Eignung mehrerer Exportkandidaten und präzisierte die Freigabebedingung für das Löschen der Original-WAV. Der lokale FFmpeg-Build dient als Prüfwerkzeug. Paketwahl und Lizenzprüfung für die Weitergabe bleiben Freigabeschritte.
4. Kein Code, keine Installation, kein Start von rekordbox und keine Signalaufnahme in diesem Arbeitsabschnitt. Die ausgeführten Prüfungen beschränkten sich auf Umgebung, Quellen und Dokumente.
5. Der Qualitätsagent hat die vier Dokumente unabhängig gegen die sieben unmittelbaren Deliverables geprüft. Im Anschluss wurden die Fremdtonkontrolle für Endpunkt-Loopback und die Freigabesperre bei fehlenden Trackdaten präzisiert.

### Entscheidungen und Fehlerhistorie

| ID | Beobachtung und Entscheidung | Zustand |
|---|---|---|
| D-01 | Reihenfolge der ersten Machbarkeitsläufe anhand der dokumentierten Herstellerkonfiguration gesetzt. FLX4-Capture, direkter Render-Loopback und Prozess-Loopback bleiben messbare Vergleichspfade. Prüfung in Phase 2. | Offen |
| D-02 | Datenquellen mit unbestätigter Trackidentität bzw. Fadersemantik bleiben Kandidaten. Die Schwellen 80/50/10 und das 15-s-Fenster sind im Versuchsplan abgebildet. Prüfung in Phase 2. | Offen |
| E-01 | `git status` scheiterte zunächst am fehlenden Repository. Lokales Repository angelegt, Projektwurzel bestätigt. | Abgeschlossen |
| E-02 | `dotnet --list-sdks` war nicht ausführbar. SDK-Suchorte und weitere Compiler geprüft. Für den später gewählten Prototyp muss die passende Toolchain verfügbar gemacht werden. | Offen |
| E-03 | Microsoft nennt für Prozess-Loopback in offiziellen Seiten zwei Buildgrenzen. Der Testhost überschreitet beide. Eine mögliche spätere Mindestversion benötigt einen eigenen Test. | Offen |

### Eskalationen und Versionshistorie

Die Machbarkeit von Live-Trackdaten ist kritisch und ungeklärt. Es liegt noch kein praktisch bestätigter Projektblocker vor. [Eskalationsbedingungen](machbarkeit.md#eskalation-und-freigabe)

2026-11-15 · Erster Dokumentationsstand für Phase 0 und 1. Ein Produktstand oder Release liegt noch nicht vor.
