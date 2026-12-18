using System.Windows;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FotoGeotagger;

public class PhotoItem : INotifyPropertyChanged
{
    private bool _isChecked;
    private string _status = "";
    private Brush _statusBrush = Brushes.Gray;

    public string Path { get; init; } = "";
    public string Name => System.IO.Path.GetFileName(Path);
    // Unterordner relativ zum Quellordner (leer = direkt im Quellordner)
    public string RelFolder { get; init; } = "";
    public string RelPath => RelFolder.Length == 0 ? Name : System.IO.Path.Combine(RelFolder, Name);
    public bool HasRelFolder => RelFolder.Length > 0;
    private DateTime _dateTaken;
    public DateTime DateTaken
    {
        get => _dateTaken;
        set { _dateTaken = value; OnChanged(nameof(DateTaken)); OnChanged(nameof(DateUnknown)); }
    }

    // Gruppenname für die Ansicht "nach Tag gruppieren"
    public string DayKey => DateTaken.Year <= 2000 ? "Datum unbekannt" : DateTaken.ToString("dddd, dd.MM.yyyy");

    // true, wenn das Foto schon ein Aufnahmedatum in den EXIF-Daten hatte
    public bool HasExifDate { get; init; }
    // true, wenn das Datum in der App geändert wurde (wird beim Anwenden in die EXIF-Daten geschrieben)
    private bool _dateEdited;
    public bool DateEdited { get => _dateEdited; set { _dateEdited = value; OnChanged(nameof(DateUnknown)); } }
    // Unbekanntes Datum: im Foto keines (und nicht in der App gesetzt) oder 1900 / 2000 (Platzhalter)
    public bool DateUnknown => DateTaken.Year <= 2000 || (!HasExifDate && !DateEdited);
    public Visibility DateUnknownVisibility => DateUnknown ? Visibility.Visible : Visibility.Collapsed;
    public bool HasGps { get; init; }
    // In dieser Sitzung bereits getaggt und geschrieben (Original ohne GPS, Kopie hat GPS)
    public bool Done { get; set; }
    public double? Lat { get; init; }
    public double? Lon { get; init; }
    public BitmapSource? Thumb { get; init; }

    // Ort, der dem Foto zugeordnet wurde (von einem anderen Foto oder nach Zeit). Hat Vorrang vor dem Pin.
    public double? AssignedLat { get; set; }
    public double? AssignedLon { get; set; }
    public string? AssignedState { get; set; }
    public string? AssignedPlace { get; set; }
    public string? AssignedCountry { get; set; }
    public bool HasAssigned => AssignedLat.HasValue && AssignedLon.HasValue;

    // Koordinaten, die für die Anzeige auf der Karte gelten: zugeordnet, sonst die im Foto gespeicherten.
    public (double Lat, double Lon)? EffectiveCoords =>
        HasAssigned ? (AssignedLat!.Value, AssignedLon!.Value)
        : (Lat.HasValue && Lon.HasValue ? (Lat.Value, Lon.Value) : null);

    // GPS-Status für die Badges in allen Ansichten: im Foto vorhanden, per Pin zugeordnet oder schon geschrieben
    public bool GpsOn => HasGps || HasAssigned || Done;
    public Brush GpsBrush => GpsOn ? GpsGreen : GpsOrange;
    public string GpsTip => GpsOn ? (HasGps ? "GPS vorhanden" : "Standort zugeordnet") : "Kein GPS";
    public TextDecorationCollection? GpsStrike => GpsOn ? null : TextDecorations.Strikethrough;
    private static readonly Brush GpsGreen = Freeze(new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32)));
    private static readonly Brush GpsOrange = Freeze(new SolidColorBrush(Color.FromRgb(0xD9, 0x8A, 0x00)));
    private static Brush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

    // Ergebnis des Aufräumens (Duplikat, Screenshot, Chat-Bild …)
    private string _cleanTag = "";
    private Brush _cleanBrush = Brushes.Gray;
    public string CleanTag { get => _cleanTag; set { _cleanTag = value; OnChanged(nameof(CleanTag)); OnChanged(nameof(CleanVis)); } }
    public Brush CleanBrush { get => _cleanBrush; set { _cleanBrush = value; OnChanged(nameof(CleanBrush)); } }
    public string CleanReason { get; set; } = "";
    public int CleanGroup { get; set; }
    public int CleanRank { get; set; }
    public Visibility CleanVis => _cleanTag.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public bool IsChecked
    {
        get => _isChecked;
        set { _isChecked = value; OnChanged(nameof(IsChecked)); }
    }

    public string Status
    {
        get => _status;
        set { _status = value; OnChanged(nameof(Status)); OnChanged(nameof(GpsOn)); OnChanged(nameof(GpsBrush)); OnChanged(nameof(GpsTip)); OnChanged(nameof(GpsStrike)); }
    }

    public Brush StatusBrush
    {
        get => _statusBrush;
        set { _statusBrush = value; OnChanged(nameof(StatusBrush)); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
