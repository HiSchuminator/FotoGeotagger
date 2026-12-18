using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace FotoGeotagger;

// Neue Oberfläche (Vorschau): Dieselben Bedienelemente, anders angeordnet.
// Oben drei Ansichten (Orte setzen, Aufräumen, Meine Orte), Ordnerleiste, Detailleiste rechts, Befehlssuche mit Strg K.
// Wird beim Start aufgebaut, wenn in den Optionen eingeschaltet (Neustart nötig). Die alte Oberfläche bleibt unverändert.
public partial class MainWindow
{
    private enum UiMode { Orte, Aufraeumen, Archiv }

    private const string PlacesModeName = "Meine Orte";

    private bool _modern;
    private UiMode _mode = UiMode.Orte;
    private double _orteWidth = 620;
    private readonly Dictionary<UiMode, ToggleButton> _modeButtons = new();
    private Grid? _rightGrid;
    private Border? _leftBorder, _oldPlaceBorder, _cleanPanel, _placesPanel, _sideBar;
    private GridSplitter? _sideSplitter;
    private FrameworkElement? _sideBody, _sideTitle;
    private Button? _sideToggle;
    private double _sideWidth = 310;
    private bool _sideCollapsed;
    private Button? _modernTrash, _cmdButton;
    private TextBlock? _ortName, _ortState, _ortCoords, _nameExample;
    private StackPanel? _ortEdit;

    private Brush Res(string key) => (Brush)FindResource(key);

    private void ApplyModernLayout()
    {
        _modern = true;
        Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF7));
        var root = (Grid)Content;
        var headerBorder = root.Children.OfType<Border>().First(b => Grid.GetRow(b) == 0);
        var headerGrid = (Grid)headerBorder.Child;

        // ---- Kopfleiste: Titel, drei Ansichten, Befehlssuche, Optionen ----
        ((FrameworkElement)Step1.Parent).Visibility = Visibility.Collapsed;
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock { Text = "Foto-Geotagger", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 22, 0) });
        var seg = new Border { Background = new SolidColorBrush(Color.FromRgb(0xEC, 0xEE, 0xF1)), CornerRadius = new CornerRadius(10), Padding = new Thickness(3) };
        var segPanel = new StackPanel { Orientation = Orientation.Horizontal };
        seg.Child = segPanel;
        foreach (var (m, text) in new[] { (UiMode.Orte, "Orte setzen"), (UiMode.Aufraeumen, "Aufräumen"), (UiMode.Archiv, PlacesModeName) })
        {
            var tb = new ToggleButton { Content = text, Template = SegTemplate(), Margin = new Thickness(0, 0, 2, 0), Cursor = Cursors.Hand, FocusVisualStyle = null };
            var mode = m;
            tb.Click += (_, _) => SetMode(mode);
            _modeButtons[m] = tb;
            segPanel.Children.Add(tb);
        }
        left.Children.Add(seg);
        Grid.SetColumn(left, 0);
        headerGrid.Children.Add(left);

        headerGrid.Children.Remove(OptionsButton);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _cmdButton = new Button { Content = "⌕  Befehle   Strg K", Padding = new Thickness(12, 4, 12, 4), ToolTip = "Alle Funktionen per Tippen suchen (Strg K)" };
        _cmdButton.Click += (_, _) => OpenPalette();
        right.Children.Add(_cmdButton);
        OptionsButton.Margin = new Thickness(8, 0, 0, 0);
        right.Children.Add(OptionsButton);
        Grid.SetColumn(right, 1);
        headerGrid.Children.Add(right);

        // ---- Ordnerleiste über die ganze Breite: Quelle | Ziel ----
        var leftBorder = BodyGrid.Children.OfType<Border>().First(b => Grid.GetColumn(b) == 0);
        _leftBorder = leftBorder;
        var leftInner = (Grid)leftBorder.Child;
        leftInner.Children.Remove(FolderGrid);
        leftInner.RowDefinitions[0].Height = new GridLength(0);
        FolderGrid.ColumnDefinitions.Clear();
        FolderGrid.RowDefinitions.Clear();
        foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            FolderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        FolderGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        FolderGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (UIElement c in FolderGrid.Children)
        {
            int r = Grid.GetRow(c), col = Grid.GetColumn(c);
            if (r == 1) { Grid.SetRow(c, 0); Grid.SetColumn(c, col + 4); }
            else if (r == 2) { Grid.SetRow(c, 1); Grid.SetColumn(c, 5); Grid.SetColumnSpan(c, 2); }
        }
        TargetLabel.Margin = new Thickness(28, 0, 10, 0);
        TargetBox.Margin = new Thickness(0);
        TargetBrowse.Margin = new Thickness(6, 0, 0, 0);
        FolderGrid.Margin = new Thickness(0);
        var strip = new Border { Background = Brushes.White, BorderBrush = Res("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(14, 8, 14, 8), Child = FolderGrid };
        root.Children.Remove(headerBorder);
        var top = new StackPanel();
        top.Children.Add(headerBorder);
        top.Children.Add(strip);
        Grid.SetRow(top, 0);
        root.Children.Add(top);

        // ---- Detailleiste rechts: Ort, Datum, Name ----
        _rightGrid = BodyGrid.Children.OfType<Grid>().First(g => Grid.GetColumn(g) == 2);
        DependencyObject p = StateBox;
        while (p != null && !(p is Border b0 && b0.Parent == _rightGrid)) p = VisualTreeHelper.GetParent(p) is { } vp ? vp : LogicalTreeHelper.GetParent(p);
        _oldPlaceBorder = (Border)p!;
        var datePanel = (Panel)DatePick.Parent;
        var dateCaption = ((Panel)datePanel.Parent).Children.OfType<TextBlock>().First();
        ((Panel)datePanel.Parent).Children.Remove(dateCaption);
        ((Panel)datePanel.Parent).Children.Remove(datePanel);
        var stateStack = (StackPanel)StateBox.Parent;
        var placeStack = (StackPanel)PlaceBox.Parent;
        ((Panel)stateStack.Parent).Children.Remove(stateStack);
        ((Panel)placeStack.Parent).Children.Remove(placeStack);
        _oldPlaceBorder.Visibility = Visibility.Collapsed;

        _ortName = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        _ortState = new TextBlock { Foreground = Res("Muted"), FontSize = 13 };
        _ortCoords = new TextBlock { Foreground = Res("Muted"), FontSize = 11.5, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        var change = new TextBlock { Text = "Ändern", Foreground = Res("Accent"), Cursor = Cursors.Hand, Margin = new Thickness(0, 8, 0, 0), ToolTip = "Bundesland und Ort von Hand anpassen (sie gehen in Dateiname, Ordner und Stichwörter ein)" };
        _ortEdit = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        stateStack.Margin = new Thickness(0, 0, 0, 6);
        _ortEdit.Children.Add(stateStack);
        _ortEdit.Children.Add(placeStack);
        change.MouseLeftButtonUp += (_, _) =>
        {
            _ortEdit.Visibility = _ortEdit.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            change.Text = _ortEdit.Visibility == Visibility.Visible ? "Fertig" : "Ändern";
        };
        var ortBody = new StackPanel();
        foreach (UIElement u in new UIElement[] { _ortName, _ortState, _ortCoords, change, _ortEdit }) ortBody.Children.Add(u);

        dateCaption.TextWrapping = TextWrapping.Wrap;
        dateCaption.Text = "Gilt zusammen mit dem Ort für alle markierten Fotos";
        var dateBody = new StackPanel();
        dateBody.Children.Add(dateCaption);
        dateBody.Children.Add(datePanel);

        _nameExample = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
        var nameBody = new StackPanel();
        nameBody.Children.Add(_nameExample);
        nameBody.Children.Add(new TextBlock { Text = "Das Namensformat stellst du unter Optionen ein.", Foreground = Res("Muted"), FontSize = 11, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });

        var side = new StackPanel { Margin = new Thickness(12, 12, 12, 12) };
        side.Children.Add(Card("ORT", ortBody));
        side.Children.Add(Card("AUFNAHMEDATUM", dateBody));
        side.Children.Add(Card("NEUER DATEINAME", nameBody));
        _sideWidth = Math.Clamp(_settings.SideWidth, 240, 560);
        _sideCollapsed = _settings.SideCollapsed;
        var sideScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = side };
        _sideBody = sideScroll;
        _sideTitle = new TextBlock { Text = "Details", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        _sideToggle = new Button { Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(4), Background = Brushes.Transparent, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, Cursor = Cursors.Hand };
        System.Windows.Automation.AutomationProperties.SetName(_sideToggle, "Detailleiste ein- oder ausklappen");
        _sideToggle.Click += (_, _) => { _sideCollapsed = !_sideCollapsed; ApplySideState(); };
        var sideHead = new DockPanel { Height = 34 };
        DockPanel.SetDock(_sideToggle, Dock.Right);
        sideHead.Children.Add(_sideToggle);
        sideHead.Children.Add(_sideTitle);
        var sideGrid = new Grid();
        sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sideGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(sideScroll, 1);
        sideGrid.Children.Add(sideHead);
        sideGrid.Children.Add(sideScroll);
        _sideBar = new Border { Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF7)), BorderBrush = Res("Line"), BorderThickness = new Thickness(1, 0, 0, 0), Child = sideGrid };
        BodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_sideWidth), MinWidth = 240, MaxWidth = 560 });
        Grid.SetColumn(_sideBar, 3);
        BodyGrid.Children.Add(_sideBar);
        _sideSplitter = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndCurrent, Cursor = Cursors.SizeWE, ToolTip = "Ziehen, um die Detailleiste breiter oder schmaler zu machen" };
        Grid.SetColumn(_sideSplitter, 3);
        BodyGrid.Children.Add(_sideSplitter);
        Closing += (_, _) =>
        {
            if (!_sideCollapsed && _sideBar.IsVisible && BodyGrid.ColumnDefinitions[3].ActualWidth >= 240) _sideWidth = BodyGrid.ColumnDefinitions[3].ActualWidth;
            _settings.SideWidth = _sideWidth;
            _settings.SideCollapsed = _sideCollapsed;
        };

        // ---- Ansicht Aufräumen: die Karten aus dem Aufräumen-Fenster ----
        var cb = (Border)CleanPopup.Child;
        CleanPopup.Child = null;
        cb.Width = double.NaN; cb.MaxWidth = 560; cb.Margin = new Thickness(0); cb.HorizontalAlignment = HorizontalAlignment.Left; cb.VerticalAlignment = VerticalAlignment.Top;
        cb.BorderBrush = Res("Line"); cb.Padding = new Thickness(18);
        var cleanStack = (StackPanel)cb.Child;
        cleanStack.Children.Insert(2, new TextBlock
        {
            Text = "Die beste Fassung bleibt immer: höchste Auflösung, dann Schärfe, Dateigröße, GPS und Datum. Vorgeschlagen werden nur eindeutig schlechtere Bilder. Die Funde erscheinen links in der Liste, markiert zum Löschen.",
            TextWrapping = TextWrapping.Wrap, Foreground = Res("Muted"), FontSize = 12.5, Margin = new Thickness(0, 0, 0, 10)
        });
        _cleanPanel = new Border { Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF7)), Visibility = Visibility.Collapsed, Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Grid { Margin = new Thickness(24), Children = { cb } } } };
        Grid.SetRow(_cleanPanel, 0); Grid.SetRowSpan(_cleanPanel, 4);
        _rightGrid.Children.Add(_cleanPanel);

        // ---- Ansicht Meine Orte: die Ortsliste aus dem Archiv-Fenster ----
        var pb = (Border)PlacesPopup.Child;
        PlacesPopup.Child = null;
        var oldStack = (StackPanel)pb.Child;
        var items = oldStack.Children.Cast<UIElement>().ToList();
        oldStack.Children.Clear();
        var pg = new Grid();
        for (int i = 0; i < 5; i++) pg.RowDefinitions.Add(new RowDefinition { Height = i == 3 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        for (int i = 0; i < items.Count && i < 5; i++) { Grid.SetRow(items[i], i); pg.Children.Add(items[i]); }
        PlacesList.Height = double.NaN;
        pb.Child = pg;
        pb.Width = double.NaN; pb.Margin = new Thickness(12); pb.BorderBrush = Res("Line");
        _placesPanel = pb;
        _placesPanel.Visibility = Visibility.Collapsed;
        Grid.SetColumn(_placesPanel, 0);
        BodyGrid.Children.Add(_placesPanel);
        CleanButton.Click -= Clean_Click;
        CleanButton.Click += (_, _) => SetMode(UiMode.Aufraeumen);
        ArchiveChip.Click -= ArchiveChip_Click;
        ArchiveChip.Click += (_, _) => SetMode(UiMode.Archiv);
        PlacesUseButton.Click += (_, _) => { if (_mode == UiMode.Archiv) SetMode(UiMode.Orte); };

        // ---- Aktionsleiste unten: Papierkorb als Hauptaktion in der Ansicht Aufräumen ----
        _modernTrash = new Button
        {
            Content = "Löschen", Padding = new Thickness(22, 10, 22, 10), FontWeight = FontWeights.SemiBold, Visibility = Visibility.Collapsed,
            Background = new SolidColorBrush(Color.FromRgb(0xA3, 0x2D, 0x2D)), Foreground = Brushes.White,
            ToolTip = "Markierte Fotos in den Windows-Papierkorb verschieben (Entf-Taste). Dort lassen sie sich wiederherstellen."
        };
        _modernTrash.Click += Trash_Click;
        ((Panel)ApplyButton.Parent).Children.Add(_modernTrash);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; OpenPalette(); }
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) => SyncModern();
        timer.Start();

        _orteWidth = BodyGrid.ColumnDefinitions[0].Width.IsAbsolute ? Math.Clamp(BodyGrid.ColumnDefinitions[0].Width.Value, 600, 720) : 620;
        SetMode(UiMode.Orte);
        SyncModern();
    }

    // Detailleiste: Breite (ziehbar) und eingeklappt (schmaler Streifen mit Pfeil).
    private void ApplySideState()
    {
        if (_sideBar == null || _sideSplitter == null) return;
        bool orte = _mode == UiMode.Orte;
        var col = BodyGrid.ColumnDefinitions[3];
        if (!orte) { col.MinWidth = 0; col.MaxWidth = double.PositiveInfinity; col.Width = new GridLength(0); _sideSplitter.Visibility = Visibility.Collapsed; return; }
        if (_sideCollapsed)
        {
            col.MinWidth = 0; col.MaxWidth = 38; col.Width = new GridLength(38);
            _sideBody!.Visibility = Visibility.Collapsed; _sideTitle!.Visibility = Visibility.Collapsed;
            _sideSplitter.Visibility = Visibility.Collapsed;
            _sideToggle!.Content = "‹"; _sideToggle.ToolTip = "Detailleiste ausklappen";
        }
        else
        {
            col.MaxWidth = 560; col.MinWidth = 240; col.Width = new GridLength(Math.Clamp(_sideWidth, 240, 560));
            _sideBody!.Visibility = Visibility.Visible; _sideTitle!.Visibility = Visibility.Visible;
            _sideSplitter.Visibility = Visibility.Visible;
            _sideToggle!.Content = "›"; _sideToggle.ToolTip = "Detailleiste einklappen";
        }
    }

    private Border Card(string head, UIElement body)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = head, Style = (Style)FindResource("GroupHead"), Margin = new Thickness(0, 0, 0, 8) });
        sp.Children.Add(body);
        return new Border { Background = Brushes.White, BorderBrush = Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 14, 14), Margin = new Thickness(0, 0, 0, 10), Child = sp };
    }

    private static ControlTemplate SegTemplate() => (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ToggleButton'>" +
        "<Border x:Name='B' CornerRadius='8' Padding='16,6' Background='Transparent'>" +
        "<ContentPresenter x:Name='C' HorizontalAlignment='Center' VerticalAlignment='Center' TextElement.Foreground='#5B6470'/></Border>" +
        "<ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Background' Value='#E1E4E8'/></Trigger>" +
        "<Trigger Property='IsChecked' Value='True'><Setter TargetName='B' Property='Background' Value='White'/>" +
        "<Setter TargetName='C' Property='TextElement.Foreground' Value='#111111'/><Setter TargetName='C' Property='TextElement.FontWeight' Value='SemiBold'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>");

    private void SetMode(UiMode m)
    {
        if (!_modern || _rightGrid == null || _leftBorder == null) return;
        if (m == UiMode.Archiv && string.IsNullOrWhiteSpace(_settings.ArchiveFolder))
        {
            foreach (var kv in _modeButtons) kv.Value.IsChecked = kv.Key == _mode;
            ArchiveBrowse_Click(this, new RoutedEventArgs());
            return;
        }
        if (_mode == UiMode.Orte && _leftBorder.IsVisible && BodyGrid.ColumnDefinitions[0].ActualWidth >= 300) _orteWidth = BodyGrid.ColumnDefinitions[0].ActualWidth;
        if (_mode == UiMode.Orte && _sideBar != null && _sideBar.IsVisible && !_sideCollapsed && BodyGrid.ColumnDefinitions[3].ActualWidth >= 240) _sideWidth = BodyGrid.ColumnDefinitions[3].ActualWidth;
        if (_mode == UiMode.Archiv && m != UiMode.Archiv) PlacesPopup_Closed(null, EventArgs.Empty);
        _mode = m;
        foreach (var kv in _modeButtons) kv.Value.IsChecked = kv.Key == m;

        bool orte = m == UiMode.Orte, clean = m == UiMode.Aufraeumen, arch = m == UiMode.Archiv;
        BodyGrid.ColumnDefinitions[0].Width = new GridLength(clean ? 760 : arch ? 440 : _orteWidth);
        _sideBar!.Visibility = orte ? Visibility.Visible : Visibility.Collapsed;
        ApplySideState();
        _leftBorder.Visibility = arch ? Visibility.Collapsed : Visibility.Visible;
        _placesPanel!.Visibility = arch ? Visibility.Visible : Visibility.Collapsed;
        _cleanPanel!.Visibility = clean ? Visibility.Visible : Visibility.Collapsed;
        foreach (UIElement c in _rightGrid.Children)
            if (c != _cleanPanel && c != _oldPlaceBorder) c.Visibility = clean ? Visibility.Collapsed : Visibility.Visible;
        ApplyButton.Visibility = orte ? Visibility.Visible : Visibility.Collapsed;
        UndoButton.Visibility = arch ? Visibility.Collapsed : Visibility.Visible;
        _modernTrash!.Visibility = clean ? Visibility.Visible : Visibility.Collapsed;

        if (clean) { Clean_Click(this, new RoutedEventArgs()); CleanPopup.IsOpen = false; }
        if (arch)
        {
            _allPlaces = BuildPlaces(_archiveEntries);
            PlacesFilter.Text = "";
            RenderPlaces();
            PlacesFilter.Focus();
            _ = ResolvePlaceNamesAsync();
        }
        SyncModern();
    }

    // Hält Ortsanzeige, Namensbeispiel und Papierkorb-Button aktuell.
    private void SyncModern()
    {
        if (!_modern) return;
        string coords = CoordText.Text ?? "";
        bool has = coords.Length > 0 && !coords.StartsWith("noch keiner", StringComparison.OrdinalIgnoreCase);
        string st = (StateBox.Text ?? "").Trim(), pl = (PlaceBox.Text ?? "").Trim();
        _ortName!.Text = !has ? "Noch kein Ort gesetzt" : pl.Length > 0 ? pl : st.Length > 0 ? st : "Ort gesetzt";
        _ortState!.Text = has && pl.Length > 0 ? st : "";
        _ortState.Visibility = _ortState.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _ortCoords!.Text = has ? coords : "Auf die Karte klicken oder oben einen Ort suchen.";
        _nameExample!.Text = ExampleRun.Text;
        if (_modernTrash != null)
        {
            _modernTrash.Content = TrashButton.Content ?? "Löschen";
            _modernTrash.IsEnabled = TrashButton.Visibility == Visibility.Visible;
        }
    }

    // ---- Befehlssuche (Strg K) ----
    private sealed record Cmd(string Title, string Group, Action Run) { public string Label => Title + "   ·   " + Group; }

    private List<Cmd> BuildCommands()
    {
        var e = new RoutedEventArgs();
        return new List<Cmd>
        {
            new("Ansicht: Orte setzen", "Ansicht", () => SetMode(UiMode.Orte)),
            new("Ansicht: Aufräumen", "Ansicht", () => SetMode(UiMode.Aufraeumen)),
            new("Ansicht: " + PlacesModeName, "Ansicht", () => SetMode(UiMode.Archiv)),
            new("Quellordner wählen", "Ordner", () => BrowseSource_Click(this, e)),
            new("Zielordner wählen", "Ordner", () => BrowseTarget_Click(this, e)),
            new("Detailleiste ein- oder ausklappen", "Ansicht", () => { if (_mode == UiMode.Orte) { _sideCollapsed = !_sideCollapsed; ApplySideState(); } }),
            new("Alle Fotos markieren", "Auswahl", () => MenuSelectAll_Click(this, e)),
            new("Markierung aufheben", "Auswahl", () => MenuSelectNone_Click(this, e)),
            new("Standort auf markierte Fotos anwenden", "Schreiben", () => Apply_Click(this, e)),
            new("Letzten Lauf rückgängig machen", "Schreiben", () => Undo_Click(this, e)),
            new("Datum auf markierte Fotos übertragen", "Datum", () => DateToChecked_Click(this, e)),
            new("Datum auf unbekannt setzen", "Datum", () => DateUnknown_Click(this, e)),
            new("Karte auf den Pin zoomen", "Karte", () => ZoomCurrent_Click(this, e)),
            new("Pin entfernen", "Karte", () => RemovePin_Click(this, e)),
            new("Alle Orte auf der Karte zeigen", "Karte", () => ZoomArchive_Click(this, e)),
            new("Favoriten", "Karte", () => Favorites_Click(this, e)),
            new("Exakte Duplikate suchen", "Aufräumen", () => { SetMode(UiMode.Aufraeumen); CleanCard_Exact(this, e); }),
            new("Ähnliche Bilder suchen", "Aufräumen", () => { SetMode(UiMode.Aufraeumen); CleanCard_Similar(this, e); }),
            new("Wenig wertvolle Bilder suchen", "Aufräumen", () => { SetMode(UiMode.Aufraeumen); CleanCard_Low(this, e); }),
            new("Markierte Fotos in den Papierkorb", "Aufräumen", () => Trash_Click(this, e)),
            new("Optionen öffnen", "Programm", () => Options_Click(this, e)),
            new("Zwischenspeicher leeren", "Programm", () => ClearCache_Click(this, e)),
            new("Anleitung", "Programm", () => Help_Click(this, e)),
            new("Protokoll öffnen", "Programm", () => OpenLog_Click(this, e)),
            new("Nach Update suchen", "Programm", () => CheckUpdate_Click(this, e)),
        };
    }

    private void OpenPalette()
    {
        var cmds = BuildCommands();
        var box = new TextBox { Margin = new Thickness(10, 10, 10, 6), FontSize = 14, Padding = new Thickness(8, 6, 8, 6), ToolTip = "Befehl eintippen, Enter führt ihn aus" };
        var list = new ListBox { MaxHeight = 360, BorderThickness = new Thickness(0), Margin = new Thickness(6, 0, 6, 8), DisplayMemberPath = "Label" };
        var popup = new Popup { PlacementTarget = (UIElement?)_cmdButton ?? this, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
        void Refresh()
        {
            string q = box.Text.Trim();
            list.ItemsSource = cmds.Where(c => q.Length == 0 || c.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Group.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            list.SelectedIndex = list.Items.Count > 0 ? 0 : -1;
        }
        void Run()
        {
            if (list.SelectedItem is not Cmd c) return;
            popup.IsOpen = false;
            Dispatcher.BeginInvoke(c.Run);
        }
        box.TextChanged += (_, _) => Refresh();
        box.PreviewKeyDown += (_, ev) =>
        {
            if (ev.Key == Key.Down) { list.SelectedIndex = Math.Min(list.Items.Count - 1, list.SelectedIndex + 1); list.ScrollIntoView(list.SelectedItem); ev.Handled = true; }
            else if (ev.Key == Key.Up) { list.SelectedIndex = Math.Max(0, list.SelectedIndex - 1); list.ScrollIntoView(list.SelectedItem); ev.Handled = true; }
            else if (ev.Key == Key.Enter) { Run(); ev.Handled = true; }
            else if (ev.Key == Key.Escape) { popup.IsOpen = false; ev.Handled = true; }
        };
        list.MouseDoubleClick += (_, _) => Run();
        var sp = new StackPanel();
        sp.Children.Add(box);
        sp.Children.Add(list);
        popup.Child = new Border { Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(0xBD, 0xBD, 0xBD)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Width = 500, Margin = new Thickness(0, 4, 8, 8), Child = sp };
        popup.Opened += (_, _) => box.Focus();
        Refresh();
        popup.IsOpen = true;
    }

    // ---- Umschalten in den Optionen ----
    private void NewUi_Click(object sender, RoutedEventArgs e)
    {
        bool on = NewUiBox.IsChecked == true;
        if (on == _settings.NewUi) return;
        _settings.NewUi = on;
        _settings.Save();
        var r = MessageBox.Show(this, (on ? "Die neue Oberfläche wird nach einem Neustart angezeigt." : "Die alte Oberfläche wird nach einem Neustart angezeigt.") +
            "\n\nJetzt neu starten? Nicht gespeicherte Auswahl geht dabei verloren, deine Fotos bleiben unverändert.", "Oberfläche wechseln", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) { StatusText.Text = "Die Umstellung gilt ab dem nächsten Start."; return; }
        try
        {
            string? exe = Environment.ProcessPath;
            if (exe != null) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            Application.Current.Shutdown();
        }
        catch (Exception ex) { StatusText.Text = "Neustart nicht möglich: " + ex.Message + " – bitte das Programm selbst neu starten."; }
    }
}
