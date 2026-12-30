using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TableUp;

/// <summary>
/// Ustawienia (⚙ w nagłówku dużego okna). Zapis do %LOCALAPPDATA%\TABLEUP\settings.txt (Settings).
/// Okno budowane w kodzie (jak SetupWindow) — współdzielone z wtyczką, bez osobnego XAML.
/// </summary>
public sealed class SettingsWindow : Window
{
    readonly bool _dark;
    readonly ComboBox _theme = new() { Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
    readonly ComboBox _mode = Combo(("light", "jasny"), ("dark", "ciemny"), ("auto", "jak w AutoCAD"));
    readonly TextBlock _imgName = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 250, Margin = new Thickness(0, 0, 10, 0) };
    // obraz tła: "wbudowany:<klucz>" (zaszyty w programie — Wallpapers.cs), ścieżka własnego pliku (kopiowana przy "Zapisz") albo "" = bez obrazu
    string _img = "";
    readonly WrapPanel _tiles = new();   // kafelki do wyboru: "bez obrazu", obrazy wbudowane, własny
    readonly ComboBox _imgMode = Combo(("header", "w nagłówku"), ("window", "w tle całego okna (za mgłą)"), ("both", "w nagłówku i w tle okna"));
    // kadr obrazu (okno CropWindow) — zapis przy "Zapisz"; proporcje miejsc z dużego okna (nagłówek, całe okno)
    Rect? _cropHeader, _cropWindow;
    readonly double _headerAspect, _windowAspect;
    readonly ComboBox _imgFog = Combo(("70", "lekka"), ("85", "średnia"), ("93", "mocna"));

    static ComboBox Combo(params (string key, string text)[] items)
    {
        var cb = new ComboBox { MinWidth = 90, Margin = new Thickness(0, 0, 14, 0) };
        foreach (var (k, t) in items) cb.Items.Add(new ComboBoxItem { Content = t, Tag = k });
        cb.SelectedIndex = 0;
        return cb;
    }

    static void Pick(ComboBox cb, string key)
    {
        var it = cb.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == key);
        if (it != null) cb.SelectedItem = it;
    }

    static string Key(ComboBox cb) => (cb.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
    readonly ComboBox _scale = new() { Width = 110, HorizontalAlignment = HorizontalAlignment.Left };
    readonly ComboBox _decimal = Combo(("dot", "kropka: 1 234.5"), ("comma", "przecinek: 1 234,5"), ("windows", WindowsNumber()));

    /// <summary>"jak w Windows: 1 234,5" — z przykładem z tego komputera.</summary>
    static string WindowsNumber() { var (dec, grp) = Settings.SeparatorsFor("windows"); return $"jak w Windows: 1{grp}234{dec}5"; }
    readonly CheckBox _changes = new() { Content = "podświetlaj komórki zmienione w Excelu (żółte)" };
    readonly CheckBox _notify = new() { Content = "po otwarciu rysunku powiadamiaj o zmianach w Excelu i brakujących plikach" };
    readonly CheckBox _update = new() { Content = "sprawdzaj, czy na serwerze jest nowsza wersja" };
    readonly ListBox _dirs = new() { Height = 78 };
    readonly TextBox _cmd = new() { Width = 140, Padding = new Thickness(6, 3, 6, 3), CharacterCasing = CharacterCasing.Upper };
    readonly TextBlock _cmdHint = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };
    static readonly int[] Scales = [90, 100, 110, 125, 150];

    Brush Fg, Sub, Card, Line, BtnBg;

    public SettingsWindow(bool dark, double headerAspect = 14, double windowAspect = 1.4)
    {
        _dark = dark;
        _headerAspect = headerAspect; _windowAspect = windowAspect;
        Fg = B(dark ? "#ECEEF2" : "#222222"); Sub = B(dark ? "#9AA3B5" : "#777784"); Card = B(dark ? "#1E2129" : "#FFFFFF");
        Line = B(dark ? "#343B4A" : "#E4E4EA"); BtnBg = B(dark ? "#2B303C" : "#FFFFFF");
        Title = "TableUp — ustawienia";
        Width = 560; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI"); FontSize = 13; Background = Card; Foreground = Fg;

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };

        root.Children.Add(Section("MOTYW (KOLORY OKNA)"));
        foreach (var (key, name) in Skins.Colors) _theme.Items.Add(ThemeItem(key, name));
        var themeRow = new WrapPanel();
        themeRow.Children.Add(Lbl("Kolor:")); themeRow.Children.Add(_theme);
        themeRow.Children.Add(Lbl("   Tryb:")); themeRow.Children.Add(_mode);
        root.Children.Add(themeRow);
        root.Children.Add(Hint("Każdy kolor jest w wersji jasnej i ciemnej. „Jak w AutoCAD” — jasny albo ciemny tak jak AutoCAD. " +
                               "Przełącznik słońce / księżyc w nagłówku zmienia tylko jasny ↔ ciemny. Podgląd Excela zostaje jasny jak w Excelu."));

        root.Children.Add(Section("OBRAZ W TLE (TAPETA)"));
        root.Children.Add(_tiles);
        var imgRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        _imgName.Foreground = Fg;
        imgRow.Children.Add(_imgName);
        var pick = Btn("Wybierz obraz…"); pick.Click += (_, _) => PickImage();
        imgRow.Children.Add(pick);
        root.Children.Add(imgRow);
        var imgOpts = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        imgOpts.Children.Add(Lbl("Gdzie:")); imgOpts.Children.Add(_imgMode);
        imgOpts.Children.Add(Lbl("Mgła tła:")); imgOpts.Children.Add(_imgFog);
        root.Children.Add(imgOpts);
        var imgPos = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var cropH = Btn("Kadr nagłówka…"); cropH.Click += (_, _) => EditCrop("header");
        var cropW = Btn("Kadr tła okna…"); cropW.Margin = new Thickness(8, 0, 0, 0); cropW.Click += (_, _) => EditCrop("window");
        imgPos.Children.Add(cropH); imgPos.Children.Add(cropW);
        root.Children.Add(imgPos);
        root.Children.Add(Hint("Obrazy wbudowane w program albo własny plik (.png / .jpg). W nagłówku po lewej przykryty kolorem motywu, żeby tytuł był czytelny; w tle okna — za mgłą " +
                               "w kolorze tła (pola, przyciski i podgląd Excela zostają na wierzchu). „Kadr…” — ramką wybierasz, którą część obrazu widać. " +
                               "Program zapamiętuje kopię obrazu — oryginał można potem przenieść albo usunąć."));

        root.Children.Add(Section("WIELKOŚĆ INTERFEJSU"));
        foreach (var s in Scales) _scale.Items.Add(s + " %");
        root.Children.Add(_scale);
        root.Children.Add(Hint("Większe napisy i przyciski (jak powiększenie w przeglądarce), np. na dużym monitorze. To okno zmienia się od razu " +
                               "i samo rośnie / maleje w tej samej proporcji; panel — od następnego otwarcia."));

        root.Children.Add(Section("LICZBY W TABELACH"));
        var decRow = new WrapPanel();
        decRow.Children.Add(Lbl("Znak dziesiętny:")); decRow.Children.Add(_decimal);
        root.Children.Add(decRow);
        root.Children.Add(Hint("Tak liczby są zapisywane w rysunku. „Jak w Windows” pisze tak samo jak zwykły DATALINK. " +
                               "Po zmianie tabele z ułamkami pokażą się jako zmienione — „Aktualizuj wszystko” zapisze je na nowo. W zespole ustawcie tak samo."));

        root.Children.Add(Section("PRACA"));
        foreach (var cb in new[] { _changes, _notify, _update }) { cb.Foreground = Fg; cb.Margin = new Thickness(0, 3, 0, 3); root.Children.Add(cb); }
        var src = Settings.Source;
        root.Children.Add(Hint(src != "" ? "Folder instalacji (tu szukamy nowej wersji): " + src
                                         : "Folder instalacji nieznany — zainstaluj program ponownie z serwera, żeby sprawdzanie wersji działało."));

        root.Children.Add(Section("DODATKOWE FOLDERY DO SZUKANIA PRZENIESIONYCH PLIKÓW EXCEL"));
        _dirs.Background = B(dark ? "#262B36" : "#F6F6F9"); _dirs.Foreground = Fg; _dirs.BorderBrush = Line;
        root.Children.Add(_dirs);
        var dirBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var add = Btn("Dodaj folder…"); add.Click += (_, _) => AddDir();
        var del = Btn("Usuń"); del.Margin = new Thickness(8, 0, 0, 0); del.Click += (_, _) => { if (_dirs.SelectedItem != null) _dirs.Items.Remove(_dirs.SelectedItem); };
        dirBtns.Children.Add(add); dirBtns.Children.Add(del);
        root.Children.Add(dirBtns);
        root.Children.Add(Hint("Gdy plik Excel zniknie (przeniesiony, zmieniona nazwa), program szuka go obok starego miejsca, obok rysunku — i w tych folderach (do 3 poziomów w głąb)."));

        root.Children.Add(Section("KOMENDA I WERSJA"));
        var cmdRow = new StackPanel { Orientation = Orientation.Horizontal };
        cmdRow.Children.Add(new TextBlock { Text = "Komenda w AutoCAD:", Foreground = Fg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        _cmd.Text = CommandName.Current;
        _cmd.Background = B(dark ? "#262B36" : "#F6F6F9"); _cmd.Foreground = Fg; _cmd.BorderBrush = Line; _cmd.CaretBrush = Fg;
        _cmd.TextChanged += (_, _) => CheckCmd();
        cmdRow.Children.Add(_cmd);
        root.Children.Add(cmdRow);
        root.Children.Add(_cmdHint);
        CheckCmd();
        var ver = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        ver.Children.Add(new TextBlock { Text = "Wersja " + AppInfo.Label + (AppInfo.IsTest ? " (testowa)" : ""), Foreground = Fg, VerticalAlignment = VerticalAlignment.Center });
        var news = Btn("Co nowego"); news.Margin = new Thickness(14, 0, 0, 0); news.Click += (_, _) => WhatsNew.Show(this, "", _dark);
        ver.Children.Add(news);
        root.Children.Add(ver);

        var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = Btn("Anuluj"); cancel.IsCancel = true; cancel.Click += (_, _) => { DialogResult = false; };
        var ok = Btn("Zapisz"); ok.IsDefault = true; ok.Margin = new Thickness(10, 0, 0, 0);
        ok.Background = B("#1E9E75"); ok.Foreground = Brushes.White; ok.BorderBrush = B("#1E9E75");
        ok.Click += (_, _) =>
        {
            var err = CommandName.Check(_cmd.Text);
            if (err != "") { MessageBox.Show(this, err, "TableUp — komenda", MessageBoxButton.OK, MessageBoxImage.Warning); _cmd.Focus(); return; }
            Save();
            DialogResult = true;
        };
        bottom.Children.Add(cancel); bottom.Children.Add(ok);

        // przyciski przypięte na dole (jak w ustawieniach Windows / przeglądarek) — przewija się tylko środek;
        // wcześniej "Zapisz" było na końcu długiej listy i po zmianie motywu trzeba było przewijać w dół (uwaga użytkownika)
        var footer = new Border
        {
            Background = Card, BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(22, 12, 22, 12),
            Child = bottom
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        var dock = new DockPanel();
        dock.Children.Add(footer);
        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root });
        Content = dock;
        // wysokość: tyle, ile treść, ale nie więcej niż ekran (wtedy przewija się środek, przyciski zostają)
        MaxHeight = Math.Min(820, SystemParameters.WorkArea.Height - 40);
        LoadValues();
    }

    void LoadValues()
    {
        Settings.Reload();
        var t = Settings.ThemeColor;
        _theme.SelectedItem = _theme.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == t) ?? _theme.Items[0];
        Pick(_mode, Settings.ThemeMode);
        _img = Settings.HeaderImage;
        ShowImg();
        BuildTiles();
        Pick(_imgMode, Settings.ImageMode);
        _cropHeader = Settings.Crop("header"); _cropWindow = Settings.Crop("window");
        var fog = Settings.ImageFog;
        Pick(_imgFog, fog <= 75 ? "70" : fog <= 88 ? "85" : "93");
        int i = Array.IndexOf(Scales, Settings.Scale);
        _scale.SelectedIndex = i >= 0 ? i : 1;
        Pick(_decimal, Settings.Decimal);
        _changes.IsChecked = Settings.ShowChanges;
        _notify.IsChecked = Settings.Notify;
        _update.IsChecked = Settings.UpdateCheck;
        foreach (var d in Settings.SearchDirs) _dirs.Items.Add(d);
    }

    void Save()
    {
        Settings.ThemeColor = (_theme.SelectedItem as ComboBoxItem)?.Tag as string ?? "fiolet";
        Settings.ThemeMode = Key(_mode) is { Length: > 0 } m ? m : "light";
        SaveImage();
        Settings.ImageMode = Key(_imgMode);
        Settings.SetCrop("header", _cropHeader); Settings.SetCrop("window", _cropWindow);
        if (int.TryParse(Key(_imgFog), out int fogv)) Settings.ImageFog = fogv;
        Settings.Scale = Scales[Math.Max(0, _scale.SelectedIndex)];
        Settings.Decimal = Key(_decimal);
        Settings.ShowChanges = _changes.IsChecked == true;
        Settings.Notify = _notify.IsChecked == true;
        Settings.UpdateCheck = _update.IsChecked == true;
        Settings.SearchDirs = _dirs.Items.Cast<string>().ToList();
        var cmd = _cmd.Text.Trim().ToUpperInvariant();
        if (cmd != CommandName.Current.ToUpperInvariant()) { CommandName.Save(cmd); CommandChanged = true; }
    }

    /// <summary>Pozycja listy motywów: dwa kwadraciki (kolor nagłówka i akcentu) + nazwa.</summary>
    ComboBoxItem ThemeItem(string key, string name)
    {
        // kwadraciki: nagłówek jasnej wersji, nagłówek ciemnej, akcent
        Skin l = Skins.Get(key, false), d = Skins.Get(key, true);
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3, 0, 0, 3), Background = B(l.Header), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new Border { Width = 14, Height = 14, Background = B(d.Card), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new Border { Width = 7, Height = 14, CornerRadius = new CornerRadius(0, 3, 3, 0), Background = B(l.Accent), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        return new ComboBoxItem { Content = sp, Tag = key };
    }

    void ShowImg() => _imgName.Text = _img == "" ? "bez obrazu"
                                    : Wallpapers.IsBuiltin(_img) ? Wallpapers.Name(Wallpapers.KeyOf(_img))
                                    : File.Exists(_img) ? Path.GetFileName(_img) : "bez obrazu";

    void PickImage()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Obrazy (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp", Title = "Obraz w tle okna TableUp" };
        if (dlg.ShowDialog(this) != true) return;
        SetImg(dlg.FileName);
        BuildTiles();   // kafelek "własny" z nowym obrazem
    }

    /// <summary>Wybór obrazu (kafelek albo plik): nowy obraz = kadr od nowa (środek).</summary>
    void SetImg(string setting)
    {
        if (setting == _img) return;
        _img = setting;
        _cropHeader = _cropWindow = null;
        ShowImg();
        MarkTiles();
    }

    /// <summary>Kafelki: "bez obrazu", obrazy wbudowane w program, na końcu własny (jeśli wybrany).</summary>
    void BuildTiles()
    {
        _tiles.Children.Clear();
        _tiles.Children.Add(Tile("", "bez obrazu", null));
        foreach (var (key, name) in Wallpapers.All)
            _tiles.Children.Add(Tile(Wallpapers.Setting(key), name, Wallpapers.Image(key, 260)));
        if (_img != "" && !Wallpapers.IsBuiltin(_img) && File.Exists(_img))
        {
            ImageSource? own = null;
            try
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;   // własny obraz pod tą samą nazwą — patrz MainWindow.ApplyHeaderImage
                b.DecodePixelWidth = 260;
                b.UriSource = new Uri(_img);
                b.EndInit();
                b.Freeze();
                own = b;
            }
            catch { }
            _tiles.Children.Add(Tile(_img, "własny: " + Path.GetFileName(_img), own));
        }
        MarkTiles();
    }

    Border Tile(string setting, string name, ImageSource? src)
    {
        var inner = src != null
            ? new Border { Background = new ImageBrush(src) { Stretch = Stretch.UniformToFill }, CornerRadius = new CornerRadius(4) }
            : new Border
            {
                Background = B(_dark ? "#262B36" : "#F2F2F6"), CornerRadius = new CornerRadius(4),
                Child = new TextBlock { Text = "bez obrazu", Foreground = Sub, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
        var tile = new Border
        {
            Width = 104, Height = 60, Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Padding = new Thickness(1),
            Tag = setting, ToolTip = name, Cursor = System.Windows.Input.Cursors.Hand, Child = inner
        };
        tile.MouseLeftButtonUp += (_, _) => SetImg(setting);
        return tile;
    }

    /// <summary>Ramka wokół wybranego kafelka.</summary>
    void MarkTiles()
    {
        foreach (var t in _tiles.Children.OfType<Border>())
            t.BorderBrush = string.Equals((string?)t.Tag ?? "", _img, StringComparison.OrdinalIgnoreCase) ? B("#1E9E75") : Brushes.Transparent;
    }

    /// <summary>Okno "Kadr" dla nagłówka albo tła okna — ramka w proporcjach tego miejsca.</summary>
    void EditCrop(string target)
    {
        var file = Wallpapers.Resolve(_img);   // obraz wbudowany rozpakowywany do pliku — CropWindow pracuje na pliku
        if (file == "") { MessageBox.Show(this, "Najpierw wybierz obraz (kafelek albo „Wybierz obraz…”).", "TableUp"); return; }
        bool header = target == "header";
        var w = new CropWindow(file, header ? _headerAspect : _windowAspect, header ? _cropHeader : _cropWindow, _dark,
                               header ? "nagłówek okna" : "tło całego okna") { Owner = this };
        if (w.ShowDialog() != true) return;
        if (header) _cropHeader = w.Result; else _cropWindow = w.Result;
    }

    /// <summary>Zapis wyboru obrazu: wbudowany — sam klucz ("wbudowany:…", rozpakowywany przy użyciu),
    /// własny — kopia do %LOCALAPPDATA%\TABLEUP\header.* (oryginał można potem przenieść); "" = bez obrazu.</summary>
    void SaveImage()
    {
        var cur = Settings.HeaderImage;
        if (string.Equals(_img, cur, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            foreach (var old in Directory.Exists(Settings.Dir) ? Directory.GetFiles(Settings.Dir, "header.*") : Array.Empty<string>())
                if (!string.Equals(old, _img, StringComparison.OrdinalIgnoreCase)) File.Delete(old);
            if (Wallpapers.IsBuiltin(_img)) { Settings.HeaderImage = _img; return; }
            if (_img == "" || !File.Exists(_img)) { Settings.HeaderImage = ""; return; }
            var dst = Path.Combine(Settings.Dir, "header" + Path.GetExtension(_img).ToLowerInvariant());
            File.Copy(_img, dst, true);
            Settings.HeaderImage = dst;
        }
        catch (Exception ex) { MessageBox.Show(this, "Nie można zapisać obrazu:\n" + ex.Message, "TableUp"); }
    }

    /// <summary>Zmieniono komendę — działa po ponownym uruchomieniu AutoCAD (LISP / wtyczka czytają command.txt przy wczytaniu).</summary>
    public bool CommandChanged { get; private set; }

    /// <summary>Podpowiedź pod polem komendy: błąd (czerwony), skrót z pgp (żółty), zmiana po restarcie AutoCAD.</summary>
    void CheckCmd()
    {
        var s = _cmd.Text.Trim();
        var err = CommandName.Check(s);
        bool same = string.Equals(s, CommandName.Current, StringComparison.OrdinalIgnoreCase);
        // skrót z pgp — tylko przy nowej nazwie (obecną użytkownik już kiedyś wybrał świadomie w instalatorze)
        string pgp = err == "" && !same ? CommandName.PgpConflict(s) : "";
        if (err != "") { _cmdHint.Text = err; _cmdHint.Foreground = B("#E04848"); }
        else if (pgp != "")
        {
            _cmdHint.Text = $"W Twoich skrótach AutoCAD (pgp) {s.ToUpperInvariant()} = {pgp}. TableUp ma pierwszeństwo, a {pgp} trzeba będzie wpisywać pełną nazwą.";
            _cmdHint.Foreground = B(_dark ? "#F0C674" : "#9A6B00");
        }
        else if (!same)
        { _cmdHint.Text = "Nowa komenda zadziała po ponownym uruchomieniu AutoCAD."; _cmdHint.Foreground = Sub; }
        else { _cmdHint.Text = "Krótka komenda otwierająca TableUp (zawsze działa też pełna nazwa TableUp)."; _cmdHint.Foreground = Sub; }
    }

    void AddDir()
    {
#if NETFRAMEWORK
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Folder, w którym szukać przeniesionych plików Excel" };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        var path = dlg.SelectedPath;
#else
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Folder, w którym szukać przeniesionych plików Excel" };
        if (dlg.ShowDialog(this) != true) return;
        var path = dlg.FolderName;
#endif
        if (path != "" && !_dirs.Items.Cast<string>().Any(d => string.Equals(d, path, StringComparison.OrdinalIgnoreCase))) _dirs.Items.Add(path);
    }

    TextBlock Lbl(string text) => new() { Text = text, Foreground = Fg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };

    TextBlock Section(string text) => new() { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Sub, Margin = new Thickness(0, 16, 0, 7) };
    TextBlock Hint(string text) => new() { Text = text, FontSize = 11.5, Foreground = Sub, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };

    Button Btn(string text) => new()
    {
        Content = text, Padding = new Thickness(14, 5, 14, 5), Background = BtnBg, Foreground = Fg, BorderBrush = Line,
        Cursor = System.Windows.Input.Cursors.Hand
    };

    static Brush B(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
}

/// <summary>"Co nowego": sekcje pliku ZMIANY.txt ("== 1.5.0 ==") nowsze niż podana wersja ("" = wszystkie).</summary>
public static class WhatsNew
{
    public static string FilePath()
    {
        foreach (var dir in new[] { Settings.Dir, AppContext.BaseDirectory })
        {
            var f = Path.Combine(dir, "ZMIANY.txt");
            if (File.Exists(f)) return f;
        }
        return "";
    }

    /// <summary>Tekst zmian nowszych niż `from` (np. "1.4.15"); pusty, gdy nic albo brak pliku.</summary>
    public static string Text(string from, string? file = null)
    {
        var f = file != null && File.Exists(file) ? file : FilePath();
        if (f == "") return "";
        // "1.5" i "1.5.0" to ta sama wersja (Version uważa 1.5 < 1.5.0 — przez to "co nowego od 1.5" pokazywało też 1.5.0)
        static Version N(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
        Version? fromV = Version.TryParse(from, out var fv0) ? N(fv0) : null;
        var sb = new System.Text.StringBuilder();
        bool take = false;
        foreach (var line in File.ReadAllLines(f))
        {
            var m = System.Text.RegularExpressions.Regex.Match(line, @"^==\s*([\d.]+)\s*==");
            if (m.Success)
            {
                take = !Version.TryParse(m.Groups[1].Value, out var v) || fromV == null || N(v) > fromV;
                // pusta linia przed sekcją jest już w pliku — bez dokładania drugiej
                if (take) { if (sb.Length > 0 && !sb.ToString().EndsWith("\n\n") && !sb.ToString().EndsWith("\r\n\r\n")) sb.AppendLine(); sb.AppendLine("Wersja " + m.Groups[1].Value); }
                continue;
            }
            if (take && sb.Length > 0) sb.AppendLine(line);
        }
        return sb.ToString().Trim();
    }

    public static void Show(Window? owner, string from, bool dark, string? file = null)
    {
        var text = Text(from, file);
        if (text == "") { MessageBox.Show(owner!, "Brak opisu zmian (plik ZMIANY.txt).", "TableUp"); return; }
        Brush fg = B(dark ? "#ECEEF2" : "#222222"), bg = B(dark ? "#1E2129" : "#FFFFFF");
        var w = new Window
        {
            Title = from != "" ? "TableUp — co nowego od wersji " + from : "TableUp — co nowego",
            Width = 640, Height = 520, WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Owner = owner, ShowInTaskbar = owner == null, Background = bg, FontFamily = new FontFamily("Segoe UI"),
            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new TextBlock { Text = text, Foreground = fg, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(22, 18, 22, 18), LineHeight = 20 }
            }
        };
        w.ShowDialog();
    }

    static Brush B(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
}
