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
    private DateTime _dateTaken;
    public DateTime DateTaken
    {
        get => _dateTaken;
        set { _dateTaken = value; OnChanged(nameof(DateTaken)); }
    }

    // true, wenn das Foto schon ein Aufnahmedatum in den EXIF-Daten hatte
    public bool HasExifDate { get; init; }
    // true, wenn das Datum in der App geändert wurde (wird beim Anwenden in die EXIF-Daten geschrieben)
    public bool DateEdited { get; set; }
    public bool HasGps { get; init; }
    public double? Lat { get; init; }
    public double? Lon { get; init; }
    public BitmapSource? Thumb { get; init; }

    public bool IsChecked
    {
        get => _isChecked;
        set { _isChecked = value; OnChanged(nameof(IsChecked)); }
    }

    public string Status
    {
        get => _status;
        set { _status = value; OnChanged(nameof(Status)); }
    }

    public Brush StatusBrush
    {
        get => _statusBrush;
        set { _statusBrush = value; OnChanged(nameof(StatusBrush)); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
