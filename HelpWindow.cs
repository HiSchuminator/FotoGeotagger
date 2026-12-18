using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace FotoGeotagger;

// Anleitung zur Bedienung (Button "Anleitung" oder F1).
public class HelpWindow : Window
{
    private static readonly (string Title, string[] Lines)[] Sections =
    {
        ("So geht es in 6 Schritten", new[]
        {
            "1. Quellordner wählen (Button „Wählen …“ oder Pfad einfügen) oder einen Ordner bzw. Fotos aufs Fenster ziehen.",
            "2. Zielordner wählen. Dorthin werden die getaggten Kopien geschrieben, die Originale bleiben unverändert.",
            "3. Fotos in der Liste anhaken.",
            "4. Auf der Karte klicken, um den Ort zu setzen. Bundesland und Ort werden automatisch ermittelt und lassen sich ändern.",
            "5. „Standort auf Fotos anwenden“ klicken, die Vorschau prüfen und „Jetzt schreiben“ wählen.",
            "6. Bei Bedarf „Letzten Lauf rückgängig“: Die erzeugten Fotos kommen in den Papierkorb."
        }),
        ("Ordner und Eingabefelder", new[]
        {
            "• Quell-, Ziel- und Archivordner lassen sich per Button wählen oder als Pfad einfügen (Strg+V).",
            "• Neues Layout (v1.14): Oben stehen die Schrittleiste (Quelle, Fotos wählen, Ort setzen, Schreiben – erledigte Schritte sind grün) und „Optionen“. Quell- und Zielordner stehen untereinander ganz oben im linken Panel; ist „Originale überschreiben“ aktiv, wird die Zielzeile ausgegraut. Selten gebrauchte Einstellungen (Ortsstichwörter, Dateidatum, Originale überschreiben, Namensformat) stecken im Menü „Optionen“. Links liegt die Fotoliste, rechts die Karte; Bundesland, Ort und gewählter Punkt stehen direkt unter der Karte. Unten zeigt die Aktionsleiste eine Zusammenfassung, z. B. „6 Fotos → Florenz, Toskana · nur GPS, Datum bleibt · Kopie nach Getaggt“.",
            "• Beim Beenden wird der letzte Stand gespeichert und beim nächsten Start wiederhergestellt: Ordner, alle Haken, Namensformat, Bundesland/Ort, Fotofilter, Ansicht sowie Fenstergröße und Spaltenbreiten.",
            "• Der letzte Quellordner wird beim nächsten Start wieder geladen.",
            "• Menü „Auswahl“ über der Fotoliste: Alle anwählen, Alle abwählen, Alle ohne/mit GPS markieren, Ausgewählte markieren.",
            "• Menü „Zuordnen“: Pin den markierten Fotos zuweisen (so lassen sich mehrere Orte nacheinander vorbereiten und in einem Lauf schreiben), Ort eines Fotos übertragen, Nach Zeit zuordnen, GPX-Track.",
            "• Menü „Datum“: Datum der markierten Fotos um Tage/Stunden/Minuten verschieben (z. B. bei falsch eingestellter Kamerauhr) oder das eingestellte Datum auf die markierten Fotos übertragen.",
            "• Menü „⋯“: „Markierte Fotos teilen …“ öffnet den Windows-Teilen-Dialog (WhatsApp, E-Mail, Teams …). Du kannst eine Nachricht oder Frage dazuschreiben; sie wird auch in die Zwischenablage gelegt (Strg+V), falls die App sie nicht übernimmt. Geteilt werden verkleinerte Kopien ohne GPS und EXIF, die Originale bleiben unverändert. Außerdem: GPS bei den markierten Fotos entfernen (mit Rückfrage; Aufnahmedatum bleibt erhalten).",
            "• „Nach Update suchen“ (unten rechts) fragt auf GitHub nach einer neueren Version. Gibt es eine, zeigt die App die Neuerungen, lädt auf Wunsch den Installer, beendet sich, installiert und startet neu. Es wird nie automatisch etwas geladen.",
            "• Die Trennlinie zwischen Fotoliste und Vorschau lässt sich nach oben/unten ziehen, um die Vorschau größer oder kleiner zu machen (wird gemerkt). Unten rechts und in der Titelleiste steht die installierte Version.",
            "• „nach Tag gruppieren“ ordnet die Fotos nach Aufnahmetag; „Tag anwählen“ in der Gruppenzeile hakt alle Fotos dieses Tages an.",
            "• Filter-Chips: JPG/TIFF/PNG, „nur ohne GPS“ und „Datum unbekannt“ (Fotos ohne Aufnahmedatum oder mit 01.01.1900/2000 oder älter) – so findest du schnell Fotos, die noch Pflege brauchen.",
            "• Ort und Datum gehören zusammen: Unter der Karte stehen Bundesland, Ort und gewählter Punkt – direkt darunter Aufnahmedatum, Uhrzeit, „Auf markierte“ und „Datum nicht übernehmen (nur GPS)“. Es werden nur die GPS-Daten geschrieben, das Aufnahmedatum im Foto bleibt wie es ist, wenn der Haken gesetzt ist.",
            "• Der Pfeil ▾ neben dem Aufnahmedatum bietet „Unbekanntes Datum 01.01.1900“ (für Fotos, deren Aufnahmedatum du nicht kennst) und das Standarddatum 01.01.2000 zur Auswahl (gilt für die gewählten Fotos), darunter die zuletzt benutzten Daten. Der Button „Datum unbekannt“ daneben setzt das Datum direkt auf 01.01.1900, bei den markierten Fotos, ohne Markierung beim gewählten Foto.",
            "• Doppelklick auf ein Foto in der Liste öffnet es groß in einem eigenen Fenster (90 % des Bildschirms). Zoom per Mausrad oder +/−, Verschieben per Ziehen, 0 = einpassen, 1 = 100 %, Esc schließt es. Mit Bild auf/Bild ab (und ←/→ bei eingepasstem Bild) blätterst du zum vorigen/nächsten Foto.",
            "• In der Vorschau (Schritt 5) zeigt eine Karte, wohin die Fotos kommen (blaue Punkte); bei Fotos mit altem Standort ist dieser grau mit gestrichelter Linie markiert. „Exportieren …“ speichert die Zuordnung als CSV oder GPX.",
            "• „Wählen …“ bietet zwei Wege: „Ordner wählen“ (zeigt alle Bilder des Ordners) oder „Über ein Foto wählen“ (du wählst eine Bilddatei, es wird ihr Ordner geladen).",
            "• Neue Oberfläche (Vorschau): Unter „Optionen“ lässt sich die neue Oberfläche einschalten (Neustart nötig, jederzeit zurückschaltbar). Oben wählst du die Ansicht: „Orte setzen“ (Fotos wählen, Ort auf der Karte setzen, Datum), „Aufräumen“ (Duplikate, ähnliche und wenig wertvolle Bilder, Löschen in den Papierkorb) und „Meine Orte“ (Karte und Liste der besuchten Orte aus dem Archiv, Doppelklick setzt den Pin). Ort, Datum und neuer Dateiname stehen in der Detailleiste rechts; „Ändern“ öffnet Bundesland und Ort zum Anpassen. Die Detailleiste lässt sich an ihrer linken Kante breiter oder schmaler ziehen und mit dem Pfeil oben rechts einklappen; Breite und Zustand bleiben erhalten. Mit Strg K suchst du jede Funktion per Tippen.",
            "• Zwischenspeicher: Die App merkt sich pro Foto Aufnahmedatum, GPS und Vorschaubild sowie die Prüfsummen der Duplikatsuche (unter %LOCALAPPDATA%\\FotoGeotagger\\cache). Beim erneuten Laden eines Ordners, vor allem von NAS oder Netzlaufwerken, werden nur neue oder geänderte Fotos gelesen. Ein Eintrag gilt nur, solange Größe und Änderungszeit der Datei gleich sind; die Fotos selbst werden nie verändert. Unter „Optionen“ lässt sich der Zwischenspeicher abschalten oder leeren; er begrenzt sich selbst auf rund 400 MB.",
            "• Aufräumen und Löschen: Der Button „Aufräumen“ findet exakte Duplikate (Prüfsumme), ähnliche Bilder (Wahrnehmungs-Hash, optional von der KI geprüft) und wenig wertvolle Bilder (Screenshots, WhatsApp-Bilder, Notizfotos; Regeln plus KI). Funde erscheinen mit Etikett und Grund (Mauszeiger darüber); Vorschläge zum Löschen sind schon markiert, das bessere Exemplar bleibt unmarkiert. Bei ähnlichen Bildern bleibt immer die beste Fassung: höchste Auflösung, dann Schärfe, Dateigröße (geringere Kompression), GPS und Aufnahmedatum; „Kopie“-Namen verlieren bei Gleichstand. Vorgeschlagen werden nur eindeutig schlechtere Bilder (geringere Auflösung, unschärfer, stärker komprimiert); gleichwertige Bilder und schlechtere Bilder mit GPS-Daten, die das beste nicht hat, werden nur angezeigt, nicht zum Löschen markiert. „Löschen“ (oder Entf, Rechtsklick) verschiebt die markierten Fotos nach Bestätigung in den Windows-Papierkorb, nie endgültig; ein Protokoll steht in geloescht.log. Alles läuft lokal.",
            "• KI-Erkennung: Unter „Optionen“ → KI-Erkennung nutzt die App eine lokal installierte KI (Ollama). Beim ersten Aufräumen prüft sie, welche Modelle mit Bildverständnis installiert sind, wählt das beste und schlägt bei Bedarf besser geeignete vor (mit Installationsbefehl). „Beste Variante suchen“ prüft erneut. Modell, Adresse, Ähnlichkeitsgrenze und KI-Schalter lassen sich einstellen; „KI nicht verwenden“ arbeitet nur mit Regeln und Prüfsummen. Es werden keine Fotos ins Internet gesendet.",
            "• Online-KI (freiwillig): Unter „Optionen“ → KI-Erkennung → „KI-Quelle“ kannst du statt Ollama Google Gemini, OpenRouter (kostenlose Modelle) oder einen eigenen OpenAI-kompatiblen Dienst wählen. Den API-Schlüssel erstellst du selbst beim Anbieter („Schlüssel besorgen“) und fügst ihn ein; er wird mit deinem Windows-Konto verschlüsselt gespeichert und lässt sich löschen. „Modelle laden“ listet passende Modelle, „Verbindung testen“ prüft alles. Vor jedem Online-Lauf fragt die App nach (abschaltbar). Gesendet werden nur verkleinerte Kopien ohne GPS, Datum und Metadaten, nie Dateinamen. Kostenlose Tarife haben Limits, und Anbieter dürfen Eingaben dort teils speichern oder nutzen. Standard bleibt lokal.",
            "• Vorschaufenster: Der Button „Vorschau“ über der Fotoliste (oder F4) klappt das Vorschaufenster unter der Liste ein oder aus, wenn du mehr Platz für die Liste brauchst. Die Größe und der Zustand werden gemerkt.",
            "• Das Häkchen „Unterordner einbeziehen“ listet auch alle Bilder in Unterordnern auf; der Unterordner steht dann in der Liste beim Foto. Der Zielordner „Getaggt“ wird dabei übersprungen.",
            "• Netzlaufwerke und NAS (Laufwerksbuchstabe oder UNC-Pfad) funktionieren. Große Ordner werden mit Fortschrittsanzeige gelesen. Getaggt wird erst auf dem lokalen Rechner, dann ans Ziel kopiert. Ist das Laufwerk nicht erreichbar, erscheint eine Meldung statt eines Hängers.",
            "• Alle Eingabefelder merken sich die zuletzt eingegebenen Werte. Über den Pfeil rechts im Feld wählst du sie wieder aus.",
            "• Drag & Drop: Einen Ordner aufs Fenster ziehen lädt ihn. Zieht man einzelne Fotos, wird deren Ordner geladen und die Fotos werden angehakt."
        }),
        ("Namensformat", new[]
        {
            "• Ordnerstruktur: Unter „Optionen“ legst du fest, in welche Unterordner des Zielordners die Kopien einsortiert werden, z. B. YYYY/MM oder Bundesland/Ort. Es gelten dieselben Platzhalter wie beim Dateinamen; „/“ trennt die Ebenen, „/“ allein bedeutet direkt in den Zielordner. Fehlende Ordner werden angelegt. Das Feld „Beispiel“ zeigt den vollständigen Pfad. Nur im Kopie-Modus. Zusätzliche Platzhalter für Datei- und Ordnernamen: „Original“ (alter Dateiname ohne Endung, so lässt sich der Originalname behalten oder mit Präfix/Postfix versehen, z. B. Urlaub_Original) und „Unterordner“ (der Unterordner des Fotos im Quellordner, so bleibt die Original-Ordnerstruktur erhalten). Fotos mit exakt gleichem Inhalt erkennt die App in der Vorschau als mögliche Duplikate und kann sie überspringen.",
            "• Standard: YYYY-MM-DD_HHMMSS_Bundesland_Ort_XXX, zum Beispiel 2024-06-15_143000_Hamburg_Hamburg_000.jpg.",
            "• Über den Pfeil im Feld stehen Vorschläge zur Auswahl, u. a. mit Ort (…_Bundesland_Ort_XXX), nur mit Datum/Uhrzeit (YYYY-MM-DD_HHMMSS_XXX, YYYY-MM-DD_HHMMSS) und mit dem alten Dateinamen (YYYY-MM-DD_HHMMSS_Original, YYYY-MM-DD_Original, Original). Darunter folgen die zuletzt benutzten Formate.",
            "• XXX ist eine automatische fortlaufende Nummer (000, 001, 002 …). Sie zählt je gleichem Namen hoch, also zum Beispiel je Tag, Bundesland und Ort, und überspringt bereits vorhandene Dateien im Zielordner.",
            "• Platzhalter: YYYY Jahr, MM Monat, DD Tag, HHMMSS Uhrzeit (Stunde, Minute, Sekunde), Bundesland, Ort, XXX laufende Nummer.",
            "• Das Feld „Beispiel“ darunter zeigt sofort, wie ein Name aussehen wird.",
            "• Bei gleichen Namen hängt die App automatisch einen Zähler an, vorhandene Dateien werden nie überschrieben."
        }),
        ("Fotoliste und Formate", new[]
        {
            "• Die Fotoliste steht links neben der Karte. Die Trennlinie dazwischen lässt sich mit der Maus verschieben. Unter der Liste zeigt ein Detailbereich die Vorschau und das Aufnahmedatum des gewählten Fotos.",
            "• Der Button „Anzeigen“ über der Fotoliste bietet dieselben Ansichten wie der Windows-Explorer: Extra große, Große, Mittelgroße und Kleine Symbole (Kacheln mit Vorschaubild), Liste (kompakt mit Dateiname), Details (Zeilen mit Name, Aufnahmedatum und Status), Kacheln (Vorschau mit Name, Datum und Status) und Inhalt (größere Vorschau mit Name, Datum, Ordner und Status). Die Ansicht wird gemerkt.",
            "• Schneller geht es mit Strg + Mausrad über der Fotoliste: Es schaltet durch die vier Symbolgrößen.",
            "• Bei den Kacheln zeigt der Streifen unten das GPS an: grün = GPS vorhanden. Den Namen sieht man per Mauszeiger.",
            "• „Nur Fotos ohne GPS anzeigen“ blendet alle Fotos aus, die schon einen Standort haben. Die Zahl über der Liste zeigt dann zum Beispiel „2 von 3“.",
            "• Formate: Die Chips „Fotos“ und „Video“ blenden die jeweilige Gruppe ein oder aus, der Pfeil daneben wählt die Formate (Fotos: JPG, TIFF, PNG, HEIC/RAW). GIF und BMP werden nicht unterstützt.",
            "• Video: Der Chip „Video“ blendet Videos ein, der Pfeil daneben wählt die Formate (MP4, MOV, AVI, MKV, WMV, MTS/M2TS, 3GP, MPG, WebM). Videos werden unverändert kopiert und wie Fotos einsortiert und benannt; der Standort steht in einer .xmp-Begleitdatei. Bei MP4/MOV liest die App „Medium erstellt“ und einen vorhandenen Standort aus der Datei, sonst gilt das ältere Datei-Datum. Doppelklick öffnet das Video im Standardplayer. Im Pfeil-Menü des Chips gibt es außerdem „Eigene Endungen …“: Dort trägst du weitere Dateiendungen ein (z. B. .ts, .flv, .vob), die dann wie Videos behandelt werden.",
            "• HEIC/RAW (HEIC, HEIF, DNG, CR2, CR3, NEF, ARW, ORF, RW2, RAF, PEF, SRW): Diese Dateien werden nie verändert. Standort und Aufnahmedatum landen in einer XMP-Begleitdatei mit gleichem Namen (z. B. IMG_0001.xmp neben IMG_0001.CR2). Lightroom, Camera Raw, darktable und digiKam lesen sie automatisch; der Windows-Explorer zeigt sie nicht an. Im Kopie-Modus wird die Datei samt .xmp ins Ziel kopiert, im Überschreiben-Modus bleibt das Original unverändert und nur die .xmp wird angelegt bzw. ergänzt. Eine schon vorhandene .xmp (z. B. von Lightroom) bleibt erhalten und wird nur um GPS und Datum ergänzt.",
            "• Vorschaubilder von HEIC/RAW zeigt die App über die Windows-Codecs („HEIF-Bilderweiterungen“ und „HEVC-Videoerweiterungen“ bzw. „RAW-Bilderweiterung“ aus dem Microsoft Store) oder, bei RAW, über das in der Datei eingebettete JPEG. Fehlt beides, bleibt die Kachel leer; Datum und Standort funktionieren trotzdem. Bei CR3 und HEIC aus manchen Kameras kann das Aufnahmedatum fehlen. Dann gilt das Dateidatum, das du vor dem Schreiben änderst.",
            "• „Standort entfernen“ ist bei HEIC/RAW nicht möglich, weil die Dateien unverändert bleiben. Die .xmp-Datei lässt sich einfach löschen.",
            "• Haken setzen: Klick auf das Kästchen, „Alle wählen“, oder mit Leertaste für alle ausgewählten Zeilen.",
            "• Mehrfachauswahl: Shift-Klick wählt einen Bereich, Strg-Klick einzelne Fotos.",
            "• Rechtsklick auf die Liste: Ausgewählte markieren, Markierung aufheben, Alle ohne GPS markieren, Alle mit GPS markieren, Zugeordneten Ort entfernen.",
            "• Der Button „Ohne GPS markieren“ hakt alle Fotos an, die noch keinen Standort haben.",
            "• Klick auf ein Foto zeigt die große Vorschau. Hat das Foto GPS-Daten, springt der Pin auf der Karte dorthin."
        }),
        ("Vorschaubild zoomen", new[]
        {
            "• Mausrad über dem Vorschaubild: hinein- und herauszoomen (bis 12-fach, um die Mausposition).",
            "• Mit gedrückter linker Maustaste ziehen: Bildausschnitt verschieben.",
            "• Doppelklick: Zoom zurücksetzen. Beim Hineinzoomen wird das Foto in höherer Auflösung nachgeladen."
        }),
        ("Karte und Pin", new[]
        {
            "• Auswahl und Datum: Auch „Auswahl“ und „Datum“ öffnen ein Fenster im gleichen Stil wie „Zuordnen“. „Auswahl“ zeigt, wie viele Fotos sichtbar, markiert und ohne GPS sind, und bietet Alle markieren/abwählen, Ohne GPS/Mit GPS markieren und die Angeklickten (blau hinterlegt) markieren/aufheben. „Datum“ zeigt das eingestellte Datum und bietet Übertragen, Verschieben (falsche Kamerauhr) und Datum unbekannt (01.01.1900).",
            "• Ort zuordnen: Der Button „Zuordnen“ öffnet ein Fenster mit vier Wegen (Pin zuweisen, Ort eines Fotos übertragen, nach Zeit, GPX-Track). Oben stehen die markierten Fotos, der gesetzte Pin und die Zahl der Fotos mit zugeordnetem Ort; „Zuordnung entfernen“ nimmt den zugeordneten Ort wieder weg.",
            "• Besuchte Orte: Über der Karte zeigt ein Chip das Archiv („Archiv: Name · Fotos · Orte“). Ein Klick öffnet die Liste der Orte, nach Bundesland, Zuletzt oder Häufigste sortiert und mit Suchfeld. Ein Klick auf einen Ort springt die Karte dorthin, Doppelklick oder „Als Pin übernehmen“ setzt ihn als Pin. Die Ortsnamen werden einmal aus dem Internet geholt und gespeichert. Das Menü ⋯ neben dem Chip wählt den Archivordner und liest das Archiv neu ein.",
            "• Farben der Pins: Blau = dein gesetzter Pin (hier landen die Fotos). Rot = besuchte Orte aus dem Archiv (bereits getaggte Fotos). Grün = Fotos im Quellordner, die schon GPS haben.",
            "• Klick auf die Karte setzt den Pin. Den Pin kannst du ziehen, um ihn zu verschieben.",
            "• Foto auf die Karte ziehen: Ein Foto aus der Fotoliste mit gedrückter Maustaste auf die Karte ziehen und loslassen. Der Pin wird genau dort gesetzt, Bundesland und Ort werden ausgefüllt.",
            "• „Pin entfernen“ oder Rechtsklick auf den Pin löscht ihn wieder.",
            "• „★ Favoriten“: Häufige Orte speichern und später per Klick als Pin setzen. Im Menü: Favorit wählen, „Aktuellen Pin als Favorit speichern …“ oder „Favorit löschen“.",
            "• „Zum Pin“ zoomt auf den Pin, ohne Pin auf die Startansicht (Berlin).",
            "• Suche: Ort oder Adresse ins Suchfeld schreiben und „Suchen“ klicken. Die Karte springt hin und setzt den Pin.",
            "• Symbol oben rechts auf der Karte: Kartenstil (Straßenkarte, Satellit, Gelände) wechseln und Ebenen ein- oder ausblenden."
        }),
        ("Besuchte Orte und Fotos im Quellordner", new[]
        {
            "• Roter Pin = ein Ort, an dem du schon Fotos getaggt hast („besuchter Ort“). Sie zeigen auf einen Blick, wo du schon überall warst.",
            "• „Archiv wählen …“: Ordner mit bereits getaggten Fotos einlesen. Ihre Orte erscheinen als rote Pins, nahe Orte als Cluster mit Anzahl.",
            "• Klick auf einen roten Pin zeigt Ort, Anzahl der Fotos und ein kleines Vorschaubild eines Beispielfotos.",
            "• „Neu einlesen“ liest nur neue Fotos nach. Der Stand wird gespeichert.",
            "• Klick auf einen roten Pin zeigt Ort und Anzahl Fotos. „Diesen Ort übernehmen“ setzt ihn als Arbeits-Pin.",
            "• Grüne Pins zeigen die Fotos mit GPS im Quellordner. Klick auf einen grünen Pin wählt das Foto in der Liste.",
            "• „Alle Orte“ zoomt so, dass alle roten und grünen Pins sichtbar sind."
        }),
        ("Orte aus einem GPX-Track (Handy-App, GPS-Logger)", new[]
        {
            "• „GPX-Track …“ öffnet einen Dialog. Dort wählst du eine GPX-Datei, zum Beispiel aus Google Maps Timeline, Komoot, Strava oder einem GPS-Logger.",
            "• Jedes Foto ohne GPS bekommt den Ort, an dem du zur Aufnahmezeit warst. Zwischen zwei Trackpunkten wird der Ort berechnet.",
            "• „Kamera-Uhr weicht ab um (Minuten)“: Ging die Kamera falsch (andere Zeitzone, Sommerzeit), trägst du hier die Abweichung ein. Plus = Kamera ging vor, Minus = ging nach. Beispiel: Kamera zeigte 14:00, tatsächlich war es 13:00 → 60.",
            "• „Größter Abstand zum Track“: Liegt ein Foto weiter als diese Zeit von den nächsten Trackpunkten entfernt, bekommt es keinen Ort.",
            "• Die Liste zeigt vorab für jedes Foto den ermittelten Ort. „Orte zuordnen“ übernimmt sie und hakt die Fotos an. Danach wie gewohnt „Standort auf Fotos anwenden“.",
            "• Die Kamerazeiten werden als Ortszeit deines PCs gelesen, die Zeiten in der GPX-Datei sind UTC und werden automatisch umgerechnet."
        }),
        ("Aufnahmedatum und Uhrzeit", new[]
        {
            "• Unter der Vorschau steht Datum und Uhrzeit des gewählten Fotos. Beides lässt sich ändern.",
            "• „Auf markierte“ übernimmt den Wert für alle ausgewählten Fotos. Das Datum wird nur geschrieben, wenn es geändert wurde oder im Foto fehlte.",
            "• Das zuletzt benutzte Datum wird gemerkt. Der kleine Pfeil „▾“ neben dem Kalender klappt die letzten 10 benutzten Aufnahmedaten (mit Uhrzeit) auf. Ein Klick darauf übernimmt Datum und Uhrzeit für die ausgewählten Fotos."
        }),
        ("Orte von anderen Fotos übernehmen", new[]
        {
            "• „Ort übertragen“: Genau ein Foto mit GPS auswählen, dann die Fotos anhaken, die denselben Ort bekommen sollen.",
            "• „Nach Zeit zuordnen …“: Fotos ohne GPS erhalten den Ort des zeitlich nächsten Fotos mit GPS. Das Zeitfenster (Standard 30 Minuten) stellst du im Dialog ein.",
            "• Ein so zugeordneter Ort hat Vorrang vor dem Pin. Mit „Zugeordneten Ort entfernen“ (Rechtsklick) nimmst du ihn zurück.",
            "• Die Ortsnamen werden online abgefragt (höchstens 1 Anfrage pro Sekunde), bei vielen Fotos dauert das etwas."
        }),
        ("Schreiben, Protokoll, Rückgängig", new[]
        {
            "• „Standort auf Fotos anwenden“ zeigt zuerst eine Vorschau mit neuem Namen, Datum, Ort und Koordinaten. Erst „Jetzt schreiben“ legt Dateien an.",
            "• Option „Dateidatum auf Aufnahmedatum setzen“: Änderungs- und Erstelldatum der geschriebenen Dateien werden auf das Aufnahmedatum gesetzt, damit die Sortierung im Explorer stimmt. Die Einstellung wird gemerkt.",
            "• Geschrieben werden GPS-Position und gegebenenfalls das Aufnahmedatum (EXIF). Die Originale bleiben unverändert.",
            "• Option „Originale umbenennen und überschreiben (keine Kopie)“ (unter dem Zielordner): Die Originalfotos werden selbst getaggt und umbenannt, der Zielordner wird nicht benutzt.",
            "   Darunter erscheint „Dabei nach Namensformat umbenennen“: Ist es aus, behalten die Originale ihren Dateinamen und bekommen nur Ort und Datum eingetragen.",
            "   Das lässt sich nicht rückgängig machen. Vorher gibt es eine rote Warnung in der Vorschau und eine zusätzliche Rückfrage. Gesperrte Dateien bleiben unverändert.",
            "   Das Häkchen ist beim Start immer ausgeschaltet. Im Protokoll steht der Vorgang als „original_ueberschrieben“.",
            "• Option „Ortsnamen als Stichwörter ins Foto schreiben (JPG)“: Stadt, Bundesland und Land kommen zusätzlich als Beschriftung (IPTC) und Stichwörter in die Fotos. Windows, Lightroom und Google Fotos finden sie dann auch über den Ortsnamen. Vorhandene Stichwörter bleiben erhalten. Bei TIFF und PNG werden nur die Koordinaten geschrieben.",
            "• Mögliche Duplikate: Gibt es im Zielordner oder Archivordner schon ein Foto mit gleicher Aufnahmezeit (auf die Sekunde) und fast gleicher Dateigröße, steht in der Vorschau „Mögliches Duplikat“. Mit dem Haken „Duplikate überspringen“ werden diese Fotos nicht geschrieben. Bei „Originale überschreiben“ entfällt die Prüfung.",
            "• Die Vorschau zeigt zu jedem Foto ein Miniaturbild.",
            "• „Protokoll“ öffnet protokoll.csv mit allen Läufen und Rückgängig-Aktionen.",
            "• „Letzten Lauf rückgängig“ verschiebt die Fotos des letzten Laufs in den Papierkorb (nach Rückfrage)."
        }),
        ("Hinweise", new[]
        {
            "• Karte und Ortsnamen brauchen eine Internetverbindung.",
            "• Einstellungen, Archiv-Speicher, Protokoll und Fehlerprotokoll (crash.log) liegen unter %LOCALAPPDATA%\\FotoGeotagger.",
            "• Windows zeigt EXIF-Daten in PNG-Dateien selbst nicht an, andere Programme lesen sie.",
            "• Diese Anleitung öffnest du jederzeit mit dem Button „Anleitung“ oder der Taste F1."
        })
    };

    // Abbildungen zu einzelnen Abschnitten (Dateiname in Images\, Bildunterschrift, Anzeigebreite)
    private static readonly Dictionary<string, (string File, string Caption, double Width)> Pictures = new()
    {
        ["So geht es in 6 Schritten"] = ("uebersicht.png",
            "Das Hauptfenster: links Ordner und Einstellungen, in der Mitte die Fotoliste, rechts die Karte mit dem blauen Pin.", 760),
        ["Fotoliste und Formate"] = ("fotoliste.png",
            "Fotoliste in mittlerer Kachelgröße: Der Streifen unten zeigt das GPS (grün = vorhanden). Über „Anzeigen“ stellst du Größe und Ansicht ein.", 380),
        ["Orte aus einem GPX-Track (Handy-App, GPS-Logger)"] = ("gpx.png",
            "Der GPX-Dialog: Datei wählen, Kamera-Uhr bei Bedarf korrigieren, Ergebnis prüfen, „Orte zuordnen“.", 640),
        ["Schreiben, Protokoll, Rückgängig"] = ("vorschau.png",
            "Die Vorschau vor dem Schreiben mit Miniaturbild, neuem Namen, Ort und Hinweis auf mögliche Duplikate.", 760)
    };

    private static UIElement? PictureBlock(string title)
    {
        if (!Pictures.TryGetValue(title, out var pic)) return null;
        try
        {
            var img = new System.Windows.Controls.Image
            {
                Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Images/" + pic.File)),
                Width = pic.Width, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(8, 4, 0, 2)
            };
            System.Windows.Media.RenderOptions.SetBitmapScalingMode(img, System.Windows.Media.BitmapScalingMode.HighQuality);
            var panel = new StackPanel();
            panel.Children.Add(new Border
            {
                Child = img, BorderBrush = new SolidColorBrush(Color.FromRgb(0xCF, 0xD4, 0xDA)), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 4, 0, 2)
            });
            img.Margin = new Thickness(0);
            panel.Children.Add(new TextBlock
            {
                Text = pic.Caption, FontSize = 12, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(8, 0, 0, 8), MaxWidth = Math.Max(pic.Width, 380), HorizontalAlignment = HorizontalAlignment.Left
            });
            return panel;
        }
        catch { return null; }
    }

    public HelpWindow(Window owner)
    {
        Owner = owner;
        Title = "Anleitung – Foto-Geotagger";
        Width = 860; Height = 700; MinWidth = 520; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7));

        var doc = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"), FontSize = 14, PagePadding = new Thickness(24),
            Background = Brushes.White, ColumnWidth = 5000, TextAlignment = TextAlignment.Left
        };
        doc.Blocks.Add(new Paragraph(new Run("Foto-Geotagger – Bedienungsanleitung"))
        {
            FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4)
        });
        doc.Blocks.Add(new Paragraph(new Run("Fotos nachträglich mit einem Ort versehen: Ort auf der Karte wählen, Fotos als Kopie unter neuem Namen speichern."))
        {
            Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 12)
        });

        foreach (var (title, lines) in Sections)
        {
            doc.Blocks.Add(new Paragraph(new Run(title))
            {
                FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4),
                Foreground = new SolidColorBrush(Color.FromRgb(0x1F, 0x5F, 0xA8))
            });
            var pic = PictureBlock(title);
            if (pic != null) doc.Blocks.Add(new BlockUIContainer(pic));
            foreach (var line in lines)
                doc.Blocks.Add(new Paragraph(new Run(line)) { Margin = new Thickness(8, 0, 0, 3) });
        }

        var viewer = new FlowDocumentScrollViewer
        {
            Document = doc, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            IsToolBarVisible = false, Margin = new Thickness(14, 14, 14, 0),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0xD9, 0xD9)), BorderThickness = new Thickness(1)
        };

        var close = new Button
        {
            Content = "Schließen", Padding = new Thickness(18, 7, 18, 7), IsCancel = true, IsDefault = true,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14)
        };
        close.Click += (_, _) => Close();

        var root = new DockPanel();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);
        root.Children.Add(viewer);
        Content = root;
    }
}
