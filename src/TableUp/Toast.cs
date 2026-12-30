using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TableUp;

/// <summary>
/// Krótkie komunikaty:
///  • ShowIn — "dymek" wewnątrz okna (np. "Zapisano 3 tabele"), na dole pośrodku, znika sam po kilku sekundach;
///  • NotifyWindow — osobne małe okienko w prawym dolnym rogu okna AutoCAD (powiadomienie po otwarciu rysunku).
/// </summary>
public static class Toast
{
    public enum Kind { Ok, Info, Warn }

    static Brush B(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }

    public static (Brush bg, Brush border, Brush fg) Colors(Kind k, bool dark) => k switch
    {
        Kind.Ok => dark ? (B("#1F4A3D"), B("#2F6650"), B("#B8F0D8")) : (B("#E3F4EE"), B("#9FD5BE"), B("#145C43")),
        Kind.Warn => dark ? (B("#3C3328"), B("#6B5530"), B("#F0C674")) : (B("#FFF4D6"), B("#F0D27A"), B("#7A5B00")),
        _ => dark ? (B("#1E2B3B"), B("#2E4763"), B("#B9DCFB")) : (B("#E8F2FC"), B("#B9D7F2"), B("#1F5F99")),
    };

    /// <summary>Dymek w oknie: host = Grid, który zajmuje całe okno (dymek kładziony na wierzch, nie zmienia układu).</summary>
    public static void ShowIn(Grid host, string text, Kind kind, bool dark, double seconds = 4.5)
    {
        var (bg, border, fg) = Colors(kind, dark);
        var box = new Border
        {
            Background = bg, BorderBrush = border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 9, 16, 9), Margin = new Thickness(0, 0, 0, 74),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.22 },
            IsHitTestVisible = false, Opacity = 0,
            Child = new TextBlock { Text = (kind == Kind.Ok ? "✓  " : kind == Kind.Warn ? "⚠  " : "") + text, Foreground = fg, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 640 }
        };
        Grid.SetRowSpan(box, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(box, Math.Max(1, host.ColumnDefinitions.Count));
        Panel.SetZIndex(box, 1000);
        host.Children.Add(box);
        var anim = new DoubleAnimationUsingKeyFrames();
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds + 0.6))));
        anim.Completed += (_, _) => host.Children.Remove(box);
        box.BeginAnimation(UIElement.OpacityProperty, anim);
    }
}

/// <summary>
/// Powiadomienie obok AutoCAD (prawy dolny róg jego okna): nie zabiera fokusu, zawsze na wierzchu, znika samo.
/// "Pokaż" — akcja podana przez wywołującego (LT: komenda do CAD przez WM_COPYDATA, wtyczka: panel).
/// </summary>
public sealed class NotifyWindow : Window
{
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);

    readonly System.Windows.Threading.DispatcherTimer _close = new() { Interval = TimeSpan.FromSeconds(14) };

    public NotifyWindow(string title, string text, IntPtr cad, bool dark, Toast.Kind kind, Action? onShow, string? button = null)
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight; FontFamily = new FontFamily("Segoe UI");
        Title = "TableUp";
        var (bg, border, fg) = Toast.Colors(kind, dark);
        Brush card = dark ? B("#1E2129") : Brushes.White, text1 = dark ? B("#ECEEF2") : B("#222222"), text2 = dark ? B("#C7CBD4") : B("#444444");

        var stack = new StackPanel { Width = 330 };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var x = new Button { Content = "✕", Width = 24, Height = 22, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                             Foreground = text2, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = Lang.S("panel.notify.close") };
        x.Click += (_, _) => Close();
        DockPanel.SetDock(x, Dock.Right);
        head.Children.Add(x);
        head.Children.Add(new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = fg, Margin = new Thickness(0, 2, 8, 2) });
        head.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = text1, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        stack.Children.Add(head);
        stack.Children.Add(new TextBlock { Text = text, FontSize = 12.5, Foreground = text2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 0, 0, 10) });
        if (onShow != null)
        {
            var btn = new Button { Content = button ?? Lang.S("panel.notify.show"), HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(14, 5, 14, 5),
                                   Background = bg, BorderBrush = border, Foreground = fg, Cursor = System.Windows.Input.Cursors.Hand, FontWeight = FontWeights.SemiBold };
            btn.Click += (_, _) => { Close(); onShow(); };
            stack.Children.Add(btn);
        }
        Content = new Border
        {
            Background = card, BorderBrush = border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 10, 12), Margin = new Thickness(12),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.28 },
            Child = stack
        };
        // przeciąganie za dowolne miejsce okienka (poza przyciskami); nowe położenie zapamiętane dla następnych powiadomień
        MouseLeftButtonDown += (_, e) =>
        {
            for (var d = e.OriginalSource as DependencyObject; d != null; d = VisualTreeHelper.GetParent(d))
                if (d is Button) return;
            try { DragMove(); } catch { }
            Settings.NotifyPos = $"{(int)Left};{(int)Top}";
        };
        Cursor = System.Windows.Input.Cursors.SizeAll;
        // najechanie myszą wstrzymuje znikanie
        MouseEnter += (_, _) => _close.Stop();
        MouseLeave += (_, _) => _close.Start();
        _close.Tick += (_, _) => Close();

        SourceInitialized += (_, _) =>
        {
            // WS_EX_NOACTIVATE: klik nie zabiera fokusu linii poleceń AutoCAD
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000);
        };
        Loaded += (_, _) =>
        {
            var wa = SystemParameters.WorkArea;
            double left = wa.Right - ActualWidth - 8, top = wa.Bottom - ActualHeight - 8;
            if (cad != IntPtr.Zero && GetWindowRect(cad, out var r) && r.R - r.L > 300)
            {
                var src = PresentationSource.FromVisual(this);
                double sx = src?.CompositionTarget?.TransformFromDevice.M11 ?? 1, sy = src?.CompositionTarget?.TransformFromDevice.M22 ?? 1;
                left = Math.Min(r.R * sx, wa.Right) - ActualWidth - 24;
                top = Math.Min(r.B * sy, wa.Bottom) - ActualHeight - 48;   // nad paskiem stanu AutoCAD
            }
            // użytkownik przesunął kiedyś powiadomienie — tam, o ile to miejsce jest nadal na ekranie (np. odłączony monitor)
            var p = Settings.NotifyPos.Split(';');
            if (p.Length == 2 && int.TryParse(p[0], out int sx0) && int.TryParse(p[1], out int sy0))
            {
                var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
                if (screen.Contains(new Point(sx0 + 40, sy0 + 20)) && screen.Contains(new Point(sx0 + ActualWidth - 40, sy0 + ActualHeight - 20)))
                { left = sx0; top = sy0; }
            }
            Left = left; Top = top;
            _close.Start();
        };
    }

    static Brush B(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
}
