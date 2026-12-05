using System.IO;
using System.Text.Json;

namespace FotoGeotagger;

public class AppSettings
{
    public string LastSourceFolder { get; set; } = "";
    public string ArchiveFolder { get; set; } = "";
    public DateTime? LastDate { get; set; }
    // Angehakte Formate (JPG, TIFF, PNG); null = alle.
    public List<string>? Formats { get; set; }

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
