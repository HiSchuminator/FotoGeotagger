using System.IO;
using System.Text.Json;

namespace FotoGeotagger;

public class Favorite
{
    public string Name { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
}

public class AppSettings
{
    public string LastSourceFolder { get; set; } = "";
    // Beim Start höchstens einmal pro Woche still bei GitHub nachsehen, ob es eine neuere Version gibt (zeigt nur einen Hinweis, installiert nichts)
    public bool AutoUpdateCheck { get; set; } = true;
    public DateTime? LastUpdateCheck { get; set; }
    public string ArchiveFolder { get; set; } = "";
    // Fotos aus Unterordnern des Quellordners mit auflisten
    public bool IncludeSubfolders { get; set; } = true;
    // Metadaten und Vorschaubilder zwischenspeichern (schnelleres Laden von NAS/Netzlaufwerken)
    public bool UseCache { get; set; } = true;
    // Neue Oberfläche (Vorschau); gilt nach einem Neustart
    public bool NewUi { get; set; } = false;
    // Detailleiste der neuen Oberfläche: Breite und eingeklappt
    public double SideWidth { get; set; } = 310;
    public bool SideCollapsed { get; set; } = false;
    public DateTime? LastDate { get; set; }
    // Zuletzt benutzte Aufnahmedaten mit Uhrzeit (neueste zuerst, höchstens 10)
    public List<DateTime> DateHistory { get; set; } = new();
    // Zeitfenster für "Nach Zeit zuordnen" in Minuten
    public int TimeWindowMinutes { get; set; } = 30;
    // Größter Abstand zum GPX-Track in Minuten
    public int GpxGapMinutes { get; set; } = 30;
    // Ortsnamen als Stichwörter/IPTC in JPG-Dateien schreiben
    public bool WritePlaceText { get; set; } = true;
    public bool KeepExifDate { get; set; } = false;
    // Letzter Stand der Oberfläche (wird beim Beenden gespeichert und beim Start wiederhergestellt)
    public bool Overwrite { get; set; }
    public bool RenameOnOverwrite { get; set; } = true;
    public bool NoGpsOnly { get; set; }
    public bool UnknownDateOnly { get; set; }
    public bool GroupByDay { get; set; }
    public string TargetFolder { get; set; } = "";
    public string NamePattern { get; set; } = "";
    public string FolderPattern { get; set; } = "";
    public string StateText { get; set; } = "";
    public string PlaceText { get; set; } = "";
    public double? WinLeft { get; set; }
    public double? WinTop { get; set; }
    public double? WinWidth { get; set; }
    public double? WinHeight { get; set; }
    public bool WinMaximized { get; set; } = true;
    public double? ColLeft { get; set; }
    public double? ColList { get; set; }
    public double? DetailHeight { get; set; }
    public bool PreviewOpen { get; set; } = true;
    // KI-Erkennung (Aufräumen)
    public bool AiOff { get; set; }
    public bool AiProbed { get; set; }
    public string AiModel { get; set; } = "";            // leer = automatisch das beste installierte Bildmodell
    public string OllamaUrl { get; set; } = "http://localhost:11434";
    public int SimilarPct { get; set; } = 90;
    public bool AiVerifyDup { get; set; } = true;
    public bool AiClassify { get; set; } = true;
    // Online-KI (nur auf ausdrücklichen Wunsch): local | gemini | openrouter | custom
    public string AiProvider { get; set; } = "local";
    public Dictionary<string, string> OnlineModels { get; set; } = new();
    public Dictionary<string, string> OnlineKeysEnc { get; set; } = new();   // DPAPI-verschlüsselt, nur für dein Windows-Konto lesbar
    public string CustomAiUrl { get; set; } = "";
    public bool OnlineAsk { get; set; } = true;
    // Angehakte Formate (JPG, TIFF, PNG); null = alle.
    public List<string>? Formats { get; set; }
    public List<string>? VideoFormats { get; set; }
    public List<string>? CustomExtensions { get; set; }

    // Datei-Änderungs- und Erstelldatum auf das Aufnahmedatum setzen
    public bool SetFileDate { get; set; }
    // Ansicht der Fotoliste: Breite der Vorschaubilder in Pixeln (stufenlos) und Listenansicht mit Dateinamen
    public int TileSize { get; set; } = 112;
    public string ViewMode { get; set; } = "";
    public bool ListMode { get; set; } = true;
    // Gespeicherte Lieblingsorte
    public List<Favorite> Favorites { get; set; } = new();

    // Zuletzt eingegebene Werte je Eingabefeld (neueste zuerst).
    public Dictionary<string, List<string>> History { get; set; } = new();

    public List<string> GetHistory(string key) =>
        History.TryGetValue(key, out var l) ? l : new List<string>();

    public void AddHistory(string key, string value, int max = 15)
    {
        value = (value ?? "").Trim();
        if (value.Length == 0) return;
        if (!History.TryGetValue(key, out var list)) History[key] = list = new List<string>();
        list.RemoveAll(x => string.Equals(x, value, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, value);
        if (list.Count > max) list.RemoveRange(max, list.Count - max);
    }

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FotoGeotagger", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch
        {
            // Defekte Einstellungsdatei: mit Standardwerten weitermachen.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch
        {
            // Speichern ist Komfort, darf nie zum Fehler führen.
        }
    }
}
