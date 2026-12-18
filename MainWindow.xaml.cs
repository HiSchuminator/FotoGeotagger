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
        InitPreviewZoom();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.F1) { e.Handled = true; new HelpWindow(this).ShowDialog(); }
            if (e.Key == System.Windows.Input.Key.F4) { e.Handled = true; SetPreviewOpen(!_previewOpen); }
        };
        PhotoList.ItemsSource = _photos;
        InitFormats();
        foreach (var key in HistoryKeys) FillHistory(key);
        {
            var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            string v = ver == null ? "" : $"{ver.Major}.{ver.Minor}";
            VersionText.Text = "Version " + v;
            foreach (var fp in FolderPresets) FolderBox.Items.Add(fp);
            Title = "Foto-Geotagger " + v;
        }
        RestoreUiState();
        if (_settings.NewUi) ApplyModernLayout();
        Closing += (_, _) => SaveUiState();
        CollectionViewSource.GetDefaultView(_photos).Filter = o => o is PhotoItem p && IsVisible(p);
        Loaded += async (_, _) =>
        {
            RestoreLastSource();
            UpdateUndoButton();
            ArchiveBox.Text = _settings.ArchiveFolder;
            _ = RefreshArchiveAsync(false);
            _ = SilentUpdateCheckAsync();
            await InitMapAsync();
        };
        UpdateExample();
    }

    private readonly AppSettings _settings = AppSettings.Load();

    // Stellt Fenster, Spaltenbreiten und alle Optionen des letzten Starts wieder her.
    private void RestoreUiState()
    {
        var s = _settings;
        if (s.WinWidth is double w && s.WinHeight is double h && s.WinLeft is double l && s.WinTop is double t
            && w >= MinWidth && h >= MinHeight
            && l + 100 > SystemParameters.VirtualScreenLeft && l < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100
            && t >= SystemParameters.VirtualScreenTop - 10 && t < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = l; Top = t; Width = w; Height = h;
        }
        WindowState = s.WinMaximized ? WindowState.Maximized : WindowState.Normal;

        if (s.ColList is double c0 && c0 >= 460 && c0 <= 1300) BodyGrid.ColumnDefinitions[0].Width = new GridLength(c0);
        if (s.DetailHeight is double dh && dh >= 110 && dh <= 900) { DetailRow.Height = new GridLength(dh); _lastDetailHeight = dh; }
        SetPreviewOpen(s.PreviewOpen);

        if (!string.IsNullOrWhiteSpace(s.NamePattern)) PatternBox.Text = s.NamePattern;
        if (!string.IsNullOrWhiteSpace(s.FolderPattern)) FolderBox.Text = s.FolderPattern;
        TargetBox.Text = s.TargetFolder;
        StateBox.Text = s.StateText;
        PlaceBox.Text = s.PlaceText;
        RenameBox.IsChecked = s.RenameOnOverwrite;
        OverwriteBox.IsChecked = s.Overwrite;
        NoGpsOnlyBox.IsChecked = s.NoGpsOnly;
        _noGpsOnly = s.NoGpsOnly;
        UnknownDateBox.IsChecked = s.UnknownDateOnly;
        GroupDayButton.IsChecked = s.GroupByDay;
        _unknownDateOnly = s.UnknownDateOnly;
    }

    private void SaveUiState()
    {
        var s = _settings;
        s.Overwrite = OverwriteBox.IsChecked == true;
        s.RenameOnOverwrite = RenameBox.IsChecked == true;
        s.NoGpsOnly = NoGpsOnlyBox.IsChecked == true;
        s.UnknownDateOnly = UnknownDateBox.IsChecked == true;
        s.TargetFolder = TargetBox.Text;
        s.NamePattern = PatternBox.Text;
        s.FolderPattern = FolderBox.Text;
        s.StateText = StateBox.Text;
        s.PlaceText = PlaceBox.Text;
        s.WinMaximized = WindowState == WindowState.Maximized;
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (b.Width > 0 && b.Height > 0) { s.WinLeft = b.Left; s.WinTop = b.Top; s.WinWidth = b.Width; s.WinHeight = b.Height; }
        s.ColList = _modern && _mode != UiMode.Orte ? _orteWidth : BodyGrid.ColumnDefinitions[0].ActualWidth;
        s.DetailHeight = _previewOpen ? DetailRow.ActualHeight : _lastDetailHeight;
        s.PreviewOpen = _previewOpen;
        s.Save();
    }
    private readonly TaskCompletionSource _mapReadyTcs = new();
    private CancellationTokenSource? _archiveCts;

    // ---------- Archiv: bereits getaggte Fotos als Pins ----------

    private async void ArchiveBrowse_Click(object sender, RoutedEventArgs e)
    {
        var (oc, path) = await Picker.PickAsync(this, true, "Archivordner mit den getaggten Fotos wählen", NormalizePath(ArchiveBox.Text));
        if (oc == Picker.Outcome.Failed) { StatusText.Text = "Der Auswahldialog wurde unerwartet beendet (meist eine Erweiterung des Windows-Kontextmenüs, z. B. bei Netzlaufwerken). Die App läuft weiter – den Pfad kannst du auch direkt ins Feld eintragen."; return; }
        if (oc != Picker.Outcome.Chosen) return;
        ArchiveBox.Text = path;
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
            UpdateArchiveChip();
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

    private List<ArchiveEntry> _archiveEntries = new();

    private void ShowArchive(List<ArchiveEntry> entries)
    {
        _archiveEntries = entries;
        UpdateArchiveChip();
        if (Map.CoreWebView2 == null) return;
        var json = JsonSerializer.Serialize(new { type = "archive", points = ArchiveIndex.ToPoints(entries) });
        Map.CoreWebView2.PostWebMessageAsJson(json);
    }

    // Zuletzt benutzten Bilderordner wieder öffnen, falls er noch existiert.
    private void RestoreLastSource()
    {
        string last = _settings.LastSourceFolder;
        if (string.IsNullOrWhiteSpace(last)) return;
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
                UpdateExample();
                break;
            case "pickPhoto":
                {
                    string nm = root.GetProperty("name").GetString() ?? "";
                    string pth = root.TryGetProperty("path", out var pe) ? pe.GetString() ?? "" : "";
                    var ph = (pth.Length > 0 ? _photos.FirstOrDefault(p => p.Path.Equals(pth, StringComparison.OrdinalIgnoreCase)) : null)
                             ?? _photos.FirstOrDefault(p => p.Name.Equals(nm, StringComparison.OrdinalIgnoreCase));
                    if (ph != null && IsVisible(ph))
                    {
                        PhotoList.SelectedItems.Clear();
                        PhotoList.SelectedItem = ph;
                        PhotoList.ScrollIntoView(ph);
                    }
                    break;
                }
            case "thumb":
                _ = SendThumbAsync(root.GetProperty("path").GetString() ?? "");
                break;
            case "cleared":
                _lat = _lon = null;
                _country = "";
                CoordText.Text = "noch keiner gesetzt";
                UpdateExample();
                StateBox.Text = "";
                PlaceBox.Text = "";
                break;
            case "place":
                StateBox.Text = root.GetProperty("state").GetString() ?? "";
                PlaceBox.Text = root.GetProperty("city").GetString() ?? "";
                _country = root.TryGetProperty("country", out var cty) ? cty.GetString() ?? "" : "";
                break;
            case "error":
                StatusText.Text = root.GetProperty("message").GetString() ?? "";
                break;
        }
    }

    // Erzeugt ein kleines JPEG des Archivfotos für das Karten-Popup und schickt es als data-URL zurück.
    private async Task SendThumbAsync(string path)
    {
        if (path.Length == 0 || !ImageFormats.IsSupported(path) || !File.Exists(path)) return;
        try
        {
            string? data = await Task.Run(() =>
            {
                var bmp = LoadImage(path, 400);
                if (bmp == null) return null;
                var enc = new JpegBitmapEncoder { QualityLevel = 80 };
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var ms = new MemoryStream();
                enc.Save(ms);
                return "data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray());
            });
            if (data == null) return;
            Map.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "thumbResult", path, data }));
        }
        catch
        {
            // Popup bleibt ohne Vorschaubild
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

    // Vorschläge für das Namensformat (stehen immer oben in der Aufklappliste).
    // XXX = automatische fortlaufende Nummer je Datum/Bundesland/Ort, vorhandene Dateien werden übersprungen.
    private static readonly string[] PatternPresets =
    {
        "YYYY-MM-DD_HHMMSS_Bundesland_Ort_XXX",
        "YYYY-MM-DD_Bundesland_Ort_XXX",
        "YYYY-MM-DD_Bundesland_Ort",
        "YYYY-MM-DD_HHMMSS_XXX",
        "YYYY-MM-DD_HHMMSS",
        "YYYY-MM-DD_HHMMSS_Original",
        "YYYY-MM-DD_Original",
        "Original"
    };

    private static readonly string[] FolderPresets =
    {
        "/", "YYYY", "YYYY/MM", "YYYY/YYYY-MM-DD", "YYYY-MM-DD", "Bundesland", "Bundesland/Ort", "YYYY/Bundesland/Ort"
    };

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
        var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (key == "Pattern")
            foreach (var preset in PatternPresets)
                if (shown.Add(preset)) box.Items.Add(preset);
        foreach (var v in _settings.GetHistory(key))
            if (shown.Add(v)) box.Items.Add(v);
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
        RawFormats.Custom = new HashSet<string>(_settings.CustomExtensions ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
        if (_settings.Formats != null)
        {
            _enabledFormats = new HashSet<string>(_settings.Formats.Where(f => ImageFormats.Names.Contains(f)));
            // Alter Stand "alle drei Formate": neues Format RAW/HEIC mit einschalten
            if (_enabledFormats.Contains("JPG") && _enabledFormats.Contains("TIFF") && _enabledFormats.Contains("PNG")) _enabledFormats.Add("RAW/HEIC");
            if (_enabledFormats.Contains("RAW/HEIC") && !_enabledFormats.Contains("Video") && _settings.VideoFormats == null) _enabledFormats.Add("Video");
        }
        SyncFormatBoxes();
        _subInit = true;
        SubfolderBox.IsChecked = _settings.IncludeSubfolders;
        _subInit = false;
        bool wantPlaceText = _settings.WritePlaceText, wantFileDate = _settings.SetFileDate, wantKeep = _settings.KeepExifDate;
        KeepDateBox.IsChecked = wantKeep;
        PlaceTextBox.IsChecked = wantPlaceText;
        FileDateBox.IsChecked = wantFileDate;
        ApplyView();
    }

    private void SyncFormatBoxes()
    {
        _updatingFmt = true;
        FmtJpg.IsChecked = _enabledFormats.Contains("JPG");
        FmtTiff.IsChecked = _enabledFormats.Contains("TIFF");
        FmtPng.IsChecked = _enabledFormats.Contains("PNG");
        FmtRaw.IsChecked = _enabledFormats.Contains("RAW/HEIC");
        FmtVideo.IsChecked = _enabledFormats.Contains("Video");
        FmtPhotos.IsChecked = PhotoGroups.Any(g => _enabledFormats.Contains(g.Key));
        FmtAll.IsChecked = _enabledFormats.Count == ImageFormats.Names.Length;
        _updatingFmt = false;
    }

    private bool _noGpsOnly;

    private bool _unknownDateOnly;

    // Unbekanntes Datum: im Foto keines (und nicht in der App gesetzt) oder 1900 / 2000 (Platzhalter, Kamera-Werkseinstellung).
    private static bool IsUnknownDate(PhotoItem p) =>
        p.DateTaken.Year <= 2000 || (!p.HasExifDate && !p.DateEdited);

    private bool IsVisible(PhotoItem p) =>
        ImageFormats.GroupOf(p.Path) is string g && _enabledFormats.Contains(g) && (g != "Video" || VideoExtEnabled(p.Path)) && (!_noGpsOnly || (!p.HasGps && !p.Done))
        && (!_unknownDateOnly || IsUnknownDate(p)) && (!_cleanOnly || p.CleanTag.Length > 0);

    private void UnknownDate_Click(object sender, RoutedEventArgs e)
    {
        _unknownDateOnly = UnknownDateBox.IsChecked == true;
        CollectionViewSource.GetDefaultView(_photos).Refresh();
        UpdateCount();
        UpdateExample();
    }

    // Entfernt den Standort aus den markierten Originalfotos (z. B. falsch getaggte Fotos).
    private bool _updateBusy;

    // Beim Start, höchstens einmal pro Woche: still nachsehen, ob es eine neuere Version gibt. Nur ein Hinweis in der Fußzeile, kein Fenster, kein Download.
    private async Task SilentUpdateCheckAsync()
    {
        try
        {
            if (!_settings.AutoUpdateCheck) return;
            if (_settings.LastUpdateCheck is DateTime last && DateTime.Now - last < TimeSpan.FromDays(7)) return;
            await Task.Delay(TimeSpan.FromSeconds(6));      // erst das Fenster fertig aufbauen lassen
            var info = await UpdateChecker.CheckAsync();
            _settings.LastUpdateCheck = DateTime.Now; _settings.Save();
            if (info == null) return;
            UpdateButton.Content = $"⬆ Update {info.Version.Major}.{info.Version.Minor} verfügbar";
            UpdateButton.Foreground = (System.Windows.Media.Brush)FindResource("Accent");
            UpdateButton.FontWeight = FontWeights.SemiBold;
            UpdateButton.ToolTip = $"Neue Version {info.Version.Major}.{info.Version.Minor} auf GitHub – klicken zum Ansehen und Installieren";
        }
        catch { /* keine Verbindung o. Ä.: beim nächsten Start wieder versuchen */ }
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updateBusy) return;
        _updateBusy = true;
        try
        {
            StatusText.Text = "Suche nach Updates …";
            UpdateInfo? info;
            try { info = await UpdateChecker.CheckAsync(); }
            catch (Exception ex)
            {
                StatusText.Text = "Update-Prüfung nicht möglich: " + (ex is System.Net.Http.HttpRequestException ? "keine Verbindung zu GitHub." : ex.Message);
                return;
            }
            if (info == null)
            {
                StatusText.Text = $"Du hast bereits die neueste Version ({UpdateChecker.Current.Major}.{UpdateChecker.Current.Minor}).";
                MessageBox.Show(this, $"Foto-Geotagger ist aktuell (Version {UpdateChecker.Current.Major}.{UpdateChecker.Current.Minor}).", "Update", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string notes = info.Notes.Trim();
            if (notes.Length > 600) notes = notes[..600] + " …";
            var ask = MessageBox.Show(this,
                $"Neue Version {info.Version.Major}.{info.Version.Minor} verfügbar (installiert: {UpdateChecker.Current.Major}.{UpdateChecker.Current.Minor}).\n\n" +
                (notes.Length > 0 ? notes + "\n\n" : "") +
                $"Jetzt herunterladen ({info.Size / 1048576.0:0} MB) und installieren? Das Programm wird dabei beendet und danach neu gestartet.",
                "Update verfügbar", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ask != MessageBoxResult.Yes) { StatusText.Text = $"Update {info.Version.Major}.{info.Version.Minor} verfügbar, nicht installiert."; return; }

            Progress.Value = 0;
            var prog = new Progress<double>(v => { Progress.Maximum = 1; Progress.Value = v; StatusText.Text = $"Update wird geladen … {v:P0}"; });
            string file;
            try { file = await UpdateChecker.DownloadAsync(info, prog); }
            catch (Exception ex) { StatusText.Text = "Download fehlgeschlagen: " + ex.Message; Progress.Value = 0; return; }
            Progress.Value = 0;
            StatusText.Text = "Installation wird gestartet …";
            try { UpdateChecker.LaunchInstaller(file); }
            catch (Exception ex) { StatusText.Text = "Installer konnte nicht gestartet werden: " + ex.Message; return; }
            Application.Current.Shutdown();
        }
        finally { _updateBusy = false; }
    }

    private async void Share_Click(object sender, RoutedEventArgs e)
    {
        var targets = Visible.Where(p => p.IsChecked).ToList();
        if (targets.Count == 0 && PhotoList.SelectedItem is PhotoItem sel) targets.Add(sel);
        if (targets.Count == 0) { StatusText.Text = "Markieren Sie die Fotos, die geteilt werden sollen."; return; }
        if (targets.Count > 20 && MessageBox.Show(this, $"{targets.Count} Fotos teilen? Das sind recht viele.", "Teilen", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        var dlg = new InputWindow(this, "Fotos teilen", "Nachricht oder Frage zu den Fotos (optional). Die Fotos werden verkleinert und ohne GPS/EXIF geteilt, die Originale bleiben unverändert:", "", "Teilen …");
        if (dlg.ShowDialog() != true) return;
        string text = dlg.Value.Trim();
        try
        {
            StatusText.Text = "Fotos werden für das Teilen vorbereitet …";
            ShareHelper.CleanOld();
            var files = await Task.Run(() => targets.Select(p => ShareHelper.PrepareCopy(p.Path, 1600)).ToList());
            if (text.Length > 0) { try { Clipboard.SetText(text); } catch { } }
            await ShareHelper.ShowAsync(this, files, text);
            StatusText.Text = $"{files.Count} {(files.Count == 1 ? "Foto" : "Fotos")} zum Teilen bereit." + (text.Length > 0 ? " Die Nachricht liegt auch in der Zwischenablage (Strg+V)." : "");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Teilen nicht möglich: " + ex.Message;
        }
    }

    private async void RemoveGps_Click(object sender, RoutedEventArgs e)
    {
        int rawSkipped = Visible.Count(p => p.IsChecked && p.HasGps && ImageFormats.IsSidecar(p.Path));
        var targets = Visible.Where(p => p.IsChecked && p.HasGps && !ImageFormats.IsSidecar(p.Path)).ToList();
        if (targets.Count == 0)
        {
            StatusText.Text = rawSkipped > 0
                ? "Bei HEIC/RAW-Fotos lässt sich der Standort nicht entfernen (die Dateien werden nie verändert). Lösche stattdessen die zugehörige .xmp-Datei."
                : "Markieren Sie Fotos mit GPS-Daten, bei denen der Standort entfernt werden soll.";
            return;
        }
        var answer = MessageBox.Show(this,
            $"Bei {targets.Count} {(targets.Count == 1 ? "Foto" : "Fotos")} den Standort (GPS) entfernen?\n\n" +
            "Das ändert die Originaldateien direkt im Ordner und lässt sich nicht rückgängig machen. Aufnahmedatum und Bildinhalt bleiben unverändert.",
            "GPS entfernen", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        int ok = 0, failed = 0;
        Progress.Maximum = targets.Count; Progress.Value = 0;
        foreach (var p in targets)
        {
            StatusText.Text = $"Entferne GPS: {p.Name} …";
            try
            {
                await Task.Run(() =>
                {
                    string tmp = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(p.Path)!, "~geotag_" + Guid.NewGuid().ToString("N") + System.IO.Path.GetExtension(p.Path));
                    try
                    {
                        File.Copy(p.Path, tmp);
                        ExifHelper.RemoveGps(tmp);
                        File.Move(tmp, p.Path, true);
                    }
                    catch { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } throw; }
                });
                ok++;
            }
            catch (Exception ex) { p.Status = "Fehler: " + ex.Message; p.StatusBrush = Brushes.Firebrick; failed++; }
            Progress.Value++;
        }
        if (!string.IsNullOrEmpty(_loadedSource)) { string src = _loadedSource; await LoadPhotosAsync(src); }
        StatusText.Text = failed == 0 ? $"Bei {ok} Fotos wurde der Standort entfernt." : $"Bei {ok} Fotos wurde der Standort entfernt, {failed} mit Fehler.";
    }

    // ---------- Optionen-Fenster und Menüs ----------

    private DateTime _optionsClosedAt = DateTime.MinValue;

    private void Options_Click(object sender, RoutedEventArgs e)
    {
        // Klick auf den Button, während das Fenster offen war, schließt es nur (StaysOpen=False schließt es schon beim Mausdruck).
        if ((DateTime.Now - _optionsClosedAt).TotalMilliseconds < 250) return;
        LoadAiOptions();
        UseCacheBox.IsChecked = _settings.UseCache;
        NewUiBox.IsChecked = _settings.NewUi;
        ShowCacheSize();
        OptionsPopup.IsOpen = true;
    }

    private void ShowCacheSize()
    {
        long b = PhotoCache.SizeBytes();
        CacheSizeText.Text = b <= 0 ? "leer" : (b >= 1048576 ? $"{b / 1048576.0:0.#} MB belegt" : $"{b / 1024.0:0} KB belegt");
    }

    private void UseCache_Click(object sender, RoutedEventArgs e) => _settings.UseCache = UseCacheBox.IsChecked == true;

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        PhotoCache.Clear();
        ShowCacheSize();
        StatusText.Text = "Zwischenspeicher geleert. Beim nächsten Laden werden alle Fotos neu gelesen.";
    }

    private void OptionsPopup_Closed(object? sender, EventArgs e) { _optionsClosedAt = DateTime.Now; SaveAiOptions(); }

    private void OpenMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.ContextMenu != null)
        {
            b.ContextMenu.PlacementTarget = b;
            b.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            b.ContextMenu.IsOpen = true;
        }
    }

    private void MenuSelectAll_Click(object sender, RoutedEventArgs e) => SelectAll_Click(sender, null!);
    private void MenuSelectNone_Click(object sender, RoutedEventArgs e) => SelectNone_Click(sender, null!);

    // Schrittleiste oben und Zusammenfassung unten.
    // Der Button „Anwenden“ ist nur aktiv, wenn mindestens ein Foto markiert ist (und gerade nichts geschrieben wird).
    private bool _applyBusy;
    private void ApplyDone() { _applyBusy = false; ApplyButton.IsEnabled = Visible.Any(p => p.IsChecked); }

    private void UpdateSummaryAndSteps()
    {
        if (SummaryText == null || Step1 == null) return;
        var vis = Visible.ToList();
        int n = vis.Count(p => p.IsChecked);
        if (!_applyBusy) ApplyButton.IsEnabled = n > 0;
        if (TrashButton != null) { TrashButton.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed; TrashButton.Content = $"Löschen ({n})"; }
        bool hasPlace = _lat.HasValue || vis.Any(p => p.IsChecked && p.HasAssigned);
        bool overwrite = OverwriteBox.IsChecked == true;

        void Step(TextBlock tb, string label, int no, bool done, bool current)
        {
            tb.Text = done ? "✓  " + label : no + "  " + label;
            tb.FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal;
            tb.Foreground = done ? Brushes.SeaGreen : current ? (Brush)FindResource("Accent") : (Brush)FindResource("Muted");
        }
        bool d1 = _photos.Count > 0, d2 = n > 0, d3 = hasPlace;
        Step(Step1, "Quelle", 1, d1, !d1);
        Step(Step2, "Fotos wählen", 2, d2, d1 && !d2);
        Step(Step3, "Ort setzen", 3, d3, d1 && d2 && !d3);
        Step(Step4, "Schreiben", 4, false, d1 && d2 && d3);

        if (n == 0) { SummaryText.Text = "Noch keine Fotos markiert."; SummaryText.Foreground = (Brush)FindResource("Muted"); return; }
        string place = !string.IsNullOrWhiteSpace(PlaceBox.Text) ? PlaceBox.Text + (string.IsNullOrWhiteSpace(StateBox.Text) ? "" : ", " + StateBox.Text)
                     : hasPlace ? "gesetzter Pin" : "kein Ort gesetzt";
        string date = KeepDateBox.IsChecked == true ? "nur GPS, Datum bleibt" : "Datum wie eingestellt";
        string mode;
        if (overwrite) mode = "ORIGINALE werden überschrieben";
        else
        {
            string t = (TargetBox.Text ?? "").TrimEnd('\\', '/');
            string folder = t.Length > 0 ? System.IO.Path.GetFileName(t) : "";
            mode = "Kopie nach " + (folder.Length > 0 ? folder : "Zielordner");
        }
        SummaryText.Text = $"{n} {(n == 1 ? "Foto" : "Fotos")} → {place} · {date} · {mode}";
        SummaryText.Foreground = overwrite ? Brushes.Firebrick : Brushes.Black;
    }

    private void AssignPin_Click(object sender, RoutedEventArgs e)
    {
        if (_lat is not double lat || _lon is not double lon)
        {
            StatusText.Text = "Setzen Sie zuerst einen Pin auf der Karte.";
            return;
        }
        var targets = Visible.Where(p => p.IsChecked).ToList();
        if (targets.Count == 0) { StatusText.Text = "Markieren Sie zuerst die Fotos, die diesen Pin bekommen sollen."; return; }
        string state = StateBox.Text, place = PlaceBox.Text;
        foreach (var p in targets)
        {
            p.AssignedLat = lat; p.AssignedLon = lon;
            p.AssignedState = state; p.AssignedPlace = place; p.AssignedCountry = _country;
            p.Status = $"Ort: {(place.Length > 0 ? place : "Pin")}{(state.Length > 0 ? ", " + state : "")} (Pin zugewiesen)";
            p.StatusBrush = Brushes.SteelBlue;
            p.IsChecked = false;
        }
        UpdateExample();
        RefreshSourcePins();
        StatusText.Text = $"Pin {(place.Length > 0 ? "„" + place + "“ " : "")}{targets.Count} Fotos zugewiesen. Neue Fotos markieren, anderen Pin setzen, erneut zuweisen. Zum Schreiben alle Fotos markieren und „anwenden“.";
    }

    private void GroupDay_Changed(object sender, RoutedEventArgs e)
    {
        _settings.GroupByDay = GroupDayButton.IsChecked == true;
        _settings.Save();
        ApplyGrouping();
    }

    private void ApplyGrouping()
    {
        bool on = GroupDayButton.IsChecked == true;
        var view = CollectionViewSource.GetDefaultView(_photos);
        PhotoList.GroupStyle.Clear();
        if (on) PhotoList.GroupStyle.Add((GroupStyle)FindResource("DayGroupStyle"));
        view.GroupDescriptions.Clear();
        view.SortDescriptions.Clear();
        if (on)
        {
            view.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(PhotoItem.DateTaken), System.ComponentModel.ListSortDirection.Ascending));
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(PhotoItem.DayKey)));
        }
    }

    // Nach Datumsänderungen: Gruppen neu bilden.
    private void RefreshGrouping()
    {
        if (GroupDayButton.IsChecked == true) CollectionViewSource.GetDefaultView(_photos).Refresh();
    }

    private void GroupSelect_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is CollectionViewGroup g)
        {
            var items = g.Items.OfType<PhotoItem>().ToList();
            bool check = items.Any(p => !p.IsChecked);
            foreach (var p in items) p.IsChecked = check;
            UpdateExample();
        }
    }

    private void ShiftDate_Click(object sender, RoutedEventArgs e)
    {
        var targets = Visible.Where(p => p.IsChecked).ToList();
        if (targets.Count == 0) { StatusText.Text = "Bitte zuerst Fotos markieren, deren Datum verschoben werden soll."; return; }
        var dlg = new ShiftDateWindow(this, targets.Count);
        if (dlg.ShowDialog() != true || dlg.Delta == TimeSpan.Zero) return;
        foreach (var p in targets) { p.DateTaken = p.DateTaken + dlg.Delta; p.DateEdited = true; }
        if (PhotoList.SelectedItem is PhotoItem sel) ShowDate(sel.DateTaken);
        RefreshGrouping();
        UpdateExample();
        StatusText.Text = $"Datum von {targets.Count} markierten Fotos um {(dlg.Delta < TimeSpan.Zero ? "-" : "+")}{dlg.Delta.Duration():d\\.hh\\:mm} (Tage.Std:Min) verschoben.";
    }

    private void NoGpsOnly_Click(object sender, RoutedEventArgs e)
    {
        _noGpsOnly = NoGpsOnlyBox.IsChecked == true;
        CollectionViewSource.GetDefaultView(_photos).Refresh();
        UpdateCount();
        UpdateExample();
    }

    private IEnumerable<PhotoItem> Visible => _photos.Where(IsVisible);

    // ---------- Videoformate ----------

    private static readonly (string Label, string[] Exts)[] VideoGroups =
    {
        ("MP4 / M4V", new[] { ".mp4", ".m4v" }), ("MOV (QuickTime, iPhone)", new[] { ".mov" }), ("AVI", new[] { ".avi" }),
        ("MKV", new[] { ".mkv" }), ("WMV", new[] { ".wmv" }), ("MTS / M2TS (AVCHD)", new[] { ".mts", ".m2ts" }),
        ("3GP", new[] { ".3gp" }), ("MPG", new[] { ".mpg" }), ("WebM", new[] { ".webm" })
    };

    private HashSet<string>? _videoExts;
    private HashSet<string> VideoExts => _videoExts ??= new HashSet<string>(
        _settings.VideoFormats ?? VideoGroups.SelectMany(g => g.Exts), StringComparer.OrdinalIgnoreCase);

    private bool VideoExtEnabled(string path) => VideoExts.Contains(Path.GetExtension(path)) || RawFormats.Custom.Contains(Path.GetExtension(path));

    private void VideoFormats_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = VideoFormatsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (label, exts) in VideoGroups)
        {
            var ex = exts;
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = ex.All(VideoExts.Contains), StaysOpenOnClick = true };
            item.Click += (_, _) =>
            {
                foreach (var x in ex) { if (item.IsChecked) VideoExts.Add(x); else VideoExts.Remove(x); }
                _settings.VideoFormats = VideoExts.ToList();
                if (VideoExts.Count > 0) _enabledFormats.Add("Video");
                SyncFormatBoxes();
                FormatsChanged();
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        string custom = RawFormats.Custom.Count == 0 ? "" : " (" + string.Join(", ", RawFormats.Custom.OrderBy(x => x)) + ")";
        var cust = new MenuItem { Header = "Eigene Endungen …" + custom };
        cust.Click += (_, _) => EditCustomExtensions();
        menu.Items.Add(cust);
        menu.IsOpen = true;
    }

    private async void EditCustomExtensions()
    {
        var dlg = new InputWindow(this, "Eigene Dateiendungen",
            "Weitere Dateiendungen, die wie Videos behandelt werden (unverändert kopiert und sortiert, Standort in .xmp). Mehrere mit Komma trennen, z. B. .ts, .flv, .vob:",
            string.Join(", ", RawFormats.Custom.OrderBy(x => x)), "Übernehmen");
        if (dlg.ShowDialog() != true) return;
        var list = new List<string>();
        var rejected = new List<string>();
        foreach (var raw in dlg.Value.Split(',', ';', ' ', '\t'))
        {
            string t = raw.Trim().TrimStart('*').ToLowerInvariant();
            if (t.Length == 0) continue;
            if (!t.StartsWith('.')) t = "." + t;
            if (t.Length < 2 || t.Length > 8 || !t.Skip(1).All(char.IsLetterOrDigit)) { rejected.Add(raw.Trim()); continue; }
            string? g = ImageFormats.GroupOf("x" + t);
            if (g != null && g != "Video") { rejected.Add(t + " (ist schon " + g + ")"); continue; }
            if (RawFormats.VideoExtensions.Contains(t)) continue; // schon als Standardformat vorhanden
            if (!list.Contains(t)) list.Add(t);
        }
        RawFormats.Custom = new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
        _settings.CustomExtensions = list;
        if (list.Count > 0) _enabledFormats.Add("Video");
        _settings.Save();
        SyncFormatBoxes();
        FormatsChanged();
        StatusText.Text = (list.Count == 0 ? "Keine eigenen Endungen." : "Eigene Endungen: " + string.Join(", ", list) + ".")
            + (rejected.Count > 0 ? " Nicht übernommen: " + string.Join(", ", rejected) + "." : "");
        if (!string.IsNullOrEmpty(_loadedSource) && Directory.Exists(_loadedSource)) await LoadPhotosAsync(_loadedSource);
    }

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

    private static readonly (string Key, string Label)[] PhotoGroups =
    {
        ("JPG", "JPG"), ("TIFF", "TIFF"), ("PNG", "PNG"), ("RAW/HEIC", "HEIC / RAW (DNG, CR2, NEF, ARW …)")
    };

    private void FmtPhotos_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingFmt) return;
        bool on = FmtPhotos.IsChecked == true;
        foreach (var g in PhotoGroups) { if (on) _enabledFormats.Add(g.Key); else _enabledFormats.Remove(g.Key); }
        SyncFormatBoxes();
        FormatsChanged();
    }

    private void PhotoFormats_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = PhotoFormatsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (key, label) in PhotoGroups)
        {
            var k = key;
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = _enabledFormats.Contains(k), StaysOpenOnClick = true };
            item.Click += (_, _) =>
            {
                if (item.IsChecked) _enabledFormats.Add(k); else _enabledFormats.Remove(k);
                SyncFormatBoxes();
                FormatsChanged();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void Fmt_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingFmt) return;
        _enabledFormats = new HashSet<string>();
        if (FmtJpg.IsChecked == true) _enabledFormats.Add("JPG");
        if (FmtTiff.IsChecked == true) _enabledFormats.Add("TIFF");
        if (FmtPng.IsChecked == true) _enabledFormats.Add("PNG");
        if (FmtRaw.IsChecked == true) _enabledFormats.Add("RAW/HEIC");
        if (FmtVideo.IsChecked == true) _enabledFormats.Add("Video");
        SyncFormatBoxes();
        FormatsChanged();
    }

    // ---------- Ordner und Fotos ----------

    private void BrowseSource_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var folder = new MenuItem { Header = "Ordner wählen … (mit allen Unterordnern)" };
        folder.Click += async (_, _) => await BrowseSourceFolderAsync();
        var photo = new MenuItem { Header = "Über ein Foto wählen … (mit Vorschau)" };
        photo.Click += async (_, _) => await BrowseSourcePhotoAsync();
        menu.Items.Add(folder);
        menu.Items.Add(photo);
        menu.IsOpen = true;
    }

    // Ordner-Dialog: Man navigiert in den gewünschten Ordner; Unterordner werden (falls angehakt) mit eingelesen.
    private async Task BrowseSourceFolderAsync()
    {
        var (oc, path) = await Picker.PickAsync(this, true, "Quellordner wählen", NormalizePath(SourceBox.Text));
        if (oc == Picker.Outcome.Failed) { StatusText.Text = "Der Auswahldialog wurde unerwartet beendet (meist eine Erweiterung des Windows-Kontextmenüs, z. B. bei Netzlaufwerken). Die App läuft weiter – den Pfad kannst du auch direkt ins Feld eintragen."; return; }
        if (oc != Picker.Outcome.Chosen) return;
        SourceBox.Text = path;
        await TryLoadSourceAsync();
    }

    // Foto-Dialog: Er zeigt die Bilder (Ansicht: Große Symbole = Vorschau), übernommen wird der Ordner des gewählten Fotos.
    private async Task BrowseSourcePhotoAsync()
    {
        const string filter = "Fotos und Videos|*.mp4;*.mov;*.m4v;*.avi;*.mkv;*.wmv;*.mts;*.m2ts;*.3gp;*.mpg;*.webm;*.jpg;*.jpeg;*.tif;*.tiff;*.png;*.heic;*.heif;*.hif;*.dng;*.cr2;*.cr3;*.nef;*.nrw;*.arw;*.orf;*.rw2;*.raf;*.pef;*.srw|Alle Dateien (*.*)|*.*";
        var (oc, path) = await Picker.PickAsync(this, false, "Ein Foto im Quellordner wählen – der Ordner wird übernommen", NormalizePath(SourceBox.Text), filter);
        if (oc == Picker.Outcome.Failed) { StatusText.Text = "Der Auswahldialog wurde unerwartet beendet (meist eine Erweiterung des Windows-Kontextmenüs, z. B. bei Netzlaufwerken). Die App läuft weiter – den Pfad kannst du auch direkt ins Feld eintragen."; return; }
        if (oc != Picker.Outcome.Chosen) return;
        SourceBox.Text = Path.GetDirectoryName(path) ?? "";
        await TryLoadSourceAsync();
    }

    private bool _subInit;

    private async void Subfolder_Changed(object sender, RoutedEventArgs e)
    {
        if (_subInit) return;
        _settings.IncludeSubfolders = SubfolderBox.IsChecked == true;
        _settings.Save();
        if (!string.IsNullOrEmpty(_loadedSource) && Directory.Exists(_loadedSource)) await LoadPhotosAsync(_loadedSource);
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
        StatusText.Text = "Ordner wird geprüft …";
        if (!await DirExistsAsync(p))
        {
            StatusText.Text = "Ordner nicht gefunden oder nicht erreichbar (Netzlaufwerk/NAS verbunden?): " + p;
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
        // Kein Dateizugriff hier (Netzlaufwerke): ein Pfad mit Bildendung gilt als Datei.
        if (s.Length > 0 && ImageFormats.IsSupported(s)) s = Path.GetDirectoryName(s) ?? s;
        return s;
    }

    private async void BrowseTarget_Click(object sender, RoutedEventArgs e)
    {
        var (oc, path) = await Picker.PickAsync(this, true, "Zielordner wählen", NormalizePath(TargetBox.Text));
        if (oc == Picker.Outcome.Failed) { StatusText.Text = "Der Auswahldialog wurde unerwartet beendet (meist eine Erweiterung des Windows-Kontextmenüs, z. B. bei Netzlaufwerken). Die App läuft weiter – den Pfad kannst du auch direkt ins Feld eintragen."; return; }
        if (oc == Picker.Outcome.Chosen) TargetBox.Text = path;
    }

    private int _loadGen;

    private async Task LoadPhotosAsync(string folder)
    {
        int gen = ++_loadGen;   // ein neuerer Ladevorgang macht einen laufenden ungültig
        _photos.Clear();
        StatusText.Text = "Fotos werden gelesen …";

        bool subs = SubfolderBox.IsChecked == true;
        string root = folder.TrimEnd('\\', '/');
        // Der Zielordner (Standard: Quellordner\Getaggt) gehört nicht zur Quelle, sonst würden fertige Kopien mit aufgelistet.
        string skip = "";
        if (OverwriteBox.IsChecked != true)
        {
            string t = NormalizePath(TargetBox.Text).TrimEnd('\\', '/');
            if (t.Length > 0 && t.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) skip = t;
        }
        // Größe und Änderungszeit kommen schon aus der Ordnerliste (ein Netzwerkaufruf für viele Dateien).
        var infos = await Task.Run(() =>
            new DirectoryInfo(folder)
                .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = subs, IgnoreInaccessible = true })
                .Where(f => ImageFormats.IsSupported(f.FullName))
                .Where(f => skip.Length == 0 || !f.FullName.StartsWith(skip + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                .Select(f => (Path: f.FullName, Len: f.Length, T: f.LastWriteTimeUtc.Ticks))
                .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
                .ToList());
        var files = infos.Select(x => x.Path).ToList();
        var cache = _settings.UseCache ? new PhotoCacheSession(root, subs) : null;

        Progress.Maximum = Math.Max(1, files.Count);
        Progress.Value = 0;

        DateTime? lastDate = _settings.LastDate;
        int doneCount = 0;
        bool loadDone = false;
        var loaded = await Task.Run(() =>
        {
            var arr = new PhotoItem?[files.Count];
            // Wenige parallele Zugriffe: auf einem NAS überlappen sich die Wartezeiten, ohne es zu überlasten.
            Parallel.For(0, files.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            {
                var f = files[i];
                try
                {
                DateTime date; bool hasGps, hasExifDate; double? pLat = null, pLon = null; BitmapSource? thumb;
                long xt = cache != null ? PhotoCache.XmpTicks(f) : 0;
                if (cache != null && cache.TryGet(f, infos[i].Len, infos[i].T, xt, out var ce, out thumb))
                {
                    date = new DateTime(ce.D); hasGps = ce.HG; hasExifDate = ce.HE;
                    if (hasGps) { pLat = ce.La; pLon = ce.Lo; }
                }
                else
                {
                    (date, hasGps, hasExifDate) = ExifHelper.Read(f);
                    if (hasGps && ExifHelper.TryGetCoords(f, out double la, out double lo)) { pLat = la; pLon = lo; }
                    thumb = LoadThumb(f);
                    cache?.Put(new CacheEntry { P = f, S = infos[i].Len, T = infos[i].T, X = xt, D = date.Ticks, HG = hasGps, HE = hasExifDate, La = pLat ?? 0, Lo = pLon ?? 0 }, thumb);
                }
                // Ohne Aufnahmedatum im Foto: zuletzt benutztes Datum, sonst Dateidatum.
                DateTime taken = hasExifDate ? date : (lastDate ?? date);
                arr[i] = new PhotoItem
                {
                    Lat = pLat,
                    Lon = pLon,
                    Path = f,
                    RelFolder = (Path.GetDirectoryName(f) ?? "").Length > root.Length ? Path.GetDirectoryName(f)![root.Length..].TrimStart('\\', '/') : "",
                    DateTaken = taken,
                    HasExifDate = hasExifDate,
                    HasGps = hasGps,
                    Thumb = thumb,
                    Status = hasGps ? "GPS vorhanden" : "kein GPS",
                    StatusBrush = hasGps ? Brushes.SeaGreen : Brushes.Gray
                };
                }
                catch { /* nicht lesbares Foto überspringen */ }
                int n = Interlocked.Increment(ref doneCount);
                if (n % 5 == 0 || n == files.Count)
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (gen != _loadGen || loadDone) return;
                        Progress.Value = n;
                        StatusText.Text = $"Fotos werden gelesen … {n} / {files.Count}";
                    });
            });
            return arr.Where(x => x != null).Select(x => x!).ToList();
        });

        loadDone = true;   // spätere Fortschrittsmeldungen dieses Laufs verwerfen
        if (gen != _loadGen) return;
        foreach (var p in loaded) _photos.Add(p);
        if (cache != null) _ = Task.Run(cache.Save);
        if (_photos.Count > 0) PhotoList.SelectedIndex = 0;
        Progress.Value = 0;
        UpdateCount();
        StatusText.Text = _photos.Count == 0
            ? (subs ? "Im Ordner und seinen Unterordnern wurden keine Fotos oder Videos gefunden." : "Im Ordner wurden keine Fotos oder Videos gefunden.")
            : "Fotos markieren und einen Punkt auf der Karte setzen.";
        UpdateExample();
        RefreshSourcePins();
    }

    // Taggt zuerst eine lokale Arbeitskopie (schnell, auch wenn Quelle/Ziel ein NAS ist) und kopiert sie dann ans Ziel.
    private static void TagViaLocalTemp(string source, string dest, PlanItem item, PlaceText? place, bool overwriteDest)
    {
        if (ImageFormats.GroupOf(source) == "Video")
        {
            // Videos sind groß und bleiben unverändert: direkt ans Ziel kopieren, Standort in die .xmp daneben schreiben.
            File.Copy(source, dest, overwriteDest);
            if (File.Exists(XmpSidecar.PathFor(source)) && !string.Equals(XmpSidecar.PathFor(source), XmpSidecar.PathFor(dest), StringComparison.OrdinalIgnoreCase))
                File.Copy(XmpSidecar.PathFor(source), XmpSidecar.PathFor(dest), true);
            ExifHelper.WriteGps(dest, item.Lat, item.Lon, item.WritesDate ? item.Date : null, place);
            return;
        }
        string local = Path.Combine(Path.GetTempPath(), "~geotag_" + Guid.NewGuid().ToString("N") + Path.GetExtension(dest));
        try
        {
            File.Copy(source, local);
            bool side = ImageFormats.IsSidecar(source);
            if (side && File.Exists(XmpSidecar.PathFor(source))) File.Copy(XmpSidecar.PathFor(source), XmpSidecar.PathFor(local));
            ExifHelper.WriteGps(local, item.Lat, item.Lon, item.WritesDate ? item.Date : null, place);
            File.Copy(local, dest, overwriteDest);
            if (side) File.Copy(XmpSidecar.PathFor(local), XmpSidecar.PathFor(dest), true);
        }
        finally
        {
            try { if (File.Exists(local)) File.Delete(local); } catch { /* egal */ }
            XmpSidecar.DeleteFor(local);
        }
    }

    // Existenzprüfung mit Zeitlimit: bei getrennten Netzlaufwerken/NAS blockiert Directory.Exists sonst die Oberfläche.
    private static async Task<bool> DirExistsAsync(string path, int timeoutMs = 10000)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var check = Task.Run(() => { try { return Directory.Exists(path); } catch { return false; } });
        var done = await Task.WhenAny(check, Task.Delay(timeoutMs));
        return done == check && check.Result;
    }

    private static BitmapSource? LoadThumb(string path) => LoadImage(path, 224);

    // Lädt ein Foto verkleinert und dreht es nach der EXIF-Ausrichtung (Handyfotos).
    private static BitmapSource? LoadImage(string path, int decodeWidth)
    {
        if (ImageFormats.IsSidecar(path)) return RawFormats.LoadPreview(path, decodeWidth);
        try
        {
            // Datei nur kurz und ohne Sperre öffnen, damit sie danach umbenannt oder ersetzt werden kann.
            const FileShare share = FileShare.ReadWrite | FileShare.Delete;
            ushort orientation = 1;
            try
            {
                using var ofs = new FileStream(path, FileMode.Open, FileAccess.Read, share);
                var frame = BitmapFrame.Create(ofs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnLoad);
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
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, share))
            {
                bmp.BeginInit();
                bmp.StreamSource = fs;
                bmp.DecodePixelWidth = decodeWidth;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
            }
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

    // Durch eine Mehrfachauswahl automatisch gesetzte Haken (werden mit der Auswahl wieder entfernt, von Hand gesetzte bleiben).
    private readonly HashSet<PhotoItem> _autoChecked = new();

    private bool _syncingChecks;

    private void SyncChecksWithSelection(SelectionChangedEventArgs e)
    {
        _syncingChecks = true;
        try { SyncChecksCore(e); } finally { _syncingChecks = false; }
        UpdateSummaryAndSteps();
    }

    private void SyncChecksCore(SelectionChangedEventArgs e)
    {
        foreach (var r in e.RemovedItems.OfType<PhotoItem>())
            if (_autoChecked.Remove(r)) r.IsChecked = false;
        if (PhotoList.SelectedItems.Count > 1)
        {
            foreach (var p in PhotoList.SelectedItems.OfType<PhotoItem>())
                if (!p.IsChecked) { p.IsChecked = true; _autoChecked.Add(p); }
        }
        else
        {
            foreach (var p in _autoChecked.ToList()) p.IsChecked = false;
            _autoChecked.Clear();
        }
    }

    private void PhotoList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SyncChecksWithSelection(e);
        // Bei Mehrfachauswahl zeigt die Vorschau das zuletzt angeklickte Foto.
        var photo = (e.AddedItems.Count > 0 ? e.AddedItems[e.AddedItems.Count - 1] : PhotoList.SelectedItem) as PhotoItem;
        if (photo == null || !PhotoList.SelectedItems.Contains(photo))
            photo = PhotoList.SelectedItems.Count > 0 ? PhotoList.SelectedItems[0] as PhotoItem : null;
        if (photo == null)
        {
            PreviewImage.Source = null;
            PreviewHint.Visibility = Visibility.Visible;
            ShowDate(_settings.LastDate ?? DateTime.Now);
            return;
        }
        var img = LoadImage(photo.Path, 800);
        ResetZoom();
        _previewPhoto = photo;
        _previewHiRes = false;
        PreviewImage.Source = img;
        PreviewHint.Visibility = img == null ? Visibility.Visible : Visibility.Collapsed;
        ShowDate(photo.DateTaken);
        _ = ShowPhotoPinAsync(photo);
    }

    // Hat das gewählte Foto GPS-Daten, wird der Pin an dieser Stelle auf der Karte gesetzt.
    private async Task ShowPhotoPinAsync(PhotoItem photo)
    {
        if (photo.EffectiveCoords is not (double lat, double lon)) return;
        try
        {
            await _mapReadyTcs.Task;
            if (!PhotoList.SelectedItems.Contains(photo)) return;
            string la = lat.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            string lo = lon.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            await Map.CoreWebView2.ExecuteScriptAsync($"setMarker({la}, {lo})");
        }
        catch
        {
            // Karte nicht verfügbar: Foto bleibt trotzdem auswählbar.
        }
    }

    // ---------- Zoom in der Vorschau ----------

    private readonly ScaleTransform _zoomScale = new(1, 1);
    private readonly TranslateTransform _zoomMove = new();
    private bool _panning;
    private Point _panStart;
    private double _panX, _panY;
    private PhotoItem? _previewPhoto;
    private bool _previewHiRes;

    private void InitPreviewZoom()
    {
        var g = new TransformGroup();
        g.Children.Add(_zoomScale);
        g.Children.Add(_zoomMove);
        PreviewImage.RenderTransform = g;
        PreviewImage.RenderTransformOrigin = new Point(0, 0);
    }

    private void ResetZoom()
    {
        _zoomScale.ScaleX = _zoomScale.ScaleY = 1;
        _zoomMove.X = _zoomMove.Y = 0;
        PreviewBox.Cursor = Cursors.Arrow;
    }

    // Verschiebung so begrenzen, dass das Bild den Rahmen immer ausfüllt.
    private void ClampZoom()
    {
        double w = PreviewImage.ActualWidth, h = PreviewImage.ActualHeight, s = _zoomScale.ScaleX;
        _zoomMove.X = Math.Clamp(_zoomMove.X, w - w * s, 0);
        _zoomMove.Y = Math.Clamp(_zoomMove.Y, h - h * s, 0);
    }

    private void PreviewBox_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (PreviewImage.Source == null) return;
        double s1 = _zoomScale.ScaleX;
        double s2 = Math.Clamp(s1 * (e.Delta > 0 ? 1.25 : 1 / 1.25), 1, 12);
        if (Math.Abs(s2 - s1) < 0.0001) return;

        // Zoom um die Mausposition
        var p = e.GetPosition(PreviewImage);
        var pos = new Point(p.X * s1 + _zoomMove.X, p.Y * s1 + _zoomMove.Y);
        _zoomScale.ScaleX = _zoomScale.ScaleY = s2;
        _zoomMove.X = pos.X - p.X * s2;
        _zoomMove.Y = pos.Y - p.Y * s2;
        ClampZoom();

        PreviewBox.Cursor = s2 > 1.001 ? Cursors.Hand : Cursors.Arrow;
        if (s2 > 1.3 && !_previewHiRes) _ = LoadHiResPreviewAsync();
        e.Handled = true;
    }

    // Beim Hineinzoomen das Foto in höherer Auflösung nachladen, damit es scharf bleibt.
    private async Task LoadHiResPreviewAsync()
    {
        var photo = _previewPhoto;
        if (photo == null) return;
        _previewHiRes = true;
        var img = await Task.Run(() => LoadImage(photo.Path, 3200));
        if (img != null && ReferenceEquals(photo, _previewPhoto)) PreviewImage.Source = img;
    }

    private void PreviewBox_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { ResetZoom(); return; }
        if (_zoomScale.ScaleX <= 1.001) return;
        _panning = true;
        _panStart = e.GetPosition(PreviewBox);
        _panX = _zoomMove.X;
        _panY = _zoomMove.Y;
        PreviewBox.CaptureMouse();
    }

    private void PreviewBox_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_panning) return;
        var p = e.GetPosition(PreviewBox);
        _zoomMove.X = _panX + (p.X - _panStart.X);
        _zoomMove.Y = _panY + (p.Y - _panStart.Y);
        ClampZoom();
    }

    private void PreviewBox_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _panning = false;
        PreviewBox.ReleaseMouseCapture();
    }

    // ---------- Mehrfachauswahl, Drag & Drop ----------

    // ---------- Foto auf die Karte ziehen: setzt den Pin ----------

    private Point _dragStart;
    // Doppelklick auf ein Foto: großes Ansichtsfenster (90 % des Bildschirms) mit Zoom und Verschieben, Esc schließt.
    private void PhotoList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject d || IsInside<System.Windows.Controls.Primitives.ButtonBase>(d)
            || IsInside<System.Windows.Controls.Primitives.ScrollBar>(d) || !IsInside<ListBoxItem>(d)) return;
        if (PhotoList.SelectedItem is not PhotoItem photo) return;
        if (ImageFormats.GroupOf(photo.Path) == "Video")
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(photo.Path) { UseShellExecute = true }); }
            catch (Exception ex) { StatusText.Text = "Video konnte nicht geöffnet werden: " + ex.Message; }
            return;
        }
        var img = LoadImage(photo.Path, 3000) ?? photo.Thumb;
        if (img == null) return;
        var list = Visible.ToList();
        int idx = Math.Max(0, list.IndexOf(photo));
        new ImageViewer(this, photo.Name, img, i =>
        {
            var ph = list[i];
            return (ph.Name, LoadImage(ph.Path, 3000) ?? ph.Thumb);
        }, list.Count, idx).Show();
    }

    private bool _dragCandidate;

    private void PhotoList_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // Nur Ziehen vom Foto selbst, nicht vom Haken oder der Bildlaufleiste
        _dragCandidate = e.OriginalSource is DependencyObject d
            && !IsInside<System.Windows.Controls.Primitives.ButtonBase>(d)
            && !IsInside<System.Windows.Controls.Primitives.ScrollBar>(d)
            && IsInside<ListBoxItem>(d);
        _dragStart = e.GetPosition(null);
    }

    private static bool IsInside<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T) return true;
            d = d is Visual || d is System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private void PhotoList_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragCandidate || e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _dragCandidate = false;
        // Die Karte (WebView2) nimmt den Drop selbst entgegen; die Marke im Text erkennt dort das Skript.
        DragDrop.DoDragDrop(PhotoList, new DataObject(DataFormats.Text, "FotoGeotaggerPhoto"), DragDropEffects.Copy);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    // Ordner oder Fotos aus dem Explorer in die App ziehen: Der Ordner wird als Quelle geladen,
    // gezogene Fotos werden markiert.
    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;
        string first = paths[0];
        // Endung statt Dateizugriff entscheidet (Netzlaufwerke): Bilddatei → ihr Ordner, sonst der Pfad selbst.
        string folder = ImageFormats.IsSupported(first) ? (Path.GetDirectoryName(first) ?? "") : first;
        if (folder.Length == 0) return;

        var droppedNames = paths.Where(ImageFormats.IsSupported)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);


        SourceBox.Text = folder;
        _loadedSource = "";
        await TryLoadSourceAsync();

        if (droppedNames.Count > 0)
        {
            foreach (var p in _photos) p.IsChecked = droppedNames.Contains(p.Path);
            UpdateExample();
            StatusText.Text = $"{droppedNames.Count} {(droppedNames.Count == 1 ? "Foto" : "Fotos")} per Drag & Drop markiert.";
        }
    }

    private void PhotoList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete) { e.Handled = true; TrashPhotos(); return; }
        if (e.Key != Key.Space) return;
        var sel = PhotoList.SelectedItems.OfType<PhotoItem>().ToList();
        if (sel.Count == 0) return;
        bool check = sel.Any(p => !p.IsChecked);
        foreach (var p in sel) p.IsChecked = check;
        UpdateExample();
        e.Handled = true;
    }

    private void SetChecked(IEnumerable<PhotoItem> items, bool value)
    {
        foreach (var p in items.ToList()) p.IsChecked = value;
        UpdateExample();
    }

    private void MarkSelected_Click(object sender, RoutedEventArgs e) =>
        SetChecked(PhotoList.SelectedItems.OfType<PhotoItem>(), true);

    private void UnmarkSelected_Click(object sender, RoutedEventArgs e) =>
        SetChecked(PhotoList.SelectedItems.OfType<PhotoItem>(), false);

    private void SelectNoGps_Click(object sender, RoutedEventArgs e)
    {
        var vis = Visible.ToList();
        foreach (var p in vis) p.IsChecked = !p.HasGps;
        UpdateExample();
        StatusText.Text = $"{vis.Count(p => !p.HasGps)} Fotos ohne GPS markiert.";
    }

    private void SelectWithGps_Click(object sender, RoutedEventArgs e)
    {
        var vis = Visible.ToList();
        foreach (var p in vis) p.IsChecked = p.HasGps;
        UpdateExample();
        StatusText.Text = $"{vis.Count(p => p.HasGps)} Fotos mit GPS markiert.";
    }

    private static void ResetStatus(PhotoItem p)
    {
        p.Done = false;
        p.Status = p.HasGps ? "GPS vorhanden" : "kein GPS";
        p.StatusBrush = p.HasGps ? Brushes.SeaGreen : Brushes.Gray;
    }

    private void RefreshFilter()
    {
        if (!_noGpsOnly) return;
        CollectionViewSource.GetDefaultView(_photos).Refresh();
        UpdateCount();
        UpdateExample();
    }

    // ---------- Ort zuordnen: von einem Foto übertragen, nach Aufnahmezeit ----------

    private void ClearAssigned_Click(object sender, RoutedEventArgs e)
    {
        var sel = PhotoList.SelectedItems.OfType<PhotoItem>().Where(p => p.HasAssigned).ToList();
        foreach (var p in sel)
        {
            p.AssignedLat = p.AssignedLon = null;
            p.AssignedState = p.AssignedPlace = p.AssignedCountry = null;
            ResetStatus(p);
        }
        RefreshSourcePins();
        StatusText.Text = sel.Count == 0 ? "Bei den ausgewählten Fotos ist kein Ort zugeordnet."
                                         : $"Zugeordneter Ort bei {sel.Count} Fotos entfernt.";
    }

    // Ort des gewählten Fotos (mit GPS) auf alle markierten Fotos übertragen.
    private async void TransferLocation_Click(object sender, RoutedEventArgs e)
    {
        var sel = PhotoList.SelectedItems.OfType<PhotoItem>().ToList();
        if (sel.Count != 1 || sel[0].EffectiveCoords is not (double lat, double lon))
        {
            StatusText.Text = "Wählen Sie genau ein Foto mit GPS-Daten als Quelle des Ortes (anklicken).";
            return;
        }
        var src = sel[0];
        var targets = Visible.Where(p => p.IsChecked && !ReferenceEquals(p, src)).ToList();
        if (targets.Count == 0)
        {
            StatusText.Text = "Markieren Sie zuerst die Fotos, die den Ort von „" + src.Name + "“ bekommen sollen.";
            return;
        }
        await AssignLocationsAsync(targets.Select(t => (t, lat, lon, "Ort von " + src.Name)).ToList());
    }

    // Fotos ohne GPS dem zeitlich nächsten Foto mit GPS zuordnen.
    private async void TimeMatch_Click(object sender, RoutedEventArgs e)
    {
        if (_photos.Count == 0) { StatusText.Text = "Laden Sie zuerst einen Quellordner."; return; }
        var dlg = new TimeMatchWindow(this, Visible.ToList(), _settings.TimeWindowMinutes);
        if (dlg.ShowDialog() != true || dlg.Result.Count == 0) return;
        _settings.TimeWindowMinutes = dlg.WindowMinutes;
        _settings.Save();
        await AssignLocationsAsync(dlg.Result
            .Where(r => r.Reference.EffectiveCoords.HasValue)
            .Select(r => (r.Photo, r.Reference.EffectiveCoords!.Value.Lat, r.Reference.EffectiveCoords!.Value.Lon,
                          $"nach Zeit von {r.Reference.Name}, {r.Delta}"))
            .ToList());
    }

    // Fotos ohne GPS anhand einer GPX-Datei einem Ort zuordnen.
    private async void GpxMatch_Click(object sender, RoutedEventArgs e)
    {
        if (_photos.Count == 0) { StatusText.Text = "Laden Sie zuerst einen Quellordner."; return; }
        var dlg = new GpxMatchWindow(this, Visible.ToList(), _settings.GpxGapMinutes);
        if (dlg.ShowDialog() != true || dlg.Result.Count == 0) return;
        _settings.GpxGapMinutes = dlg.GapMinutes;
        _settings.Save();
        await AssignLocationsAsync(dlg.Result
            .Select(r => (r.Photo, r.Lat, r.Lon, $"aus GPX-Track, Abstand {r.GapText}"))
            .ToList());
    }

    // Weist Fotos einen Ort zu, markiert sie und ermittelt Bundesland und Ort (höchstens 1 Anfrage pro Sekunde).
    private async Task AssignLocationsAsync(List<(PhotoItem Photo, double Lat, double Lon, string Note)> items)
    {
        foreach (var it in items)
        {
            it.Photo.AssignedLat = it.Lat;
            it.Photo.AssignedLon = it.Lon;
            it.Photo.AssignedState = null;
            it.Photo.AssignedPlace = null;
            it.Photo.AssignedCountry = null;
            it.Photo.IsChecked = true;
            it.Photo.Status = "Ort zugeordnet (" + it.Note + ")";
            it.Photo.StatusBrush = Brushes.SteelBlue;
        }
        UpdateExample();
        RefreshSourcePins();

        int done = 0;
        foreach (var it in items)
        {
            StatusText.Text = $"Ortsnamen werden ermittelt … {++done}/{items.Count}";
            var info = await Geocoder.ReverseAsync(it.Lat, it.Lon);
            if (info != null)
            {
                it.Photo.AssignedState = info.State;
                it.Photo.AssignedPlace = info.City;
                it.Photo.AssignedCountry = info.Country;
                it.Photo.Status = $"Ort: {info.City}, {info.State} ({it.Note})";
            }
        }
        StatusText.Text = $"{items.Count} {(items.Count == 1 ? "Foto" : "Fotos")} mit Ort versehen und markiert. " +
                          "Mit „Standort auf Fotos anwenden“ werden sie geschrieben.";
    }

    // ---------- Fotos des Quellordners als grüne Pins ----------

    private async void RefreshSourcePins()
    {
        try
        {
            await _mapReadyTcs.Task;
            var points = _photos
                .Select(p => (Photo: p, C: p.EffectiveCoords))
                .Where(x => x.C.HasValue)
                .GroupBy(x => (Math.Round(x.C!.Value.Lat, 5), Math.Round(x.C!.Value.Lon, 5)))
                .Select(g => new object[] { g.Key.Item1, g.Key.Item2, g.Select(x => x.Photo.Name).ToList(), g.First().Photo.Path })
                .ToList();
            Map.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "source", points }));
        }
        catch
        {
            // Karte nicht verfügbar: Pins fehlen nur in der Anzeige.
        }
    }

    // ---------- Aufnahmedatum bearbeiten ----------

    private bool _updatingDate;

    private DateTime _shownDate;

    private void ShowDate(DateTime value)
    {
        _shownDate = new DateTime(value.Ticks - value.Ticks % TimeSpan.TicksPerSecond);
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
        _settings.DateHistory.RemoveAll(d => d == value);
        _settings.DateHistory.Insert(0, value);
        if (_settings.DateHistory.Count > 10) _settings.DateHistory.RemoveRange(10, _settings.DateHistory.Count - 10);
        _settings.Save();
    }

    // Aufklapp-Liste mit den zuletzt benutzten Aufnahmedaten
    private void DateHistory_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void AddFixed(string header, DateTime value)
        {
            var it = new MenuItem { Header = header };
            it.Click += (_, _) =>
            {
                _updatingDate = true;
                DatePick.SelectedDate = value.Date;
                TimeBox.Text = value.ToString("HH:mm:ss");
                _updatingDate = false;
                ApplyDateToSelected();
            };
            menu.Items.Add(it);
        }
        AddFixed("Unbekanntes Datum 01.01.1900  00:00:00", new DateTime(1900, 1, 1));
        AddFixed("Standarddatum 01.01.2000  00:00:00", new DateTime(2000, 1, 1));
        if (_settings.DateHistory.Count > 0) menu.Items.Add(new Separator());
        foreach (var d in _settings.DateHistory)
        {
            var value = d;
            var item = new MenuItem { Header = value.ToString("dd.MM.yyyy  HH:mm:ss") };
            item.Click += (_, _) =>
            {
                _updatingDate = true;
                DatePick.SelectedDate = value.Date;
                TimeBox.Text = value.ToString("HH:mm:ss");
                _updatingDate = false;
                ApplyDateToSelected(); // gilt für die ausgewählten Fotos
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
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
        // Nur wirklich geänderte Werte übernehmen (sonst würde schon das Verlassen des Feldes
        // bei Mehrfachauswahl alle Fotos auf dasselbe Datum setzen).
        if (value.Value == _shownDate) return;
        _shownDate = value.Value;
        RememberDate(value.Value);
        // Bei Mehrfachauswahl gilt das Datum für alle ausgewählten Fotos.
        var targets = PhotoList.SelectedItems.OfType<PhotoItem>().ToList();
        foreach (var photo in targets)
        {
            photo.DateTaken = value.Value;
            photo.DateEdited = true;
        }
        if (targets.Count > 0) { RefreshGrouping(); UpdateExample(); }
    }

    private void DatePick_Changed(object sender, SelectionChangedEventArgs e) => ApplyDateToSelected();

    private void TimeBox_LostFocus(object sender, RoutedEventArgs e) => ApplyDateToSelected();

    private void TimeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ApplyDateToSelected();
    }

    // Direktwahl „Datum unbekannt“: 01.01.1900 für die markierten Fotos, ohne Markierung für das gewählte Foto.
    private void DateUnknown_Click(object sender, RoutedEventArgs e)
    {
        var value = new DateTime(1900, 1, 1);
        var targets = Visible.Where(p => p.IsChecked).ToList();
        if (targets.Count == 0 && PhotoList.SelectedItem is PhotoItem sel) targets.Add(sel);
        if (targets.Count == 0) { StatusText.Text = "Markieren oder wählen Sie zuerst die Fotos, deren Datum unbekannt sein soll."; return; }
        foreach (var p in targets) { p.DateTaken = value; p.DateEdited = true; }
        _updatingDate = true;
        DatePick.SelectedDate = value;
        TimeBox.Text = "00:00:00";
        _updatingDate = false;
        RefreshGrouping();
        UpdateExample();
        StatusText.Text = $"Datum auf „unbekannt“ (01.01.1900) gesetzt für {targets.Count} {(targets.Count == 1 ? "Foto" : "Fotos")}.";
    }

    private void DateToChecked_Click(object sender, RoutedEventArgs e)
    {
        var value = ReadDateFields();
        if (value is null) { StatusText.Text = "Uhrzeit bitte als HH:mm:ss eingeben, z. B. 14:30:00."; return; }
        var targets = Visible.Where(p => p.IsChecked).ToList();
        if (targets.Count == 0) { StatusText.Text = "Markieren Sie zuerst die Fotos, die dieses Datum bekommen sollen."; return; }
        foreach (var p in targets) { p.DateTaken = value.Value; p.DateEdited = true; }
        RefreshGrouping();
        RememberDate(value.Value);
        UpdateExample();
        StatusText.Text = $"Datum {value.Value:dd.MM.yyyy HH:mm:ss} für {targets.Count} markierte Fotos gesetzt.";
    }

    private void SelectAll_Click(object sender, MouseButtonEventArgs e)
    {
        foreach (var p in Visible.ToList()) p.IsChecked = true;
        UpdateExample();
    }

    private void SelectNone_Click(object sender, MouseButtonEventArgs e)
    {
        foreach (var p in Visible.ToList()) p.IsChecked = false;
        UpdateExample();
    }

    private void Check_Changed(object sender, RoutedEventArgs e)
    {
        // Ein von Hand umgeschalteter Haken gehört nicht mehr zur automatischen Mehrfachauswahl.
        if (!_syncingChecks && sender is FrameworkElement { DataContext: PhotoItem p }) _autoChecked.Remove(p);
        UpdateExample();
    }

    // ---------- Namensformat ----------

    private void Naming_Changed(object sender, TextChangedEventArgs e) => UpdateExample();

    private void UpdateExample()
    {
        if (ExampleRun == null || PatternBox == null || FolderBox == null || StateBox == null || PlaceBox == null) return;

        var sample = Visible.FirstOrDefault(p => p.IsChecked) ?? Visible.FirstOrDefault();
        DateTime date = sample?.DateTaken ?? DateTime.Now;
        string state = string.IsNullOrWhiteSpace(StateBox.Text) ? "Bayern" : StateBox.Text;
        string place = string.IsNullOrWhiteSpace(PlaceBox.Text) ? "Muenchen" : PlaceBox.Text;

        string orig = sample != null ? Path.GetFileNameWithoutExtension(sample.Path) : "IMG_0001";
        string subs = sample != null ? (Path.GetDirectoryName(sample.RelPath) ?? "") : "";
        string rel = NameFormatter.FormatFolder(FolderBox.Text, date, state, place, orig, subs);
        ExampleRun.Text = " " + (rel.Length > 0 ? rel.Replace(Path.DirectorySeparatorChar, '/') + "/" : "/") + NameFormatter.Format(PatternBox.Text, date, state, place, 0, orig, subs)
            + (sample != null ? Path.GetExtension(sample.Path).ToLowerInvariant() : ".jpg");

        int checkedCount = Visible.Count(p => p.IsChecked);
        string what = checkedCount > 0 ? $"{checkedCount} {(checkedCount == 1 ? "Foto" : "Fotos")}" : "Fotos";
        ApplyButton.Content = OverwriteBox.IsChecked != true ? $"Standort auf {what} anwenden"
            : RenameBox.IsChecked == true ? $"{what} umbenennen und überschreiben"
            : $"{what} direkt taggen (Name bleibt)";
        UpdateSummaryAndSteps();
    }

    // ---------- Anwenden ----------

    private sealed record PlanItem(PhotoItem Photo, string Dest, double Lat, double Lon, string State, string Place,
                                   DateTime Date, bool WritesDate, string Country = "", string? DuplicateOf = null);

    private string _country = "";

    // Legt fest, welches Foto unter welchem Namen mit welchem Ort entsteht. Schreibt noch nichts.
    private async Task<List<PlanItem>> BuildPlanAsync(List<PhotoItem> selected, string target, string pattern, bool overwrite,
                                                      bool rename = true)
    {
        bool keepDate = KeepDateBox.IsChecked == true;
        var plan = new List<PlanItem>();
        var counters = new Dictionary<string, int>();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var photo in selected)
        {
            double lat, lon;
            string state, place, country;
            if (photo.AssignedLat is double al && photo.AssignedLon is double ao)
            {
                // Zugeordneter Ort (von einem Foto oder nach Zeit) hat Vorrang vor dem Pin.
                lat = al; lon = ao;
                if (photo.AssignedState == null)
                {
                    var info = await Geocoder.ReverseAsync(al, ao);
                    photo.AssignedState = info?.State ?? "";
                    photo.AssignedPlace = info?.City ?? "";
                    photo.AssignedCountry = info?.Country ?? "";
                }
                state = photo.AssignedState ?? "";
                place = photo.AssignedPlace ?? "";
                country = photo.AssignedCountry ?? "";
            }
            else
            {
                lat = _lat!.Value; lon = _lon!.Value;
                state = StateBox.Text;
                place = PlaceBox.Text;
                country = _country;
            }

            if (overwrite && !rename)
            {
                // Nur taggen: Originale behalten ihren Namen und Ort im Ordner.
                reserved.Add(photo.Path);
                plan.Add(new PlanItem(photo, photo.Path, lat, lon, state, place, photo.DateTaken,
                                      !keepDate && (photo.DateEdited || !photo.HasExifDate), country));
                continue;
            }

            string ext = Path.GetExtension(photo.Path).ToLowerInvariant();
            string orig = Path.GetFileNameWithoutExtension(photo.Path), subs = Path.GetDirectoryName(photo.RelPath) ?? "";
            string relFolder = overwrite ? "" : NameFormatter.FormatFolder(FolderBox.Text, photo.DateTaken, state, place, orig, subs);
            string key = relFolder + "|" + NameFormatter.Format(pattern, photo.DateTaken, state, place, -1, orig, subs);
            counters.TryGetValue(key, out int n);

            // Bei gleichem Namen (Format ohne XXX) wird ein Zähler angehängt, sonst zählt XXX hoch.
            string dest, prevStem = "";
            int dup = 0;
            do
            {
                string stem = NameFormatter.Format(pattern, photo.DateTaken, state, place, n, orig, subs);
                if (stem.Length == 0) stem = "Foto";
                dup = stem == prevStem ? dup + 1 : 0;
                prevStem = stem;
                // Beim Überschreiben bleibt das Foto in seinem Ordner; der eigene Name zählt nicht als Kollision.
                string folder = overwrite ? Path.GetDirectoryName(photo.Path)! : Path.Combine(target, relFolder);
                dest = Path.Combine(folder, stem + (dup > 0 ? "_" + dup : "") + ext);
                n++;
            } while ((File.Exists(dest) && !(overwrite && string.Equals(dest, photo.Path, StringComparison.OrdinalIgnoreCase)))
                     || reserved.Contains(dest));
            counters[key] = n;
            reserved.Add(dest);

            // Aufnahmedatum nur schreiben, wenn es geändert wurde oder im Foto fehlte.
            plan.Add(new PlanItem(photo, dest, lat, lon, state, place, photo.DateTaken,
                                  !keepDate && (photo.DateEdited || !photo.HasExifDate), country));
        }
        return plan;
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        var selected = Visible.Where(p => p.IsChecked).ToList();
        if (selected.Count == 0) { StatusText.Text = "Markieren Sie zuerst mindestens ein Foto."; return; }
        if (selected.Any(p => !p.HasAssigned) && (_lat is null || _lon is null))
        {
            StatusText.Text = "Setzen Sie zuerst einen Punkt auf der Karte (oder ordnen Sie den Fotos einen Ort zu).";
            return;
        }
        bool overwrite = OverwriteBox.IsChecked == true;
        if (!overwrite && string.IsNullOrWhiteSpace(TargetBox.Text)) { StatusText.Text = "Wählen Sie einen Zielordner."; return; }

        if (!overwrite) TargetBox.Text = NormalizePath(TargetBox.Text);
        string target = overwrite ? "" : TargetBox.Text, pattern = PatternBox.Text;
        foreach (var k in overwrite ? new[] { "Pattern", "State", "Place" } : new[] { "Target", "Pattern", "State", "Place" })
            RememberHistory(k);

        _applyBusy = true; ApplyButton.IsEnabled = false;
        StatusText.Text = "Vorschau wird erstellt …";

        List<PlanItem> plan;
        try
        {
            plan = await BuildPlanAsync(selected, target, pattern, overwrite, RenameBox.IsChecked == true);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Vorschau nicht möglich: " + ex.Message;
            ApplyDone();
            return;
        }

        // Mögliche Duplikate im Zielordner und Archiv suchen (nur bei Kopien)
        int dupCount = 0;
        if (!overwrite)
        {
            StatusText.Text = "Prüfe auf mögliche Duplikate …";
            try
            {
                var index = await DuplicateFinder.IndexAsync(new[] { target, _settings.ArchiveFolder });
                for (int i = 0; i < plan.Count; i++)
                {
                    string? dup = DuplicateFinder.Find(index, plan[i].Photo);
                    if (dup != null) { plan[i] = plan[i] with { DuplicateOf = dup }; dupCount++; }
                }
            }
            catch { /* Prüfung ist Zugabe: bei Fehlern einfach ohne Hinweise weitermachen */ }

            // Exakt gleicher Inhalt innerhalb der Auswahl: nur das erste Foto wird kopiert.
            try
            {
                var snapshot = plan.ToList();
                var exact = await Task.Run(() =>
                {
                    var res = new Dictionary<int, string>();
                    var seen = new Dictionary<string, int>();
                    foreach (var grp in snapshot.Select((p, i) => (p, i)).GroupBy(x => { try { var l = new FileInfo(x.p.Photo.Path).Length; return l > 300L * 1024 * 1024 ? -1L : l; } catch { return -1L; } }).Where(g => g.Key >= 0 && g.Count() > 1))
                        foreach (var (p, i) in grp)
                        {
                            string h;
                            try { using var fs = File.OpenRead(p.Photo.Path); h = grp.Key + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fs)); }
                            catch { continue; }
                            if (seen.TryGetValue(h, out int first)) res[i] = snapshot[first].Photo.Path; else seen[h] = i;
                        }
                    return res;
                });
                foreach (var (i, orig) in exact)
                    if (plan[i].DuplicateOf == null) { plan[i] = plan[i] with { DuplicateOf = orig }; dupCount++; }
            }
            catch { /* Zugabe */ }
        }

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var rows = plan.Select(p => new PlanRow
        {
            Thumb = p.Photo.Thumb,
            Source = p.Photo.RelPath,
            NewName = Path.GetFileName(p.Dest),
            DateText = p.Date.ToString("dd.MM.yyyy HH:mm:ss") + (p.WritesDate ? "  (wird eingetragen)" : ""),
            State = p.State,
            Place = p.Place,
            Coords = p.Lat.ToString("0.00000", inv) + ", " + p.Lon.ToString("0.00000", inv),
            Hint = p.DuplicateOf == null ? "" : "Mögliches Duplikat: " + Path.GetFileName(p.DuplicateOf),
            Lat = p.Lat, Lon = p.Lon, Date = p.Date, FromLat = p.Photo.Lat, FromLon = p.Photo.Lon
        }).ToList();

        var planWin = new PlanWindow(this, rows, target, overwrite, dupCount, Map.CoreWebView2?.Environment);
        if (planWin.ShowDialog() != true)
        {
            StatusText.Text = "Abgebrochen. Es wurde nichts geschrieben.";
            ApplyDone();
            return;
        }
        if (planWin.SkipDuplicates && dupCount > 0)
        {
            plan = plan.Where(p => p.DuplicateOf == null).ToList();
            if (plan.Count == 0)
            {
                StatusText.Text = "Alle gewählten Fotos sind mögliche Duplikate und wurden übersprungen. Es wurde nichts geschrieben.";
                ApplyDone();
                return;
            }
        }

        if (overwrite)
        {
            var sure = MessageBox.Show(this,
                $"{plan.Count} {(plan.Count == 1 ? "Originalfoto wird" : "Originalfotos werden")} {(RenameBox.IsChecked == true ? "umbenannt und " : "")}mit dem neuen Ort " +
                "überschrieben.\n\nDas lässt sich nicht rückgängig machen und es bleibt keine Kopie mit dem alten Zustand.\n\nFortfahren?",
                "Originale überschreiben", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (sure != MessageBoxResult.Yes)
            {
                StatusText.Text = "Abgebrochen. Es wurde nichts geschrieben.";
                ApplyDone();
                return;
            }
        }

        Progress.Maximum = plan.Count;
        Progress.Value = 0;
        int ok = 0, failed = 0;
        var written = new List<LogEntry>();
        bool setFileDate = FileDateBox.IsChecked == true;
        bool writePlaceText = PlaceTextBox.IsChecked == true;
        PlaceText? PlaceFor(PlanItem it) =>
            writePlaceText ? new PlaceText(it.Place, it.State, it.Country) : null;
        void StampFileDate(string path, DateTime date)
        {
            if (!setFileDate) return;
            try
            {
                File.SetCreationTime(path, date);
                File.SetLastWriteTime(path, date);
            }
            catch { /* Dateidatum ist Zugabe, darf das Schreiben nicht scheitern lassen */ }
        }

        try
        {
            if (!overwrite) Directory.CreateDirectory(target);
            foreach (var item in plan)
            {
                var photo = item.Photo;
                StatusText.Text = $"Verarbeite {photo.Name} …";
                try
                {
                    await Task.Run(() =>
                    {
                        if (overwrite && ImageFormats.IsSidecar(photo.Path) && string.Equals(item.Dest, photo.Path, StringComparison.OrdinalIgnoreCase))
                        {
                            // HEIC/RAW/Video bleiben unberührt: nur die Begleitdatei (.xmp) anlegen bzw. ergänzen.
                            ExifHelper.WriteGps(photo.Path, item.Lat, item.Lon, item.WritesDate ? item.Date : null, PlaceFor(item));
                            return;
                        }
                        if (overwrite)
                        {
                            // Erst eine Arbeitskopie taggen, das Original wird erst danach ersetzt. Bei Fehlern bleibt es unberührt.
                            string tmp = Path.Combine(Path.GetDirectoryName(item.Dest)!,
                                "~geotag_" + Guid.NewGuid().ToString("N") + Path.GetExtension(item.Dest));
                            try
                            {
                                TagViaLocalTemp(photo.Path, tmp, item, PlaceFor(item), overwriteDest: false);
                                if (string.Equals(item.Dest, photo.Path, StringComparison.OrdinalIgnoreCase))
                                {
                                    File.Move(tmp, item.Dest, true);
                                    if (ImageFormats.IsSidecar(item.Dest)) XmpSidecar.MoveWith(tmp, item.Dest);
                                }
                                else
                                {
                                    File.Move(tmp, item.Dest);
                                    if (ImageFormats.IsSidecar(item.Dest)) XmpSidecar.MoveWith(tmp, item.Dest);
                                    try
                                    {
                                        File.Delete(photo.Path);
                                        if (ImageFormats.IsSidecar(photo.Path)) XmpSidecar.DeleteFor(photo.Path);
                                    }
                                    catch
                                    {
                                        // Original nicht entfernbar (z. B. gesperrt): keine doppelte Datei hinterlassen.
                                        try { File.Delete(item.Dest); } catch { /* egal */ }
                                        throw;
                                    }
                                }
                            }
                            catch
                            {
                                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* egal */ }
                                XmpSidecar.DeleteFor(tmp);
                                throw;
                            }
                            StampFileDate(item.Dest, item.Date);
                            return;
                        }

                        if (File.Exists(item.Dest)) throw new IOException("Zieldatei existiert bereits.");
                        Directory.CreateDirectory(Path.GetDirectoryName(item.Dest)!);
                        try
                        {
                            TagViaLocalTemp(photo.Path, item.Dest, item, PlaceFor(item), overwriteDest: false);
                        }
                        catch
                        {
                            // Keine halbfertige Kopie zurücklassen.
                            try { File.Delete(item.Dest); } catch { /* egal */ }
                            if (ImageFormats.IsSidecar(item.Dest)) XmpSidecar.DeleteFor(item.Dest);
                            throw;
                        }
                        StampFileDate(item.Dest, item.Date);
                    });

                    photo.Status = "→ " + Path.GetFileName(item.Dest);
                    photo.StatusBrush = Brushes.SeaGreen;
                    photo.Done = true;
                    written.Add(new LogEntry(photo.Path, item.Dest, item.Date, item.Lat, item.Lon, item.State, item.Place));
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
            ApplyDone();
            return;
        }

        if (overwrite)
        {
            if (written.Count > 0) RunLog.RecordOverwrite(written);
            // Namen und Pfade haben sich geändert: Liste neu einlesen.
            if (!string.IsNullOrEmpty(_loadedSource) && Directory.Exists(_loadedSource)) await LoadPhotosAsync(_loadedSource);
            StatusText.Text = failed == 0
                ? $"{ok} Originalfotos getaggt{(RenameBox.IsChecked == true ? " und umbenannt" : "")}."
                : $"{ok} Originalfotos getaggt, {failed} mit Fehler (diese blieben unverändert).";
            ApplyDone();
            return;
        }

        if (written.Count > 0) RunLog.RecordRun(written);
        UpdateUndoButton();
        RefreshFilter();

        StatusText.Text = failed == 0
            ? $"{ok} Fotos getaggt und in {target} gespeichert. Die Originale blieben unverändert."
            : $"{ok} Fotos getaggt, {failed} mit Fehler.";
        ApplyDone();
    }

    // ---------- Ansicht der Fotoliste (wie im Windows-Explorer) ----------

    private static readonly (string Key, string Name)[] ViewModes =
    {
        ("XL", "Extra große Symbole"), ("L", "Große Symbole"), ("M", "Mittelgroße Symbole"), ("S", "Kleine Symbole"),
        ("Liste", "Liste"), ("Details", "Details"), ("Kacheln", "Kacheln"), ("Inhalt", "Inhalt")
    };
    private static readonly string[] SizeModes = { "XL", "L", "M", "S" };

    private string CurrentView
    {
        get
        {
            if (!string.IsNullOrEmpty(_settings.ViewMode) && ViewModes.Any(v => v.Key == _settings.ViewMode)) return _settings.ViewMode;
            // Einstellungen aus älteren Versionen übernehmen
            if (_settings.ListMode) return "Details";
            int t = _settings.TileSize;
            return t >= 200 ? "XL" : t >= 136 ? "L" : t >= 80 ? "M" : "S";
        }
    }

    private void SetView(string key)
    {
        _settings.ViewMode = key;
        _settings.Save();
        ApplyView();
    }

    private void ViewButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ViewButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        string cur = CurrentView;
        for (int i = 0; i < ViewModes.Length; i++)
        {
            var (key, name) = ViewModes[i];
            var item = new MenuItem { Header = name, IsChecked = key == cur };
            string k = key;
            item.Click += (_, _) => SetView(k);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    // Strg + Mausrad über der Fotoliste: durch die Symbolgrößen schalten.
    private void PhotoList_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || e.Delta == 0) return;
        e.Handled = true;
        int idx = Array.IndexOf(SizeModes, CurrentView);
        if (idx < 0) idx = 2;
        idx = Math.Clamp(idx + (e.Delta > 0 ? -1 : 1), 0, SizeModes.Length - 1);
        SetView(SizeModes[idx]);
        if (PhotoList.SelectedItem != null) PhotoList.ScrollIntoView(PhotoList.SelectedItem);
    }

    private void ApplyView()
    {
        string view = CurrentView;
        ViewButton.Content = ViewModes.First(v => v.Key == view).Name + " ▾";

        bool tiles = SizeModes.Contains(view);
        int size = view switch { "XL" => 256, "L" => 160, "M" => 112, "S" => 48, _ => 0 };
        double itemWidth = 0;

        if (tiles) PhotoList.ItemTemplate = BuildTileTemplate(size);
        else
        {
            switch (view)
            {
                case "Liste": PhotoList.ItemTemplate = BuildRowTemplate(26, false, false, false); itemWidth = 230; break;
                case "Kacheln": PhotoList.ItemTemplate = BuildRowTemplate(64, true, false, false); itemWidth = 270; break;
                case "Inhalt": PhotoList.ItemTemplate = BuildRowTemplate(72, true, true, true); break;
                default: PhotoList.ItemTemplate = BuildRowTemplate(36, false, true, false); break; // Details
            }
        }
        bool wrap = tiles || itemWidth > 0;
        PhotoList.ItemsPanel = (ItemsPanelTemplate)FindResource(wrap ? "PanelWrap" : "PanelStack");
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(tiles ? (size >= 96 ? 3 : 2) : 4)));
        style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(tiles ? 1 : 0)));
        if (itemWidth > 0) style.Setters.Add(new Setter(FrameworkElement.WidthProperty, itemWidth));
        PhotoList.ItemContainerStyle = style;
        ScrollViewer.SetHorizontalScrollBarVisibility(PhotoList, ScrollBarVisibility.Disabled);
    }

    // Kleine runde Badges: GPS (grün Pin / orange durchgestrichen) und – nur bei unbekanntem Datum – ein orangener Kalender.
    private FrameworkElementFactory GpsBadges(double glyph, bool vertical = false)
    {
        FrameworkElementFactory Badge(string g, string? brushPath, string? tipPath, string? tip, string? strikePath, string? visPath)
        {
            var b = new FrameworkElementFactory(typeof(Border));
            b.SetValue(Border.CornerRadiusProperty, new CornerRadius(glyph));
            b.SetValue(Border.PaddingProperty, new Thickness(glyph * 0.28));
            b.SetValue(FrameworkElement.MarginProperty, new Thickness(1));
            if (brushPath != null) b.SetBinding(Border.BackgroundProperty, new Binding(brushPath));
            else b.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xD9, 0x8A, 0x00)));
            if (tipPath != null) b.SetBinding(FrameworkElement.ToolTipProperty, new Binding(tipPath));
            else if (tip != null) b.SetValue(FrameworkElement.ToolTipProperty, tip);
            if (visPath != null) b.SetBinding(UIElement.VisibilityProperty, new Binding(visPath));
            var t = new FrameworkElementFactory(typeof(TextBlock));
            t.SetValue(TextBlock.TextProperty, g);
            t.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
            t.SetValue(TextBlock.FontSizeProperty, glyph);
            t.SetValue(TextBlock.ForegroundProperty, Brushes.White);
            if (strikePath != null) t.SetBinding(TextBlock.TextDecorationsProperty, new Binding(strikePath));
            b.AppendChild(t);
            return b;
        }
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, vertical ? Orientation.Vertical : Orientation.Horizontal);
        panel.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        panel.AppendChild(Badge("\uE787", null, null, "Aufnahmedatum unbekannt", null, "DateUnknownVisibility"));
        panel.AppendChild(Badge("\uE707", "GpsBrush", "GpsTip", null, "GpsStrike", null));
        return panel;
    }

    // Kleines Etikett mit dem Ergebnis aus „Aufräumen“ (Duplikat, Screenshot 97 % …)
    private FrameworkElementFactory CleanBadge(double font)
    {
        var b = new FrameworkElementFactory(typeof(Border));
        b.SetValue(Border.CornerRadiusProperty, new CornerRadius(font));
        b.SetValue(Border.PaddingProperty, new Thickness(font * 0.55, 1, font * 0.55, 1));
        b.SetBinding(Border.BackgroundProperty, new Binding("CleanBrush"));
        b.SetBinding(UIElement.VisibilityProperty, new Binding("CleanVis"));
        b.SetBinding(FrameworkElement.ToolTipProperty, new Binding("CleanReason"));
        b.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var t = new FrameworkElementFactory(typeof(TextBlock));
        t.SetBinding(TextBlock.TextProperty, new Binding("CleanTag"));
        t.SetValue(TextBlock.FontSizeProperty, font);
        t.SetValue(TextBlock.ForegroundProperty, Brushes.White);
        b.AppendChild(t);
        return b;
    }

    private FrameworkElementFactory CheckFactory(int size)
    {
        var cb = new FrameworkElementFactory(typeof(CheckBox));
        cb.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding("IsChecked"));
        cb.AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent, new RoutedEventHandler(Check_Changed));
        cb.AddHandler(System.Windows.Controls.Primitives.ToggleButton.UncheckedEvent, new RoutedEventHandler(Check_Changed));
        double scale = size < 56 ? 0.6 : size < 80 ? 0.8 : 1.0;
        if (scale < 1) cb.SetValue(FrameworkElement.LayoutTransformProperty, new ScaleTransform(scale, scale));
        return cb;
    }

    // Kacheln: Vorschaubild mit GPS-Streifen unten und Haken oben links; ab mittlerer Größe mit Dateiname darunter
    private DataTemplate BuildTileTemplate(int size)
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetValue(FrameworkElement.HeightProperty, size * 0.75);
        grid.SetValue(Panel.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE)));

        var img = new FrameworkElementFactory(typeof(Image));
        img.SetBinding(Image.SourceProperty, new Binding("Thumb"));
        img.SetValue(Image.StretchProperty, Stretch.UniformToFill);
        grid.AppendChild(img);

        var bar = new FrameworkElementFactory(typeof(Border));
        bar.SetValue(FrameworkElement.HeightProperty, size >= 64 ? 4.0 : 3.0);
        bar.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Bottom);
        bar.SetBinding(Border.BackgroundProperty, new Binding("StatusBrush"));
        grid.AppendChild(bar);

        var badges = GpsBadges(size >= 160 ? 15 : size >= 96 ? 12 : size >= 56 ? 9 : 7);
        badges.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        badges.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Bottom);
        badges.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 2, 6));
        grid.AppendChild(badges);

        var cleanTag = CleanBadge(size >= 96 ? 11 : 9);
        cleanTag.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        cleanTag.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Bottom);
        cleanTag.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 0, 0, 6));
        grid.AppendChild(cleanTag);

        var cb = CheckFactory(size);
        cb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        cb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
        cb.SetValue(FrameworkElement.MarginProperty, new Thickness(size >= 96 ? 5 : size >= 56 ? 3 : 2));
        grid.AppendChild(cb);

        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(FrameworkElement.WidthProperty, (double)size);
        panel.SetBinding(FrameworkElement.ToolTipProperty, new Binding("RelPath"));
        panel.AppendChild(grid);

        if (size >= 80)
        {
            var name = new FrameworkElementFactory(typeof(TextBlock));
            name.SetBinding(TextBlock.TextProperty, new Binding("Name"));
            name.SetValue(TextBlock.FontSizeProperty, size >= 144 ? 12.0 : 10.0);
            name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            name.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 2, 0, 0));
            panel.AppendChild(name);
        }
        return new DataTemplate { VisualTree = panel };
    }

    // Zeilenansichten (Liste, Details, Kacheln, Inhalt): Haken, Vorschaubild, Dateiname und je nach Ansicht Datum, Status, Ordner.
    private DataTemplate BuildRowTemplate(int thumb, bool stacked, bool columns, bool dateUnderName)
    {
        var dock = new FrameworkElementFactory(typeof(DockPanel));
        dock.SetValue(DockPanel.LastChildFillProperty, true);

        var cb = CheckFactory(thumb >= 56 ? 100 : 40);
        cb.SetValue(DockPanel.DockProperty, Dock.Left);
        cb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        cb.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
        dock.AppendChild(cb);

        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(DockPanel.DockProperty, Dock.Left);
        border.SetValue(FrameworkElement.WidthProperty, thumb * 1.33);
        border.SetValue(FrameworkElement.HeightProperty, (double)thumb);
        border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE)));
        border.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
        var img = new FrameworkElementFactory(typeof(Image));
        img.SetBinding(Image.SourceProperty, new Binding("Thumb"));
        img.SetValue(Image.StretchProperty, Stretch.UniformToFill);
        border.AppendChild(img);
        dock.AppendChild(border);

        var rowBadges = GpsBadges(thumb >= 56 ? 13 : 11);
        rowBadges.SetValue(DockPanel.DockProperty, Dock.Right);
        rowBadges.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 0, 4, 0));
        dock.AppendChild(rowBadges);
        var rowClean = CleanBadge(11);
        rowClean.SetValue(DockPanel.DockProperty, Dock.Right);
        rowClean.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 0, 0, 0));
        dock.AppendChild(rowClean);

        FrameworkElementFactory Text(string path, double size = 12, Brush? fg = null, string? fmt = null)
        {
            var t = new FrameworkElementFactory(typeof(TextBlock));
            t.SetBinding(TextBlock.TextProperty, fmt == null ? new Binding(path) : new Binding(path) { StringFormat = fmt });
            t.SetValue(TextBlock.FontSizeProperty, size);
            t.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            if (fg != null) t.SetValue(TextBlock.ForegroundProperty, fg);
            t.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            return t;
        }

        if (columns && !stacked)
        {
            // Details: Spalten Name | Aufnahmedatum | Status
            var status = Text("Status", 12); status.SetBinding(TextBlock.ForegroundProperty, new Binding("StatusBrush"));
            status.SetValue(DockPanel.DockProperty, Dock.Right); status.SetValue(FrameworkElement.WidthProperty, 160.0);
            dock.AppendChild(status);
            var date = Text("DateTaken", 12, Brushes.DimGray, "dd.MM.yyyy HH:mm");
            date.SetValue(DockPanel.DockProperty, Dock.Right); date.SetValue(FrameworkElement.WidthProperty, 125.0);
            dock.AppendChild(date);
            dock.AppendChild(Text("RelPath"));
            return new DataTemplate { VisualTree = dock };
        }

        var stack = new FrameworkElementFactory(typeof(StackPanel));
        stack.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        stack.AppendChild(Text("Name"));
        if (!stacked && !columns) { dock.AppendChild(stack); return new DataTemplate { VisualTree = dock }; } // Liste: nur Name

        stack.AppendChild(Text("DateTaken", 11, Brushes.DimGray, "dd.MM.yyyy HH:mm"));
        if (dateUnderName)
        {
            var folderText = Text("RelFolder", 11, Brushes.DimGray);
            folderText.SetBinding(UIElement.VisibilityProperty, new Binding("HasRelFolder") { Converter = new BooleanToVisibilityConverter() });
            stack.AppendChild(folderText);
        }
        var st = Text("Status", 11); st.SetBinding(TextBlock.ForegroundProperty, new Binding("StatusBrush"));
        stack.AppendChild(st);
        dock.AppendChild(stack);
        return new DataTemplate { VisualTree = dock };
    }

    private void Rename_Click(object sender, RoutedEventArgs e) => UpdateExample();

    private void FileDate_Changed(object sender, RoutedEventArgs e)
    {
        UpdateExample();
        _settings.SetFileDate = FileDateBox.IsChecked == true;
        _settings.WritePlaceText = PlaceTextBox.IsChecked == true;
        _settings.KeepExifDate = KeepDateBox.IsChecked == true;
        _settings.Save();
    }



    // ---------- Aufräumen: Papierkorb, Duplikate, wenig wertvolle Bilder ----------

    private bool _cleanOnly;
    private CancellationTokenSource? _cleanCts;
    private OllamaClient? _ollama;
    private List<OllamaModel> _aiModels = new();
    private OllamaModel? _aiBest;
    private int _vramMb;
    private bool _aiChecked;
    private string _aiUrlChecked = "";
    private string _aiSummary = "";

    private void Trash_Click(object sender, RoutedEventArgs e) => TrashPhotos();

    private void TrashPhotos()
    {
        var targets = Visible.Where(p => p.IsChecked).ToList();
        if (targets.Count == 0) targets = PhotoList.SelectedItems.OfType<PhotoItem>().ToList();
        if (targets.Count == 0) { StatusText.Text = "Markiere zuerst die Fotos, die in den Papierkorb sollen."; return; }

        string list = string.Join("\n", targets.Take(6).Select(p => "• " + p.RelPath)) + (targets.Count > 6 ? $"\n… und {targets.Count - 6} weitere" : "");
        var ask = MessageBox.Show(this,
            $"{targets.Count} {(targets.Count == 1 ? "Foto" : "Fotos")} in den Papierkorb verschieben?\n\n{list}\n\nDu kannst sie im Windows-Papierkorb wiederherstellen.",
            "In den Papierkorb", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (ask != MessageBoxResult.Yes) return;

        int ok = 0, failed = 0;
        var log = new List<string>();
        foreach (var p in targets)
        {
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                string xmp = XmpSidecar.PathFor(p.Path);
                if (File.Exists(xmp))
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(xmp, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                log.Add($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Papierkorb: {p.Path}");
                _photos.Remove(p);
                _autoChecked.Remove(p);
                ok++;
            }
            catch { failed++; }
        }
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FotoGeotagger");
            Directory.CreateDirectory(dir);
            File.AppendAllLines(Path.Combine(dir, "geloescht.log"), log);
        }
        catch { /* Protokoll ist Komfort */ }
        UpdateCount();
        UpdateExample();
        StatusText.Text = failed == 0
            ? $"{ok} {(ok == 1 ? "Foto" : "Fotos")} in den Papierkorb verschoben."
            : $"{ok} in den Papierkorb verschoben, {failed} konnten nicht gelöscht werden (geöffnet oder schreibgeschützt?).";
    }


    // ---------- Online-KI (nur auf Wunsch) ----------

    private string _provShown = "local";
    private bool _loadingAi;
    private string _aiLastError = "";

    private static string ProvId(int idx) => idx >= 0 && idx < OnlineProviders.Ids.Length ? OnlineProviders.Ids[idx] : "local";
    private string OnlineModelOf(string prov) => _settings.OnlineModels.TryGetValue(prov, out var m) && m.Length > 0 ? m : OnlineProviders.DefaultModel(prov);
    private string OnlineKeyOf(string prov) => _settings.OnlineKeysEnc.TryGetValue(prov, out var e) && e.Length > 0 ? Secrets.Unprotect(e) : "";

    // Übernimmt die Online-Felder des gerade gezeigten Anbieters in die Einstellungen.
    private void CommitOnlineFields()
    {
        string prov = _provShown;
        if (prov == "local" || OnlineModelBox == null) return;
        string model = (OnlineModelBox.Text ?? "").Trim();
        _settings.OnlineModels[prov] = model;
        if (prov == "custom") _settings.CustomAiUrl = CustomUrlBox.Text.Trim();
        string typed = AiKeyBox.Password.Trim();
        if (typed.Length > 0) { _settings.OnlineKeysEnc[prov] = Secrets.Protect(typed); AiKeyBox.Password = ""; }
        _settings.OnlineAsk = OnlineAskBox.IsChecked == true;
    }

    private void ShowProvider(string prov)
    {
        _provShown = prov;
        bool online = prov != "local";
        LocalAiPanel.Visibility = online ? Visibility.Collapsed : Visibility.Visible;
        OnlineAiPanel.Visibility = online ? Visibility.Visible : Visibility.Collapsed;
        AiProbeButton.Content = online ? "Verbindung testen" : "Beste Variante suchen";
        if (!online) return;
        AiStatusText.Text = "Online-KI gewählt: Bilder werden nur nach deiner Bestätigung und nur verkleinert ohne Metadaten gesendet. „Verbindung testen“ prüft Schlüssel und Modell.";
        OnlineHintText.Text = "Achtung: Bei dieser Quelle werden Bilder ins Internet gesendet. " + OnlineProviders.Hint(prov);
        OnlineModelBox.Items.Clear();
        OnlineModelBox.Text = OnlineModelOf(prov);
        CustomUrlPanel.Visibility = prov == "custom" ? Visibility.Visible : Visibility.Collapsed;
        CustomUrlBox.Text = _settings.CustomAiUrl;
        AiKeyBox.Password = "";
        AiKeyPageButton.Visibility = OnlineProviders.KeyPage(prov).Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        OnlineAskBox.IsChecked = _settings.OnlineAsk;
        AiKeyState.Text = OnlineKeyOf(prov).Length > 0
            ? "Ein Schlüssel ist gespeichert. Feld leer lassen, um ihn zu behalten; neuen Schlüssel eintippen, um ihn zu ersetzen."
            : "Noch kein Schlüssel gespeichert. Den Schlüssel erstellst du selbst beim Anbieter und fügst ihn hier ein.";
    }

    private void AiProvider_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingAi || AiProviderBox.SelectedIndex < 0 || OnlineAiPanel == null) return;
        CommitOnlineFields();
        ShowProvider(ProvId(AiProviderBox.SelectedIndex));
    }

    private void AiKeyPage_Click(object sender, RoutedEventArgs e)
    {
        string url = OnlineProviders.KeyPage(_provShown);
        if (url.Length == 0) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { /* kein Browser */ }
    }

    private void AiKeyDelete_Click(object sender, RoutedEventArgs e)
    {
        _settings.OnlineKeysEnc.Remove(_provShown);
        AiKeyBox.Password = "";
        _settings.Save();
        ShowProvider(_provShown);
        AiStatusText.Text = "Schlüssel gelöscht.";
    }

    private OnlineVisionClient? OnlineClient(string prov, out string error)
    {
        error = "";
        string key = OnlineKeyOf(prov);
        if (key.Length == 0 && prov != "custom") { error = "Kein API-Schlüssel hinterlegt (Optionen → KI-Erkennung)."; return null; }
        if (prov == "custom" && _settings.CustomAiUrl.Trim().Length == 0) { error = "Keine Adresse für den eigenen Endpunkt eingetragen."; return null; }
        return new OnlineVisionClient(prov, key, _settings.CustomAiUrl);
    }

    private async void AiModels_Click(object sender, RoutedEventArgs e)
    {
        CommitOnlineFields();
        var c = OnlineClient(_provShown, out string err);
        if (c == null) { AiStatusText.Text = err; return; }
        AiStatusText.Text = "Lade Modellliste …";
        try
        {
            var list = await c.ListModelsAsync(CancellationToken.None);
            string cur = OnlineModelBox.Text;
            OnlineModelBox.Items.Clear();
            foreach (var m in list) OnlineModelBox.Items.Add(m);
            OnlineModelBox.Text = cur;
            AiStatusText.Text = $"{list.Count} Modelle mit Bildverständnis gefunden. Wähle eines in der Liste (Pfeil im Feld „Modell“).";
        }
        catch (Exception ex) { AiStatusText.Text = "Modellliste nicht abrufbar: " + ex.Message; }
    }

    private async Task<string> TestOnlineAsync()
    {
        CommitOnlineFields();
        string prov = _provShown;
        var c = OnlineClient(prov, out string err);
        if (c == null) return err;
        string model = OnlineModelOf(prov);
        if (model.Length == 0) return "Bitte ein Modell eintragen.";
        // winziges Testbild (kein Foto aus deiner Sammlung)
        var bmp = BitmapSource.Create(32, 32, 96, 96, PixelFormats.Bgr24, null, Enumerable.Range(0, 32 * 32 * 3).Select(i => (byte)(i % 3 == 2 ? 200 : 40)).ToArray(), 32 * 3);
        var jpg = AiJudge.Jpeg(bmp, 64);
        try
        {
            string? r = await c.ChatAsync(model, "Antworte ausschließlich mit dem JSON {\"ok\":true}. Das Bild ist nur ein Test.", new[] { jpg! }, CancellationToken.None);
            return string.IsNullOrWhiteSpace(r) ? "Verbindung steht, aber das Modell hat nicht geantwortet." : $"Verbindung erfolgreich ({OnlineProviders.Title(prov)}, {model}).";
        }
        catch (Exception ex) { return "Test fehlgeschlagen: " + ex.Message; }
    }

    // Fragt vor einem Online-Lauf nach, was gesendet wird. false = nicht senden.
    private bool ConfirmOnline(string prov, string model, int maxImages)
    {
        if (!_settings.OnlineAsk) return true;
        var r = MessageBox.Show(this,
            $"Online-KI verwenden?\n\nDienst: {OnlineProviders.Title(prov)}\nModell: {model}\nBis zu {maxImages} verkleinerte Bilder werden ins Internet gesendet.\n\n" +
            "Gesendet wird nur eine verkleinerte Kopie (höchstens 640 Pixel) ohne GPS, Datum und andere Metadaten. Dateinamen und Ordner werden nicht gesendet.\n" +
            "Bei kostenlosen Tarifen kann der Anbieter die Bilder speichern oder zur Verbesserung seiner Produkte nutzen.\n\n" +
            "„Nein“ arbeitet nur mit Regeln und Prüfsummen weiter.",
            "Bilder online senden?", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        return r == MessageBoxResult.Yes;
    }

    private AiJudge? GetOnlineJudge(int maxImages)
    {
        string prov = _settings.AiProvider;
        var c = OnlineClient(prov, out string err);
        if (c == null) { _aiLastError = err; return null; }
        string model = OnlineModelOf(prov);
        if (model.Length == 0) { _aiLastError = "Kein Modell für die Online-KI eingetragen."; return null; }
        if (!ConfirmOnline(prov, model, maxImages)) { _aiLastError = "Online-KI nicht freigegeben – nur Regeln und Hash."; return null; }
        return new AiJudge(c, model, true, OnlineProviders.Title(prov));
    }

    // ---- KI (Ollama): Ersteinsatz-Prüfung und Modellwahl ----

    private OllamaModel? ChosenModel()
    {
        if (!string.IsNullOrEmpty(_settings.AiModel))
        {
            var m = _aiModels.FirstOrDefault(x => x.Name == _settings.AiModel && x.Vision);
            if (m != null) return m;
        }
        return _aiBest;
    }

    private async Task<bool> ProbeAiAsync(bool force)
    {
        string url = _settings.OllamaUrl;
        if (_aiChecked && !force && _aiUrlChecked == url) return ChosenModel() != null;
        _ollama = new OllamaClient(url);
        _vramMb = await Task.Run(OllamaClient.DetectVramMb);
        string? ver = await _ollama.VersionAsync();
        _aiChecked = true; _aiUrlChecked = url;
        if (ver == null)
        {
            _aiModels = new(); _aiBest = null;
            _aiSummary = $"Ollama ist unter {url} nicht erreichbar. Starte Ollama oder prüfe die Adresse. Bis dahin arbeitet das Aufräumen nur mit Regeln und Prüfsummen.";
            return false;
        }
        try { _aiModels = await _ollama.ListModelsAsync(); } catch { _aiModels = new(); }
        _aiBest = AiAdvisor.Best(_aiModels, _vramMb);
        var sb = new System.Text.StringBuilder();
        sb.Append($"Ollama {ver} läuft. ");
        sb.Append(_vramMb > 0 ? $"Grafikspeicher: {_vramMb / 1024.0:0.#} GB. " : "Grafikkarte nicht erkannt (die KI läuft dann auf der CPU, langsamer). ");
        var chosen = ChosenModel();
        if (chosen != null) sb.Append($"Verwendet wird das Bildmodell {chosen.Name} ({chosen.Size / 1073741824.0:0.#} GB). ");
        else sb.Append("Es ist noch kein Modell mit Bildverständnis installiert. ");
        if (_aiModels.Count > 0 && !_aiModels.Any(m => m.Vision)) sb.Append("Die installierten Modelle verstehen nur Text. ");
        bool offer = chosen == null || (_vramMb > 0 && chosen.Size / 1048576.0 < _vramMb * 0.7);
        if (offer)
        {
            var sug = AiAdvisor.Suggest(_aiModels, _vramMb);
            foreach (var s in sug)
                sb.Append($"\nBesser geeignet: {s.Model} – {s.Why}. Installieren in der Eingabeaufforderung: {s.Command}");
        }
        _aiSummary = sb.ToString().Trim();
        return chosen != null;
    }

    private async Task<AiJudge?> GetJudgeAsync(int maxImages = 60)
    {
        _aiLastError = "";
        if (_settings.AiOff) return null;
        if (_settings.AiProvider != "local") return GetOnlineJudge(maxImages);
        if (!await ProbeAiAsync(false)) return null;
        var m = ChosenModel();
        return m == null || _ollama == null ? null : new AiJudge(_ollama, m.Name);
    }

    private void FillAiModelBox()
    {
        AiModelBox.Items.Clear();
        AiModelBox.Items.Add("Automatisch (bestes installiertes)");
        foreach (var m in _aiModels.Where(x => x.Vision)) AiModelBox.Items.Add(m.Name);
        int idx = string.IsNullOrEmpty(_settings.AiModel) ? 0 : AiModelBox.Items.IndexOf(_settings.AiModel);
        if (idx < 0 && !string.IsNullOrEmpty(_settings.AiModel)) { AiModelBox.Items.Add(_settings.AiModel); idx = AiModelBox.Items.Count - 1; }
        AiModelBox.SelectedIndex = Math.Max(idx, 0);
    }

    private void LoadAiOptions()
    {
        _loadingAi = true;
        AiProviderBox.SelectedIndex = Math.Max(0, Array.IndexOf(OnlineProviders.Ids, _settings.AiProvider));
        _loadingAi = false;
        ShowProvider(ProvId(AiProviderBox.SelectedIndex));
        AiOffBox.IsChecked = _settings.AiOff;
        AiUrlBox.Text = _settings.OllamaUrl;
        SimilarSlider.Value = Math.Clamp(_settings.SimilarPct, 80, 99);
        SimilarLabel.Text = _settings.SimilarPct + " %";
        AiVerifyBox.IsChecked = _settings.AiVerifyDup;
        AiClassifyBox.IsChecked = _settings.AiClassify;
        FillAiModelBox();
        if (_aiSummary.Length > 0) AiStatusText.Text = _aiSummary;
    }

    private void SaveAiOptions()
    {
        if (AiOffBox == null || AiUrlBox == null || AiModelBox.Items.Count == 0) return;
        CommitOnlineFields();
        _settings.AiProvider = ProvId(AiProviderBox.SelectedIndex);
        _settings.AiOff = AiOffBox.IsChecked == true;
        string url = AiUrlBox.Text.Trim();
        if (url.Length > 0 && url != _settings.OllamaUrl) { _settings.OllamaUrl = url; _aiChecked = false; }
        _settings.AiModel = AiModelBox.SelectedIndex > 0 ? (AiModelBox.SelectedItem as string ?? "") : "";
        _settings.SimilarPct = (int)SimilarSlider.Value;
        _settings.AiVerifyDup = AiVerifyBox.IsChecked == true;
        _settings.AiClassify = AiClassifyBox.IsChecked == true;
        _settings.Save();
    }

    private void SimilarSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SimilarLabel != null) SimilarLabel.Text = (int)e.NewValue + " %";
    }

    private async void AiProbe_Click(object sender, RoutedEventArgs e)
    {
        if (_provShown != "local")
        {
            AiStatusText.Text = "Teste Verbindung …";
            AiStatusText.Text = await TestOnlineAsync();
            return;
        }
        AiStatusText.Text = "Prüfe lokale KI …";
        string url = AiUrlBox.Text.Trim();
        if (url.Length > 0) _settings.OllamaUrl = url;
        await ProbeAiAsync(true);
        FillAiModelBox();
        AiStatusText.Text = _aiSummary;
    }

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        CleanInfoCount.Text = $"{Visible.Count()} Fotos in der Liste";
        CleanInfoAi.Text = _settings.AiOff ? "KI aus" : "KI wird geprüft …";
        CleanPopup.IsOpen = true;
        if (_settings.AiOff) return;
        if (_settings.AiProvider != "local")
        {
            string prov = _settings.AiProvider;
            CleanInfoAi.Text = OnlineKeyOf(prov).Length > 0 || prov == "custom"
                ? $"KI: {OnlineProviders.Title(prov)} · {OnlineModelOf(prov)}"
                : "Online-KI: Schlüssel fehlt – nur Regeln und Hash";
            return;
        }
        bool ok = await ProbeAiAsync(false);
        CleanInfoAi.Text = ok ? $"KI: Ollama · {ChosenModel()!.Name}" : "KI nicht verfügbar – nur Regeln und Hash";
        if (!_settings.AiProbed)
        {
            _settings.AiProbed = true;
            _settings.Save();
            CleanPopup.IsOpen = false;
            MessageBox.Show(this, "Erste Prüfung der KI-Möglichkeiten\n\n" + _aiSummary +
                "\n\nDie Einstellungen findest du unter Optionen → KI-Erkennung.", "Aufräumen", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void CleanSettings_Click(object sender, RoutedEventArgs e) { CleanPopup.IsOpen = false; LoadAiOptions(); OptionsPopup.IsOpen = true; }

    private void CleanReset_Click(object sender, RoutedEventArgs e)
    {
        CleanPopup.IsOpen = false;
        ClearCleanTags();
        StatusText.Text = "Funde zurückgesetzt.";
    }

    private void ClearCleanTags()
    {
        foreach (var p in _photos) { p.CleanTag = ""; p.CleanReason = ""; p.CleanGroup = 0; p.CleanRank = 0; }
        _cleanOnly = false;
        CleanOnlyBox.IsChecked = false;
        CleanOnlyBox.Visibility = Visibility.Collapsed;
        ApplyCleanSort();
        CollectionViewSource.GetDefaultView(_photos).Refresh();
        UpdateCount();
    }

    private void ApplyCleanSort()
    {
        var view = CollectionViewSource.GetDefaultView(_photos);
        view.SortDescriptions.Clear();
        if (_cleanOnly)
        {
            view.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(PhotoItem.CleanGroup), System.ComponentModel.ListSortDirection.Ascending));
            view.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(PhotoItem.CleanRank), System.ComponentModel.ListSortDirection.Ascending));
        }
    }

    private void CleanOnly_Click(object sender, RoutedEventArgs e)
    {
        _cleanOnly = CleanOnlyBox.IsChecked == true;
        ApplyCleanSort();
        CollectionViewSource.GetDefaultView(_photos).Refresh();
        UpdateCount();
    }

    private async void CleanCard_Exact(object sender, RoutedEventArgs e) => await RunCleanAsync("exact");
    private async void CleanCard_Similar(object sender, RoutedEventArgs e) => await RunCleanAsync("similar");
    private async void CleanCard_Low(object sender, RoutedEventArgs e) => await RunCleanAsync("low");

    private async Task RunCleanAsync(string kind)
    {
        CleanPopup.IsOpen = false;
        var photos = Visible.ToList();
        if (photos.Count == 0) { StatusText.Text = "Keine Fotos in der Liste."; return; }
        _cleanCts?.Cancel();
        var cts = _cleanCts = new CancellationTokenSource();
        var ct = cts.Token;
        var prog = new Progress<string>(t => StatusText.Text = t);
        var brushGreen = Brushes.SeaGreen; var brushWarn = new SolidColorBrush(Color.FromRgb(0xD9, 0x8A, 0x00)); var brushInfo = Brushes.SteelBlue;
        var hits = new List<CleanHit>();
        try
        {
            if (kind == "exact")
            {
                StatusText.Text = "Suche exakte Duplikate …";
                hits = await Task.Run(() =>
                {
                    var res = new List<CleanHit>(); int gi = 0;
                    foreach (var g in CleanupEngine.FindExact(photos, prog, ct))
                    {
                        gi++;
                        var ranked = CleanupEngine.RankGroup(g);
                        res.Add(new CleanHit(ranked[0], "Original", 0, "Bestes Exemplar bleibt", gi, 0, false));
                        for (int i = 1; i < ranked.Count; i++)
                            res.Add(new CleanHit(ranked[i], "Duplikat", 1, "Gleicher Inhalt wie " + ranked[0].Name, gi, i, true));
                    }
                    return res;
                }, ct);
            }
            else if (kind == "similar")
            {
                StatusText.Text = "Suche ähnliche Bilder …";
                var judge = _settings.AiVerifyDup ? await GetJudgeAsync(120) : null;
                if (judge == null && _aiLastError.Length > 0) StatusText.Text = _aiLastError;
                Func<PhotoItem, PhotoItem, Task<bool>>? verify = null;
                if (judge != null)
                    verify = async (a, b) =>
                    {
                        var ja = AiJudge.Jpeg(LoadImage(a.Path, 640), 640); var jb = AiJudge.Jpeg(LoadImage(b.Path, 640), 640);
                        return ja != null && jb != null && await judge.SameMotifAsync(ja, jb, ct);
                    };
                int pct = _settings.SimilarPct;
                hits = await Task.Run(async () =>
                {
                    var res = new List<CleanHit>(); int gi = 0;
                    foreach (var g in await CleanupEngine.FindSimilarAsync(photos, pct, verify, prog, ct))
                    {
                        gi++;
                        var graded = CleanupEngine.GradeSimilar(g, LoadImage);
                        var best = graded[0].Photo;
                        res.Add(new CleanHit(best, "Behalten", 0, graded[0].Reason, gi, 0, false));
                        ulong? h0 = CleanupEngine.DHash(best.Thumb);
                        for (int i = 1; i < graded.Count; i++)
                        {
                            var gr = graded[i];
                            ulong? hi = CleanupEngine.DHash(gr.Photo.Thumb);
                            int sim = h0 is ulong a && hi is ulong b ? 100 - CleanupEngine.Hamming(a, b) * 100 / 64 : pct;
                            string tag = gr.Kind switch { "Equal" => $"Gleichwertig {sim} %", "GpsNote" => "Hat GPS – prüfen", _ => $"Schlechter {sim} %" };
                            res.Add(new CleanHit(gr.Photo, tag, 1, gr.Reason, gi, i, gr.Suggest));
                        }
                    }
                    return res;
                }, ct);
            }
            else
            {
                StatusText.Text = "Bewerte Bilder …";
                var judge = _settings.AiClassify ? await GetJudgeAsync(150) : null;
                if (judge == null && _aiLastError.Length > 0) StatusText.Text = _aiLastError;
                hits = await Task.Run(async () =>
                {
                    var res = new List<CleanHit>();
                    var rated = new List<(PhotoItem p, CleanupEngine.RuleResult r)>();
                    int i = 0;
                    foreach (var p in photos)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (ImageFormats.GroupOf(p.Path) == "Video") continue;
                        rated.Add((p, CleanupEngine.Evaluate(p)));
                        if (++i % 25 == 0) ((IProgress<string>)prog).Report($"Bewerte Bilder … {i}/{photos.Count}");
                    }
                    var aiResults = new Dictionary<PhotoItem, (string cat, int value, string reason)>();
                    if (judge != null)
                    {
                        var uncertain = rated.Where(x => x.r.Score is >= 0.2 and < 0.85 && x.p.Thumb != null).OrderByDescending(x => x.r.Score).Take(150).ToList();
                        int k = 0;
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        foreach (var (p, _) in uncertain)
                        {
                            ct.ThrowIfCancellationRequested();
                            ((IProgress<string>)prog).Report("KI bewertet unsichere Fälle … " + Eta.Format(k++, uncertain.Count, sw));
                            var jpg = AiJudge.Jpeg(LoadImage(p.Path, 640) ?? p.Thumb, 640);
                            if (jpg == null) continue;
                            try { if (await judge.ClassifyAsync(jpg, ct) is { } r) aiResults[p] = r; }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex) { _aiLastError = ex.Message; break; } // KI nicht erreichbar: mit den Regeln weitermachen
                        }
                    }
                    foreach (var (p, r) in rated)
                    {
                        double score = r.Score; string cat = r.Category; string reason = r.Reason;
                        if (aiResults.TryGetValue(p, out var ai))
                        {
                            score = Math.Clamp(0.75 * (1 - ai.value / 100.0) + 0.25 * r.Score, 0, 0.99);
                            string aiCat = ai.cat.ToLowerInvariant() switch
                            {
                                "screenshot" => "Screenshot", "notiz" => "Notiz", "dokument" => "Dokument", "meme" => "Meme", "werbung" => "Werbung", _ => ""
                            };
                            if (aiCat.Length > 0) cat = aiCat;
                            reason = (ai.reason.Length > 0 ? ai.reason + " (KI)" : "KI-Bewertung") + (r.Reason.Length > 0 ? "; " + r.Reason : "");
                        }
                        if (score < 0.45) continue;
                        bool suggest = score >= 0.75;
                        int pct = (int)Math.Round(score * 100);
                        res.Add(new CleanHit(p, suggest ? $"{cat} {pct} %" : $"Prüfen: {cat} {pct} %", score, reason, 0, (int)((1 - score) * 1000), suggest));
                    }
                    return res;
                }, ct);
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { StatusText.Text = "Aufräumen fehlgeschlagen: " + ex.Message; return; }

        // Ergebnis anzeigen: vorherige Funde und Markierungen zurücksetzen, Vorschläge markieren
        foreach (var p in _photos) { p.CleanTag = ""; p.CleanReason = ""; p.CleanGroup = 0; p.CleanRank = 0; p.IsChecked = false; }
        _autoChecked.Clear();
        foreach (var h in hits)
        {
            h.Photo.CleanTag = h.Tag;
            h.Photo.CleanReason = h.Reason;
            h.Photo.CleanGroup = h.Group;
            h.Photo.CleanRank = h.Rank;
            h.Photo.CleanBrush = h.Tag is "Original" or "Behalten" ? brushGreen : h.Suggest ? brushWarn : brushInfo;
            h.Photo.IsChecked = h.Suggest;
        }
        int marked = hits.Count(h => h.Suggest);
        if (hits.Count == 0)
        {
            ClearCleanTags();
            StatusText.Text = kind == "low" ? "Keine wenig wertvollen Bilder gefunden." : "Keine Duplikate gefunden.";
            return;
        }
        CleanOnlyBox.Visibility = Visibility.Visible;
        CleanOnlyBox.IsChecked = true;
        _cleanOnly = true;
        ApplyCleanSort();
        CollectionViewSource.GetDefaultView(_photos).Refresh();
        UpdateCount();
        UpdateExample();
        StatusText.Text = $"{hits.Count} Fotos gefunden, {marked} davon zum Löschen vorgeschlagen und markiert. Prüfe die Liste, ein Klick auf das Häkchen nimmt ein Foto heraus. Dann „Löschen“." + (_aiLastError.Length > 0 ? "  Hinweis zur KI: " + _aiLastError : "");
    }

    // ---------- Auswahl- und Datum-Popover ----------

    private void SelectPanel_Click(object sender, RoutedEventArgs e)
    {
        var vis = Visible.ToList();
        int marked = vis.Count(p => p.IsChecked);
        int noGps = vis.Count(p => !p.HasGps && !p.HasAssigned && !p.Done);
        int clicked = PhotoList.SelectedItems.Count;
        SelInfoVisible.Text = vis.Count == 1 ? "1 Foto sichtbar" : $"{vis.Count} Fotos sichtbar";
        SelInfoMarked.Text = marked == 1 ? "1 Foto markiert" : $"{marked} Fotos markiert";
        SelInfoNoGps.Text = $"{noGps} ohne GPS";
        SelSubClicked.Text = clicked == 0
            ? "Noch nichts angeklickt. Angeklickte Fotos sind in der Liste blau hinterlegt (Strg/Shift-Klick)."
            : (clicked == 1 ? "1 Foto angeklickt (blau hinterlegt)" : $"{clicked} Fotos angeklickt (blau hinterlegt)");
        SelectPopup.IsOpen = true;
    }

    private void SelCard_All(object sender, RoutedEventArgs e) { SelectPopup.IsOpen = false; MenuSelectAll_Click(sender, e); }
    private void SelCard_None(object sender, RoutedEventArgs e) { SelectPopup.IsOpen = false; MenuSelectNone_Click(sender, e); }
    private void SelCard_NoGps(object sender, RoutedEventArgs e) { SelectPopup.IsOpen = false; SelectNoGps_Click(sender, e); }
    private void SelCard_WithGps(object sender, RoutedEventArgs e) { SelectPopup.IsOpen = false; SelectWithGps_Click(sender, e); }
    private void SelCard_Mark(object sender, RoutedEventArgs e) { SelectPopup.IsOpen = false; MarkSelected_Click(sender, e); }
    private void SelCard_Unmark(object sender, RoutedEventArgs e) { SelectPopup.IsOpen = false; UnmarkSelected_Click(sender, e); }

    private void DatePanel_Click(object sender, RoutedEventArgs e)
    {
        var vis = Visible.ToList();
        int marked = vis.Count(p => p.IsChecked);
        var value = ReadDateFields();
        DateInfoMarked.Text = marked == 1 ? "1 Foto markiert" : $"{marked} Fotos markiert";
        DateInfoSet.Text = value is DateTime v ? $"Eingestellt: {v:dd.MM.yyyy HH:mm:ss}" : "Kein gültiges Datum eingestellt";
        int unknown = vis.Count(IsUnknownDate);
        DateInfoUnknown.Text = $"{unknown} mit unbekanntem Datum";
        DateSubSet.Text = value is DateTime d
            ? $"Das eingestellte Datum {d:dd.MM.yyyy HH:mm:ss} (Felder unter der Karte) auf alle markierten Fotos"
            : "Stelle unter der Karte ein gültiges Datum und eine Uhrzeit (HH:mm:ss) ein.";
        DatePopup.IsOpen = true;
    }

    private void DateCard_Set(object sender, RoutedEventArgs e) { DatePopup.IsOpen = false; DateToChecked_Click(sender, e); }
    private void DateCard_Shift(object sender, RoutedEventArgs e) { DatePopup.IsOpen = false; ShiftDate_Click(sender, e); }
    private void DateCard_Unknown(object sender, RoutedEventArgs e) { DatePopup.IsOpen = false; DateUnknown_Click(sender, e); }

    // ---------- Zuordnen-Popover ----------

    private void Assign_Click(object sender, RoutedEventArgs e)
    {
        int marked = Visible.Count(p => p.IsChecked);
        int done = Visible.Count(p => p.HasAssigned);
        AssignInfoMarked.Text = marked == 1 ? "1 Foto markiert" : $"{marked} Fotos markiert";
        bool pin = _lat.HasValue && _lon.HasValue;
        AssignInfoPin.Text = pin ? "Pin: " + (string.IsNullOrWhiteSpace(PlaceBox.Text) ? CoordText.Text : PlaceBox.Text) : "Kein Pin gesetzt";
        AssignInfoDone.Text = done == 1 ? "1 Foto mit zugeordnetem Ort" : $"{done} Fotos mit zugeordnetem Ort";
        AssignSubPin.Text = pin
            ? (marked == 1 ? "Pin von der Karte auf das markierte Foto" : $"Pin von der Karte auf die {marked} markierten Fotos")
            : "Setze zuerst einen Pin auf der Karte.";
        var sel = PhotoList.SelectedItems.OfType<PhotoItem>().ToList();
        AssignSubTransfer.Text = sel.Count == 1 && sel[0].EffectiveCoords != null
            ? $"Ort von „{sel[0].Name}“ auf die markierten Fotos"
            : "Wähle genau ein Foto mit GPS als Quelle des Ortes (anklicken).";
        AssignPopup.IsOpen = true;
    }

    private void AssignCard_Pin(object sender, RoutedEventArgs e) { AssignPopup.IsOpen = false; AssignPin_Click(sender, e); }
    private void AssignCard_Transfer(object sender, RoutedEventArgs e) { AssignPopup.IsOpen = false; TransferLocation_Click(sender, e); }
    private void AssignCard_Time(object sender, RoutedEventArgs e) { AssignPopup.IsOpen = false; TimeMatch_Click(sender, e); }
    private void AssignCard_Gpx(object sender, RoutedEventArgs e) { AssignPopup.IsOpen = false; GpxMatch_Click(sender, e); }
    private void AssignCard_Clear(object sender, RoutedEventArgs e) { AssignPopup.IsOpen = false; ClearAssigned_Click(sender, e); }

    // ---------- Besuchte Orte: Archiv-Chip und Liste ----------

    private string _placeSort = "State";
    private List<PlaceRow> _allPlaces = new();
    private CancellationTokenSource? _placeNamesCts;

    private void UpdateArchiveChip()
    {
        string folder = _settings.ArchiveFolder;
        if (string.IsNullOrWhiteSpace(folder)) { ArchiveChipText.Text = "Kein Archiv gewählt – hier einrichten"; return; }
        string name = new DirectoryInfo(folder).Name;
        int photos = _archiveEntries.Count(x => x.G);
        int places = BuildPlaces(_archiveEntries).Count;
        ArchiveChipText.Text = _archiveEntries.Count == 0
            ? $"Archiv: {name} · wird gelesen …"
            : $"Archiv: {name} · {photos:N0} Fotos · {places:N0} Orte";
    }

    // Fotos im Umkreis von ca. 5 km zu einem Ort zusammenfassen
    private static List<PlaceRow> BuildPlaces(IEnumerable<ArchiveEntry> entries) =>
        entries.Where(x => x.G)
            .GroupBy(x => ((long)Math.Round(x.La / 0.05), (long)Math.Round(x.Lo / 0.05)))
            .Select(g =>
            {
                double la = g.Average(x => x.La), lo = g.Average(x => x.Lo);
                var row = new PlaceRow { Lat = Math.Round(la, 5), Lon = Math.Round(lo, 5), Count = g.Count(), LastTicks = g.Max(x => x.T) };
                if (PlaceNames.TryGet(la, lo, out var st, out var ci)) { row.State = st; row.City = ci; }
                return row;
            })
            .ToList();

    private void ArchiveChip_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_settings.ArchiveFolder)) { ArchiveBrowse_Click(sender, e); return; }
        _allPlaces = BuildPlaces(_archiveEntries);
        PlacesFilter.Text = "";
        RenderPlaces();
        PlacesPopup.IsOpen = true;
        PlacesFilter.Focus();
        _ = ResolvePlaceNamesAsync();
    }

    private void PlacesPopup_Closed(object? sender, EventArgs e) { _placeNamesCts?.Cancel(); PlaceNames.Save(); }

    private async Task ResolvePlaceNamesAsync()
    {
        _placeNamesCts?.Cancel();
        var cts = _placeNamesCts = new CancellationTokenSource();
        var open = _allPlaces.Where(p => !p.Resolved).OrderByDescending(p => p.Count).Take(200).ToList();
        int done = 0;
        foreach (var p in open)
        {
            if (cts.IsCancellationRequested) return;
            PlacesInfo.Text = $"Ortsnamen werden ermittelt … {done}/{open.Count}";
            try
            {
                var info = await Geocoder.ReverseAsync(p.Lat, p.Lon);
                if (cts.IsCancellationRequested) return;
                if (info != null)
                {
                    p.State = info.State; p.City = info.City;
                    PlaceNames.Put(p.Lat, p.Lon, info.State, info.City);
                }
            }
            catch { break; } // kein Netz: Koordinaten bleiben stehen
            done++;
            if (done % 10 == 0) RenderPlaces();
        }
        if (cts.IsCancellationRequested) return;
        PlaceNames.Save();
        RenderPlaces();
    }

    private void PlacesSort_Click(object sender, RoutedEventArgs e)
    {
        _placeSort = sender == SortRecent ? "Recent" : sender == SortCount ? "Count" : "State";
        SortState.IsChecked = _placeSort == "State";
        SortRecent.IsChecked = _placeSort == "Recent";
        SortCount.IsChecked = _placeSort == "Count";
        RenderPlaces();
    }

    private void PlacesFilter_Changed(object sender, TextChangedEventArgs e) { if (IsLoaded) RenderPlaces(); }

    private void RenderPlaces()
    {
        string f = PlacesFilter.Text.Trim();
        var src = _allPlaces.Where(p => f.Length == 0
            || p.Title.Contains(f, StringComparison.CurrentCultureIgnoreCase)
            || p.State.Contains(f, StringComparison.CurrentCultureIgnoreCase)).ToList();
        var rows = new List<PlaceRow>();
        if (_placeSort == "State")
        {
            foreach (var g in src.GroupBy(p => p.State.Length > 0 ? p.State : (p.Resolved ? "Ohne Bundesland" : "Wird ermittelt …"))
                                 .OrderBy(g => g.Key == "Wird ermittelt …" ? 1 : 0).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                rows.Add(new PlaceRow { IsHeader = true, HeaderText = g.Key });
                rows.AddRange(g.OrderByDescending(p => p.Count));
            }
        }
        else if (_placeSort == "Recent") rows.AddRange(src.OrderByDescending(p => p.LastTicks));
        else rows.AddRange(src.OrderByDescending(p => p.Count));
        PlacesList.ItemsSource = rows;
        if (PlacesInfo.Text.StartsWith("Ortsnamen") == false)
            PlacesInfo.Text = $"{src.Count} Orte · Klick springt hin, Doppelklick setzt den Pin";
    }

    private async void PlacesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var row = PlacesList.SelectedItem as PlaceRow;
        PlacesUseButton.IsEnabled = row is { IsHeader: false };
        if (row is not { IsHeader: false } || !_mapReady) return;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        await Map.CoreWebView2.ExecuteScriptAsync($"flyToPlace({row.Lat.ToString("R", inv)}, {row.Lon.ToString("R", inv)})");
    }

    private void PlacesList_DoubleClick(object sender, MouseButtonEventArgs e) => PlacesUse_Click(sender, e);

    private async void PlacesUse_Click(object sender, RoutedEventArgs e)
    {
        if (PlacesList.SelectedItem is not PlaceRow { IsHeader: false } row || !_mapReady) return;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        PlacesPopup.IsOpen = false;
        await Map.CoreWebView2.ExecuteScriptAsync($"useArchivePlace({row.Lat.ToString("R", inv)}, {row.Lon.ToString("R", inv)})");
    }

    private void ArchiveMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ArchiveMenuButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var choose = new MenuItem { Header = "Archivordner wählen …" };
        choose.Click += (_, _) => ArchiveBrowse_Click(sender, e);
        menu.Items.Add(choose);
        var rescan = new MenuItem { Header = "Archiv neu einlesen", IsEnabled = !string.IsNullOrWhiteSpace(_settings.ArchiveFolder),
                                    ToolTip = "Alle Fotos im Archiv komplett neu auslesen" };
        rescan.Click += (_, _) => ArchiveRescan_Click(sender, e);
        menu.Items.Add(rescan);
        if (!string.IsNullOrWhiteSpace(_settings.ArchiveFolder))
            menu.Items.Add(new MenuItem { Header = _settings.ArchiveFolder.Replace("_", "__"), IsEnabled = false });
        var recent = ArchiveBox.Items.OfType<string>().Where(x => !string.Equals(x, _settings.ArchiveFolder, StringComparison.OrdinalIgnoreCase)).Take(8).ToList();
        if (recent.Count > 0)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "Zuletzt benutzt", IsEnabled = false });
            foreach (var r in recent)
            {
                var path = r;
                var it = new MenuItem { Header = path.Replace("_", "__") };
                it.Click += async (_, _) => { ArchiveBox.Text = path; await RefreshArchiveAsync(false); };
                menu.Items.Add(it);
            }
        }
        menu.IsOpen = true;
    }

    // ---------- Favoriten ----------

    private void Favorites_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var inv = System.Globalization.CultureInfo.InvariantCulture;

        foreach (var fav in _settings.Favorites)
        {
            var f = fav;
            var item = new MenuItem { Header = f.Name.Replace("_", "__") };
            item.Click += async (_, _) =>
            {
                try
                {
                    await _mapReadyTcs.Task;
                    await Map.CoreWebView2.ExecuteScriptAsync(
                        $"setMarker({f.Lat.ToString("R", inv)}, {f.Lon.ToString("R", inv)})");
                }
                catch { /* Karte nicht verfügbar */ }
            };
            menu.Items.Add(item);
        }
        if (_settings.Favorites.Count == 0)
            menu.Items.Add(new MenuItem { Header = "Noch keine Favoriten gespeichert", IsEnabled = false });

        menu.Items.Add(new Separator());

        var save = new MenuItem { Header = "Aktuellen Pin als Favorit speichern …", IsEnabled = _lat != null && _lon != null };
        save.Click += (_, _) =>
        {
            if (_lat is not double la || _lon is not double lo) return;
            var dlg = new InputWindow(this, "Favorit speichern", "Name des Ortes:",
                string.IsNullOrWhiteSpace(PlaceBox.Text) ? "" : PlaceBox.Text);
            if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.Value)) return;
            string name = dlg.Value.Trim();
            _settings.Favorites.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            _settings.Favorites.Add(new Favorite { Name = name, Lat = la, Lon = lo });
            _settings.Favorites = _settings.Favorites.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            _settings.Save();
            StatusText.Text = $"Favorit „{name}“ gespeichert.";
        };
        menu.Items.Add(save);

        if (_settings.Favorites.Count > 0)
        {
            var del = new MenuItem { Header = "Favorit löschen" };
            foreach (var fav in _settings.Favorites)
            {
                var f = fav;
                var d = new MenuItem { Header = f.Name.Replace("_", "__") };
                d.Click += (_, _) =>
                {
                    _settings.Favorites.Remove(f);
                    _settings.Save();
                    StatusText.Text = $"Favorit „{f.Name}“ gelöscht.";
                };
                del.Items.Add(d);
            }
            menu.Items.Add(del);
        }
        menu.IsOpen = true;
    }

    // Vorschaufenster unter der Fotoliste ein-/ausklappen
    private bool _previewOpen = true;
    private double _lastDetailHeight = 190;

    private void SetPreviewOpen(bool open)
    {
        if (!open && _previewOpen && DetailRow.ActualHeight >= 110) _lastDetailHeight = DetailRow.ActualHeight;
        _previewOpen = open;
        DetailRow.MinHeight = open ? 110 : 0;
        DetailRow.Height = new GridLength(open ? _lastDetailHeight : 0);
        DetailSplitter.Visibility = DetailPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        PreviewToggle.Content = open ? "Vorschau ▾" : "Vorschau ▸";
    }

    private void PreviewToggle_Click(object sender, RoutedEventArgs e) => SetPreviewOpen(!_previewOpen);

    private void Overwrite_Changed(object sender, RoutedEventArgs e)
    {
        bool on = OverwriteBox.IsChecked == true;
        TargetBox.IsEnabled = on == false;
        TargetBrowse.IsEnabled = on == false;
        TargetLabel.Opacity = on ? 0.4 : 1;
        TargetOffHint.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        FolderBox.IsEnabled = on == false;
        RenameBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        UpdateExample();
    }

    // ---------- Protokoll und Rückgängig ----------

    private void UpdateUndoButton() => UndoButton.IsEnabled = RunLog.LoadLastRun().Any(File.Exists);

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        var files = RunLog.LoadLastRun().Where(File.Exists).ToList();
        if (files.Count == 0)
        {
            StatusText.Text = "Es gibt keinen Lauf zum Rückgängigmachen.";
            UpdateUndoButton();
            return;
        }

        var answer = MessageBox.Show(this,
            $"{files.Count} im letzten Lauf erstellte {(files.Count == 1 ? "Foto" : "Fotos")} in den Papierkorb verschieben?\n\n" +
            "Die Originale im Quellordner bleiben unverändert.",
            "Letzten Lauf rückgängig", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        var removed = new List<string>();
        int failed = 0;
        foreach (var f in files)
        {
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                removed.Add(f);
                if (ImageFormats.IsSidecar(f) && File.Exists(XmpSidecar.PathFor(f)))
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(XmpSidecar.PathFor(f),
                        Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            catch
            {
                failed++;
            }
        }

        RunLog.RecordUndo(removed);
        if (failed == 0) RunLog.ClearLastRun();
        foreach (var p in _photos.Where(p => p.Status.StartsWith("→", StringComparison.Ordinal))) ResetStatus(p);
        RefreshFilter();
        UpdateUndoButton();
        StatusText.Text = failed == 0
            ? $"{removed.Count} {(removed.Count == 1 ? "Foto" : "Fotos")} in den Papierkorb verschoben."
            : $"{removed.Count} Fotos in den Papierkorb verschoben, {failed} nicht möglich.";
    }

    private void Help_Click(object sender, RoutedEventArgs e) => new HelpWindow(this).ShowDialog();

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(RunLog.LogPath)) { StatusText.Text = "Es gibt noch kein Protokoll."; return; }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(RunLog.LogPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText.Text = "Protokoll konnte nicht geöffnet werden: " + ex.Message;
        }
    }
}
