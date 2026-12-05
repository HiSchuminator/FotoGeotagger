using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace FotoGeotagger;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<PhotoItem> _photos = new();
    private double? _lat, _lon;
    private bool _mapReady;

    public MainWindow()
    {
        InitializeComponent();
        PhotoList.ItemsSource = _photos;
        InitFormats();
        foreach (var key in HistoryKeys) FillHistory(key);
        CollectionViewSource.GetDefaultView(_photos).Filter = o => o is PhotoItem p && IsVisible(p);
        Loaded += async (_, _) =>
        {
            RestoreLastSource();
            ArchiveBox.Text = _settings.ArchiveFolder;
            _ = RefreshArchiveAsync(false);
            await InitMapAsync();
        };
        UpdateExample();
    }

    private readonly AppSettings _settings = AppSettings.Load();
    private readonly TaskCompletionSource _mapReadyTcs = new();
    private CancellationTokenSource? _archiveCts;

    // ---------- Archiv: bereits getaggte Fotos als Pins ----------

    private async void ArchiveBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Archivordner mit den getaggten Fotos wählen" };
        string start = NormalizePath(ArchiveBox.Text);
        if (Directory.Exists(start)) dlg.InitialDirectory = start;
        if (dlg.ShowDialog(this) != true) return;
        ArchiveBox.Text = dlg.FolderName;
        await RefreshArchiveAsync(false);
    }

    private bool _zoomArchiveOnce = true;

    private async void ArchiveRescan_Click(object sender, RoutedEventArgs e) => await RefreshArchiveAsync(true);

    private async void ArchiveBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await RefreshArchiveAsync(false);
    }

    private async void ArchiveBox_LostFocus(object sender, RoutedEventArgs e)
    {
        string p = NormalizePath(ArchiveBox.Text);
        if (!string.Equals(p, _settings.ArchiveFolder, StringComparison.OrdinalIgnoreCase))
            await RefreshArchiveAsync(false);
    }

    private async Task RefreshArchiveAsync(bool force)
    {
        string folder = NormalizePath(ArchiveBox.Text);
        if (folder.Length == 0)
        {
            ArchiveStatus.Text = "";
            if (_settings.ArchiveFolder.Length > 0)
            {
                _settings.ArchiveFolder = "";
                _settings.Save();
                ShowArchive(new List<ArchiveEntry>());
            }
            return;
        }
        if (!Directory.Exists(folder))
        {
            ArchiveStatus.Text = "Archivordner nicht gefunden: " + folder;
            return;
        }

        _archiveCts?.Cancel();
        var cts = _archiveCts = new CancellationTokenSource();
        ArchiveBox.Text = folder;
        if (!string.Equals(folder, _settings.ArchiveFolder, StringComparison.OrdinalIgnoreCase)) _zoomArchiveOnce = true;
        _settings.ArchiveFolder = folder;
        _settings.Save();
        RememberHistory("Archive");

        try
        {
            await _mapReadyTcs.Task;

            var cached = force ? new List<ArchiveEntry>() : await Task.Run(() => ArchiveIndex.LoadCache(folder));
            if (cts.IsCancellationRequested) return;
            if (cached.Count > 0)
            {
                ShowArchive(cached);
                ArchiveStatus.Text = "Gespeicherter Stand geladen, prüfe auf neue Fotos …";
            }
            else
            {
                ArchiveStatus.Text = "Lese Archiv ein …";
            }

            var progress = new Progress<int>(n =>
            {
                if (!cts.IsCancellationRequested) ArchiveStatus.Text = $"Lese Archiv ein … {n} Fotos geprüft";
            });

            var res = await Task.Run(() => ArchiveIndex.Scan(folder, cached, force, progress, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;

            if (res.Changed)
            {
                await Task.Run(() => ArchiveIndex.SaveCache(folder, res.Entries));
                ShowArchive(res.Entries);
            }

            int withGps = res.Entries.Count(x => x.G);
            int places = ArchiveIndex.ToPoints(res.Entries).Count;
            ArchiveStatus.Text = $"Besuchte Orte: {withGps} Fotos mit GPS an {places} Orten ({res.Read} neu gelesen)";
            // Nach dem ersten Einlesen eines Ordners direkt alle Orte im Überblick zeigen.
            if (_zoomArchiveOnce && places > 0 && Map.CoreWebView2 != null)
            {
                _zoomArchiveOnce = false;
                await Map.CoreWebView2.ExecuteScriptAsync("zoomToArchive()");
            }
        }
        catch (OperationCanceledException)
        {
            // Neuer Lauf gestartet: der alte wird verworfen.
        }
        catch (Exception ex)
        {
            ArchiveStatus.Text = "Archiv konnte nicht gelesen werden: " + ex.Message;
        }
    }

    private void ShowArchive(List<ArchiveEntry> entries)
    {
        if (Map.CoreWebView2 == null) return;
        var json = JsonSerializer.Serialize(new { type = "archive", points = ArchiveIndex.ToPoints(entries) });
        Map.CoreWebView2.PostWebMessageAsJson(json);
    }

    // Zuletzt benutzten Bilderordner wieder öffnen, falls er noch existiert.
    private void RestoreLastSource()
    {
        string last = _settings.LastSourceFolder;
        if (string.IsNullOrWhiteSpace(last) || !Directory.Exists(last)) return;
        SourceBox.Text = last;
        _ = TryLoadSourceAsync();
    }

    // ---------- Karte ----------

    private async Task InitMapAsync()
    {
        try
        {
            string userData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FotoGeotagger");
            var env = await CoreWebView2Environment.CreateAsync(null, userData);
            await Map.EnsureCoreWebView2Async(env);

            string webDir = Path.Combine(AppContext.BaseDirectory, "Web");
            Map.CoreWebView2.SetVirtualHostNameToFolderMapping("app.local", webDir, CoreWebView2HostResourceAccessKind.Allow);
            Map.CoreWebView2.WebMessageReceived += OnMapMessage;
            Map.Source = new Uri("https://app.local/map.html");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Karte konnte nicht geladen werden: " + ex.Message;
        }
    }

    private void OnMapMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        using var doc = JsonDocument.Parse(e.WebMessageAsJson);
        var root = doc.RootElement;
        switch (root.GetProperty("type").GetString())
        {
            case "ready":
                _mapReady = true;
                _mapReadyTcs.TrySetResult();
                break;
            case "point":
                _lat = root.GetProperty("lat").GetDouble();
                _lon = root.GetProperty("lon").GetDouble();
                CoordText.Text = $"{_lat:0.00000}, {_lon:0.00000}";
                break;
            case "cleared":
                _lat = _lon = null;
                CoordText.Text = "";
                StateBox.Text = "";
                PlaceBox.Text = "";
                break;
            case "place":
                StateBox.Text = root.GetProperty("state").GetString() ?? "";
                PlaceBox.Text = root.GetProperty("city").GetString() ?? "";
                break;
            case "error":
                StatusText.Text = root.GetProperty("message").GetString() ?? "";
                break;
        }
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync();

    private async void ZoomArchive_Click(object sender, RoutedEventArgs e)
    {
        if (!_mapReady) return;
        await Map.CoreWebView2.ExecuteScriptAsync("zoomToArchive()");
    }

    private async void RemovePin_Click(object sender, RoutedEventArgs e)
    {
        if (!_mapReady) return;
        await Map.CoreWebView2.ExecuteScriptAsync("removeMarker()");
    }

    private async void ZoomCurrent_Click(object sender, RoutedEventArgs e)
    {
        if (!_mapReady) return;
        await Map.CoreWebView2.ExecuteScriptAsync("zoomToCurrent()");
    }

    private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await SearchAsync();
    }

    private async Task SearchAsync()
    {
        string q = SearchBox.Text.Trim();
        if (q.Length == 0 || !_mapReady) return;
        RememberHistory("Search");
        await Map.CoreWebView2.ExecuteScriptAsync($"searchPlace({JsonSerializer.Serialize(q)})");
    }

    // ---------- Verlauf der Eingabefelder (Aufklappliste) ----------

    private static readonly string[] HistoryKeys = { "Source", "Target", "Pattern", "State", "Place", "Search", "Archive" };
    private bool _historyUpdating;

    private ComboBox HistoryBox(string key) => key switch
    {
        "Source" => SourceBox,
        "Target" => TargetBox,
        "Pattern" => PatternBox,
        "State" => StateBox,
        "Place" => PlaceBox,
        "Search" => SearchBox,
        _ => ArchiveBox
    };

    private void FillHistory(string key)
    {
        var box = HistoryBox(key);
        string keep = box.Text;
        _historyUpdating = true;
        box.Items.Clear();
        foreach (var v in _settings.GetHistory(key)) box.Items.Add(v);
        box.Text = keep;
        _historyUpdating = false;
    }

    // Merkt sich den aktuellen Wert des Feldes und zeigt ihn künftig in der Aufklappliste.
    private void RememberHistory(string key)
    {
        string text = HistoryBox(key).Text.Trim();
        if (text.Length == 0) return;
        _settings.AddHistory(key, text);
        _settings.Save();
        FillHistory(key);
    }

    private async void Source_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_historyUpdating || e.AddedItems.Count == 0 || e.AddedItems[0] is not string s) return;
        SourceBox.Text = s;
        await TryLoadSourceAsync();
    }

    private async void ArchiveBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_historyUpdating || e.AddedItems.Count == 0 || e.AddedItems[0] is not string s) return;
        ArchiveBox.Text = s;
        await RefreshArchiveAsync(false);
    }

    private async void SearchBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_historyUpdating || e.AddedItems.Count == 0 || e.AddedItems[0] is not string s) return;
        SearchBox.Text = s;
        await SearchAsync();
    }

    // ---------- Formatfilter ----------

    private bool _updatingFmt;
    private HashSet<string> _enabledFormats = new(ImageFormats.Names);
    private void InitFormats()
    {
        if (_settings.Formats != null)
            _enabledFormats = new HashSet<string>(_settings.Formats.Where(f => ImageFormats.Names.Contains(f)));
        SyncFormatBoxes();
    }

    private void SyncFormatBoxes()
    {
        _updatingFmt = true;
        FmtJpg.IsChecked = _enabledFormats.Contains("JPG");
        FmtTiff.IsChecked = _enabledFormats.Contains("TIFF");
        FmtPng.IsChecked = _enabledFormats.Contains("PNG");
        FmtAll.IsChecked = _enabledFormats.Count == ImageFormats.Names.Length;
        _updatingFmt = false;
    }

    private bool IsVisible(PhotoItem p) => ImageFormats.GroupOf(p.Path) is string g && _enabledFormats.Contains(g);

    private IEnumerable<PhotoItem> Visible => _photos.Where(IsVisible);

    private void FormatsChanged()
    {
        _settings.Formats = _enabledFormats.ToList();
        _settings.Save();
        CollectionViewSource.GetDefaultView(_photos).Refresh();
        UpdateCount();
        UpdateExample();
    }

    private void UpdateCount()
    {
        if (CountText == null) return;
        int vis = Visible.Count();
        CountText.Text = vis == _photos.Count ? $"Fotos ({vis})" : $"Fotos ({vis} von {_photos.Count})";
    }

    private void FmtAll_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingFmt) return;
        bool on = FmtAll.IsChecked == true;
        _enabledFormats = on ? new HashSet<string>(ImageFormats.Names) : new HashSet<string>();
        SyncFormatBoxes();
        FormatsChanged();
    }

    private void Fmt_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingFmt) return;
        _enabledFormats = new HashSet<string>();
        if (FmtJpg.IsChecked == true) _enabledFormats.Add("JPG");
        if (FmtTiff.IsChecked == true) _enabledFormats.Add("TIFF");
        if (FmtPng.IsChecked == true) _enabledFormats.Add("PNG");
        SyncFormatBoxes();
        FormatsChanged();
    }

    // ---------- Ordner und Fotos ----------

    private async void BrowseSource_Click(object sender, RoutedEventArgs e)
    {
        // Foto-Dialog statt Ordner-Dialog: Er zeigt die Bilder (Ansicht: Große Symbole = Vorschau),
        // übernommen wird der Ordner des gewählten Fotos.
        var dlg = new OpenFileDialog
        {
            Title = "Ein Foto im Quellordner wählen – der Ordner wird übernommen",
            Filter = "Fotos (JPG, TIFF, PNG)|*.jpg;*.jpeg;*.tif;*.tiff;*.png|Alle Dateien (*.*)|*.*",
            CheckFileExists = true
        };
        string start = NormalizePath(SourceBox.Text);
        if (Directory.Exists(start)) dlg.InitialDirectory = start;
        if (dlg.ShowDialog(this) != true) return;
        SourceBox.Text = Path.GetDirectoryName(dlg.FileName) ?? "";
        await TryLoadSourceAsync();
    }

    // Pfad per Eintippen oder Einfügen (Strg+V, auch aus dem Explorer)

    private string _loadedSource = "";

    private async void Source_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await TryLoadSourceAsync();
    }

    private async void Source_LostFocus(object sender, RoutedEventArgs e) => await TryLoadSourceAsync();

    private void Source_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        // Nach dem Einfügen steht der Text erst im nächsten Schritt im Feld.
        Dispatcher.BeginInvoke(new Action(async () => await TryLoadSourceAsync()),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    private void Target_LostFocus(object sender, RoutedEventArgs e)
    {
        string p = NormalizePath(TargetBox.Text);
        if (p != TargetBox.Text) TargetBox.Text = p;
    }

    private async Task TryLoadSourceAsync()
    {
        string p = NormalizePath(SourceBox.Text);
        if (p.Length == 0) return;
        if (!Directory.Exists(p))
        {
            StatusText.Text = "Ordner nicht gefunden: " + p;
            return;
        }
        SourceBox.Text = p;
        if (string.Equals(p, _loadedSource, StringComparison.OrdinalIgnoreCase)) return;
        _loadedSource = p;
        _settings.LastSourceFolder = p;
        _settings.Save();
        RememberHistory("Source");

        if (string.IsNullOrWhiteSpace(TargetBox.Text))
            TargetBox.Text = Path.Combine(p, "Getaggt");
        await LoadPhotosAsync(p);
    }

    // Entfernt Anführungszeichen ("Als Pfad kopieren"), wandelt file:///-Adressen und
    // Umgebungsvariablen um und nimmt bei einer Datei deren Ordner.
    private static string NormalizePath(string raw)
    {
        string s = (raw ?? "").Trim().Trim('"').Trim();
        if (s.StartsWith("file:", StringComparison.OrdinalIgnoreCase) &&
            Uri.TryCreate(s, UriKind.Absolute, out var uri) && uri.IsFile)
            s = uri.LocalPath;
        s = Environment.ExpandEnvironmentVariables(s);
        if (File.Exists(s)) s = Path.GetDirectoryName(s) ?? s;
        return s;
    }

    private void BrowseTarget_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Zielordner wählen" };
        if (dlg.ShowDialog(this) == true) TargetBox.Text = dlg.FolderName;
    }

    private async Task LoadPhotosAsync(string folder)
    {
        _photos.Clear();
        StatusText.Text = "Fotos werden gelesen …";

        var files = Directory.EnumerateFiles(folder)
            .Where(ImageFormats.IsSupported)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Progress.Maximum = Math.Max(1, files.Count);
        Progress.Value = 0;

        DateTime? lastDate = _settings.LastDate;
        var loaded = await Task.Run(() =>
        {
            var list = new List<PhotoItem>();
            foreach (var f in files)
            {
                var (date, hasGps, hasExifDate) = ExifHelper.Read(f);
                // Ohne Aufnahmedatum im Foto: zuletzt benutztes Datum, sonst Dateidatum.
                DateTime taken = hasExifDate ? date : (lastDate ?? date);
                double? pLat = null, pLon = null;
                if (hasGps && ExifHelper.TryGetCoords(f, out double la, out double lo)) { pLat = la; pLon = lo; }
                list.Add(new PhotoItem
                {
                    Lat = pLat,
                    Lon = pLon,
                    Path = f,
                    DateTaken = taken,
                    HasExifDate = hasExifDate,
                    HasGps = hasGps,
                    Thumb = LoadThumb(f),
                    Status = hasGps ? "GPS vorhanden" : "kein GPS",
                    StatusBrush = hasGps ? Brushes.SeaGreen : Brushes.Gray
                });
            }
            return list;
        });

        foreach (var p in loaded) _photos.Add(p);
        if (_photos.Count > 0) PhotoList.SelectedIndex = 0;
        Progress.Value = 0;
        UpdateCount();
        StatusText.Text = _photos.Count == 0
            ? "Im Ordner wurden keine Fotos (JPG, TIFF, PNG) gefunden."
            : "Fotos markieren und einen Punkt auf der Karte setzen.";
        UpdateExample();
    }

    private static BitmapSource? LoadThumb(string path) => LoadImage(path, 112);

    // Lädt ein Foto verkleinert und dreht es nach der EXIF-Ausrichtung (Handyfotos).
    private static BitmapSource? LoadImage(string path, int decodeWidth)
    {
        try
        {
            ushort orientation = 1;
            try
            {
                var frame = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                if (frame.Metadata is BitmapMetadata meta)
                {
                    string q = ImageFormats.GroupOf(path) == "TIFF" ? "/ifd/{ushort=274}" : "/app1/ifd/{ushort=274}";
                    if (meta.GetQuery(q) is ushort o) orientation = o;
                }
            }
            catch
            {
                // Keine Ausrichtung lesbar: Foto unverändert anzeigen.
            }

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelWidth = decodeWidth;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();

            double angle = orientation switch { 6 => 90, 3 => 180, 8 => 270, _ => 0 };
            if (angle == 0) return bmp;

            var rotated = new TransformedBitmap(bmp, new RotateTransform(angle));
            rotated.Freeze();
            return rotated;
        }
        catch
        {
            return null;
        }
    }

    private void PhotoList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PhotoList.SelectedItem is not PhotoItem photo)
        {
            PreviewImage.Source = null;
            PreviewHint.Visibility = Visibility.Visible;
            ShowDate(_settings.LastDate ?? DateTime.Now);
            return;
        }
        var img = LoadImage(photo.Path, 800);
        PreviewImage.Source = img;
        PreviewHint.Visibility = img == null ? Visibility.Visible : Visibility.Collapsed;
        ShowDate(photo.DateTaken);
        _ = ShowPhotoPinAsync(photo);
    }

    // Hat das gewählte Foto GPS-Daten, wird der Pin an dieser Stelle auf der Karte gesetzt.
    private async Task ShowPhotoPinAsync(PhotoItem photo)
    {
        if (photo.Lat is not double lat || photo.Lon is not double lon) return;
        try
        {
            await _mapReadyTcs.Task;
            if (!ReferenceEquals(PhotoList.SelectedItem, photo)) return;
            string la = lat.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            string lo = lon.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            await Map.CoreWebView2.ExecuteScriptAsync($"setMarker({la}, {lo})");
        }
        catch
        {
            // Karte nicht verfügbar: Foto bleibt trotzdem auswählbar.
        }
    }

    // ---------- Aufnahmedatum bearbeiten ----------

    private bool _updatingDate;

    private void ShowDate(DateTime value)
    {
        _updatingDate = true;
        DatePick.SelectedDate = value.Date;
        TimeBox.Text = value.ToString("HH:mm:ss");
        _updatingDate = false;
    }

    // Datum und Uhrzeit aus den Feldern; null, wenn eines ungültig ist.
    private DateTime? ReadDateFields()
    {
        if (DatePick.SelectedDate is not DateTime d) return null;
        string[] formats = { "HH:mm:ss", "H:mm:ss", "HH:mm", "H:mm" };
        if (!DateTime.TryParseExact(TimeBox.Text.Trim(), formats, System.Globalization.CultureInfo.InvariantCulture,
                                    System.Globalization.DateTimeStyles.None, out var t))
            return null;
        return d.Date + t.TimeOfDay;
    }

    private void RememberDate(DateTime value)
    {
        _settings.LastDate = value;
        _settings.Save();
    }

    // Änderung gilt für das gewählte Foto; das Datum wird gemerkt.
    private void ApplyDateToSelected()
    {
        if (_updatingDate) return;
        var value = ReadDateFields();
        if (value is null)
        {
            if (PhotoList.SelectedItem is PhotoItem p) ShowDate(p.DateTaken);
            StatusText.Text = "Uhrzeit bitte als HH:mm:ss eingeben, z. B. 14:30:00.";
            return;
        }
        RememberDate(value.Value);
        if (PhotoList.SelectedItem is PhotoItem photo)
        {
            photo.DateTaken = value.Value;
            photo.DateEdited = true;
            UpdateExample();
        }
    }

    private void DatePick_Changed(object sender, SelectionChangedEventArgs e) => ApplyDateToSelected();

    private void TimeBox_LostFocus(object sender, RoutedEventArgs e) => ApplyDateToSelected();

    private void TimeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ApplyDateToSelected();
    }

    private void DateToChecked_Click(object sender, RoutedEventArgs e)
    {
        var value = ReadDateFields();
        if (value is null) { StatusText.Text = "Uhrzeit bitte als HH:mm:ss eingeben, z. B. 14:30:00."; return; }
        var targets = Visible.Where(p => p.IsChecked).ToList();
        if (targets.Count == 0) { StatusText.Text = "Markieren Sie zuerst die Fotos, die dieses Datum bekommen sollen."; return; }
        foreach (var p in targets) { p.DateTaken = value.Value; p.DateEdited = true; }
        RememberDate(value.Value);
        UpdateExample();
        StatusText.Text = $"Datum {value.Value:dd.MM.yyyy HH:mm:ss} für {targets.Count} markierte Fotos gesetzt.";
    }

    private void SelectAll_Click(object sender, MouseButtonEventArgs e)
    {
        var vis = Visible.ToList();
        bool all = vis.All(p => p.IsChecked);
        foreach (var p in vis) p.IsChecked = !all;
        UpdateExample();
    }

    private void Check_Changed(object sender, RoutedEventArgs e) => UpdateExample();

    // ---------- Namensformat ----------

    private void Naming_Changed(object sender, TextChangedEventArgs e) => UpdateExample();

    private void UpdateExample()
    {
        if (ExampleRun == null || PatternBox == null || StateBox == null || PlaceBox == null) return;

        var sample = Visible.FirstOrDefault(p => p.IsChecked) ?? Visible.FirstOrDefault();
        DateTime date = sample?.DateTaken ?? DateTime.Now;
        string state = string.IsNullOrWhiteSpace(StateBox.Text) ? "Bayern" : StateBox.Text;
        string place = string.IsNullOrWhiteSpace(PlaceBox.Text) ? "Muenchen" : PlaceBox.Text;

        ExampleRun.Text = " " + NameFormatter.Format(PatternBox.Text, date, state, place, 0)
            + (sample != null ? Path.GetExtension(sample.Path).ToLowerInvariant() : ".jpg");

        int checkedCount = Visible.Count(p => p.IsChecked);
        ApplyButton.Content = checkedCount > 0
            ? $"Standort auf {checkedCount} {(checkedCount == 1 ? "Foto" : "Fotos")} anwenden"
            : "Standort auf Fotos anwenden";
    }

    // ---------- Anwenden ----------

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        var selected = Visible.Where(p => p.IsChecked).ToList();
        if (selected.Count == 0) { StatusText.Text = "Markieren Sie zuerst mindestens ein Foto."; return; }
        if (_lat is null || _lon is null) { StatusText.Text = "Setzen Sie zuerst einen Punkt auf der Karte."; return; }
        if (string.IsNullOrWhiteSpace(TargetBox.Text)) { StatusText.Text = "Wählen Sie einen Zielordner."; return; }

        double lat = _lat.Value, lon = _lon.Value;
        TargetBox.Text = NormalizePath(TargetBox.Text);
        string target = TargetBox.Text, pattern = PatternBox.Text, state = StateBox.Text, place = PlaceBox.Text;
        foreach (var k in new[] { "Target", "Pattern", "State", "Place" }) RememberHistory(k);

        ApplyButton.IsEnabled = false;
        Progress.Maximum = selected.Count;
        Progress.Value = 0;

        int ok = 0, failed = 0;
        try
        {
            Directory.CreateDirectory(target);
            var counters = new Dictionary<string, int>();

            foreach (var photo in selected)
            {
                StatusText.Text = $"Verarbeite {photo.Name} …";
                try
                {
                    string ext = Path.GetExtension(photo.Path).ToLowerInvariant();
                    string key = NameFormatter.Format(pattern, photo.DateTaken, state, place, -1);
                    counters.TryGetValue(key, out int n);

                    // Endlosschleife vermeiden: ändert sich der Name nicht (Format ohne XXX),
                    // wird bei Kollision ein Zähler angehängt.
                    string dest;
                    int attempt = 0;
                    do
                    {
                        string stem = NameFormatter.Format(pattern, photo.DateTaken, state, place, n);
                        if (stem.Length == 0) stem = "Foto";
                        dest = Path.Combine(target, stem + (attempt > 0 ? "_" + attempt : "") + ext);
                        n++;
                        attempt++;
                    } while (File.Exists(dest));
                    counters[key] = n;

                    await Task.Run(() =>
                    {
                        File.Copy(photo.Path, dest);
                        // Aufnahmedatum nur schreiben, wenn es geändert wurde oder im Foto fehlte.
                        DateTime? exifDate = (photo.DateEdited || !photo.HasExifDate) ? photo.DateTaken : null;
                        ExifHelper.WriteGps(dest, lat, lon, exifDate);
                    });

                    photo.Status = "→ " + Path.GetFileName(dest);
                    photo.StatusBrush = Brushes.SeaGreen;
                    ok++;
                }
                catch (Exception ex)
                {
                    photo.Status = "Fehler: " + ex.Message;
                    photo.StatusBrush = Brushes.Firebrick;
                    failed++;
                }
                Progress.Value++;
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = "Zielordner nicht nutzbar: " + ex.Message;
            ApplyButton.IsEnabled = true;
            return;
        }

        StatusText.Text = failed == 0
            ? $"{ok} Fotos getaggt und in {target} gespeichert. Die Originale blieben unverändert."
            : $"{ok} Fotos getaggt, {failed} mit Fehler.";
        ApplyButton.IsEnabled = true;
    }
}

