using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace FotoGeotagger;

public record LogEntry(string Source, string Dest, DateTime Date, double Lat, double Lon, string State, string Place);

// Protokoll aller Läufe (CSV) und Merkzettel für "Letzten Lauf rückgängig".
public static class RunLog
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FotoGeotagger");

    public static string LogPath => Path.Combine(Dir, "protokoll.csv");
    private static string LastRunPath => Path.Combine(Dir, "lastrun.json");

    private static string Csv(string s)
    {
        s ??= "";
        return s.Contains(';') || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    private static void Write(string action, IEnumerable<LogEntry> entries)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            bool isNew = !File.Exists(LogPath);
            var sb = new StringBuilder();
            if (isNew) sb.AppendLine("Zeitpunkt;Aktion;Quelle;Ziel;Aufnahmedatum;Breite;Laenge;Bundesland;Ort");
            string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            foreach (var e in entries)
                sb.AppendLine(string.Join(";", now, action, Csv(e.Source), Csv(e.Dest),
                    e.Date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    e.Lat.ToString("0.000000", CultureInfo.InvariantCulture),
                    e.Lon.ToString("0.000000", CultureInfo.InvariantCulture),
                    Csv(e.State), Csv(e.Place)));
            File.AppendAllText(LogPath, sb.ToString(), new UTF8Encoding(true));
        }
        catch
        {
            // Protokoll ist Komfort und darf nie zum Fehler führen.
        }
    }

    // Hält einen abgeschlossenen Lauf fest und merkt sich die erzeugten Dateien für "Rückgängig".
    public static void RecordRun(IReadOnlyList<LogEntry> entries)
    {
        Write("geschrieben", entries);
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(LastRunPath, JsonSerializer.Serialize(entries.Select(e => e.Dest).ToList()));
        }
        catch { /* siehe oben */ }
    }

    // Originale wurden direkt geändert: nur ins Protokoll, nicht rückgängig zu machen.
    public static void RecordOverwrite(IReadOnlyList<LogEntry> entries) => Write("original_ueberschrieben", entries);

    public static void RecordUndo(IEnumerable<string> dests) =>
        Write("rueckgaengig", dests.Select(d => new LogEntry("", d, DateTime.MinValue, 0, 0, "", "")));

    public static List<string> LoadLastRun()
    {
        try
        {
            if (File.Exists(LastRunPath))
                return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(LastRunPath)) ?? new List<string>();
        }
        catch { /* defekte Datei: kein Lauf */ }
        return new List<string>();
    }

    public static void ClearLastRun()
    {
        try { if (File.Exists(LastRunPath)) File.Delete(LastRunPath); } catch { /* egal */ }
    }
}
