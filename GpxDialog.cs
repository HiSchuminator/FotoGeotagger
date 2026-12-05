using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace FotoGeotagger;

public class GpxRow
{
    public PhotoItem Photo { get; init; } = null!;
    public double Lat { get; init; }
    public double Lon { get; init; }
    public TimeSpan Gap { get; init; }
    public string Name => Photo.Name;
    public string DateText => Photo.DateTaken.ToString("dd.MM.yyyy HH:mm:ss");
    public string Position => Lat.ToString("0.00000", CultureInfo.InvariantCulture) + ", " + Lon.ToString("0.00000", CultureInfo.InvariantCulture);
    public string GapText => Gap.TotalSeconds < 1 ? "genau" :
        Gap.TotalMinutes < 1 ? $"{(int)Gap.TotalSeconds} Sek." :
        Gap.TotalHours < 1 ? $"{(int)Gap.TotalMinutes} Min." : $"{(int)Gap.TotalHours} Std. {Gap.Minutes} Min.";
}

// Ordnet Fotos ohne GPS anhand eines GPX-Tracks (Handy-App, GPS-Logger) den Ort zu, an dem man zur Aufnahmezeit war.
public class GpxMatchWindow : Window
{
    private readonly IReadOnlyList<PhotoItem> _photos;
    private readonly TextBlock _fileText, _summary;
    private readonly TextBox _offset, _gap;
    private readonly DataGrid _grid;
    private readonly Button _ok;
    private GpxTrack? _track;

    public List<GpxRow> Result { get; private set; } = new();
    public int GapMinutes { get; private set; }

    public GpxMatchWindow(Window owner, IReadOnlyList<PhotoItem> photos, int startGapMinutes)
    {
        _photos = photos;
        Owner = owner;
        Title = "Orte aus GPX-Track zuordnen";
        Width = 940; Height = 620; MinWidth = 720; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7));

        var root = new Grid { Margin = new Thickness(14) };
        for (int i = 0; i < 3; i++) root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var info = new TextBlock
        {
            Text = "Eine GPX-Datei (zum Beispiel aus Google Maps Timeline, Komoot, Strava oder einem GPS-Logger) enthält Ihren Weg mit " +
                   "Uhrzeiten. Jedes Foto ohne GPS bekommt den Ort, an dem Sie zu seiner Aufnahmezeit waren (zwischen zwei Trackpunkten wird " +
                   "berechnet). Fotos ohne Aufnahmedatum werden nicht berücksichtigt.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
        };
        Grid.SetRow(info, 0);
        root.Children.Add(info);

        var fileBar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var choose = new Button { Content = "GPX-Datei wählen …", Padding = new Thickness(12, 4, 12, 4) };
        choose.Click += (_, _) => ChooseFile();
        DockPanel.SetDock(choose, Dock.Left);
        fileBar.Children.Add(choose);
        _fileText = new TextBlock { Text = "Noch keine Datei gewählt.", Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.DimGray, TextTrimming = TextTrimming.CharacterEllipsis };
        fileBar.Children.Add(_fileText);
        Grid.SetRow(fileBar, 1);
        root.Children.Add(fileBar);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        bar.Children.Add(new TextBlock { Text = "Kamera-Uhr weicht ab um (Minuten):", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        _offset = new TextBox { Width = 60, Text = "0", TextAlignment = TextAlignment.Center, Padding = new Thickness(4),
            ToolTip = "Plus: Die Kamera ging vor. Minus: Sie ging nach. Beispiel: Kamera zeigte 14:00, tatsächlich war es 13:00 → 60." };
        _offset.TextChanged += (_, _) => Recompute();
        bar.Children.Add(_offset);
        bar.Children.Add(new TextBlock { Text = "Größter Abstand zum Track (Minuten):", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 8, 0) });
        _gap = new TextBox { Width = 60, Text = startGapMinutes.ToString(), TextAlignment = TextAlignment.Center, Padding = new Thickness(4),
            ToolTip = "Liegt ein Foto weiter als diese Zeit von den nächsten Trackpunkten entfernt, bekommt es keinen Ort." };
        _gap.TextChanged += (_, _) => Recompute();
        bar.Children.Add(_gap);
        Grid.SetRow(bar, 2);
        root.Children.Add(bar);

        var gridHost = new DockPanel();
        _summary = new TextBlock { Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(_summary, Dock.Top);
        gridHost.Children.Add(_summary);
        _grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, Background = Brushes.White, RowBackground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0xD9, 0xD9))
        };
        void Col(string header, string path, double width) =>
            _grid.Columns.Add(new DataGridTextColumn
            {
                Header = header, Binding = new Binding(path),
                Width = width > 0 ? new DataGridLength(width) : new DataGridLength(1, DataGridLengthUnitType.Star)
            });
        Col("Foto ohne GPS", nameof(GpxRow.Name), 0);
        Col("Aufnahmezeit", nameof(GpxRow.DateText), 160);
        Col("Ort im Track", nameof(GpxRow.Position), 180);
        Col("Abstand zum Trackpunkt", nameof(GpxRow.GapText), 160);
        gridHost.Children.Add(_grid);
        Grid.SetRow(gridHost, 3);
        root.Children.Add(gridHost);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        _ok = new Button { Content = "Orte zuordnen", Padding = new Thickness(18, 7, 18, 7), IsDefault = true, Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
        _ok.Click += (_, _) => { GapMinutes = ReadGap(); DialogResult = true; };
        var cancel = new Button { Content = "Abbrechen", Padding = new Thickness(18, 7, 18, 7), IsCancel = true };
        buttons.Children.Add(_ok);
        buttons.Children.Add(cancel);
        Grid.SetRow(buttons, 4);
        root.Children.Add(buttons);

        Content = root;
        GapMinutes = ReadGap();
        Recompute();
    }

    private int ReadGap() => int.TryParse(_gap.Text.Trim(), out int m) && m > 0 ? Math.Min(m, 24 * 60) : 30;

    private int ReadOffset() => int.TryParse(_offset.Text.Trim().Replace('−', '-'), out int m) ? Math.Clamp(m, -24 * 60, 24 * 60) : 0;

    private void ChooseFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "GPX-Dateien (*.gpx)|*.gpx|Alle Dateien|*.*", Title = "GPX-Datei wählen" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            _track = GpxTrack.Load(dlg.FileName);
        }
        catch (Exception ex)
        {
            _track = null;
            _fileText.Text = "Datei nicht lesbar: " + ex.Message;
            Recompute();
            return;
        }
        _fileText.Text = _track.Points.Count == 0
            ? $"{Path.GetFileName(dlg.FileName)}: keine Punkte mit Uhrzeit gefunden."
            : $"{Path.GetFileName(dlg.FileName)}: {_track.Points.Count} Punkte, {_track.FirstUtc!.Value.ToLocalTime():dd.MM.yyyy HH:mm} bis {_track.LastUtc!.Value.ToLocalTime():dd.MM.yyyy HH:mm}";
        Recompute();
    }

    // Kamerazeit (ohne Zeitzone, lokale Zeit) → UTC. Die Kamera-Uhr-Abweichung wird zuvor abgezogen.
    private static DateTime ToUtc(DateTime camera, int offsetMinutes)
    {
        var local = DateTime.SpecifyKind(camera.AddMinutes(-offsetMinutes), DateTimeKind.Unspecified);
        try { return TimeZoneInfo.ConvertTimeToUtc(local, TimeZoneInfo.Local); }
        catch (ArgumentException) { return local - TimeZoneInfo.Local.BaseUtcOffset; }
    }

    private void Recompute()
    {
        if (_grid == null) return;
        var rows = new List<GpxRow>();
        int noDate = 0, outside = 0;
        if (_track != null && _track.Points.Count > 0)
        {
            var gap = TimeSpan.FromMinutes(ReadGap());
            int off = ReadOffset();
            foreach (var p in _photos.Where(p => !p.Lat.HasValue))
            {
                if (!p.HasExifDate && !p.DateEdited) { noDate++; continue; }
                if (!_track.TryGetPosition(ToUtc(p.DateTaken, off), gap, out double la, out double lo, out var g)) { outside++; continue; }
                rows.Add(new GpxRow { Photo = p, Lat = la, Lon = lo, Gap = g });
            }
        }
        Result = rows;
        _grid.ItemsSource = rows;
        _ok.IsEnabled = rows.Count > 0;
        _summary.Text = _track == null ? "Wählen Sie zuerst eine GPX-Datei."
            : $"{rows.Count} zuordenbar, {outside} außerhalb des Tracks oder zu weit entfernt, {noDate} ohne Aufnahmedatum." +
              (rows.Count == 0 && outside > 0 ? " Tipp: Prüfen Sie die Kamera-Uhr-Abweichung (z. B. Zeitzone, Sommerzeit)." : "");
    }
}
