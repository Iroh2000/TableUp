using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace TableUp;

/// <summary>
/// Jedno okno: po lewej lista tabel rysunku (☰ chowa), po prawej edycja zaznaczonej.
/// Zmiany w kilku tabelach zbierają się i trafiają do CAD przy "Zapisz" (zawsze też bieżąca tabela — świeże dane z Excela).
/// Bez --list: tryb jednej tabeli (np. nowa tabela) — bez listy.
/// </summary>
public partial class MainWindow : Window
{
    readonly Args _args;
    readonly Books _books = new();
    readonly bool _listMode;
    readonly List<LinkItem> _items = new();
    LinkItem? _current;

    string _file = "";
    bool _done;
    bool _loadingSheets;
    bool _dark;
    string _pendingRange = "", _pendingSheet = "";

    // skórka (motyw kolorystyczny, Skins.cs) — kolory nagłówka, tła, akcentu; _dark = jej baza (jasna / ciemna)
    Skin _skin = Skins.Get("fiolet", false);
    Brush Accent => Skins.B(_skin.Accent);

    public MainWindow(Args args)
    {
        _args = args;
        _listMode = args.List != "";
        InitializeComponent();
        // ikony wektorowe zamiast znaków czcionki (jeden rozmiar i grubość z ikonami listy)
        RefreshAllBtn.Content = Glyphs.Label(Glyphs.Refresh(), "Aktualizuj wszystko");
        OkBtn.Content = Glyphs.Label(Glyphs.Check(), "OK");
        NewLinkBtn.Content = Glyphs.Label(Glyphs.Plus(), "Nowe połączenie");
        // kolorowy folder jak w Eksploratorze (Glyphs.Folder): emoji 📁 WPF rysuje jednym kolorem (na Windows 10 cienki kontur),
        // a poprzedni płaski wektor był mały i niewyraźny (uwaga użytkownika, 2026-11-25)
        RelocateBtn.Content = Glyphs.Label(Glyphs.Folder(), "Zmień lokalizację pliku…");
        SettingsBtn.Content = Glyphs.Gear(Brushes.White, 16);
        // nie Setup.ThisVersion: Setup.cs nie jest współdzielony z wtyczką (TableUp.Cad) — AppInfo czyta wersję
        // z zestawu zawierającego to okno (exe albo wtyczka, każdy ma swój <Version> w csproj); "-test" = wydanie testowe.
        VersionText.Text = "v" + AppInfo.Label;
        if (AppInfo.IsTest)
        {
            VersionText.Foreground = Accent;
            VersionText.FontWeight = FontWeights.SemiBold;
            VersionText.ToolTip = "wersja testowa — tylko do sprawdzania, nie do rozsyłania";
        }
        Settings.Reload();
        _skin = Skins.Current(_args.CadTheme);
        _dark = _skin.Dark;
        ApplyMainTheme();
        ApplyScale();
        ChangeShowBox.IsChecked = Settings.ShowChanges;
        RootGrid.SizeChanged += (_, _) => UpdateCardClip();
        View.SelectionChanged += OnSelectionChanged;
        View.NewRangeModeChanged += OnNewRangeModeChanged;
        if (args.Shot == "") LoadUiState();

        // Nie ustawiamy okna AutoCAD jako właściciela: właściciel z innego procesu łączy kolejki wejścia,
        // a AutoCAD w tym czasie czeka w pętli DELAY -> nasze okno czarne i "tnie się".
        // Zamiast tego: gdy na wierzchu jest AutoCAD, nasze okno jest "zawsze na wierzchu"; przy innych programach — zwykłe.
        if (args.Owner != 0) WatchCad(new IntPtr(args.Owner));

        StateChanged += (_, _) => OnWindowStateChanged();
        Activated += (_, _) => ReloadIfSaved();   // wróciliśmy z Excela po zapisaniu pliku
        SourceInitialized += (_, _) =>
        {
            System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)?.AddHook(WndProc);
            OnWindowStateChanged();   // LoadUiState mógł już ustawić Maximized
        };

        Loaded += (_, _) =>
        {
            App.T("Loaded");
            Topmost = true;   // ma się pokazać nad oknem AutoCAD
            Activate();
            BringToFront();
            Topmost = false;
            // najpierw narysuj okno, potem wczytuj
            Dispatcher.BeginInvoke(Start, System.Windows.Threading.DispatcherPriority.Background);
            Dispatcher.BeginInvoke(AfterOpen, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        };
        Closing += (_, e) =>
        {
            if (_args.Shot != "") return;
            if (!_done && !Finish("none", null, refreshAll: false, saveCurrent: false, ask: true, closing: true)) { e.Cancel = true; return; }
            SaveUiState();
        };
        Closed += (_, _) => _books.Dispose();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    void WatchCad(IntPtr cad)
    {
        GetWindowThreadProcessId(cad, out uint cadPid);
        uint myPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        t.Tick += (_, _) =>
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return;
            GetWindowThreadProcessId(fg, out uint pid);
            if (pid == myPid) return;                 // nasze okno / nasz komunikat — bez zmian
            bool onCad = cadPid != 0 && pid == cadPid;
            if (Topmost != onCad) Topmost = onCad;
        };
        Loaded += (_, _) => t.Start();
        Closed += (_, _) => t.Stop();
    }

    /// <summary>Windows nie zawsze pozwala nowemu procesowi wyjść na wierzch — wymuszamy.</summary>
    void BringToFront()
    {
        try
        {
            var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            AllowSetForegroundWindow(-1);
            SetForegroundWindow(h);
            Focus();
        }
        catch { }
    }

    // ---------- położenie / rozmiar okna i stan listy między otwarciami ----------

    // %LOCALAPPDATA%, nie %TEMP%: rozmiar i położenie okna mają przetrwać ponowne uruchomienie komputera
    static string UiFile => System.IO.Path.Combine(Settings.Dir, "ui.txt");
    static string OldUiFile => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tableup_ui.txt");

    void SaveUiState()
    {
        try
        {
            var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            Directory.CreateDirectory(Settings.Dir);
            File.WriteAllText(UiFile, string.Join(";", new[] { b.Left, b.Top, b.Width, b.Height }.Select(v => ((int)v).ToString()))
                                      + ";" + (WindowState == WindowState.Maximized ? 1 : 0)
                                      + ";" + (SidePanel.Visibility == Visibility.Visible ? 1 : 0));
        }
        catch { }
    }

    bool? _savedSidebar;

    void LoadUiState()
    {
        try
        {
            var p = File.ReadAllText(File.Exists(UiFile) ? UiFile : OldUiFile).Split(';').Select(int.Parse).ToArray();
            var r = new Rect(p[0], p[1], p[2], p[3]);
            // tylko jeśli okno nadal mieści się na ekranach (np. po odłączeniu monitora)
            var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (r.Width >= MinWidth && r.Height >= MinHeight && screen.Contains(new Point(r.Left + 60, r.Top + 30)))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = r.Left; Top = r.Top; Width = r.Width; Height = r.Height;
                if (p[4] == 1) WindowState = WindowState.Maximized;
            }
            if (p.Length > 5) _savedSidebar = p[5] == 1;
        }
        catch { }
    }

    static Brush B(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }

    // ---------- jasny / ciemny motyw ----------

    // Motyw w Settings (settings.txt, przejmuje dawny theme.txt): light / dark / auto (jak AutoCAD — --cadtheme, bez niego jak Windows).
    // Przycisk w nagłówku przełącza jasny <-> ciemny na stałe; "jak w AutoCAD" — w ustawieniach (⚙).
    bool _themeAnimating;

    /// <summary>Przełącznik w nagłówku: ten sam kolor, jasny <-> ciemny (kolor — w ustawieniach).
    /// Jak w telefonach / Windows 11 — od razu i razem, ale płynnie (najpierw "mignięcie",
    /// gdy okno zmieniało się skokiem; potem "zwłoka", gdy okno czekało, aż suwak dojedzie):
    /// zrzut starego widoku na wierzchu (z "okienkiem" na przełącznik), nowy motyw pod spodem, zrzut wygasa ~0,45 s,
    /// a w tym samym czasie suwak jedzie ~0,35 s — widać go przez okienko.</summary>
    void Theme_Click(object s, RoutedEventArgs e)
    {
        if (_themeAnimating) return;
        _themeAnimating = true;
        bool wasDark = _dark;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var snap = Snapshot(ThemeBtn);
        long tSnap = sw.ElapsedMilliseconds;
        _skin = Skins.Get(_skin.Key, !_dark);
        _dark = _skin.Dark;
        Settings.ThemeMode = _dark ? "dark" : "light";
        ApplyMainTheme();
        RebuildList();   // kolory nazw / tła wierszy liczone na nowo (patrz Tc)
        App.T($"motyw: zrzut {tSnap} ms, przełączenie {sw.ElapsedMilliseconds - tSnap} ms");
        SetSwitchState(wasDark);           // przełącznik wraca na start i jedzie do nowego położenia
        AnimateSwitch(_skin, () => { if (snap == null) _themeAnimating = false; });
        if (snap == null) return;
        var anim = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(420))
        { EasingFunction = new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } };
        anim.Completed += (_, _) => { RootGrid.Children.Remove(snap); _themeAnimating = false; };
        snap.BeginAnimation(OpacityProperty, anim);
    }

    /// <summary>Zrzut całego okna (bez skali — VisualBrush), położony na wierzchu: pod nim przełącza się motyw, a on wygasa.
    /// hole — element, nad którym zrzut ma dziurę (przełącznik: jego ruch widać od razu, przez wygasający zrzut).</summary>
    Image? Snapshot(FrameworkElement? hole = null)
    {
        try
        {
            double w = RootGrid.ActualWidth, h = RootGrid.ActualHeight;
            if (w < 10 || h < 10) return null;
            // skala interfejsu (⚙ "wielkość interfejsu"): RootGrid ma własny LayoutTransform (ScaleTransform s,s),
            // który VisualBrush poniżej "widzi" razem z zawartością — bez odwrócenia go zrzut wychodził s razy mniejszy
            // niż w,h (treść w lewym górnym rogu, reszta przezroczysta), a dokładając zrzut jako dziecko RootGrid
            // (ten sam LayoutTransform) wychodziło s² — stąd przy skali != 100% "jedno okno mniejsze, drugie większe"
            // przy przejściu motywu
            double s = RootGrid.LayoutTransform is ScaleTransform st ? st.ScaleX : 1.0;
            if (s <= 0) s = 1.0;
            // pełna rozdzielczość, piksel w piksel z oknem: zmniejszony zrzut (75 %) po rozciągnięciu był rozmyty —
            // jasna linia na krawędzi i w rogach "świeciła", a tytuł przesuwał się o ułamek piksela
            double k = VisualTreeHelper.GetDpi(this).DpiScaleX * s;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                // tło karty (kolor albo obraz w tle) jest na RootGrid — zrzut ma je od razu (bez tła zrzut był przezroczysty
                // i nowe ciemne tło pojawiało się natychmiast, a wygasały tylko pola — wyglądało jak mignięcie)
                if (Math.Abs(s - 1) > 0.001)
                {
                    // odwrócenie LayoutTransform RootGrid: VisualBrush rysowany w (w*s, h*s) — jego "prawdziwym" rozmiarze
                    // na ekranie — po czym PushTransform(1/s) rozciąga to z powrotem na pełne w×h (lokalny układ RootGrid)
                    dc.PushTransform(new ScaleTransform(1 / s, 1 / s));
                    dc.DrawRectangle(new VisualBrush(RootGrid) { Stretch = Stretch.None }, null, new Rect(0, 0, w * s, h * s));
                    dc.Pop();
                }
                else
                    dc.DrawRectangle(new VisualBrush(RootGrid) { Stretch = Stretch.None }, null, new Rect(0, 0, w, h));
            }
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(w * k), (int)Math.Ceiling(h * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
            bmp.Render(dv);
            bmp.Freeze();
            // bez rozciągania (Stretch.None, DPI bitmapy = DPI okna) i przycięty do zaokrąglonej karty — nic nie wystaje poza ramkę okna
            double rr = CardRadius();
            var img = new Image { Source = bmp, Stretch = Stretch.None, IsHitTestVisible = false,
                                  HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                                  Clip = new RectangleGeometry(new Rect(0, 0, w, h), rr, rr) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
            Grid.SetRowSpan(img, Math.Max(1, RootGrid.RowDefinitions.Count));
            Panel.SetZIndex(img, 2000);
            if (hole != null && hole.ActualWidth > 0)
            {
                // maska: cały zrzut poza prostokątem elementu (we współrzędnych RootGrid — te same co zrzutu)
                var hr = hole.TransformToAncestor(RootGrid).TransformBounds(new Rect(0, 0, hole.ActualWidth, hole.ActualHeight));
                var geom = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, w, h)), new RectangleGeometry(hr, 6, 6));
                img.OpacityMask = new DrawingBrush(new GeometryDrawing(Brushes.Black, null, geom))
                {
                    Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h),
                    ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, w, h)
                };
            }
            RootGrid.Children.Add(img);
            return img;
        }
        catch { return null; }
    }

    // ---------- przełącznik jasny / ciemny w nagłówku ----------
    // Pigułka: słońce po lewej, księżyc po prawej; kółko-suwak jeździ (animacja) i zmienia kolor —
    // jasny: białe kółko na słońcu, ciemny: ciemne kółko na księżycu. Zamiast jednej ikony, która wyglądała jak koło zębate (ustawienia).
    readonly TranslateTransform _swT = new();
    readonly SolidColorBrush _swKnobBrush = new(Colors.White);
    // każda ikona w dwóch warstwach: wyraźna (na kółku) i przygaszona — przy przełączaniu przenikają się (opacity), bez skoku
    readonly ContentControl _swSunOn = SwIcon(true), _swSunOff = SwIcon(true), _swMoonOn = SwIcon(false), _swMoonOff = SwIcon(false);
    bool _swBuilt;
    const double SwW = 62, SwH = 30, SwKnob = 26, SwPad = 2;
    static readonly Color KnobLight = Colors.White, KnobDark = Color.FromRgb(0x1B, 0x1E, 0x27);

    static ContentControl SwIcon(bool left) => new()
    {
        HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
        Margin = left ? new Thickness(8, 0, 0, 0) : new Thickness(0, 0, 8, 0), IsHitTestVisible = false
    };

    /// <summary>Stan przełącznika bez animacji (start okna, zmiana w ustawieniach, koniec animacji).</summary>
    void UpdateThemeSwitch()
    {
        if (!_swBuilt)
        {
            var grid = new Grid { Width = SwW, Height = SwH };
            grid.Children.Add(new Border { CornerRadius = new CornerRadius(SwH / 2), Background = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)),
                                           BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderThickness = new Thickness(1) });
            grid.Children.Add(new Border
            {
                Width = SwKnob, Height = SwKnob, CornerRadius = new CornerRadius(SwKnob / 2), Background = _swKnobBrush,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(SwPad, 0, 0, 0),
                RenderTransform = _swT, IsHitTestVisible = false,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.35 }
            });
            foreach (var ic in new[] { _swSunOff, _swMoonOff, _swSunOn, _swMoonOn }) grid.Children.Add(ic);
            ThemeBtn.Content = grid;
            _swBuilt = true;
        }
        // wyraźna ikona: na białym kółku w kolorze nagłówka, na ciemnym — biała; przygaszona — półprzezroczysta biel
        var dim = new SolidColorBrush(Color.FromArgb(0xA8, 255, 255, 255));
        _swSunOn.Content = Glyphs.Sun(Skins.B(Skins.Get(_skin.Key, false).Header), 14);
        _swSunOff.Content = Glyphs.Sun(dim, 14);
        _swMoonOn.Content = Glyphs.Moon(Brushes.White, 14);
        _swMoonOff.Content = Glyphs.Moon(dim, 14);
        SetSwitchState(_dark);
        ThemeBtn.ToolTip = _dark ? "motyw ciemny — kliknij, żeby przełączyć na jasny" : "motyw jasny — kliknij, żeby przełączyć na ciemny";
    }

    /// <summary>Przełącznik w położeniu jasny / ciemny bez animacji (zatrzymane animacje + wartości).</summary>
    void SetSwitchState(bool dark)
    {
        _swT.BeginAnimation(TranslateTransform.XProperty, null);
        _swKnobBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        _swT.X = dark ? SwW - SwKnob - 2 * SwPad : 0;
        _swKnobBrush.Color = dark ? KnobDark : KnobLight;
        foreach (var (ic, on) in new[] { (_swSunOn, !dark), (_swSunOff, dark), (_swMoonOn, dark), (_swMoonOff, !dark) })
        {
            ic.BeginAnimation(OpacityProperty, null);
            ic.Opacity = on ? 1 : 0;
        }
    }

    /// <summary>Animacja przełącznika do motywu target; done — po dojechaniu suwaka (wtedy zmiana kolorów okna).</summary>
    void AnimateSwitch(Skin target, Action done)
    {
        // jak w telefonach: rusza od razu, hamuje miękko (EaseOut); EaseInOut ruszał tak wolno, że wyglądało na opóźnienie
        var dur = TimeSpan.FromMilliseconds(380);
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        bool dark = target.Dark;
        var move = new System.Windows.Media.Animation.DoubleAnimation(dark ? SwW - SwKnob - 2 * SwPad : 0, dur) { EasingFunction = ease };
        move.Completed += (_, _) => done();
        _swKnobBrush.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(dark ? KnobDark : KnobLight, dur) { EasingFunction = ease });
        foreach (var (ic, on) in new[] { (_swSunOn, !dark), (_swSunOff, dark), (_swMoonOn, dark), (_swMoonOff, !dark) })
            ic.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(on ? 1 : 0, dur) { EasingFunction = ease });
        _swT.BeginAnimation(TranslateTransform.XProperty, move);
    }

    void ApplyScale()
    {
        double s = Settings.Scale / 100.0;
        RootGrid.LayoutTransform = Math.Abs(s - 1) < 0.01 ? null : new ScaleTransform(s, s);
        UpdateCardClip();
    }

    void Settings_Click(object sender, RoutedEventArgs e)
    {
        // proporcje miejsc na obraz — ramka w oknie "Kadr" ma pokazać dokładnie to, co będzie widać
        double ha = HeaderBorder.ActualHeight > 0 ? HeaderBorder.ActualWidth / HeaderBorder.ActualHeight : 14;
        double wa = RootCard.ActualHeight > 0 ? RootCard.ActualWidth / RootCard.ActualHeight : 1.4;
        var w = new SettingsWindow(_dark, ha, wa) { Owner = this };
        int oldScale = Settings.Scale;
        var oldSep = Settings.Separators();
        if (w.ShowDialog() != true) return;
        Settings.Reload();
        _skin = Skins.Current(_args.CadTheme);
        _dark = _skin.Dark;
        ApplyMainTheme();
        ApplyScale();
        if (Settings.Scale != oldScale) ResizeForScale(Settings.Scale / (double)oldScale);
        ChangeShowBox.IsChecked = Settings.ShowChanges;
        if (Settings.Separators() != oldSep) ReloadExcel(force: true);   // inne liczby w podglądzie i w porównaniu z rysunkiem
        RebuildList();
        UpdateChanges(View.Selection);
        ShowToast(w.CommandChanged ? $"Zapisano ustawienia · komenda {CommandName.Current} — po ponownym uruchomieniu AutoCAD" : "Zapisano ustawienia", Toast.Kind.Ok);
    }

    /// <summary>Zmiana wielkości interfejsu: okno rośnie / maleje w tej samej proporcji (w granicach ekranu),
    /// żeby przy 125–150 % podgląd nie ścisnął się w tym samym oknie. Na całym ekranie — bez zmian.</summary>
    double _wantW, _wantH, _setW = -1, _setH = -1;

    void ResizeForScale(double ratio)
    {
        if (WindowState != WindowState.Normal) return;
        // obszar roboczy monitora, na którym stoi okno — nie SystemParameters.WorkArea (to tylko monitor główny:
        // okno z drugiego monitora przeskakiwało na pierwszy, sprawdzone w LT 2026-12-01)
        var wa = SystemParameters.WorkArea;
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var mi = new MONITORINFO { Size = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
            var src = PresentationSource.FromVisual(this);
            if (src?.CompositionTarget != null && GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref mi))
            {
                var m = src.CompositionTarget.TransformFromDevice;
                var tl = m.Transform(new Point(mi.Work.Left, mi.Work.Top));
                var br = m.Transform(new Point(mi.Work.Right, mi.Work.Bottom));
                wa = new Rect(tl, br);
            }
        }
        catch { }
        // rozmiar "chciany" (przed przycięciem do ekranu) — żeby 100 → 125 → 100 % wróciło do tego samego okna;
        // tylko jeśli użytkownik w międzyczasie sam nie zmienił rozmiaru
        bool ours = Math.Abs(Width - _setW) < 1 && Math.Abs(Height - _setH) < 1;
        double tw = (ours ? _wantW : Width) * ratio, th = (ours ? _wantH : Height) * ratio;
        double w = Math.Max(MinWidth, Math.Min(tw, wa.Width)), h = Math.Max(MinHeight, Math.Min(th, wa.Height));
        _wantW = tw; _wantH = th; _setW = w; _setH = h;
        // środek okna zostaje w miejscu, ale całe okno na ekranie
        double left = Left + (Width - w) / 2, top = Top + (Height - h) / 2;
        Left = Math.Max(wa.Left, Math.Min(left, wa.Right - w));
        Top = Math.Max(wa.Top, Math.Min(top, wa.Bottom - h));
        Width = w; Height = h;
    }

    /// <summary>Obraz w nagłówku (ustawienia ⚙): tło nagłówka = obraz + gradient w kolorze skórki (po lewej mocny — tytuł czytelny,
    /// po prawej słaby — obraz widać). Pędzel tła Border, więc obraz przycięty do zaokrąglonych rogów nagłówka.</summary>
    BitmapImage? _imgCache;
    string _imgCachePath = "";
    DateTime _imgCacheStamp;

    void ApplyHeaderImage()
    {
        // tło okna: domyślnie kolor skórki (zasób CardBg); obraz w tle ustawiany niżej
        RootGrid.SetResourceReference(Panel.BackgroundProperty, "CardBg");
        // obraz wbudowany ("wbudowany:klucz") rozpakowywany do pliku przy pierwszym użyciu — dalej wszystko działa na ścieżkach
        var path = Wallpapers.Resolve(Settings.HeaderImage);
        if (path == "" || !File.Exists(path)) return;   // bez obrazu: zwykłe kolory (ApplyMainTheme)
        try
        {
            // wczytany obraz pamiętany (ścieżka + data zapisu) — przełączanie motywu nie dekoduje go co raz od nowa
            // (to był główny koszt ~0,2 s "zawieszenia" przed animacją); nowy plik pod tą samą nazwą — inna data -> wczytany od nowa
            var stamp = File.GetLastWriteTimeUtc(path);
            if (_imgCache == null || _imgCachePath != path || _imgCacheStamp != stamp)
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;   // plik nie zostaje zablokowany
                // nowy obraz jest kopiowany pod tą samą nazwą (header.jpg) — bez tego WPF brał stary z pamięci,
                // obraz zmieniał się dopiero po ponownym otwarciu okna
                b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                b.UriSource = new Uri(path);
                b.EndInit();
                b.Freeze();
                _imgCache = b; _imgCachePath = path; _imgCacheStamp = stamp;
            }
            var bmp = _imgCache;
            var rect = new Rect(0, 0, bmp.Width, bmp.Height);
            var mode = Settings.ImageMode;

            if (mode is "header" or "both")
            {
                var c = (Color)ColorConverter.ConvertFromString(_skin.Header);
                var shade = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
                shade.GradientStops.Add(new GradientStop(Color.FromArgb(235, c.R, c.G, c.B), 0));
                shade.GradientStops.Add(new GradientStop(Color.FromArgb(190, c.R, c.G, c.B), 0.4));
                shade.GradientStops.Add(new GradientStop(Color.FromArgb(70, c.R, c.G, c.B), 1));
                HeaderBorder.Background = Layered(bmp, rect, Skins.B(_skin.Header), shade, Settings.Crop("header"));
            }
            if (mode is "window" or "both")
            {
                // "mgła": obraz przykryty kolorem tła skórki (np. 85 %) — widać go delikatnie, nie przeszkadza w czytaniu
                var c = (Color)ColorConverter.ConvertFromString(_skin.Card);
                var fog = new SolidColorBrush(Color.FromArgb((byte)(255 * Settings.ImageFog / 100), c.R, c.G, c.B));
                RootGrid.Background = Layered(bmp, rect, Skins.B(_skin.Card), fog, Settings.Crop("window"));
            }
        }
        catch (Exception ex) { App.T("obraz: " + ex.Message); }
    }

    /// <summary>Pędzel: kolor pod spodem + obraz (wypełnia miejsce) + warstwa przykrycia (gradient / mgła).
    /// crop — część obrazu wybrana ramką (okno "Kadr", ułamki 0–1); null = środek obrazu.</summary>
    static Brush Layered(BitmapSource bmp, Rect rect, Brush under, Brush over, Rect? crop)
    {
        var g = new DrawingGroup();
        g.Children.Add(new GeometryDrawing(under, null, new RectangleGeometry(rect)));
        g.Children.Add(new ImageDrawing(bmp, rect));
        g.Children.Add(new GeometryDrawing(over, null, new RectangleGeometry(rect)));
        var brush = new DrawingBrush(g) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center };
        if (crop is { } c) { brush.ViewboxUnits = BrushMappingMode.RelativeToBoundingBox; brush.Viewbox = c; }
        brush.Freeze();
        return brush;
    }

    void ShowToast(string text, Toast.Kind kind) => Toast.ShowIn(RootGrid, text, kind, _dark);

    /// <summary>Kolor z osobną wersją dla ciemnego motywu — do miejsc budowanych w kodzie (wiersze listy),
    /// gdzie nie da się podmienić zasobu XAML. Reszta okna: patrz mutowane pędzle w MainWindow.xaml (CardBg, Border1…).</summary>
    Brush Tc(string light, string dark) => B(_dark ? dark : light);

    void ApplyMainTheme()
    {
        // ikony wektorowe zamiast ☀/🌙: na niektórych maszynach renderowały się niespójnie (np. bez promieni)
        UpdateThemeSwitch();
        // nie mutacja Color istniejącego pędzla: WPF zamraża Freezable użyte jako Setter.Value w Style (np. BtnWhite) —
        // trzeba podmienić sam obiekt w słowniku zasobów; dlatego w XAML te klucze jako {DynamicResource}, nie {StaticResource}.
        void Set(string key, string hex) => Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)!);
        // kolory ze skórki (Skins.cs); "Jasny" / "Ciemny" = dotychczasowe kolory
        var k = _skin;
        Set("CardBg", k.Card); Set("Border1", k.Border); Set("Field", k.Field);
        Set("BtnBg", k.BtnBg); Set("BtnBorder", k.BtnBorder); Set("BtnFg", k.BtnFg);
        Set("TextSub", k.TextSub); Set("PreviewBg", k.PreviewBg); Set("Label", k.Label);
        HeaderBorder.Background = Skins.B(k.Header);
        foreach (var hb in new[] { SettingsBtn, MaxBtn, CloseBtn }) hb.Background = Skins.B(k.HeaderBtn);
        MenuBtn.Background = Skins.B(SidePanel.Visibility == Visibility.Visible ? k.HeaderBtnOn : k.HeaderBtn);
        SubtitleText.Foreground = Skins.B(k.HeaderSub);
        if (AppInfo.IsTest) VersionText.Foreground = Accent;
        if (View.NewRangeMode) OnNewRangeModeChanged();
        ApplyHeaderImage();
        // "+ Nowe połączenie": lekko zielone tło (ta sama rodzina co plakietka "nowa" na liście) — żeby było od razu
        // widać, że to główna czynność tworzenia, nie zwykły przycisk pomocniczy obok niego.
        NewLinkBtn.Background = Tc("#E3F4EE", "#1F4A3D");
        NewLinkBtn.BorderBrush = Tc("#BFE3D3", "#2F6650");
        NewLinkBtn.Foreground = Tc("#167A5B", "#7FD8B5");
        // pasek "zmieniono N komórek": niebieski jak plakietka "⟳ Excel zmieniony" na liście
        ChangeBar.Background = Tc("#E8F2FC", "#1E2B3B");
        ChangeBar.BorderBrush = Tc("#B9D7F2", "#2E4763");
        ChangeText.Foreground = ChangeShowBox.Foreground = Tc("#1F5F99", "#8CC4F5");
        // nowa wersja na serwerze: zielony pasek pod nagłówkiem
        UpdateBar.Background = Tc("#E6F4EE", "#1F3A31");
        UpdateBar.BorderBrush = Tc("#9FD5BE", "#2F6650");
        UpdateText.Foreground = Tc("#145C43", "#9FE3C6");
        StyleSaveBtn();
    }

    /// <summary>"Zapisz": różowe (jak OK) tylko gdy jest co zapisać, inaczej zwykły neutralny przycisk —
    /// żeby nie mylić z "zawsze aktywny, zawsze kolorowy" (klik na pusto by nic nie robił, ale wyglądał ważnie).</summary>
    void StyleSaveBtn()
    {
        if (PendingCount() > 0 || CurrentDirty())
        {
            SaveBtn.Background = Accent;
            SaveBtn.BorderBrush = Accent;
            SaveBtn.Foreground = Brushes.White;
        }
        else
        {
            SaveBtn.ClearValue(BackgroundProperty);
            SaveBtn.ClearValue(BorderBrushProperty);
            SaveBtn.ClearValue(ForegroundProperty);
        }
    }

    /// <summary>Czy bieżąca tabela ma niezapisane zmiany w polach edytora — bez mutacji stanu (patrz KeepEdits,
    /// które robi to samo porównanie, ale od razu zapisuje do LinkItem; tu tylko odczyt, do kolorowania przycisku).</summary>
    bool CurrentDirty()
    {
        var it = _current;
        if (it == null) return false;
        if (it.IsNew) return it.Path != "" || it.Name != "";
        if (it.Changed || it.Delete || it.Remove != "") return true;
        if (_file == "" || SheetBox.SelectedItem is not string sheet || View.Selection == null) return false;
        var range = View.Selection.Value.ToString();
        return NameBox.Text.Trim() != it.Name || !string.Equals(_file, it.Path, StringComparison.OrdinalIgnoreCase)
               || sheet != it.Sheet || !string.Equals(range, it.Range, StringComparison.OrdinalIgnoreCase);
    }

    // ================= start =================

    void Start()
    {
        if (_listMode)
        {
            try { _items.AddRange(LinkItem.ReadList(_args.List)); }
            catch (Exception ex) { MessageBox.Show(this, "Nie można odczytać listy tabel:\n" + ex.Message, "TableUp"); }
            if (_args.Restore) Pending.Restore(_items);
            Pending.Clear();
            LinkItem.ReadCells(_args.Cells, _items);
            // wynik zapisu (tylko po "Zapisz" / ⟳ — okno otwiera się ponownie); stary plik nie może zostać na później
            var results = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tableup_result.txt");
            if (_args.Restore) LinkItem.ReadResults(results, _items);
            try { System.IO.File.Delete(results); } catch { }
            _savedToast = SavedText(_items.Where(i => i.Updated != null).ToList());
        }
        else
        {
            _items.Add(new LinkItem { Id = "0", Name = _args.Title, File = _args.File, Rel = _args.Rel, Sheet = _args.Sheet, Range = _args.Range });
            MenuBtn.Visibility = Visibility.Collapsed;
            DeleteBtn.Visibility = Visibility.Collapsed;
        }
        App.T("lista wczytana");
        foreach (var it in _items) it.Check(_books, _args.DwgDir, growth: false);
        App.T("pliki sprawdzone");

        // po "Zapisz" okno wraca w tym samym stanie listy; przy zwykłym otwarciu — wg tego, czy tabela była zaznaczona
        SetSidebar(_listMode && (_args.Restore && _savedSidebar.HasValue ? _savedSidebar.Value : !_args.Collapsed));
        var first = (_args.SelectHandle != "" ? _items.FirstOrDefault(i => string.Equals(i.Handle, _args.SelectHandle, StringComparison.OrdinalIgnoreCase)) : null)
                    ?? _items.FirstOrDefault(i => i.Id == _args.Select)
                    ?? Sorted().FirstOrDefault(i => !i.Orphan) ?? Sorted().FirstOrDefault();
        RebuildList();
        UpdateCounts();
        // start z przycisku wstążki (wtyczka pełnego AutoCAD): od razu nowe połączenie / zmiana lokalizacji pliku
        if (_args.StartAction == "new") Dispatcher.BeginInvoke(() => NewLink_Click(this, new RoutedEventArgs()), System.Windows.Threading.DispatcherPriority.Background);
        else if (_args.StartAction == "relocate") Dispatcher.BeginInvoke(() => Relocate_Click(this, new RoutedEventArgs()), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        if (first == null)
        {
            TitleText.Text = "TableUp";
            EmptyText.Text = "W rysunku nie ma tabel połączonych z Excelem.\nUżyj „＋ Nowe połączenie”.";
            SetEditorEnabled(false);
            CheckGrowthInBackground();
            FindMissingInBackground();
            ShotWhenIdle();
            return;
        }
        // Excel czytany w tle (ClosedXML: 1–3 s) — okno od razu się rysuje, zamiast stać czarne
        TitleText.Text = "TableUp — " + first.Title;
        EmptyText.Text = "Wczytywanie pliku Excel…";
        EmptyText.Visibility = Visibility.Visible;
        SetEditorEnabled(false);
        string path = first.Path, sheet = first.Sheet;
        Task.Run(() =>
        {
            try { if (path != "" && first.Problem == "") { _books.Get(path); App.T("plik Excel wczytany"); _books.Model(path, sheet); App.T("arkusz przeliczony"); } } catch { }
        }).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            if (_current == null) Select(first);   // użytkownik mógł już kliknąć inną tabelę
            App.T("tabela pokazana");
            CheckGrowthInBackground();
            FindMissingInBackground();
            ShotWhenIdle();
        }));
    }

    string _savedToast = "";

    /// <summary>"Zapisano 3 tabele · zmieniono 12 komórek" — po "Zapisz" / ⟳ (wyniki z LISP / wtyczki, tableup_result.txt).</summary>
    static string SavedText(List<LinkItem> upd)
    {
        if (upd.Count == 0) return "";
        int cells = upd.Where(i => i.Updated > 0).Sum(i => i.Updated!.Value);
        int rebuilt = upd.Count(i => i.Updated < 0);
        var s = "Zapisano " + Pl(upd.Count, "tabelę", "tabele", "tabel");
        if (cells > 0) s += " · zmieniono " + Pl(cells, "komórkę", "komórki", "komórek");
        else if (rebuilt == 0) s += " · dane były aktualne";
        if (rebuilt > 0) s += " · " + Pl(rebuilt, "tabela utworzona", "tabele utworzone", "tabel utworzonych") + " od nowa";
        return s;
    }

    /// <summary>Po pokazaniu okna: komunikat o zapisie, "Co nowego" po aktualizacji, sprawdzenie nowej wersji na serwerze.</summary>
    void AfterOpen()
    {
        if (_savedToast != "") ShowToast(_savedToast, Toast.Kind.Ok);
        else if (_args.Shot != "" && Environment.GetEnvironmentVariable("TABLEUP_SHOTTOAST") is { Length: > 0 } t) ShowToast(t, Toast.Kind.Ok);   // test --shot
        if (_args.Shot != "")
        {
            // test --shot: TABLEUP_SHOTDIALOG=settings / news — zrzut okna ustawień / "Co nowego" obok zrzutu okna
            var dlg = Environment.GetEnvironmentVariable("TABLEUP_SHOTDIALOG") ?? "";
            Window? d = dlg == "settings" ? new SettingsWindow(_dark) : null;
            if (dlg == "update") { UpdateText.Text = "Dostępna nowa wersja TableUp 1.5.1 (masz " + AppInfo.Label + "). Przed aktualizacją zamknij AutoCAD."; UpdateBar.Visibility = Visibility.Visible; }
            if (d != null)
            {
                d.Show();
                d.UpdateLayout();
                var root = (FrameworkElement)d.Content;
                var bmp = new RenderTargetBitmap((int)root.ActualWidth + 1, (int)root.ActualHeight + 1, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(root);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using (var f = File.Create(System.IO.Path.ChangeExtension(_args.Shot, ".dialog.png"))) enc.Save(f);
                d.Close();
            }
            return;
        }
        var from = Settings.UpdatedFrom;
        if (from != "")
        {
            Settings.ClearUpdatedFrom();
            if (WhatsNew.Text(from) != "") WhatsNew.Show(this, from, _dark);
        }
        CheckUpdate();
    }

    string _updateExe = "", _updateFrom = "";

    /// <summary>Nowsza wersja w folderze instalacji (zwykle serwer): czytamy tylko numer wersji TableUp.exe, w tle, max 4 s.</summary>
    async void CheckUpdate()
    {
        if (!Settings.UpdateCheck) return;
        var label = await Task.Run(() => Notify.NewerVersion());
        if (label == null) return;
        _updateExe = Notify.UpdateExe;
        _updateFrom = Settings.Source;
        UpdateText.Text = $"Dostępna nowa wersja TableUp {label} (masz {AppInfo.Label}). Przed aktualizacją zamknij AutoCAD.";
        UpdateBar.Visibility = Visibility.Visible;
        App.T("nowa wersja: " + label + " w " + _updateFrom);
    }

    void UpdateHide_Click(object sender, RoutedEventArgs e) => UpdateBar.Visibility = Visibility.Collapsed;

    void UpdateNews_Click(object sender, RoutedEventArgs e) =>
        WhatsNew.Show(this, AppInfo.Number.ToString(), _dark, System.IO.Path.Combine(_updateFrom, "ZMIANY.txt"));

    void UpdateRun_Click(object sender, RoutedEventArgs e)
    {
        // instalator czeka na zamknięcie AutoCAD i sam aktualizuje (--update-wait); to okno trzeba zamknąć, żeby AutoCAD dało się zamknąć
        Notify.RunInstaller();
        UpdateBar.Visibility = Visibility.Collapsed;
        ShowToast("Instalator czeka: zamknij to okno i AutoCAD (zapisz rysunki) — aktualizacja zrobi się sama", Toast.Kind.Info);
    }

    void ShotWhenIdle()
    {
        if (_args.Shot == "") return;
        // test: zrzut po N krokach "następna zmieniona komórka" (pasek pokazuje było → jest)
        if (int.TryParse(Environment.GetEnvironmentVariable("TABLEUP_SHOTSTEP"), out int steps))
        {
            var st = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            st.Tick += (_, _) => { st.Stop(); for (int i = 0; i < steps; i++) StepChange(1); };
            st.Start();
        }
        // chwila na zadania w tle (wzrost tabel, szukanie brakujących plików), żeby były na zrzucie
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) => { t.Stop(); Dispatcher.BeginInvoke(TakeShot, System.Windows.Threading.DispatcherPriority.ApplicationIdle); };
        t.Start();
    }

    /// <summary>Sprawdzenie "tabela w Excelu urosła" po otwarciu okna, w tle (czyta całe arkusze — trwa kilka sekund).
    /// Własne Books: ClosedXML nie jest bezpieczny wątkowo.</summary>
    void CheckGrowthInBackground()
    {
        var jobs = _items.Where(i => !i.Orphan && i.Problem == "" && i.Path != "")
                         .Select(i => (it: i, path: i.Path, sheet: i.Sheet, range: i.Range)).ToList();
        if (jobs.Count == 0) return;
        var cur = _current;
        Task.Run(() =>
        {
            using var books = new Books();
            foreach (var j in jobs.OrderBy(j => j.it == cur ? 0 : 1))
            {
                var probe = new LinkItem { Path = j.path, Sheet = j.sheet, Range = j.range,
                                           Hash = j.it.Hash, DwgCells = j.it.DwgCells, DwgRows = j.it.DwgRows, DwgCols = j.it.DwgCols };
                probe.CheckGrowth(books);
                (bool stale, int count) cmp = (false, -1);
                string shifted = "";
                try
                {
                    var m = books.Model(j.path, j.sheet);
                    cmp = probe.CompareWithDwg(m);
                    if (cmp.stale) shifted = probe.FindShift(m);
                }
                catch { }
                Dispatcher.BeginInvoke(() =>
                {
                    // w międzyczasie zmieniono zakres w oknie -> KeepEdits już to sprawdził
                    if (j.it.Range != j.range || j.it.Sheet != j.sheet || j.it.Path != j.path) return;
                    if (j.it.Grown == probe.Grown && j.it.Stale == cmp.stale && j.it.StaleCount == cmp.count && j.it.Shifted == shifted) return;
                    j.it.Shifted = shifted;
                    j.it.Grown = probe.Grown;
                    j.it.Stale = cmp.stale;
                    j.it.StaleCount = cmp.count;
                    RebuildList();
                    UpdateCounts();
                    if (j.it == _current) OnSelectionChanged();
                });
            }
        });
    }

    void SetSidebar(bool show)
    {
        SidePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        SideCol.Width = show ? new GridLength(370) : new GridLength(0);
        MenuBtn.Background = Skins.B(show ? _skin.HeaderBtnOn : _skin.HeaderBtn);
    }

    void Menu_Click(object sender, RoutedEventArgs e) => SetSidebar(SidePanel.Visibility != Visibility.Visible);

    void UpdateCounts()
    {
        var tables = _items.Where(i => !i.Orphan).ToList();
        int bad = tables.Count(i => i.Problem != "");
        int orphans = _items.Count(i => i.Orphan && !i.Delete);
        int stale = tables.Count(i => i.Stale && !i.Changed && i.Remove == "");
        var upd = tables.Where(i => i.Updated != null).ToList();
        int cells = upd.Where(i => i.Updated > 0).Sum(i => i.Updated!.Value);
        SubtitleText.Text = _listMode
            ? $"{tables.Count - bad} aktywnych, {bad} zerwanych" + (orphans > 0 ? $", {orphans} łączy bez tabeli" : "")
              + (stale > 0 ? $" · ⟳ {stale} do aktualizacji" : "")
              + (upd.Count > 0 ? $" · ✓ zaktualizowano {upd.Count} ({cells} komórek)" : "")
            : "edycja połączenia";
        int pending = PendingCount();
        SaveBtn.Content = pending > 0 ? $"Zapisz (+{pending})" : "Zapisz";
        SaveBtn.ToolTip = (pending > 0 ? $"zapisze bieżącą tabelę oraz {pending} innych zmian" : "zapisze bieżącą tabelę")
                          + " w rysunku — okno zostaje otwarte (Ctrl+S)";
        StyleSaveBtn();
    }

    int PendingCount() => _items.Count(i => i != _current && (i.Changed || i.Delete || i.Remove != "" || (i.IsNew && i.Path != "")));

    // ================= lista =================

    // Severity (0 = wymaga uwagi) jako pierwszy klucz: grupy arkuszy z problemem wypływają na górę listy
    // (GroupBy niżej zachowuje kolejność pierwszego wystąpienia), a w środku grupy problemy są przed resztą —
    // przy długiej liście nie trzeba przewijać, żeby znaleźć tabelę z problemem (np. po kliknięciu „Stan” na wstążce).
    IEnumerable<LinkItem> Sorted() => _items
        .OrderBy(i => i.Severity)
        .ThenBy(i => i.Sheet, StringComparer.CurrentCultureIgnoreCase)
        .ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase);

    void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        RebuildList();
    }

    void RebuildList()
    {
        var q = SearchBox.Text.Trim();
        var vis = Sorted().Where(i => q == "" ||
            (i.Title + " " + i.Sheet + " " + i.Range + " " + System.IO.Path.GetFileName(i.File + i.Rel)).Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        ListItems.Children.Clear();
        foreach (var g in vis.Where(i => !i.Orphan).GroupBy(i => i.Sheet == "" ? "(bez arkusza)" : i.Sheet))
        {
            ListItems.Children.Add(GroupHeader(g.Key.ToUpperInvariant(), g.Count().ToString(), null));
            foreach (var it in g) ListItems.Children.Add(TableRow(it));
        }

        var orphans = vis.Where(i => i.Orphan).ToList();
        if (orphans.Count > 0)
        {
            bool allMarked = orphans.All(o => o.Delete);
            var btn = new Button
            {
                Content = allMarked ? "przywróć" : $"🗑 usuń wszystkie ({orphans.Count})",
                Style = (Style)FindResource("BtnWhite"), Padding = new Thickness(8, 1, 8, 1), FontSize = 11,
                ToolTip = "łącza DATALINK bez tabeli w rysunku — śmieci po kopiowaniu tabel albo połączenia „na później”.\nUsunięcie następuje po „Zapisz”."
            };
            btn.Click += (_, _) => { foreach (var o in orphans) o.Delete = !allMarked; RebuildList(); UpdateCounts(); };
            ListItems.Children.Add(GroupHeader("⚠ BEZ TABELI (łącza DATALINK)", "", btn));
            foreach (var it in orphans) ListItems.Children.Add(OrphanRow(it));
        }

        if (vis.Count == 0)
            ListItems.Children.Add(new TextBlock
            {
                Text = _items.Count == 0 ? "Brak tabel połączonych z Excelem." : "Nic nie znaleziono.",
                Foreground = (Brush)FindResource("Label"), Margin = new Thickness(6, 20, 0, 0)
            });
    }

    UIElement GroupHeader(string text, string count, Button? action)
    {
        var hdr = new Grid { Margin = new Thickness(4, 14, 4, 4) };
        hdr.Children.Add(new TextBlock { Text = text, Foreground = (Brush)FindResource("Label"), FontSize = 11, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 40, 0) });
        UIElement right = action != null ? action : new TextBlock { Text = count, Foreground = (Brush)FindResource("Label"), FontSize = 11 };
        ((FrameworkElement)right).HorizontalAlignment = HorizontalAlignment.Right;
        ((FrameworkElement)right).VerticalAlignment = VerticalAlignment.Center;
        hdr.Children.Add(right);
        return hdr;
    }

    Border RowShell(out Grid grid)
    {
        var row = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 8, 8, 8), Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 1, 0, 1) };
        grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Child = grid;
        return row;
    }

    static T At<T>(T el, int col) where T : UIElement { Grid.SetColumn(el, col); return el; }

    UIElement TableRow(LinkItem it)
    {
        var row = RowShell(out var grid);
        bool sel = it == _current;
        if (sel) row.Background = Tc("#ECECF3", "#3A4150");

        grid.Children.Add(new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            Fill = it.IsNew ? B("#2B8FD6") : it.Problem != "" ? B("#E04848") : it.Changed ? B("#E0592A") : it.Shifted != "" || it.Grown != "" ? B("#E5B300") : it.Stale ? B("#2B8FD6") : B("#1E9E75") });

        var name = At(new TextBlock { Text = it.Title, FontSize = 13, Foreground = Tc("#222222", "#ECEEF2"), FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = it.Title }, 1);
        grid.Children.Add(name);

        var chip = At(new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }, 2);
        var chipText = new TextBlock { FontSize = 11 };
        if (it.Remove != "")
        {
            chip.Background = Tc("#FDE7E7", "#4A2323"); chipText.Foreground = Tc("#C0392B", "#E0726B");
            chipText.Text = it.Remove == "table" ? "do usunięcia" : "odłączyć";
            name.TextDecorations = TextDecorations.Strikethrough; name.Foreground = Tc("#999999", "#6B7280");
        }
        else if (it.IsNew) { chip.Background = Tc("#E3F4EE", "#1F4A3D"); chipText.Foreground = Tc("#167A5B", "#7FD8B5"); chipText.Text = it.Path == "" ? "nowa · wybierz plik" : "nowa · " + it.Range; }
        else if (it.Problem != "" && it.Path == "" && _found.TryGetValue(SourceKey(it), out var fnd))
        {
            chip.Background = Tc("#E6F4EE", "#1F4A3D"); chipText.Foreground = Tc("#145C43", "#7FD8B5"); chipText.Text = "💡 znaleziono plik";
            chip.ToolTip = "Pliku nie ma, ale znaleziono plik z tymi samymi arkuszami:\n" + fnd + "\nOtwórz tabelę i kliknij „Podłącz”.";
        }
        else if (it.Problem != "")
        {
            chip.Background = Tc("#FDE7E7", "#4A2323"); chipText.Foreground = Tc("#C0392B", "#E0726B"); chipText.Text = it.Problem;
            if (it.ProblemHint != "") chip.ToolTip = it.ProblemHint;
        }
        else if (it.Changed) { chip.Background = Tc("#FDEBDD", "#3C3328"); chipText.Foreground = Tc("#C2551F", "#D9A043"); chipText.Text = "zmieniono"; }
        else if (it.Shifted != "")
        {
            chip.Background = Tc("#FFF4D6", "#3C3328"); chipText.Foreground = Tc("#8A6500", "#D9A043"); chipText.Text = "⚠ przesunięta → " + it.Shifted;
            chip.ToolTip = $"Tabela w Excelu się przesunęła ({ShiftText(it.Range, it.Shifted)}): teraz jest w {it.Shifted}, a połączenie wskazuje {it.Range}.\n" +
                           "Otwórz i kliknij „Popraw zakres”.";
        }
        else if (it.Grown != "")
        {
            bool bigger = IsBigger(it.Grown, it.Range);
            chip.Background = Tc("#FFF4D6", "#3C3328"); chipText.Foreground = Tc("#8A6500", "#D9A043"); chipText.Text = "⚠ " + it.Range + (bigger ? " → więcej" : " → mniej");
            chip.ToolTip = (bigger ? "W Excelu tabela urosła" : "W Excelu tabela zmalała") +
                           $": zakres {it.Range}, a tabela zajmuje {it.Grown}.\nOtwórz i kliknij „Dopasuj zakres”." +
                           (it.Stale ? "\nDane w Excelu też się zmieniły." : "");
        }
        else if (it.Stale)
        {
            chip.Background = Tc("#E5F0FC", "#233F5A"); chipText.Foreground = Tc("#1F5F9E", "#2B8FD6");
            chipText.Text = it.StaleCount > 0 ? $"⟳ Excel zmieniony · {it.StaleCount}" : "⟳ Excel zmieniony";
            chip.ToolTip = "Dane w Excelu różnią się od tabeli w rysunku" +
                           (it.StaleCount > 0 ? $" ({it.StaleCount} komórek)" : "") + ".\nKliknij ⟳, żeby zaktualizować tę tabelę.";
        }
        else if (it.Updated != null)
        {
            chip.Background = Tc("#E3F4EE", "#1F4A3D"); chipText.Foreground = Tc("#167A5B", "#7FD8B5");
            chipText.Text = it.Updated < 0 ? "✓ utworzona od nowa" : it.Updated == 0 ? "✓ bez zmian" : $"✓ zaktualizowano · {it.Updated}";
            chip.ToolTip = it.Updated < 0 ? "Tabela utworzona od nowa (zmiana pliku / arkusza / zakresu)."
                         : it.Updated == 0 ? "Zapisano — dane były już aktualne."
                         : $"Zapisano — zmieniono {it.Updated} komórek.";
        }
        else { chip.Background = Tc("#EFEFF3", "#2F3642"); chipText.Foreground = Tc("#8A8A96", "#8A93A6"); chipText.Text = it.Range; }
        chip.Child = Glyphs.Inline(chipText);   // "⟳ …" / "✓ …" -> ikona wektorowa + tekst
        grid.Children.Add(chip);

        // oba przyciski tej samej wielkości, ikony wektorowe 14 px (Glyphs)
        bool canRefresh = !it.IsNew && it.Remove == "" && it.Path != "" && it.Problem == "";
        var refresh = At(new Button { Content = Glyphs.Refresh(), Style = (Style)FindResource("BtnWhite"), Width = 28, Height = 24, Padding = new Thickness(0),
            Margin = new Thickness(6, 0, 0, 0), IsEnabled = canRefresh,
            ToolTip = it.Changed ? "zapisz w rysunku teraz tylko tę tabelę (pozostałe zmiany czekają na Zapisz / OK)"
                                 : "zaktualizuj teraz tylko tę tabelę danymi z Excela",
            // tylko przy tabelach ze zmianami (w oknie albo w Excelu), na stałe — nic nie "skacze" pod myszką
            // przesunięta tabela: bez ⟳ — wpisałby do rysunku dane z sąsiednich komórek
            Visibility = (it.Changed || (it.Stale && it.Shifted == "")) && canRefresh ? Visibility.Visible : Visibility.Collapsed }, 3);
        refresh.Click += (_, e) => { e.Handled = true; Finish("apply", it, refreshAll: false, saveCurrent: false, ask: false, only: it); };
        grid.Children.Add(refresh);

        var show = At(new Button { Content = Glyphs.Magnifier(), Style = (Style)FindResource("BtnWhite"), Width = 28, Height = 24, Padding = new Thickness(0),
            Margin = new Thickness(6, 0, 0, 0), ToolTip = "pokaż tę tabelę w rysunku (potem Enter wraca do okna)", Visibility = Visibility.Hidden }, 4);   // Hidden = miejsce zarezerwowane
        show.Click += (_, e) => { e.Handled = true; Finish("zoom", it, refreshAll: false, saveCurrent: false, ask: false); };
        if (it.IsNew) show.IsEnabled = false;
        grid.Children.Add(show);

        row.MouseEnter += (_, _) => { if (!sel) row.Background = Tc("#F4F4F7", "#2F3542"); show.Visibility = Visibility.Visible; };
        row.MouseLeave += (_, _) => { if (!sel) row.Background = Brushes.Transparent; show.Visibility = Visibility.Hidden; };
        row.MouseLeftButtonUp += (_, _) => Select(it);
        return row;
    }

    UIElement OrphanRow(LinkItem it)
    {
        var row = RowShell(out var grid);
        bool sel = it == _current;
        if (sel) row.Background = Tc("#ECECF3", "#3A4150");
        row.ToolTip = "łącze DATALINK bez tabeli: " + (it.File != "" ? it.File : it.Rel) + " · " + it.Sheet + " · " + it.Range
                      + "\nkliknij, aby otworzyć — można wstawić tabelę albo usunąć łącze";
        grid.Children.Add(new TextBlock { Text = "⚠", Foreground = B("#D9A400"), FontSize = 12, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        var name = At(new TextBlock { Text = it.Title, FontSize = 13, Foreground = it.Delete ? Tc("#AAAAAA", "#6B7280") : Tc("#555555", "#A9B0BE"), FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }, 1);
        if (it.Delete) name.TextDecorations = TextDecorations.Strikethrough;
        grid.Children.Add(name);
        string chipTxt = it.Delete ? "do usunięcia" : it.Changed ? "zmieniono" : it.Problem != "" ? it.Problem : "bez tabeli";
        var chip = At(new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = it.Delete || it.Problem != "" ? Tc("#FDE7E7", "#4A2323") : Tc("#FFF4D6", "#3C3328"),
            Child = new TextBlock { FontSize = 11, Text = chipTxt, Foreground = it.Delete || it.Problem != "" ? Tc("#C0392B", "#E0726B") : Tc("#9A7400", "#D9A043") } }, 2);
        grid.Children.Add(chip);
        row.MouseEnter += (_, _) => { if (!sel) row.Background = Tc("#F4F4F7", "#2F3542"); };
        row.MouseLeave += (_, _) => { if (!sel) row.Background = Brushes.Transparent; };
        row.MouseLeftButtonUp += (_, _) => Select(it);
        return row;
    }

    // ================= wybór / edycja =================

    void Select(LinkItem it)
    {
        if (_current != null && _current != it) KeepEdits();
        _current = it;
        SetEditorEnabled(true);
        _settingName = true;
        NameBox.Text = it.Name;
        _settingName = false;
        TitleText.Text = "TableUp — " + it.Title;
        DeleteBtn.Content = it.Remove != "" || it.Delete ? "↶  Nie usuwaj" : it.Orphan ? "🗑  Usuń łącze" : "🗑  Usuń";
        InsertBtn.Visibility = _listMode && (it.Orphan || it.IsNew) && !it.Delete ? Visibility.Visible : Visibility.Collapsed;
        LoadIntoEditor(it.Path != "" ? it.Path : it.File, it.Rel, it.Sheet, it.Range);
        RebuildList();
        UpdateCounts();
        UpdateFoundBanner();
    }

    void SetEditorEnabled(bool on)
    {
        EditPanel.IsEnabled = on;
        EditPanel.Opacity = on ? 1 : 0.55;
    }

    /// <summary>Przenosi stan edytora do bieżącej tabeli (jeśli coś się zmieniło).</summary>
    void KeepEdits()
    {
        var it = _current;
        if (it == null || _file == "" || SheetBox.SelectedItem is not string sheet || View.Selection == null) return;
        var range = View.Selection.Value.ToString();
        var name = NameBox.Text.Trim();
        if (name != it.Name) { it.Name = name; it.Changed = true; }
        if (!string.Equals(_file, it.Path, StringComparison.OrdinalIgnoreCase) || sheet != it.Sheet || !string.Equals(range, it.Range, StringComparison.OrdinalIgnoreCase))
        {
            it.Path = _file; it.File = _file; it.Rel = Args.RelativeTo(_file, _args.DwgDir);
            it.Sheet = sheet; it.Range = range;
            it.Problem = ""; it.ProblemHint = ""; it.Changed = true; it.SrcChanged = true;
            it.Shifted = "";
            it.CheckGrowth(_books);
        }
    }

    /// <summary>Wstaw tabelę dla łącza bez tabeli albo nowego połączenia: zapis + CAD pyta o punkt wstawienia.</summary>
    void Insert_Click(object sender, RoutedEventArgs e)
    {
        ApplyRangeText();
        KeepEdits();
        if (_current == null) return;
        if (_current.IsNew && _current.Path == "")
        {
            MessageBox.Show(this, "Najpierw wybierz plik Excel, arkusz i zakres.", "TableUp");
            return;
        }
        Finish("insert", _current, refreshAll: false, saveCurrent: true, ask: false);
    }

    void RefreshAll_Click(object sender, RoutedEventArgs e)
    {
        KeepEdits();   // bieżącej tabeli zakres mógł być właśnie poprawiony
        var shifted = _items.Where(i => i.Shifted != "" && i.Remove == "").ToList();
        if (shifted.Count > 0 && MessageBox.Show(this,
                "W Excelu przesunęły się tabele:\n\n" + string.Join("\n", shifted.Take(10).Select(i => $"•  {i.Title}:  {i.Range} → {i.Shifted}")) +
                (shifted.Count > 10 ? "\n…" : "") +
                "\n\nPrzed aktualizacją otwórz każdą i kliknij „Popraw zakres” — inaczej do rysunku trafią dane z sąsiednich komórek.\n\nAktualizować mimo to?",
                "TableUp", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        Finish("none", null, refreshAll: true, saveCurrent: true, ask: false);
    }

    bool _settingName;

    void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_settingName || _current == null) return;
        TitleText.Text = "TableUp — " + (NameBox.Text.Trim() != "" ? NameBox.Text.Trim() : _current.Title);
        StyleSaveBtn();
    }

    /// <summary>Nowe połączenie jak w DATALINK: nazwa, plik, arkusz, zakres; tabela powstanie w CAD po Zapisz (CAD zapyta o punkt).</summary>
    void NewLink_Click(object sender, RoutedEventArgs e)
    {
        int n = _items.Count(i => i.IsNew) + 1;
        var it = new LinkItem { Id = "n" + n, Name = "Nowe połączenie " + n, IsNew = true, Changed = true, Handle = "nowa" };
        _items.Add(it);
        SearchBox.Text = "";
        Select(it);
        NameBox.Focus();
        NameBox.SelectAll();
        Browse_Click(sender, e);
    }

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        var it = _current;
        if (it == null) return;
        if (it.Remove != "") { it.Remove = ""; Select(it); return; }
        if (it.IsNew) { _items.Remove(it); _current = null; SelectNext(); return; }
        if (it.Orphan) { it.Delete = !it.Delete; Select(it); return; }
        var r = MessageBox.Show(this,
            $"„{it.Title}”\n\nTAK — usuń tabelę z rysunku (razem z połączeniem)\nNIE — zostaw tabelę, usuń tylko połączenie z Excelem\n\nZmiana zostanie wykonana po „Zapisz”.",
            "Usuń tabelę", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (r == MessageBoxResult.Cancel) return;
        it.Remove = r == MessageBoxResult.Yes ? "table" : "unlink";
        SelectNext();
    }

    void SelectNext()
    {
        var next = Sorted().FirstOrDefault(i => !i.Orphan && i.Remove == "" && i != _current);
        if (next != null) Select(next);
        else { RebuildList(); UpdateCounts(); }
    }
    /// <summary>Zapisz: zmiany trafiają do rysunku, CAD od razu otwiera okno ponownie na tej samej tabeli.</summary>
    void Save_Click(object sender, RoutedEventArgs e)
    {
        ApplyRangeText();
        Finish(_listMode ? "apply" : "none", _current, refreshAll: false, saveCurrent: true, ask: false);
    }

    /// <summary>OK: zapisz wszystko i zamknij.</summary>
    void Ok_Click(object sender, RoutedEventArgs e)
    {
        ApplyRangeText();
        Finish("none", null, refreshAll: false, saveCurrent: true, ask: false);
    }
    void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Kończy pracę okna: bloki tabel do zapisania + akcja dla CAD.
    /// saveCurrent — bieżąca tabela zawsze (świeże dane z Excela), refreshAll — wszystkie tabele.
    /// </summary>
    /// <param name="only">tylko ta jedna tabela (⟳ w liście); pozostałe niezapisane zmiany wracają po ponownym otwarciu okna</param>
    bool Finish(string action, LinkItem? target, bool refreshAll, bool saveCurrent, bool ask, bool closing = false, LinkItem? only = null)
    {
        KeepEdits();
        var todo = only != null ? new List<LinkItem> { only } :
                   _items.Where(i => i.Remove == "" && !i.Delete && !(i.IsNew && i.Path == "")
                                     && (i.Orphan ? i.Changed
                                                  : refreshAll || i.Changed || i.IsNew || (saveCurrent && i == _current))).ToList();
        var del = only != null ? new List<LinkItem>() : _items.Where(i => i.Orphan && i.Delete).ToList();
        var rem = only != null ? new List<LinkItem>() : _items.Where(i => i.Remove != "" && !i.IsNew).ToList();
        if (only != null) Pending.Save(_items.Where(i => i != only)); else Pending.Clear();
        if (ask)
        {
            int n = todo.Count + del.Count + rem.Count;
            if (n > 0)
            {
                var r = MessageBox.Show(this, $"Są niezapisane zmiany ({n}). Zapisać je w rysunku?", "TableUp",
                                        MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel) return false;
                if (r == MessageBoxResult.No) { todo.Clear(); del.Clear(); rem.Clear(); }
            }
        }
        Cursor = Cursors.Wait;
        // 2+ tabele: po zamknięciu okna pasek postępu zapisu w CAD (CAD w tym czasie nie odświeża ekranu)
        bool follow = todo.Count >= 2 && _args.Progress != "";
        if (follow) ProgressWindow.Reset(_args.Progress);
        WriteResult(sb =>
        {
            foreach (var it in todo) it.Export(sb, _books, _args.DwgDir);
            if (!_listMode && todo.Count == 0) Exporter.WriteStatus(sb, "0", "cancel");
            Exporter.WriteAction(sb, action, target?.Id ?? "", del.Select(d => d.Id), rem.Select(x => (x.Id, x.Remove)));
        });
        _done = true;
        if (follow)
        {
            App.StopPulse();
            new ProgressWindow(_args.Owner).Follow(_args.Progress, todo.Count);
        }
        if (!closing) Close();   // wywołane z Closing — okno i tak się zamyka; drugi Close() wywala WPF
        return true;
    }

    // ================= edytor =================

    void LoadIntoEditor(string file, string rel, string sheet, string range)
    {
        View.SetModel(null, null);
        _loadingSheets = true;
        SheetBox.Items.Clear();
        _loadingSheets = false;
        _file = "";
        RangeBox.Text = "";
        _pendingSheet = sheet;
        _pendingRange = range;
        var path = Args.Resolve(file, rel, _args.DwgDir);
        if (path != "") { OpenFile(path, sheet, range, quiet: true); return; }
        bool any = file != "" || rel != "";
        FileNameText.Text = any ? System.IO.Path.GetFileName(file != "" ? file : rel) : "nie wybrano pliku";
        if (any)
        {
            var mi = LinkItem.MissingInfo(file, rel, _args.DwgDir);
            FilePathText.Text = mi.Short + ": " + (file != "" ? file : rel);
            EmptyText.Text = mi.Long;
        }
        else
        {
            FilePathText.Text = "";
            EmptyText.Text = "Wybierz plik Excel przyciskiem „Przeglądaj”";
        }
        FilePathText.Foreground = Brushes.IndianRed;
        EmptyText.Visibility = Visibility.Visible;
    }

    /// <param name="quiet">true = błąd pokazany w samym oknie (wybór tabeli z listy, powrót z Excela) zamiast okna komunikatu —
    /// inaczej tabela z problemem na górze listy wyskakiwała komunikatem od razu przy otwarciu okna</param>
    void OpenFile(string path, string sheet, string range, bool quiet = false)
    {
        try
        {
            var wb = _books.Get(path);
            _file = path;
            FileNameText.Text = System.IO.Path.GetFileName(path);
            var rel = Args.RelativeTo(path, _args.DwgDir);
            FilePathText.Text = rel != "" ? "ścieżka względna · " + rel : path;
            FilePathText.Foreground = (Brush)FindResource("Label");
            EmptyText.Visibility = Visibility.Collapsed;

            _loadingSheets = true;
            SheetBox.Items.Clear();
            foreach (var ws in wb.Worksheets) SheetBox.Items.Add(ws.Name);
            _loadingSheets = false;
            int idx = sheet != "" ? SheetBox.Items.IndexOf(sheet) : -1;
            _pendingRange = idx >= 0 ? range : "";
            SheetBox.SelectedIndex = idx >= 0 ? idx : 0;
        }
        catch (Exception ex)
        {
            var e = ExcelError.Describe(ex, path);
            App.T("otwarcie pliku: " + ex.GetType().Name + ": " + ex.Message);   // surowy komunikat zostaje w logu
            // plik tej tabeli przeszedł szybkie sprawdzenie (lista arkuszy), a pełny odczyt się nie udał — pokaż to w liście
            if (_current != null && string.Equals(_current.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                _current.SetProblem(e);
                RebuildList();
                UpdateCounts();
            }
            if (quiet)
            {
                FileNameText.Text = System.IO.Path.GetFileName(path);
                FilePathText.Text = e.Short + ": " + path;
                FilePathText.Foreground = Brushes.IndianRed;
                EmptyText.Text = e.Long;
                EmptyText.Visibility = Visibility.Visible;
            }
            else MessageBox.Show(this, "Nie można otworzyć pliku:\n" + path + "\n\n" + e.Long, "TableUp", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Otwiera bieżący plik w Excelu na wybranym arkuszu z zaznaczonym zakresem.</summary>
    void OpenExcel_Click(object sender, RoutedEventArgs e)
    {
        if (_file == "")
        {
            MessageBox.Show(this, "Najpierw wybierz plik Excel („Przeglądaj”).", "TableUp");
            return;
        }
        Cursor = Cursors.Wait;
        try
        {
            var err = ExcelOpen.Open(_file, SheetBox.SelectedItem as string ?? "", View.Selection?.ToString() ?? "");
            if (err != "") MessageBox.Show(this, err, "TableUp", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Nie można otworzyć pliku w Excelu:\n" + ex.Message, "TableUp", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { Cursor = null; }
    }

    bool _reloading;

    /// <summary>Powrót do okna: jeśli plik zapisano w Excelu — wczytaj go od nowa (ten sam arkusz i zakres).</summary>
    void ReloadIfSaved() => ReloadExcel(force: false);

    /// <param name="force">F5: wczytaj plik od nowa także wtedy, gdy data zapisu się nie zmieniła</param>
    void ReloadExcel(bool force)
    {
        if (_reloading || _file == "" || (!force && !_books.IsStale(_file))) return;
        _reloading = true;
        try
        {
            var file = _file;
            var sheet = SheetBox.SelectedItem as string ?? "";
            var range = View.Selection?.ToString() ?? "";
            _books.Forget(file);
            LinkItem.ForgetSheetNames(file);
            OpenFile(file, sheet, range, quiet: true);
            _current?.CheckGrowth(_books);
            OnSelectionChanged();
            RebuildList();
            CheckGrowthInBackground();   // inne tabele z tego pliku
        }
        finally { _reloading = false; }
    }

    void SheetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSheets || _file == "" || SheetBox.SelectedItem is not string name) return;
        Cursor = Cursors.Wait;
        try
        {
            var m = _books.Model(_file, name);
            var t = m.DetectTable();
            var sel = CellRange.Parse(_pendingRange) ?? new CellRange(t.r1, t.c1, t.r2, t.c2);
            _pendingRange = "";
            View.SetModel(m, sel);
        }
        catch (Exception ex)
        {
            App.T("odczyt arkusza: " + ex.GetType().Name + ": " + ex.Message);
            MessageBox.Show(this, "Błąd odczytu arkusza „" + name + "”:\n\n" + ExcelError.Describe(ex, _file).Long, "TableUp", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { Cursor = null; }
    }

    void OnSelectionChanged()
    {
        var g = View.Selection;
        SaveBtn.IsEnabled = g != null || PendingCount() > 0;
        StyleSaveBtn();
        // żółta podpowiedź: tabela w Excelu przesunęła się albo przybyło danych za zakresem.
        // Przesunięcie ma pierwszeństwo — "Dopasuj zakres" rozciągnąłby wtedy stary początek zamiast go przenieść.
        var cur = _current;
        string target = cur == null ? "" : cur.Shifted != "" ? cur.Shifted : cur.Grown;
        bool showGrow = cur != null && target != "" && g != null && SheetBox.SelectedItem as string == cur.Sheet
                        && !string.Equals(g.Value.ToString(), target, StringComparison.OrdinalIgnoreCase);
        GrowBanner.Visibility = showGrow ? Visibility.Visible : Visibility.Collapsed;
        UpdateChanges(g);
        HintText.Visibility = showGrow || ChangeBar.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (showGrow)
        {
            bool shifted = cur!.Shifted != "";
            GrowText.Text = shifted
                ? $"⚠ Tabela w Excelu się przesunęła ({ShiftText(cur.Range, cur.Shifted)}): teraz jest w {cur.Shifted}, a zakres wskazuje {g!.Value}."
                : IsBigger(cur.Grown, g!.Value.ToString())
                    ? $"⚠ W Excelu tabela jest większa niż zakres: dane sięgają do {cur.Grown} (teraz {g.Value})."
                    : $"⚠ W Excelu tabela jest mniejsza niż zakres: zajmuje tylko {cur.Grown} (teraz {g.Value}) — na końcu są puste wiersze / kolumny.";
            GrowBtn.Content = shifted ? "Popraw zakres" : "Dopasuj zakres";
            GrowBtn.ToolTip = shifted ? "przenieś zakres tam, gdzie teraz jest tabela (zapis przez Zapisz / OK)"
                                      : "ustaw zakres tak, aby objął nowe wiersze / kolumny (zapis przez Zapisz / OK)";
        }
        if (g == null) { RangeBadge.Text = "—"; InfoText.Text = ""; return; }
        RangeBadge.Text = g.Value.ToString().Replace(":", " : ");
        if (!RangeBox.IsKeyboardFocused) RangeBox.Text = g.Value.ToString();
        InfoText.Text = $"zaznaczono {g.Value.RowCount} wierszy × {g.Value.ColCount} kolumn";
        InfoText.ToolTip = null;
        // ukryte w Excelu wiersze / kolumny: DATALINK ich nie pomija — w tabeli rysunku będą widoczne
        try
        {
            if (_file != "" && SheetBox.SelectedItem is string sh)
            {
                var (hr, hc) = _books.Model(_file, sh).HiddenIn(g.Value);
                if (hr + hc > 0)
                {
                    InfoText.Text += " · ⚠ ukryte: " + string.Join(", ",
                        new[] { hr > 0 ? Pl(hr, "wiersz", "wiersze", "wierszy") : "", hc > 0 ? Pl(hc, "kolumna", "kolumny", "kolumn") : "" }
                        .Where(s => s != ""));
                    InfoText.ToolTip = "W Excelu są ukryte (na podglądzie szare, zakreskowane).\n" +
                                       "W tabeli w rysunku będą WIDOCZNE — tak działa też DATALINK w AutoCAD.\n" +
                                       "Jeśli mają zniknąć — usuń je w Excelu albo zmień zakres.";
                }
            }
        }
        catch { }
    }

    // ---------- co się zmieniło w Excelu względem tabeli w rysunku ----------

    (LinkItem it, SheetModel m, string range)? _chgKey;
    List<(int r, int c)> _chgList = new();
    Dictionary<(int r, int c), (string dwg, string xls)>? _chgMap;
    int _chgIdx = -1;

    /// <summary>Porównanie komórka po komórce (treść tabeli z rysunku: LISP tup:dumpcells / Dwg.DumpCells)
    /// — tylko gdy w podglądzie jest dokładnie ten zakres, który ma tabela w rysunku, albo ten, na który ją przesunięto.</summary>
    void UpdateChanges(CellRange? g)
    {
        var cur = _current;
        string sheet = SheetBox.SelectedItem as string ?? "";
        bool same = cur != null && g != null && cur.DwgCells != null && !cur.IsNew && !cur.Orphan
                    && string.Equals(_file, cur.Path, StringComparison.OrdinalIgnoreCase) && sheet == cur.Sheet
                    && (string.Equals(g.Value.ToString(), cur.Range, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(g.Value.ToString(), cur.Shifted, StringComparison.OrdinalIgnoreCase))
                    && (cur.Hash == "" || cur.Stale);   // z odciskiem: tylko gdy odcisk mówi "zmieniony" (bez fałszywych alarmów)
        if (!same) { _chgKey = null; _chgMap = null; _chgList.Clear(); View.SetChanges(null); ChangeBar.Visibility = Visibility.Collapsed; return; }
        SheetModel m;
        try { m = _books.Model(_file, sheet); } catch { same = false; m = null!; }
        if (!same) { _chgKey = null; _chgMap = null; _chgList.Clear(); View.SetChanges(null); ChangeBar.Visibility = Visibility.Collapsed; return; }
        var key = (cur!, m, g!.Value.ToString());
        if (_chgKey != key)
        {
            _chgKey = key; _chgIdx = -1;
            var map = new Dictionary<(int r, int c), (string dwg, string xls)>();
            try
            {
                var rg = g!.Value;
                foreach (var (r, c, text) in Exporter.Cells(m, rg))
                {
                    var old = cur.DwgCells!.GetValueOrDefault((r, c), "");
                    if (Hex.Comparable(old) != Hex.Comparable(text)) map[(r + rg.R1, c + rg.C1)] = (old, text);
                }
            }
            catch { map.Clear(); }
            _chgMap = map;
            _chgList = map.Keys.OrderBy(k => k.r).ThenBy(k => k.c).ToList();
        }
        var rgv = g!.Value;
        bool resized = cur.DwgRows >= 0 && (cur.DwgRows != rgv.RowCount || cur.DwgCols != rgv.ColCount);
        int n = _chgList.Count;
        if (n == 0 && !resized)
        {
            View.SetChanges(null);
            // po "Popraw zakres": potwierdzenie, że to naprawdę ta tabela
            bool fixedShift = cur.Shifted != "" && string.Equals(rgv.ToString(), cur.Shifted, StringComparison.OrdinalIgnoreCase);
            ChangeBar.Visibility = fixedShift ? Visibility.Visible : Visibility.Collapsed;
            if (!fixedShift) return;
            ChangePrevBtn.Visibility = ChangeNextBtn.Visibility = ChangeShowBox.Visibility = Visibility.Collapsed;
            ChangeText.Text = "✓ Po poprawieniu zakresu dane zgadzają się z tabelą w rysunku — zapisz („Zapisz” / OK).";
            return;
        }
        View.SetChanges(ChangeShowBox.IsChecked == true && n > 0 ? _chgMap : null);
        ChangeBar.Visibility = Visibility.Visible;
        ChangePrevBtn.Visibility = ChangeNextBtn.Visibility = ChangeShowBox.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        var txt = n > 0 ? $"⟳ W Excelu zmieniono {Pl(n, "komórkę", "komórki", "komórek")} względem tabeli w rysunku"
                        : "⟳ W Excelu zmienił się rozmiar tabeli";
        if (resized) txt += $" · w rysunku {cur.DwgRows} × {cur.DwgCols}, w Excelu {rgv.RowCount} × {rgv.ColCount}";
        if (n > 0 && _chgIdx >= 0)
        {
            var k = _chgList[_chgIdx]; var (dwg, xls) = _chgMap![k];
            txt += $" · {_chgIdx + 1} z {n}: {CellName(k)}  w rysunku: {Short(dwg)}  →  w Excelu: {Short(xls)}";
        }
        else if (n > 0) txt += " · najedź na żółtą komórkę albo użyj ‹ ›: było → jest";
        ChangeText.Text = txt;
    }

    static string CellName((int r, int c) k) => CellRange.ColName(k.c) + (k.r + 1);

    static string Short(string s)
    {
        var t = SheetView.Show(s).Replace("\n", " ");
        return t.Length > 40 ? t[..40] + "…" : t;
    }

    void StepChange(int d)
    {
        int n = _chgList.Count;
        if (n == 0) return;
        _chgIdx = _chgIdx < 0 ? (d > 0 ? 0 : n - 1) : ((_chgIdx + d) % n + n) % n;
        if (ChangeShowBox.IsChecked != true) ChangeShowBox.IsChecked = true;
        UpdateChanges(View.Selection);
        var k = _chgList[_chgIdx];
        View.FocusChange(k.r, k.c);
    }

    void ChangePrev_Click(object sender, RoutedEventArgs e) => StepChange(-1);
    void ChangeNext_Click(object sender, RoutedEventArgs e) => StepChange(1);
    void ChangeShow_Click(object sender, RoutedEventArgs e)
    {
        Settings.ShowChanges = ChangeShowBox.IsChecked == true;   // zapamiętane na następne otwarcie (też w ustawieniach ⚙)
        UpdateChanges(View.Selection);
    }

    /// <summary>Polska odmiana: 1 wiersz, 2–4 wiersze, 5+ wierszy (12–14 też "wierszy").</summary>
    static string Pl(int n, string one, string few, string many) =>
        $"{n} " + (n == 1 ? one : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? few : many);

    /// <summary>Czy zakres a obejmuje więcej komórek niż b (urosła) — inaczej zmalała.</summary>
    static bool IsBigger(string a, string b)
    {
        var x = CellRange.Parse(a); var y = CellRange.Parse(b);
        return x != null && y != null && x.Value.RowCount * x.Value.ColCount >= y.Value.RowCount * y.Value.ColCount;
    }

    void Grow_Click(object sender, RoutedEventArgs e)
    {
        var g = _current != null ? CellRange.Parse(_current.Shifted != "" ? _current.Shifted : _current.Grown) : null;
        if (g != null) View.SetSelection(g);
    }

    /// <summary>"o 1 wiersz w dół", "o 2 kolumny w prawo".</summary>
    static string ShiftText(string from, string to)
    {
        var a = CellRange.Parse(from); var b = CellRange.Parse(to);
        if (a == null || b == null) return "";
        int dr = b.Value.R1 - a.Value.R1, dc = b.Value.C1 - a.Value.C1;
        var parts = new List<string>();
        if (dr != 0) parts.Add("o " + Pl(Math.Abs(dr), "wiersz", "wiersze", "wierszy") + (dr > 0 ? " w dół" : " w górę"));
        if (dc != 0) parts.Add("o " + Pl(Math.Abs(dc), "kolumnę", "kolumny", "kolumn") + (dc > 0 ? " w prawo" : " w lewo"));
        return string.Join(" i ", parts);
    }

    void ApplyRangeText()
    {
        var g = CellRange.Parse(RangeBox.Text);
        if (g != null) View.SetSelection(g);
        else if (View.Selection != null) RangeBox.Text = View.Selection.Value.ToString();
    }

    void RangeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ApplyRangeText(); e.Handled = true; }
    }

    void RangeBox_LostFocus(object sender, RoutedEventArgs e) => ApplyRangeText();

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Pliki Excel (*.xlsx;*.xlsm)|*.xlsx;*.xlsm",
            InitialDirectory = _file != "" ? System.IO.Path.GetDirectoryName(_file) ?? "" : _args.DwgDir
        };
        if (dlg.ShowDialog(this) != true) return;
        UseFile(dlg.FileName);
    }

    /// <summary>Plik wybrany przez użytkownika (Przeglądaj / ostatnie pliki ▾ / przeciągnięty do okna) dla bieżącej tabeli.</summary>
    void UseFile(string file)
    {
        if (_current == null)
        {
            // nic nie wybrano (np. rysunek bez tabel) — nowe połączenie z tym plikiem
            if (!_listMode) return;
            int n = _items.Count(i => i.IsNew) + 1;
            var it = new LinkItem { Id = "n" + n, Name = "Nowe połączenie " + n, IsNew = true, Changed = true, Handle = "nowa" };
            _items.Add(it);
            SearchBox.Text = "";
            Select(it);
        }
        Settings.AddRecent(file);
        var oldKey = _current != null ? SourceKey(_current) : "";
        OpenFile(file, SheetBox.SelectedItem as string ?? _pendingSheet, View.Selection?.ToString() ?? _pendingRange);
        if (_current == null || oldKey == "" || string.Equals(oldKey, file, StringComparison.OrdinalIgnoreCase)) return;

        // plik przeniesiony / zamieniony: to samo dla wszystkich połączeń, które brały dane ze starego pliku
        var others = _items.Where(i => i != _current && i.Remove == "" && !i.Delete && SourceKey(i) == oldKey).ToList();
        if (others.Count == 0) return;
        var r = MessageBox.Show(this,
            $"Ten sam plik ({System.IO.Path.GetFileName(oldKey)}) jest używany jeszcze w {others.Count} połączeniach.\n\n" +
            $"Zmienić plik na „{System.IO.Path.GetFileName(file)}” we wszystkich?\n(arkusze i zakresy zostaną bez zmian)",
            "Zmiana lokalizacji pliku", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) return;
        ApplyRelocation(oldKey, file, _current);
    }

    /// <summary>▾ przy "Przeglądaj": ostatnio używane pliki Excel (Settings.Recent, istniejące).</summary>
    void Recent_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = RecentBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var files = Settings.Recent().Where(File.Exists).ToList();
        if (files.Count == 0) menu.Items.Add(new MenuItem { Header = "brak ostatnio używanych plików", IsEnabled = false });
        foreach (var f in files)
        {
            // ta sama nazwa w dwóch folderach (np. kopia) — dopisz folder, inaczej pozycji nie da się odróżnić
            var name = System.IO.Path.GetFileName(f);
            if (files.Count(x => string.Equals(System.IO.Path.GetFileName(x), name, StringComparison.OrdinalIgnoreCase)) > 1)
                name += "   —   " + System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(f));
            var mi = new MenuItem { Header = name.Replace("_", "__"), ToolTip = f };
            mi.Click += (_, _) => UseFile(f);
            menu.Items.Add(mi);
        }
        menu.IsOpen = true;
    }

    // ---------- przeciąganie pliku Excel do okna ----------

    static string? DroppedFile(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length == 1 ? f[0] : null;

    void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedFile(e) != null && (EditPanel.IsEnabled || _listMode) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Window_Drop(object sender, DragEventArgs e)
    {
        var f = DroppedFile(e);
        if (f == null) return;
        var ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
        if (ext is not (".xlsx" or ".xlsm"))
        {
            MessageBox.Show(this, $"„{System.IO.Path.GetFileName(f)}” — to nie jest plik .xlsx / .xlsm.\n\n" +
                                  (ext is ".xls" or ".xlsb" ? "Otwórz go w Excelu i zapisz jako „Skoroszyt programu Excel (*.xlsx)”." : "TableUp czyta tylko pliki Excel .xlsx i .xlsm."),
                            "TableUp", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Activate();
        UseFile(f);
    }

    /// <summary>Pełna ścieżka pliku połączenia (także gdy pliku już nie ma) — do porównań przy przenoszeniu.</summary>
    string SourceKey(LinkItem it)
    {
        if (it.Path != "") return System.IO.Path.GetFullPath(it.Path).ToLowerInvariant();
        try
        {
            if (it.Rel != "" && _args.DwgDir != "") return System.IO.Path.GetFullPath(System.IO.Path.Combine(_args.DwgDir, it.Rel)).ToLowerInvariant();
            if (it.File != "") return System.IO.Path.GetFullPath(it.File).ToLowerInvariant();
        }
        catch { }
        return "";
    }

    void NewRange_Click(object sender, RoutedEventArgs e)
    {
        if (View.NewRangeMode) View.CancelNewRange(); else View.StartNewRange();
    }

    void OnNewRangeModeChanged()
    {
        bool on = View.NewRangeMode;
        NewRangeBtn.Background = on ? Accent : (Brush)Resources["BtnBg"];
        NewRangeBtn.Foreground = on ? Brushes.White : (Brush)Resources["BtnFg"];
        NewRangeBtn.Content = on ? "wskaż pierwszą komórkę i ciągnij… (Esc)" : "＋ Nowy zakres";
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (View.NewRangeMode) View.CancelNewRange();
            else Close();
            e.Handled = true;
            return;
        }
        // skróty jak w Excelu / Wordzie (opis: ZMIANY.txt, podpowiedzi przycisków)
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool inText = Keyboard.FocusedElement is TextBox;
        if (ctrl && e.Key == Key.S)
        {
            if (SaveBtn.IsEnabled && EditPanel.IsEnabled) Save_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.F && _listMode)
        {
            SetSidebar(true);
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.F5)
        {
            if (_file != "") { ReloadExcel(force: true); ShowToast("Wczytano plik Excel od nowa", Toast.Kind.Info); }
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.Z && !inText)
        {
            UndoCurrent();
            e.Handled = true;
        }
        if (!e.Handled) base.OnPreviewKeyDown(e);
    }

    /// <summary>Ctrl+Z: przywróć bieżącą tabelę do stanu z rysunku (plik / arkusz / zakres / nazwa), dopóki nie przełączono tabeli.</summary>
    void UndoCurrent()
    {
        var it = _current;
        if (it == null) return;
        if (it.IsNew) { ShowToast("Nowe połączenie — żeby je odrzucić, użyj „Usuń”", Toast.Kind.Info); return; }
        if (it.Changed)
        {
            ShowToast("Zmiany tej tabeli są już zapamiętane — „Anuluj” → „Nie” zamyka okno bez zapisu", Toast.Kind.Warn);
            return;
        }
        if (!CurrentDirty()) { ShowToast("Nie ma czego cofać", Toast.Kind.Info); return; }
        Select(it);   // ten sam LinkItem — KeepEdits się nie wykona, edytor wraca do wartości z rysunku
        ShowToast("Cofnięto zmiany tabeli", Toast.Kind.Ok);
    }

    void Fit_Click(object sender, RoutedEventArgs e) => View.FitToWindow(false);
    void Whole_Click(object sender, RoutedEventArgs e) => View.FitToWindow(true);

    void Max_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>Na cały ekran: bez cienia i zaokrągleń; ikona ▢ / ❐.</summary>
    void OnWindowStateChanged()
    {
        bool max = WindowState == WindowState.Maximized;
        RootCard.Margin = new Thickness(max ? 0 : 14);
        RootCard.CornerRadius = new CornerRadius(max ? 0 : 18);
        HeaderBorder.CornerRadius = new CornerRadius(0);   // rogi nagłówka daje przycięcie RootGrid (jedno zaokrąglenie, bez jasnej kreski)
        UpdateCardClip();
        MaxBtn.Content = max ? "❐" : "▢";
        MaxBtn.ToolTip = max ? "przywróć rozmiar okna" : "na cały ekran";
        GripIcon.Visibility = max ? Visibility.Collapsed : Visibility.Visible;
        System.Windows.Shell.WindowChrome.GetWindowChrome(this).ResizeBorderThickness = new Thickness(max ? 0 : 22);
    }

    /// <summary>Promień rogów karty we współrzędnych RootGrid (skala interfejsu powiększa też promień — dzielimy przez nią).</summary>
    double CardRadius() => WindowState == WindowState.Maximized ? 0 : 18 / Math.Max(0.5, Settings.Scale / 100.0);

    /// <summary>Całe okno przycięte jednym zaokrąglonym prostokątem: tło, nagłówek, obraz w tle i uchwyt w rogu nie wystają za rogi.</summary>
    void UpdateCardClip()
    {
        double w = RootGrid.ActualWidth, h = RootGrid.ActualHeight, r = CardRadius();
        RootGrid.Clip = w > 0 && h > 0 ? new RectangleGeometry(new Rect(0, 0, w, h), r, r) : null;
    }

    // Okno bez ramki po maksymalizacji zasłania pasek zadań — WM_GETMINMAXINFO ogranicza je do obszaru roboczego monitora.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct POINT { public int X, Y; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct MINMAXINFO { public POINT Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct MONITORINFO { public int Size; public RECT Monitor, Work; public int Flags; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_GETMINMAXINFO = 0x0024;
        if (msg == WM_GETMINMAXINFO)
        {
            var mon = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            var mi = new MONITORINFO { Size = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
            if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref mi))
            {
                var mmi = System.Runtime.InteropServices.Marshal.PtrToStructure<MINMAXINFO>(lParam);
                mmi.MaxPosition = new POINT { X = mi.Work.Left - mi.Monitor.Left, Y = mi.Work.Top - mi.Monitor.Top };
                mmi.MaxSize = new POINT { X = mi.Work.Right - mi.Work.Left, Y = mi.Work.Bottom - mi.Work.Top };
                System.Runtime.InteropServices.Marshal.StructureToPtr(mmi, lParam, true);
            }
        }
        return IntPtr.Zero;
    }

    void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) return;
        if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else DragMove();
    }

    static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        for (var p = d; p != null; p = VisualTreeHelper.GetParent(p))
            if (p is T t) return t;
        return null;
    }

    void WriteResult(Action<StringBuilder> fill)
    {
        try
        {
            var sb = new StringBuilder();
            fill(sb);
            Exporter.Save(_args.Out, sb);
        }
        catch (Exception ex) { MessageBox.Show(this, "Nie można zapisać wyniku:\n" + ex.Message, "TableUp"); }
    }

    /// <summary>Tryb testowy --shot: zrzut okna do PNG.</summary>
    void TakeShot()
    {
        App.T("bezczynne (zrzut)");
        UpdateLayout();
        var root = (FrameworkElement)Content;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerInchX;
        var bmp = new RenderTargetBitmap((int)(root.ActualWidth * dpi / 96), (int)(root.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var f = File.Create(_args.Shot)) enc.Save(f);
        _done = true;
        Close();
    }
}
