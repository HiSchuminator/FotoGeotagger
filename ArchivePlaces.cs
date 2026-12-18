using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace FotoGeotagger;

// Ein besuchter Ort aus dem Archiv (Fotos im Umkreis von ca. 5 km zusammengefasst) bzw. eine Gruppenüberschrift in der Liste.
public class PlaceRow : INotifyPropertyChanged
{
    public double Lat { get; init; }
    public double Lon { get; init; }
    public int Count { get; init; }
    public long LastTicks { get; init; }
    public bool IsHeader { get; init; }
    public string HeaderText { get; init; } = "";

    private string _state = "", _city = "";
    public string State { get => _state; set { _state = value; Changed(nameof(State)); Changed(nameof(Title)); } }
    public string City { get => _city; set { _city = value; Changed(nameof(City)); Changed(nameof(Title)); } }
    public bool Resolved => City.Length > 0 || State.Length > 0;
    public string Title => IsHeader ? HeaderText : (Resolved ? (City.Length > 0 ? City : State) : $"{Lat.ToString("0.000", CultureInfo.InvariantCulture)}, {Lon.ToString("0.000", CultureInfo.InvariantCulture)}");
    public string CountText => Count == 1 ? "1 Foto" : $"{Count} Fotos";
    public Visibility HeaderVis => IsHeader ? Visibility.Visible : Visibility.Collapsed;
    public Visibility PlaceVis => IsHeader ? Visibility.Collapsed : Visibility.Visible;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

// Namen der Archiv-Orte: werden einmal per Nominatim ermittelt und dauerhaft gespeichert.
public static class PlaceNames
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FotoGeotagger", "placenames.json");
    private static Dictionary<string, string[]>? _cache;

    public static string Key(double lat, double lon) =>
        Math.Round(lat, 2).ToString("0.00", CultureInfo.InvariantCulture) + "," + Math.Round(lon, 2).ToString("0.00", CultureInfo.InvariantCulture);

    private static Dictionary<string, string[]> Cache()
    {
        if (_cache != null) return _cache;
        try { if (File.Exists(FilePath)) _cache = JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(FilePath)); }
        catch { /* defekt: neu aufbauen */ }
        return _cache ??= new();
    }

    public static bool TryGet(double lat, double lon, out string state, out string city)
    {
        if (Cache().TryGetValue(Key(lat, lon), out var v)) { state = v[0]; city = v[1]; return true; }
        state = city = ""; return false;
    }

    public static void Put(double lat, double lon, string state, string city)
    {
        Cache()[Key(lat, lon)] = new[] { state, city };
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Cache()));
        }
        catch { /* Komfort, darf nie stören */ }
    }
}
