# Foto-Geotagger

Windows-App (WPF, .NET 8), mit der Fotos nachträglich mit einem Standort versehen werden.
Der Ort wird per Klick auf einer Karte (OpenStreetMap, Leaflet) gesetzt und als GPS-Position in die
EXIF-Daten geschrieben. Die Fotos werden in einen Zielordner gespeichert, die Originale bleiben unverändert.

## Funktionen

- Quell- und Zielordner wählen oder per Copy und Paste einfügen, letzter Quellordner wird gemerkt
- Namensformat, Standard: `YYYY-MM-DD_HHMMSS_Bundesland_Ort_XXX`; weitere Vorschläge in der Aufklappliste:
  `YYYY-MM-DD_Bundesland_Ort_XXX` und `YYYY-MM-DD_Bundesland_Ort`. `XXX` ist eine automatische fortlaufende
  Nummer (000, 001, …) je gleichem Namen, vorhandene Dateien werden übersprungen
- Karte mit Berlin als Startansicht, Ortssuche, Button "Zum Pin", Button "Pin entfernen" (auch per Rechtsklick auf den Pin)
- Alle Eingabefelder (Quell-, Ziel-, Archivordner, Namensformat, Bundesland, Ort, Suche) merken sich die zuletzt
  eingegebenen Werte und bieten sie über den Pfeil rechts im Feld zur Auswahl an (je Feld die letzten 15)
- Klick auf ein Foto mit GPS-Daten setzt den Pin an dessen Standort auf der Karte
- Bundesland und Ort werden nach dem Klick automatisch ermittelt (Nominatim)
- Besuchte Orte: Archivordner einlesen, alle Orte als rote Pins (nahe Orte als Cluster mit Anzahl) für eine Übersicht,
  Button "Alle Orte" zoomt auf alle Pins, gespeicherter Stand, nur Neues wird nachgelesen
- Aufnahmedatum und Uhrzeit bearbeiten, letztes Datum wird gemerkt
- Fotoliste mit Miniaturen, große Vorschau, Drehung nach EXIF-Ausrichtung
- Start im maximierten Fenster
- Eingebaute Bedienungsanleitung: Button "Anleitung (F1)" unten rechts oder Taste F1
- Vorschaubild zoomen: Mausrad (bis 12-fach, um die Mausposition), Ziehen verschiebt, Doppelklick setzt zurück;
  beim Hineinzoomen wird das Foto in höherer Auflösung nachgeladen
- Mehrfachauswahl in der Fotoliste (Shift/Strg, Leertaste setzt Haken), Rechtsklick-Menü zum Markieren
  (ausgewählte, alle ohne GPS, alle mit GPS)
- Drag & Drop: Ordner oder Fotos aufs Fenster ziehen lädt sie
- "Ort übertragen": Ort eines ausgewählten Fotos mit GPS auf die markierten Fotos übertragen
- "Nach Zeit zuordnen": Fotos ohne GPS bekommen den Ort des zeitlich nächsten Fotos mit GPS (Zeitfenster einstellbar,
  Standard 30 Minuten). Ein zugeordneter Ort hat Vorrang vor dem Pin.
- Vorschau vor dem Schreiben: Tabelle mit neuem Namen, Datum, Ort und Koordinaten, erst "Jetzt schreiben" legt Dateien an
- Option "Originale umbenennen und überschreiben (keine Kopie)": taggt und benennt die Originale direkt um, mit roter
  Warnung, Rückfrage und Arbeitskopie (bei Fehlern bleibt das Original unverändert). Nicht rückgängig zu machen.
- Beim Überschreiben der Originale optional ohne Umbenennen (Name bleibt, nur Ort und Datum werden eingetragen)
- Filter "Nur Fotos ohne GPS anzeigen"
- Roter Archiv-Pin: Popup mit kleinem Vorschaubild eines Beispielfotos
- Moderne, abgerundete Buttons; Protokoll und Anleitung dezent ohne Rahmen
- Fotoliste in eigener Spalte, Spaltenbreiten verschiebbar; Ansicht umschaltbar (Groß, Mittel, Klein, Mini) für mehr Fotos auf einmal
- Option "Dateidatum auf Aufnahmedatum setzen" (Änderungs- und Erstelldatum der geschriebenen Dateien)
- GPX-Track zuordnen: Fotos ohne GPS bekommen den Ort aus einer GPX-Datei passend zur Aufnahmezeit (mit Korrektur der Kamera-Uhr)
- Ortsnamen (Stadt, Bundesland, Land) als IPTC-Stichwörter in JPG schreiben (Option)
- Duplikat-Warnung in der Vorschau (gleiche Aufnahmezeit und fast gleiche Größe im Zielordner/Archiv), Miniaturbilder in der Vorschau
- Vorschaubildgröße stufenlos per Schieberegler oder Strg + Mausrad, Umschalter Kacheln/Liste
- Foto aus der Liste per Drag & Drop auf die Karte ziehen setzt den Pin an der Fallposition
- Favoriten: häufige Orte speichern, per Klick als Pin setzen, löschen (Button "★ Favoriten")
- Protokoll (`protokoll.csv`) und "Letzten Lauf rückgängig" (erzeugte Fotos landen im Papierkorb)
- Grüne Pins zeigen die Fotos mit GPS im Quellordner, "Alle Orte" zoomt auf rote und grüne Pins
- Kartenstil umschaltbar (Straßenkarte, Satellit, Gelände) und Ebenen ein- oder ausblendbar (Symbol oben rechts)
- Klick auf einen roten Archiv-Pin: "Diesen Ort übernehmen" setzt ihn als Arbeits-Pin
- Formate: JPG/JPEG, TIFF und PNG (Haken über der Fotoliste blenden Formate ein oder aus). TIFF und PNG werden
  mit eigenem Code beschrieben (Aufnahmedatum und GPS). HEIC, GIF und BMP sind nicht möglich, dafür wäre ExifTool nötig.
  Hinweis: Windows zeigt EXIF in PNG-Dateien selbst nicht an, andere Programme (z. B. ExifTool) lesen es.

## Bauen und starten

Voraussetzungen: .NET 8 SDK, Microsoft WebView2 Runtime (unter Windows 11 meist vorhanden).

```powershell
dotnet run -c Release
```

Einzelne EXE erzeugen:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Installer (Setup.exe) erzeugen, benötigt Inno Setup 6:

```powershell
powershell -File installer\build.ps1
```

Ergebnis: `installer\Output\FotoGeotagger-Setup.exe` (rund 70 MB, Installation pro Benutzer ohne Administratorrechte,
Startmenü-Eintrag, optional Desktop-Symbol, Deinstallation über die Windows-Einstellungen). Die Setup-Datei liegt nicht
im Quellcode (in `.gitignore`), sondern als Datei unter **Releases** des GitHub-Projekts zum Herunterladen.

Der Ordner `Web` (Karte) muss neben der EXE liegen, er wird beim Veröffentlichen mitkopiert.

## Beispielbilder

Der Ordner `Beispielbilder` enthält Fotos zum Ausprobieren in JPG, TIFF und PNG (Unsplash-Lizenz, Autoren in `QUELLEN.txt`).
Die drei Dateien `Beispiel_GPS_*.jpg` haben bereits GPS-Daten und ein Aufnahmedatum. Beides wurde nachträglich
eingetragen und gehört nicht zum echten Aufnahmeort der Motive.

## Hinweise

- Einstellungen und Speicher liegen unter `%LOCALAPPDATA%\FotoGeotagger`.
- Fehler werden in `%LOCALAPPDATA%\FotoGeotagger\crash.log` protokolliert.
- Kartenkacheln und Ortsnamen benötigen eine Internetverbindung.


## Unterordner und Netzlaufwerke (v1.7)

- „Wählen …“ → „Ordner wählen“ oder „Über ein Foto wählen“; Häkchen „Unterordner einbeziehen“ listet auch Bilder in Unterordnern.
- Netzlaufwerke/NAS (Laufwerksbuchstabe oder UNC-Pfad) werden unterstützt: Zeitlimit bei nicht erreichbaren Laufwerken, paralleles Lesen mit Fortschritt, Tagging über lokale Arbeitskopie.

- Doppelklick auf ein Foto oeffnet es gross (90 % des Bildschirms) (v1.8).

- Option "Aufnahmedatum im Foto nicht aendern (nur GPS schreiben)" sowie "Alle anwaehlen / Alle abwaehlen" (v1.10).

- Optionen links in Gruppen; letzter Stand (Optionen, Formate, Fenster, Spaltenbreiten) bleibt beim Neustart erhalten (v1.11).

- "Datum nicht uebernehmen (nur GPS)" am Anwenden-Button; Standarddatum 01.01.2000 im Datums-Aufklappmenue (v1.12).

- Datumsmenue: "Unbekanntes Datum 01.01.1900" fuer Fotos ohne bekanntes Aufnahmedatum (v1.13).

- Neues Layout (v1.14): Schrittleiste, Ordner-Kopfzeile, Menue "Optionen", Filter-Chips, Menues Auswahl/Zuordnen/Datum/..., Zusammenfassung in der Aktionsleiste; Filter "Datum unbekannt", Datum verschieben, Pin zuweisen, nach Tag gruppieren, GPS entfernen, Vorschaukarte und Export (CSV/GPX), Bildwechsel im Viewer.

- Teilen ueber den Windows-Teilen-Dialog (WhatsApp, E-Mail, Teams) mit Nachricht; Version in Titelleiste und Fussleiste; Vorschaubereich per Trennlinie in der Hoehe verstellbar (v1.15).

- Untere Aktionsleiste neu gestaltet: Fortschritt als duenner Streifen, Zusammenfassung links, Aktionen rechts, Fusszeile mit Protokoll, Anleitung und Version (v1.16).

- HEIC/RAW-Unterstuetzung (v1.17): Dateien bleiben unveraendert, Standort/Datum in XMP-Begleitdatei. Manuelle Update-Pruefung mit Download und Installation ("Nach Update suchen").

- Ordnerstruktur im Zielordner (z. B. YYYY/MM, Bundesland/Ort), Platzhalter Original und Unterordner, exakte Duplikate in der Auswahl erkennen, Dateidatum-Fallback = aelteres von Erstell-/Aenderungsdatum (v1.18).

- Dateinamen-Vorschlaege mit Original-Dateiname im Aufklappmenue (v1.19).

- Explorer-Ansichten (Symbole, Liste, Details, Kacheln, Inhalt), Videoformate, Ort und Datum in einer Karte unter der Map (v1.20).

- Eigene Dateiendungen (Menue am Video-Chip), v1.21.

- GPS- und Datum-Badges in allen Ansichten, Haken bei Mehrfachauswahl, Foto-Formate im Dropdown (v1.22).

- Quell- und Zielordner untereinander im linken Panel, Zielzeile bei Ueberschreiben ausgegraut (v1.23).

- Button "Datum unbekannt" zur Direktwahl neben "Auf markierte" (v1.24).

- Vorschaufenster ein-/ausklappbar (Button "Vorschau" oder F4), v1.25.

- Zuordnen als Fenster mit vier Karten, Archiv-Chip mit durchsuchbarer Liste der besuchten Orte (v1.26).

- Auswahl und Datum als Fenster im Stil von Zuordnen (v1.27).
- Aufraeumen (v1.28): exakte Duplikate (SHA-256), aehnliche Bilder (dHash, Grenzfaelle optional per KI), wenig wertvolle Bilder (Screenshots, Chat-Bilder, Notizfotos: Regeln + KI); Loeschen nur in den Papierkorb (Entf, Protokoll geloescht.log); lokale KI ueber Ollama mit Erkennung des besten Bildmodells und Modellvorschlaegen, Einstellungen unter Optionen > KI-Erkennung. Online-KI ist fuer v1.29 geplant.
- Online-KI (v1.29, optional): Google Gemini, OpenRouter (kostenlose Vision-Modelle) oder eigener OpenAI-kompatibler Endpunkt; API-Schluessel per DPAPI verschluesselt, Abfrage vor jedem Online-Lauf, nur verkleinerte Bilder ohne Metadaten, Modellliste und Verbindungstest unter Optionen > KI-Erkennung.
- Startbild (v1.30): Splashscreen erscheint sofort beim Programmstart, bis das Hauptfenster geladen ist.
- Restzeit-Anzeige (v1.31): bei der KI-Pruefung zeigt die Statuszeile Anzahl, Prozent und geschaetzte Restzeit.
- Splashscreen mittig (v1.32): DPI-Manifest (PerMonitorV2), damit das Startbild auf skalierten Monitoren genau mittig erscheint.
- Auswahldialoge im Hilfsprozess (v1.33): Quell-, Ziel-, Archivordner und Fotoauswahl laufen in einem eigenen Prozess, damit ein Absturz einer Windows-Kontextmenue-Erweiterung (z. B. Netzlaufwerk) nicht die App beendet.
- Anwenden-Button (v1.34): nur aktiv, wenn mindestens ein Foto markiert ist.
- Aehnliche Bilder (v1.35): die beste Fassung bleibt immer (Aufloesung, Schaerfe, Dateigroesse, GPS, Datum); nur eindeutig schlechtere Bilder werden zum Loeschen vorgeschlagen, gleichwertige und solche mit exklusiven GPS-Daten nur angezeigt.
- Zwischenspeicher (v1.36): Metadaten, Vorschaubilder und Pruefsummen werden lokal gemerkt, damit das erneute Laden von NAS/Netzlaufwerken schnell geht; Schalter und Leeren unter Optionen.
- Neue Oberflaeche als Vorschau (v1.36): Optionen > Oberflaeche; Ansichten Orte setzen / Aufraeumen / Meine Orte, Detailleiste rechts, Befehlssuche Strg K; Neustart noetig, alte Oberflaeche bleibt Standard.
- v1.37: kleinere Aktionsleiste (Buttons), robustere Fortschrittsanzeige beim Laden.
