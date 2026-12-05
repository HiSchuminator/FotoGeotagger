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
            "• Der letzte Quellordner wird beim nächsten Start wieder geladen.",
            "• Alle Eingabefelder merken sich die zuletzt eingegebenen Werte. Über den Pfeil rechts im Feld wählst du sie wieder aus.",
            "• Drag & Drop: Einen Ordner aufs Fenster ziehen lädt ihn. Zieht man einzelne Fotos, wird deren Ordner geladen und die Fotos werden angehakt."
        }),
        ("Namensformat", new[]
        {
            "• Standard: YYYY-MM-DD_HHMMSS_Bundesland_Ort_XXX, zum Beispiel 2024-06-15_143000_Hamburg_Hamburg_000.jpg.",
            "• Über den Pfeil im Feld stehen drei Vorschläge zur Auswahl: …_HHMMSS_Bundesland_Ort_XXX, YYYY-MM-DD_Bundesland_Ort_XXX und YYYY-MM-DD_Bundesland_Ort (ohne Nummer). Darunter folgen die zuletzt benutzten Formate.",
            "• XXX ist eine automatische fortlaufende Nummer (000, 001, 002 …). Sie zählt je gleichem Namen hoch, also zum Beispiel je Tag, Bundesland und Ort, und überspringt bereits vorhandene Dateien im Zielordner.",
            "• Platzhalter: YYYY Jahr, MM Monat, DD Tag, HHMMSS Uhrzeit (Stunde, Minute, Sekunde), Bundesland, Ort, XXX laufende Nummer.",
            "• Das Feld „Beispiel“ darunter zeigt sofort, wie ein Name aussehen wird.",
            "• Bei gleichen Namen hängt die App automatisch einen Zähler an, vorhandene Dateien werden nie überschrieben."
        }),
        ("Fotoliste und Formate", new[]
        {
            "• Die Fotoliste hat eine eigene Spalte zwischen Funktionen und Karte. Die Trennlinien links und rechts davon lassen sich mit der Maus verschieben.",
            "• „Ansicht“ stellt die Größe um: Groß (Liste mit Namen), Mittel, Klein und Mini (Kacheln, damit viele Fotos auf einmal sichtbar sind). Die Wahl wird gemerkt.",
            "• Bei den Kacheln zeigt der Streifen unten das GPS an: grün = GPS vorhanden. Den Namen sieht man per Mauszeiger.",
            "• „Nur Fotos ohne GPS anzeigen“ blendet alle Fotos aus, die schon einen Standort haben. Die Zahl über der Liste zeigt dann zum Beispiel „2 von 3“.",
            "• Die Haken über der Liste blenden JPG, TIFF und PNG ein oder aus. HEIC, GIF und BMP werden nicht unterstützt.",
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
        ("Aufnahmedatum und Uhrzeit", new[]
        {
            "• Unter der Vorschau steht Datum und Uhrzeit des gewählten Fotos. Beides lässt sich ändern.",
            "• „Auf markierte“ übernimmt den Wert für alle ausgewählten Fotos. Das Datum wird nur geschrieben, wenn es geändert wurde oder im Foto fehlte.",
            "• Das zuletzt benutzte Datum wird gemerkt."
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
