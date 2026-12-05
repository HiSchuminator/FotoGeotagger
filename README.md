# Foto-Geotagger

Windows-App (WPF, .NET 8), mit der Fotos nachtrÃ¤glich mit einem Standort versehen werden.
Der Ort wird per Klick auf einer Karte (OpenStreetMap, Leaflet) gesetzt und als GPS-Position in die
EXIF-Daten geschrieben. Die Fotos werden in einen Zielordner gespeichert, die Originale bleiben unverÃ¤ndert.

## Funktionen

- Quell- und Zielordner wÃ¤hlen oder per Copy und Paste einfÃ¼gen, letzter Quellordner wird gemerkt
- Namensformat, Standard: `YYYY-MM-DD_HHMMSS_Bundesland_Ort_XXX`
- Karte mit Berlin als Startansicht, Ortssuche, Button "Zum Pin", Button "Pin entfernen" (auch per Rechtsklick auf den Pin)
- Bundesland und Ort werden nach dem Klick automatisch ermittelt (Nominatim)
- Besuchte Orte: Archivordner einlesen, Fotos als Cluster-Pins, gespeicherter Stand, nur Neues wird nachgelesen
- Aufnahmedatum und Uhrzeit bearbeiten, letztes Datum wird gemerkt
- Fotoliste mit Miniaturen, groÃŸe Vorschau, Drehung nach EXIF-Ausrichtung
- Start im maximierten Fenster
- Formate: JPG/JPEG, TIFF und PNG (Haken Ã¼ber der Fotoliste blenden Formate ein oder aus). TIFF und PNG werden
  mit eigenem Code beschrieben (Aufnahmedatum und GPS). HEIC, GIF und BMP sind nicht mÃ¶glich, dafÃ¼r wÃ¤re ExifTool nÃ¶tig.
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

Der Ordner `Web` (Karte) muss neben der EXE liegen, er wird beim VerÃ¶ffentlichen mitkopiert.

## Beispielbilder

Der Ordner `Beispielbilder` enthÃ¤lt fÃ¼nf Fotos zum Ausprobieren (Unsplash-Lizenz, Autoren in `QUELLEN.txt`).

## Hinweise

- Einstellungen und Speicher liegen unter `%LOCALAPPDATA%\FotoGeotagger`.
- Fehler werden in `%LOCALAPPDATA%\FotoGeotagger\crash.log` protokolliert.
- Kartenkacheln und Ortsnamen benÃ¶tigen eine Internetverbindung.

