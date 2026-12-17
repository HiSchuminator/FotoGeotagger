using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FotoGeotagger;

// Großansicht mit Zoom (Mausrad, +/-), Verschieben (Ziehen, Pfeiltasten), Doppelklick/0 = einpassen, 1 = 100 %, Bild auf/ab = nächstes Foto, Esc = schließen.
public class ImageViewer : Window
{
    private readonly Image _img;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _move = new();
    private readonly Grid _host;
    private readonly TextBlock _info;
    private double _fit = 1;
    private Point _dragFrom;
    private bool _dragging;
    private bool _fitted = true;

    private readonly Func<int, (string Title, BitmapSource? Image)>? _provider;
    private readonly int _count;
    private int _index;

    // provider/count/index: Blättern durch die Fotoliste (Bild-auf/-ab oder Pfeil links/rechts bei eingepasstem Bild).
    public ImageViewer(Window owner, string title, BitmapSource source,
                       Func<int, (string Title, BitmapSource? Image)>? provider = null, int count = 1, int index = 0)
    {
        _provider = provider; _count = count; _index = index;
        Owner = owner;
        Title = title;
        Width = SystemParameters.WorkArea.Width * 0.9;
        Height = SystemParameters.WorkArea.Height * 0.9;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brushes.Black;

        _img = new Image { Source = source, Stretch = Stretch.Fill, Width = source.PixelWidth * 96.0 / source.DpiX, Height = source.PixelHeight * 96.0 / source.DpiY, RenderTransformOrigin = new Point(0.5, 0.5) };
        RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.HighQuality);
        var group = new TransformGroup();
        group.Children.Add(_scale);
        group.Children.Add(_move);
        _img.RenderTransform = group;

        _info = new TextBlock { Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        _host = new Grid { ClipToBounds = true, Background = Brushes.Black };
        // Canvas ohne Größe in der Fenstermitte: das Bild wird dort nicht auf Fenstergröße gestutzt.
        var canvas = new Canvas { Width = 0, Height = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Canvas.SetLeft(_img, -_img.Width / 2);
        Canvas.SetTop(_img, -_img.Height / 2);
        canvas.Children.Add(_img);
        _host.Children.Add(canvas);
        _host.Children.Add(_info);
        Content = _host;

        _host.SizeChanged += (_, _) => { if (_fitted) FitToWindow(); };
        _host.MouseWheel += (_, e) => ZoomAt(e.GetPosition(_host), e.Delta > 0 ? 1.15 : 1 / 1.15);
        _host.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { FitToWindow(); return; }
            _dragging = true; _dragFrom = e.GetPosition(_host); _host.CaptureMouse(); _host.Cursor = Cursors.SizeAll;
        };
        _host.MouseMove += (_, e) =>
        {
            if (!_dragging) return;
            var p = e.GetPosition(_host);
            _move.X += p.X - _dragFrom.X; _move.Y += p.Y - _dragFrom.Y; _dragFrom = p;
        };
        _host.MouseLeftButtonUp += (_, _) => { _dragging = false; _host.ReleaseMouseCapture(); _host.Cursor = Cursors.Arrow; };
        KeyDown += OnKey;
    }

    private double ImgW => ((BitmapSource)_img.Source).PixelWidth * 96.0 / ((BitmapSource)_img.Source).DpiX;
    private double ImgH => ((BitmapSource)_img.Source).PixelHeight * 96.0 / ((BitmapSource)_img.Source).DpiY;

    private void FitToWindow()
    {
        if (_host.ActualWidth < 1 || _host.ActualHeight < 1) return;
        _fit = Math.Min(_host.ActualWidth / ImgW, _host.ActualHeight / ImgH);
        _scale.ScaleX = _scale.ScaleY = _fit;
        _move.X = _move.Y = 0;
        _fitted = true;
        UpdateInfo();
    }

    private void SetScale(double s, Point? around = null)
    {
        s = Math.Clamp(s, _fit * 0.5, 32);
        var c = around ?? new Point(_host.ActualWidth / 2, _host.ActualHeight / 2);
        // Punkt unter dem Mauszeiger bleibt beim Zoomen an seiner Stelle (Bildmitte = Mitte des Fensters + Verschiebung).
        double cx = _host.ActualWidth / 2 + _move.X, cy = _host.ActualHeight / 2 + _move.Y;
        double k = s / _scale.ScaleX;
        _move.X += (c.X - cx) * (1 - k);
        _move.Y += (c.Y - cy) * (1 - k);
        _scale.ScaleX = _scale.ScaleY = s;
        _fitted = s <= _fit * 1.001;
        if (_fitted) { _move.X = _move.Y = 0; }
        UpdateInfo();
    }

    private void ZoomAt(Point p, double factor) => SetScale(_scale.ScaleX * factor, p);

    private void UpdateInfo() =>
        _info.Text = $"{_scale.ScaleX * 100:0} %   ·   Mausrad = Zoom, Ziehen = Verschieben, Doppelklick = einpassen, 1 = 100 %, Bild auf/ab = nächstes Foto, Esc = schließen";

    private void Navigate(int dir)
    {
        if (_provider == null || _count < 2) return;
        for (int tries = 0; tries < _count; tries++)
        {
            _index = (_index + dir + _count) % _count;
            var (title, image) = _provider(_index);
            if (image == null) continue;
            Title = title;
            _img.Source = image;
            _img.Width = image.PixelWidth * 96.0 / image.DpiX;
            _img.Height = image.PixelHeight * 96.0 / image.DpiY;
            Canvas.SetLeft(_img, -_img.Width / 2);
            Canvas.SetTop(_img, -_img.Height / 2);
            FitToWindow();
            return;
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        const double step = 60;
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Add or Key.OemPlus: SetScale(_scale.ScaleX * 1.25); break;
            case Key.Subtract or Key.OemMinus: SetScale(_scale.ScaleX / 1.25); break;
            case Key.D0 or Key.NumPad0: FitToWindow(); break;
            case Key.D1 or Key.NumPad1: SetScale(1.0); break;
            case Key.PageUp: Navigate(-1); break;
            case Key.PageDown: Navigate(1); break;
            case Key.Left: if (_fitted) Navigate(-1); else _move.X += step; break;
            case Key.Right: if (_fitted) Navigate(1); else _move.X -= step; break;
            case Key.Up: _move.Y += step; break;
            case Key.Down: _move.Y -= step; break;
            default: return;
        }
        e.Handled = true;
    }
}
