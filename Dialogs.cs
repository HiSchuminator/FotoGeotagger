using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace FotoGeotagger;

// Kleiner Eingabedialog mit einer Textzeile.
public class InputWindow : Window
{
    public string Value => _box.Text;
    private readonly TextBox _box;

    public InputWindow(Window owner, string title, string label, string initial = "", string okText = "Speichern")
    {
        Owner = owner;
        Title = title;
        Width = 420; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7));

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        _box = new TextBox { Text = initial };
        panel.Children.Add(_box);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = okText, Padding = new Thickness(18, 7, 18, 7), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "Abbrechen", Padding = new Thickness(18, 7, 18, 7), IsCancel = true };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
    }
}

public class PlanRow
{
    public string Source { get; set; } = "";
    public string NewName { get; set; } = "";
    public string DateText { get; set; } = "";
    public string State { get; set; } = "";
    public string Place { get; set; } = "";
    public string Coords { get; set; } = "";
    public string Hint { get; set; } = "";
    public ImageSource? Thumb { get; set; }
    // für Karte und Export
    public double Lat { get; set; }
    public double Lon { get; set; }
    public double? FromLat { get; set; }
    public double? FromLon { get; set; }
    public DateTime Date { get; set; }
}

// Vorschau vor dem Schreiben: zeigt alte und neue Namen, Datum und Ort. Erst "Schreiben" ändert etwas.
public class PlanWindow : Window
{
    // true: Fotos mit Hinweis "mögliches Duplikat" werden nicht geschrieben
    public bool SkipDuplicates { get; private set; }

    public PlanWindow(Window owner, IReadOnlyList<PlanRow> rows, string target, bool overwrite = false, int duplicates = 0,
                      Microsoft.Web.WebView2.Core.CoreWebView2Environment? mapEnv = null)
    {
        Owner = owner;
        Title = overwrite ? "Vorschau – Originale werden umbenannt und überschrieben" : "Vorschau – das wird geschrieben";
        Width = (duplicates > 0 ? 1340 : 1100) + (mapEnv != null ? 380 : 0); Height = 580; MinWidth = 800; MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7));

        var root = new Grid { Margin = new Thickness(14) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new TextBlock
        {
            Text = overwrite
                ? $"ACHTUNG: {rows.Count} {(rows.Count == 1 ? "Originalfoto wird" : "Originalfotos werden")} direkt mit Ort und " +
                  "Datum überschrieben (und, wo ein neuer Name angezeigt wird, umbenannt). Es entsteht keine Kopie, das lässt sich nicht rückgängig machen."
                : $"{rows.Count} {(rows.Count == 1 ? "Foto wird" : "Fotos werden")} nach „{target}“ kopiert und dort mit Ort und " +
                  "Datum versehen. Die Originale bleiben unverändert.",
            Foreground = overwrite ? Brushes.Firebrick : Brushes.Black,
            FontWeight = overwrite ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
        };
        Grid.SetRow(head, 0);
        root.Children.Add(head);

        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            ItemsSource = rows, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0xD9, 0xD9)), SelectionMode = DataGridSelectionMode.Single,
            Background = Brushes.White, RowBackground = Brushes.White
        };
        void Col(string header, string path, double width) =>
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = header, Binding = new Binding(path),
                Width = width > 0 ? new DataGridLength(width) : new DataGridLength(1, DataGridLengthUnitType.Star)
            });
        // Miniaturbild des Fotos
        var thumbImg = new FrameworkElementFactory(typeof(Image));
        thumbImg.SetBinding(Image.SourceProperty, new Binding(nameof(PlanRow.Thumb)));
        thumbImg.SetValue(Image.WidthProperty, 64.0);
        thumbImg.SetValue(Image.HeightProperty, 48.0);
        thumbImg.SetValue(Image.StretchProperty, Stretch.UniformToFill);
        thumbImg.SetValue(FrameworkElement.MarginProperty, new Thickness(2));
        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Bild", Width = new DataGridLength(76),
            CellTemplate = new DataTemplate { VisualTree = thumbImg }
        });
        grid.RowHeight = 54;
        Col("Foto", nameof(PlanRow.Source), 170);
        Col("Neuer Name", nameof(PlanRow.NewName), 0);
        grid.Columns[^1].MinWidth = 280;
        Col("Aufnahmedatum", nameof(PlanRow.DateText), 190);
        Col("Bundesland", nameof(PlanRow.State), 130);
        Col("Ort", nameof(PlanRow.Place), 130);
        Col("Koordinaten", nameof(PlanRow.Coords), 150);
        if (duplicates > 0) Col("Hinweis", nameof(PlanRow.Hint), 230);
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(grid);
        if (mapEnv != null) AddMap(body, rows, mapEnv);
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = overwrite ? "Originale überschreiben" : "Jetzt schreiben", Padding = new Thickness(18, 7, 18, 7), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        CheckBox? skip = null;
        if (duplicates > 0)
        {
            skip = new CheckBox
            {
                Content = $"{duplicates} mögliche {(duplicates == 1 ? "Duplikat" : "Duplikate")} überspringen",
                IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0),
                ToolTip = "Für diese Fotos gibt es im Zielordner oder Archiv schon ein Foto mit gleicher Aufnahmezeit und fast gleicher Größe."
            };
            buttons.Children.Add(skip);
        }
        ok.Click += (_, _) => { SkipDuplicates = skip?.IsChecked == true; DialogResult = true; };
        var cancel = new Button { Content = "Abbrechen", Padding = new Thickness(18, 7, 18, 7), IsCancel = true };
        var export = new Button { Content = "Exportieren …", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 18, 0),
                                  ToolTip = "Die Zuordnungen (Foto, Datum, Ort, Koordinaten) als CSV- oder GPX-Datei speichern" };
        export.Click += (_, _) => ExportRows(rows);
        buttons.Children.Insert(0, export);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);

        Content = root;
    }

    // Karte rechts: neue Orte (blau) und, bei Fotos die schon GPS haben, der bisherige Ort (grau, mit Linie).
    private static void AddMap(Grid body, IReadOnlyList<PlanRow> rows, Microsoft.Web.WebView2.Core.CoreWebView2Environment env)
    {
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380) });
        var web = new Microsoft.Web.WebView2.Wpf.WebView2 { Margin = new Thickness(10, 0, 0, 0) };
        Grid.SetColumn(web, 1);
        body.Children.Add(web);
        web.Loaded += async (_, _) =>
        {
            try
            {
                await web.EnsureCoreWebView2Async(env);
                string webDir = System.IO.Path.Combine(AppContext.BaseDirectory, "Web");
                web.CoreWebView2.SetVirtualHostNameToFolderMapping("app.local", webDir, Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                web.CoreWebView2.WebMessageReceived += (_, e) =>
                {
                    if (e.TryGetWebMessageAsString() != "ready") return;
                    var points = rows.GroupBy(r => (Math.Round(r.Lat, 4), Math.Round(r.Lon, 4)))
                        .Select(g => new { lat = g.First().Lat, lon = g.First().Lon, n = g.Count(),
                                           label = g.Select(r => r.Place).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)) ?? "Pin" });
                    var moves = rows.Where(r => r.FromLat.HasValue && r.FromLon.HasValue
                                                && (Math.Abs(r.FromLat.Value - r.Lat) > 0.0001 || Math.Abs(r.FromLon.Value - r.Lon) > 0.0001))
                        .Select(r => new { fromLat = r.FromLat, fromLon = r.FromLon, lat = r.Lat, lon = r.Lon, name = r.Source });
                    web.CoreWebView2.PostWebMessageAsJson(System.Text.Json.JsonSerializer.Serialize(new { points, moves }));
                };
                web.Source = new Uri("https://app.local/planmap.html");
            }
            catch { /* Karte ist Zugabe */ }
        };
    }

    private void ExportRows(IReadOnlyList<PlanRow> rows)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Zuordnungen exportieren", FileName = "Zuordnungen",
            Filter = "CSV-Datei (*.csv)|*.csv|GPX-Datei (*.gpx)|*.gpx", DefaultExt = ".csv"
        };
        if (dlg.ShowDialog(this) != true) return;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        try
        {
            if (dlg.FileName.EndsWith(".gpx", StringComparison.OrdinalIgnoreCase))
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
                sb.AppendLine("<gpx version=\"1.1\" creator=\"Foto-Geotagger\" xmlns=\"http://www.topografix.com/GPX/1/1\">");
                foreach (var r in rows)
                {
                    string name = System.Security.SecurityElement.Escape(r.Source) ?? "";
                    string desc = System.Security.SecurityElement.Escape((r.Place + " " + r.State).Trim()) ?? "";
                    sb.AppendLine($"  <wpt lat=\"{r.Lat.ToString("0.000000", inv)}\" lon=\"{r.Lon.ToString("0.000000", inv)}\"><time>{r.Date.ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ}</time><name>{name}</name><desc>{desc}</desc></wpt>");
                }
                sb.AppendLine("</gpx>");
                System.IO.File.WriteAllText(dlg.FileName, sb.ToString(), new System.Text.UTF8Encoding(false));
            }
            else
            {
                static string Q(string v) => "\"" + (v ?? "").Replace("\"", "\"\"") + "\"";
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("Foto;Neuer Name;Aufnahmedatum;Bundesland;Ort;Breitengrad;Laengengrad");
                foreach (var r in rows)
                    sb.AppendLine(string.Join(";", Q(r.Source), Q(r.NewName), r.Date.ToString("yyyy-MM-dd HH:mm:ss"), Q(r.State), Q(r.Place),
                                              r.Lat.ToString("0.000000", inv), r.Lon.ToString("0.000000", inv)));
                System.IO.File.WriteAllText(dlg.FileName, sb.ToString(), new System.Text.UTF8Encoding(true));
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Speichern nicht möglich: " + ex.Message, "Exportieren", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

public class MatchRow
{
    public PhotoItem Photo { get; init; } = null!;
    public PhotoItem Reference { get; init; } = null!;
    public string Name => Photo.Name;
    public string DateText => Photo.DateTaken.ToString("dd.MM.yyyy HH:mm:ss");
    public string RefName => Reference.Name;
    public string Delta { get; init; } = "";
    public TimeSpan Diff { get; init; }
}

// Ordnet Fotos ohne GPS dem zeitlich nächsten Foto mit GPS zu (innerhalb eines Zeitfensters).
public class TimeMatchWindow : Window
{
    private readonly IReadOnlyList<PhotoItem> _photos;
    private readonly TextBox _minutes;
    private readonly TextBlock _summary;
    private readonly DataGrid _grid;
    private readonly Button _ok;

    public List<MatchRow> Result { get; private set; } = new();
    public int WindowMinutes { get; private set; } = 30;

    public TimeMatchWindow(Window owner, IReadOnlyList<PhotoItem> photos, int startMinutes)
    {
        _photos = photos;
        Owner = owner;
        Title = "Nach Aufnahmezeit zuordnen";
        Width = 900; Height = 560; MinWidth = 700; MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7));

        var root = new Grid { Margin = new Thickness(14) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var info = new TextBlock
        {
            Text = "Jedes Foto ohne GPS bekommt den Ort des zeitlich nächsten Fotos mit GPS, sofern es innerhalb des " +
                   "Zeitfensters aufgenommen wurde. Fotos ohne Aufnahmedatum werden nicht berücksichtigt.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
        };
        Grid.SetRow(info, 0);
        root.Children.Add(info);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        bar.Children.Add(new TextBlock { Text = "Zeitfenster (Minuten):", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        _minutes = new TextBox { Width = 70, Text = startMinutes.ToString(), TextAlignment = TextAlignment.Center, Padding = new Thickness(4, 4, 4, 4) };
        _minutes.TextChanged += (_, _) => Recompute();
        bar.Children.Add(_minutes);
        _summary = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Foreground = Brushes.DimGray };
        bar.Children.Add(_summary);
        Grid.SetRow(bar, 1);
        root.Children.Add(bar);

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
        Col("Foto ohne GPS", nameof(MatchRow.Name), 0);
        Col("Aufnahmezeit", nameof(MatchRow.DateText), 170);
        Col("Bekommt den Ort von", nameof(MatchRow.RefName), 0);
        Col("Zeitabstand", nameof(MatchRow.Delta), 120);
        Grid.SetRow(_grid, 2);
        root.Children.Add(_grid);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        _ok = new Button { Content = "Orte zuordnen", Padding = new Thickness(18, 7, 18, 7), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        _ok.Click += (_, _) => { WindowMinutes = ReadMinutes(); DialogResult = true; };
        var cancel = new Button { Content = "Abbrechen", Padding = new Thickness(18, 7, 18, 7), IsCancel = true };
        buttons.Children.Add(_ok);
        buttons.Children.Add(cancel);
        Grid.SetRow(buttons, 3);
        root.Children.Add(buttons);

        Content = root;
        Recompute();
    }

    private int ReadMinutes() => int.TryParse(_minutes.Text.Trim(), out int m) && m > 0 ? Math.Min(m, 24 * 60 * 30) : 30;

    private void Recompute()
    {
        if (_grid == null) return;
        var window = TimeSpan.FromMinutes(ReadMinutes());
        var refs = _photos.Where(p => p.Lat.HasValue && p.Lon.HasValue && p.HasExifDate).ToList();
        var candidates = _photos.Where(p => !p.Lat.HasValue && !p.HasAssigned).ToList();

        var rows = new List<MatchRow>();
        int noDate = 0, noMatch = 0;
        foreach (var c in candidates)
        {
            if (!c.HasExifDate && !c.DateEdited) { noDate++; continue; }
            PhotoItem? best = null;
            TimeSpan bestDiff = TimeSpan.MaxValue;
            foreach (var r in refs)
            {
                var d = (c.DateTaken - r.DateTaken).Duration();
                if (d < bestDiff) { bestDiff = d; best = r; }
            }
            if (best == null || bestDiff > window) { noMatch++; continue; }
            rows.Add(new MatchRow { Photo = c, Reference = best, Diff = bestDiff, Delta = FormatDiff(bestDiff) });
        }

        Result = rows;
        _grid.ItemsSource = rows;
        _ok.IsEnabled = rows.Count > 0;
        _summary.Text = refs.Count == 0
            ? "Im Ordner gibt es kein Foto mit GPS und Aufnahmedatum."
            : $"{rows.Count} zuordenbar, {noMatch} ohne Treffer im Zeitfenster, {noDate} ohne Aufnahmedatum";
    }

    private static string FormatDiff(TimeSpan d) =>
        d.TotalMinutes < 1 ? $"{d.Seconds} Sek." :
        d.TotalHours < 1 ? $"{(int)d.TotalMinutes} Min." :
        d.TotalDays < 1 ? $"{(int)d.TotalHours} Std. {d.Minutes} Min." : $"{(int)d.TotalDays} Tage";
}

// Datum um Tage/Stunden/Minuten verschieben.
public class ShiftDateWindow : Window
{
    public TimeSpan Delta { get; private set; }
    private readonly ComboBox _dir = new();
    private readonly TextBox _days = new() { Text = "0", Width = 50, TextAlignment = TextAlignment.Center };
    private readonly TextBox _hours = new() { Text = "1", Width = 50, TextAlignment = TextAlignment.Center };
    private readonly TextBox _mins = new() { Text = "0", Width = 50, TextAlignment = TextAlignment.Center };

    public ShiftDateWindow(Window owner, int count)
    {
        Owner = owner;
        Title = "Datum verschieben";
        Width = 430; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7));

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = $"Aufnahmedatum von {count} markierten {(count == 1 ? "Foto" : "Fotos")} verschieben:",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
        });
        _dir.Items.Add("später (+)");
        _dir.Items.Add("früher (−)");
        _dir.SelectedIndex = 0;
        _dir.Width = 100;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_dir);
        void Add(string label, TextBox box)
        {
            row.Children.Add(new TextBlock { Text = label, Margin = new Thickness(12, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(box);
        }
        Add("Tage", _days); Add("Std.", _hours); Add("Min.", _mins);
        panel.Children.Add(row);
        panel.Children.Add(new TextBlock
        {
            Text = "Beispiele: Sommerzeit/Zeitzone = 1 Std. · Kamera-Uhr ging 3 Min. nach = 3 Min. später",
            Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0)
        });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = "Verschieben", Padding = new Thickness(18, 7, 18, 7), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) =>
        {
            if (!int.TryParse(_days.Text, out int d) || !int.TryParse(_hours.Text, out int h) || !int.TryParse(_mins.Text, out int m)
                || d < 0 || h < 0 || m < 0)
            {
                MessageBox.Show(this, "Bitte ganze Zahlen (0 oder größer) eingeben.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Delta = new TimeSpan(d, h, m, 0) * (_dir.SelectedIndex == 1 ? -1 : 1);
            DialogResult = true;
        };
        var cancel = new Button { Content = "Abbrechen", Padding = new Thickness(18, 7, 18, 7), IsCancel = true };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;
    }
}
