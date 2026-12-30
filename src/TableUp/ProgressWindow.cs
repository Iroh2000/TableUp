using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace TableUp;

/// <summary>
/// Pasek postępu przy zapisie wielu tabel. CAD w czasie pętli LISP nie odświeża ekranu,
/// więc postęp pokazuje nasz proces: LISP po każdej tabeli zapisuje plik "i \t z \t nazwa", na końcu "done".
/// </summary>
public sealed class ProgressWindow : Window
{
    readonly TextBlock _title = new() { FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = B("#222") };
    readonly TextBlock _detail = new() { FontSize = 12, Foreground = B("#6A6A76"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) };
    readonly ProgressBar _bar = new() { Height = 8, Margin = new Thickness(0, 10, 0, 0), Foreground = B("#1E9E75"), Background = B("#ECECF2"), BorderThickness = new Thickness(0) };
    readonly long _owner;

    static SolidColorBrush B(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;

    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

    public ProgressWindow(long owner)
    {
        _owner = owner;
        Title = "TableUp";
        Width = 420; SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false;   // nie zabiera klawiatury z AutoCAD
        FontFamily = new FontFamily("Segoe UI");

        var head = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center,
                               Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/icon_2x2.png")) };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        head.Children.Add(icon);
        head.Children.Add(_title);
        var body = new StackPanel();
        body.Children.Add(head);
        body.Children.Add(_bar);
        body.Children.Add(_detail);
        Content = new Border
        {
            Margin = new Thickness(12), Padding = new Thickness(18, 14, 18, 14), CornerRadius = new CornerRadius(12),
            Background = Brushes.White, BorderBrush = B("#D6D6DE"), BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.25 },
            Child = body
        };
        Loaded += (_, _) => PlaceOverCad();
    }

    public void Set(string title, int done, int total, string name)
    {
        _title.Text = title;
        _bar.Maximum = Math.Max(total, 1);
        _bar.Value = Math.Min(done, total);
        _detail.Text = Lang.S("panel.progress.count", Math.Min(done + 1, total), total) + (name != "" ? " · " + name : "");
    }

    /// <summary>Na dole okna AutoCAD, na środku (jak pasek postępu CAD); bez uchwytu CAD — środek ekranu.</summary>
    void PlaceOverCad()
    {
        var h = (IntPtr)_owner;
        if (_owner != 0 && IsWindow(h) && GetWindowRect(h, out var r))
        {
            double k = 96.0 / Math.Max(GetDpiForWindow(h), 96u);
            Left = (r.Left + r.Right) / 2.0 * k - ActualWidth / 2;
            Top = r.Bottom * k - ActualHeight - 90;
        }
        else
        {
            Left = (SystemParameters.WorkArea.Width - ActualWidth) / 2;
            Top = SystemParameters.WorkArea.Height * 0.7;
        }
    }

    /// <summary>Usuwa stary plik postępu — przed zapisem wyniku dla LISP (inaczej stare "done" zamknęłoby okno od razu).</summary>
    public static void Reset(string file)
    {
        try { if (file != "") File.Delete(file); } catch { }
    }

    /// <summary>
    /// Śledzi zapis w CAD. Okno pokazuje się dopiero po chwili (szybki zapis = bez migania) i zamyka program,
    /// gdy LISP skończy, CAD zniknie albo przez 3 min nic się nie dzieje (np. błąd w LISP).
    /// </summary>
    public void Follow(string file, int total)
    {
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var start = DateTime.Now;
        var last = DateTime.Now;
        string prev = "";
        Set(Lang.S("panel.progress.writing"), 0, total, "");
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        t.Tick += (_, _) =>
        {
            string s = "";
            try
            {
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var rd = new StreamReader(fs);
                s = rd.ReadLine() ?? "";
            }
            catch { }
            if (s.Trim() == "done" || (_owner != 0 && !IsWindow((IntPtr)_owner)) || (DateTime.Now - last).TotalMinutes > 3)
            {
                t.Stop();
                Application.Current.Shutdown();
                return;
            }
            if (s != "" && s != prev)
            {
                prev = s;
                last = DateTime.Now;
                var p = s.Split('\t');
                if (p.Length >= 2 && int.TryParse(p[0], out int i) && int.TryParse(p[1], out int n))
                    Set(Lang.S("panel.progress.writing"), i, n, p.Length > 2 ? Hex.Decode(p[2]) : "");
            }
            if (!IsVisible && (DateTime.Now - start).TotalMilliseconds > 300) Show();
        };
        t.Start();
    }
}
