using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace TableUp;

/// <summary>
/// Okno "Kadr": cały obraz, na nim ramka w proporcjach miejsca (nagłówek albo tło okna).
/// Ramkę przesuwa się myszą, rozmiar — kółkiem myszy albo suwakiem "Powiększenie". Poza ramką przyciemnione.
/// Wynik: część obrazu (x, y, w, h w ułamkach 0–1) — Settings.SetCrop, MainWindow.Layered (Viewbox pędzla).
/// </summary>
public sealed class CropWindow : Window
{
    readonly double _aspect;                 // szerokość / wysokość miejsca na obraz
    readonly double _iw, _ih;                // obraz na ekranie (przeskalowany)
    readonly Canvas _canvas = new() { ClipToBounds = true, Cursor = Cursors.SizeAll };
    readonly Rectangle _frame = new() { Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
    readonly Rectangle _frame2 = new() { Stroke = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), StrokeThickness = 1, IsHitTestVisible = false };
    readonly Path _dim = new() { Fill = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), IsHitTestVisible = false };
    readonly Slider _zoom = new() { Minimum = 1, Maximum = 6, Width = 220, VerticalAlignment = VerticalAlignment.Center, SmallChange = 0.1, LargeChange = 0.5 };
    Rect _f;                                 // ramka na ekranie
    Point? _drag;                            // przesunięcie kursora względem lewego górnego rogu ramki
    bool _setting;

    public Rect? Result { get; private set; }

    public CropWindow(string path, double aspect, Rect? current, bool dark, string what)
    {
        _aspect = Math.Max(0.2, Math.Min(aspect, 40));
        Title = "TableUp — kadr obrazu: " + what;
        SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
        Brush bg = B(dark ? "#1E2129" : "#FFFFFF"), fg = B(dark ? "#ECEEF2" : "#222222"), sub = B(dark ? "#9AA3B5" : "#777784");
        Background = bg; Foreground = fg;

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        bmp.UriSource = new Uri(path);
        bmp.EndInit();
        bmp.Freeze();
        // obraz zmieszczony w 900 x 520
        double s = Math.Min(900 / bmp.Width, 520 / bmp.Height);
        _iw = bmp.Width * s; _ih = bmp.Height * s;
        _canvas.Width = _iw; _canvas.Height = _ih;
        _canvas.Children.Add(new Image { Source = bmp, Width = _iw, Height = _ih, Stretch = Stretch.Fill });
        _canvas.Children.Add(_dim);
        _canvas.Children.Add(_frame2);
        _canvas.Children.Add(_frame);

        var (mw, mh) = MaxFrame();
        if (current is { } c)
        {
            // zapisany kadr — dopasowany do proporcji miejsca (okno mogło zmienić rozmiar)
            double w = Math.Min(mw, c.Width * _iw);
            _f = new Rect(0, 0, w, w / _aspect);
            Center(new Point((c.X + c.Width / 2) * _iw, (c.Y + c.Height / 2) * _ih));
        }
        else { _f = new Rect(0, 0, mw, mh); Center(new Point(_iw / 2, _ih / 2)); }

        _canvas.MouseLeftButtonDown += (_, e) =>
        {
            var p = e.GetPosition(_canvas);
            // klik poza ramką: ramka skacze środkiem w to miejsce, potem można ciągnąć dalej
            if (!_f.Contains(p)) Center(p);
            _drag = new Point(p.X - _f.X, p.Y - _f.Y);
            _canvas.CaptureMouse();
        };
        _canvas.MouseMove += (_, e) =>
        {
            if (_drag is not { } d) return;
            var p = e.GetPosition(_canvas);
            _f.X = p.X - d.X; _f.Y = p.Y - d.Y;
            Clamp(); Redraw();
        };
        _canvas.MouseLeftButtonUp += (_, _) => { _drag = null; _canvas.ReleaseMouseCapture(); };
        _canvas.MouseWheel += (_, e) => _zoom.Value = Math.Max(_zoom.Minimum, Math.Min(_zoom.Maximum, _zoom.Value * (e.Delta > 0 ? 1.12 : 1 / 1.12)));
        _zoom.ValueChanged += (_, _) => { if (!_setting) Zoom(_zoom.Value); };

        var root = new StackPanel { Margin = new Thickness(18) };
        root.Children.Add(new TextBlock
        {
            Text = "Przesuń ramkę myszą tam, gdzie ma być widoczna część obrazu. Kółko myszy albo suwak — większy / mniejszy fragment " +
                   "(ramka ma proporcje miejsca w oknie: " + what + ").",
            Foreground = sub, TextWrapping = TextWrapping.Wrap, MaxWidth = Math.Max(_iw, 520), Margin = new Thickness(0, 0, 0, 10)
        });
        root.Children.Add(new Border { BorderBrush = B(dark ? "#343B4A" : "#D9D9E0"), BorderThickness = new Thickness(1), Child = _canvas, HorizontalAlignment = HorizontalAlignment.Left });
        var bottom = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var zoomRow = new StackPanel { Orientation = Orientation.Horizontal };
        zoomRow.Children.Add(new TextBlock { Text = "Powiększenie:", Foreground = fg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        zoomRow.Children.Add(_zoom);
        var reset = Btn("Środek", bg, fg); reset.Margin = new Thickness(14, 0, 0, 0);
        reset.Click += (_, _) => { var (w0, h0) = MaxFrame(); _f = new Rect(0, 0, w0, h0); Center(new Point(_iw / 2, _ih / 2)); };
        zoomRow.Children.Add(reset);
        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = Btn("Anuluj", bg, fg); cancel.IsCancel = true;
        var ok = Btn("OK", B("#1E9E75"), Brushes.White); ok.IsDefault = true; ok.Margin = new Thickness(10, 0, 0, 0);
        ok.Click += (_, _) => { Result = new Rect(_f.X / _iw, _f.Y / _ih, _f.Width / _iw, _f.Height / _ih); DialogResult = true; };
        btns.Children.Add(cancel); btns.Children.Add(ok);
        DockPanel.SetDock(btns, Dock.Right);
        bottom.Children.Add(btns);
        bottom.Children.Add(zoomRow);
        root.Children.Add(bottom);
        Content = root;
    }

    /// <summary>Największa ramka w proporcjach miejsca, która mieści się w obrazie.</summary>
    (double w, double h) MaxFrame() => _iw / _ih > _aspect ? (_ih * _aspect, _ih) : (_iw, _iw / _aspect);

    void Zoom(double z)
    {
        var c = new Point(_f.X + _f.Width / 2, _f.Y + _f.Height / 2);
        var (mw, mh) = MaxFrame();
        _f.Width = mw / z; _f.Height = mh / z;
        Center(c);
    }

    void Center(Point c)
    {
        _f.X = c.X - _f.Width / 2; _f.Y = c.Y - _f.Height / 2;
        Clamp(); Redraw();
    }

    void Clamp()
    {
        _f.X = Math.Max(0, Math.Min(_f.X, _iw - _f.Width));
        _f.Y = Math.Max(0, Math.Min(_f.Y, _ih - _f.Height));
    }

    void Redraw()
    {
        foreach (var r in new[] { _frame, _frame2 })
        {
            Canvas.SetLeft(r, _f.X); Canvas.SetTop(r, _f.Y); r.Width = _f.Width; r.Height = _f.Height;
        }
        _dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, _iw, _ih)), new RectangleGeometry(_f));
        var (mw, _) = MaxFrame();
        _setting = true;
        _zoom.Value = Math.Max(_zoom.Minimum, Math.Min(_zoom.Maximum, mw / _f.Width));
        _setting = false;
    }

    static Button Btn(string text, Brush bg, Brush fg) => new()
    {
        Content = text, Padding = new Thickness(16, 6, 16, 6), Background = bg, Foreground = fg, Cursor = Cursors.Hand
    };

    static Brush B(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
}
