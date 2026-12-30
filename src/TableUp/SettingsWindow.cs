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
    readonly ComboBox _mode = Combo(("light", Lang.S("settings.theme.light")), ("dark", Lang.S("settings.theme.dark")), ("auto", Lang.S("settings.theme.auto")));
    readonly TextBlock _imgName = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 250, Margin = new Thickness(0, 0, 10, 0) };
    // obraz tła: "wbudowany:<klucz>" (zaszyty w programie — Wallpapers.cs), ścieżka własnego pliku (kopiowana przy "Zapisz") albo "" = bez obrazu
    string _img = "";
    readonly WrapPanel _tiles = new();   // kafelki do wyboru: "bez obrazu", obrazy wbudowane, własny
    readonly ComboBox _imgMode = Combo(("header", Lang.S("settings.image.place.header")), ("window", Lang.S("settings.image.place.window")), ("both", Lang.S("settings.image.place.both")));
    // kadr obrazu (okno CropWindow) — zapis przy "Zapisz"; proporcje miejsc z dużego okna (nagłówek, całe okno)
    Rect? _cropHeader, _cropWindow;
    readonly double _headerAspect, _windowAspect;
    readonly ComboBox _imgFog = Combo(("70", Lang.S("settings.image.fog.light")), ("85", Lang.S("settings.image.fog.medium")), ("93", Lang.S("settings.image.fog.strong")));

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
    readonly ComboBox _decimal = Combo(("dot", Lang.S("settings.numbers.dot")), ("comma", Lang.S("settings.numbers.comma")), ("windows", WindowsNumber()));

    /// <summary>"jak w Windows: 1 234,5" — z przykładem z tego komputera.</summary>
    static string WindowsNumber() { var (dec, grp) = Settings.SeparatorsFor("windows"); return Lang.S("settings.numbers.windows", grp, dec); }
    readonly CheckBox _changes = new() { Content = Lang.S("settings.work.changes") };
    readonly CheckBox _notify = new() { Content = Lang.S("settings.work.notify") };
    readonly CheckBox _update = new() { Content = Lang.S("settings.work.update") };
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
        Title = Lang.S("settings.title");
        Width = 560; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI"); FontSize = 13; Background = Card; Foreground = Fg;

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };

        root.Children.Add(Section(Lang.S("settings.language.section")));
        root.Children.Add(_language);
        root.Children.Add(Hint(Lang.S("settings.language.hint")));

        root.Children.Add(Section(Lang.S("settings.theme")));
        foreach (var (key, name) in Skins.Colors) _theme.Items.Add(ThemeItem(key, Lang.S(name)));
        var themeRow = new WrapPanel();
        themeRow.Children.Add(Lbl(Lang.S("settings.theme.color"))); themeRow.Children.Add(_theme);
        themeRow.Children.Add(Lbl(Lang.S("settings.theme.mode"))); themeRow.Children.Add(_mode);
        root.Children.Add(themeRow);
        root.Children.Add(Hint(Lang.S("settings.theme.hint")));

        root.Children.Add(Section(Lang.S("settings.image")));
        root.Children.Add(_tiles);
        var imgRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        _imgName.Foreground = Fg;
        imgRow.Children.Add(_imgName);
        var pick = Btn(Lang.S("settings.image.pick")); pick.Click += (_, _) => PickImage();
        imgRow.Children.Add(pick);
        root.Children.Add(imgRow);
        var imgOpts = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        imgOpts.Children.Add(Lbl(Lang.S("settings.image.place"))); imgOpts.Children.Add(_imgMode);
        imgOpts.Children.Add(Lbl(Lang.S("settings.image.fog"))); imgOpts.Children.Add(_imgFog);
        root.Children.Add(imgOpts);
        var imgPos = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var cropH = Btn(Lang.S("settings.image.cropHeader")); cropH.Click += (_, _) => EditCrop("header");
        var cropW = Btn(Lang.S("settings.image.cropWindow")); cropW.Margin = new Thickness(8, 0, 0, 0); cropW.Click += (_, _) => EditCrop("window");
        imgPos.Children.Add(cropH); imgPos.Children.Add(cropW);
        root.Children.Add(imgPos);
        root.Children.Add(Hint(Lang.S("settings.image.hint")));

        root.Children.Add(Section(Lang.S("settings.scale")));
        foreach (var s in Scales) _scale.Items.Add(s + " %");
        root.Children.Add(_scale);
        root.Children.Add(Hint(Lang.S("settings.scale.hint")));

        root.Children.Add(Section(Lang.S("settings.numbers")));
        var decRow = new WrapPanel();
        decRow.Children.Add(Lbl(Lang.S("settings.numbers.decimal"))); decRow.Children.Add(_decimal);
        root.Children.Add(decRow);
        root.Children.Add(Hint(Lang.S("settings.numbers.hint")));

        root.Children.Add(Section(Lang.S("settings.work")));
        foreach (var cb in new[] { _changes, _notify, _update }) { cb.Foreground = Fg; cb.Margin = new Thickness(0, 3, 0, 3); root.Children.Add(cb); }
        var src = Settings.Source;
        root.Children.Add(Hint(src != "" ? Lang.S("settings.work.source", src)
                                         : Lang.S("settings.work.sourceUnknown")));

        root.Children.Add(Section(Lang.S("settings.folders")));
        _dirs.Background = B(dark ? "#262B36" : "#F6F6F9"); _dirs.Foreground = Fg; _dirs.BorderBrush = Line;
        root.Children.Add(_dirs);
        var dirBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var add = Btn(Lang.S("settings.folders.add")); add.Click += (_, _) => AddDir();
        var del = Btn(Lang.S("settings.folders.remove")); del.Margin = new Thickness(8, 0, 0, 0); del.Click += (_, _) => { if (_dirs.SelectedItem != null) _dirs.Items.Remove(_dirs.SelectedItem); };
        dirBtns.Children.Add(add); dirBtns.Children.Add(del);
        root.Children.Add(dirBtns);
        root.Children.Add(Hint(Lang.S("settings.folders.hint")));

        root.Children.Add(Section(Lang.S("settings.command")));
        var cmdRow = new StackPanel { Orientation = Orientation.Horizontal };
        cmdRow.Children.Add(new TextBlock { Text = Lang.S("settings.command.name"), Foreground = Fg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        _cmd.Text = CommandName.Current;
        _cmd.Background = B(dark ? "#262B36" : "#F6F6F9"); _cmd.Foreground = Fg; _cmd.BorderBrush = Line; _cmd.CaretBrush = Fg;
        _cmd.TextChanged += (_, _) => CheckCmd();
        cmdRow.Children.Add(_cmd);
        root.Children.Add(cmdRow);
        root.Children.Add(_cmdHint);
        CheckCmd();
        var ver = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        ver.Children.Add(new TextBlock { Text = AppInfo.IsTest ? Lang.S("settings.version.test", AppInfo.Label) : Lang.S("settings.version", AppInfo.Label), Foreground = Fg, VerticalAlignment = VerticalAlignment.Center });
        var news = Btn(Lang.S("settings.whatsNew")); news.Margin = new Thickness(14, 0, 0, 0); news.Click += (_, _) => WhatsNew.Show(this, "", _dark);
        ver.Children.Add(news);
        root.Children.Add(ver);

        var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = Btn(Lang.S("settings.cancel")); cancel.IsCancel = true; cancel.Click += (_, _) => { DialogResult = false; };
        var ok = Btn(Lang.S("settings.save")); ok.IsDefault = true; ok.Margin = new Thickness(10, 0, 0, 0);
        ok.Background = B("#1E9E75"); ok.Foreground = Brushes.White; ok.BorderBrush = B("#1E9E75");
        ok.Click += (_, _) =>
        {
            var err = CommandName.Check(_cmd.Text);
            if (err != "") { MessageBox.Show(this, err, Lang.S("settings.command.errorTitle"), MessageBoxButton.OK, MessageBoxImage.Warning); _cmd.Focus(); return; }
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
        Pick(_language, Lang.ReadChoice());
        _language.HorizontalAlignment = HorizontalAlignment.Left;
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
        if (Key(_language) != Lang.ReadChoice()) LanguageChanged = Lang.SaveChoice(Key(_language));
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

    void ShowImg() => _imgName.Text = _img == "" ? Lang.S("settings.image.none")
                                    : Wallpapers.IsBuiltin(_img) ? Wallpapers.Name(Wallpapers.KeyOf(_img))
                                    : File.Exists(_img) ? Path.GetFileName(_img) : Lang.S("settings.image.none");

    void PickImage()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Lang.S("settings.image.pick.filter") + "|*.png;*.jpg;*.jpeg;*.bmp", Title = Lang.S("settings.image.pick.title") };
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
        _tiles.Children.Add(Tile("", Lang.S("settings.image.none"), null));
        foreach (var (key, name) in Wallpapers.All)
            _tiles.Children.Add(Tile(Wallpapers.Setting(key), Lang.S(name), Wallpapers.Image(key, 260)));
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
            _tiles.Children.Add(Tile(_img, Lang.S("settings.image.own", Path.GetFileName(_img)), own));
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
                Child = new TextBlock { Text = Lang.S("settings.image.none"), Foreground = Sub, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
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
        if (file == "") { MessageBox.Show(this, Lang.S("settings.image.pickFirst"), "TableUp"); return; }
        bool header = target == "header";
        var w = new CropWindow(file, header ? _headerAspect : _windowAspect, header ? _cropHeader : _cropWindow, _dark,
                               header ? Lang.S("settings.crop.header") : Lang.S("settings.crop.window")) { Owner = this };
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
        catch (Exception ex) { MessageBox.Show(this, Lang.S("settings.image.saveError", ex.Message), "TableUp"); }
    }

    /// <summary>Zmieniono komendę — działa po ponownym uruchomieniu AutoCAD (LISP / wtyczka czytają command.txt przy wczytaniu).</summary>
    public bool CommandChanged { get; private set; }

    /// <summary>Zmieniono język — działa po ponownym uruchomieniu AutoCAD: panel i wstążka biorą napisy przy tworzeniu,
    /// zmiana od razu dałaby mieszankę języków.</summary>
    public bool LanguageChanged { get; private set; }

    // nazwy języków zawsze we własnym języku — żeby dało się wrócić, gdy ktoś wybierze nieznany
    readonly ComboBox _language = Combo((Lang.Auto, Lang.S("settings.language.auto")), ("pl", "Polski"), ("en", "English"));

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
            _cmdHint.Text = Lang.S("settings.command.pgp", s.ToUpperInvariant(), pgp);
            _cmdHint.Foreground = B(_dark ? "#F0C674" : "#9A6B00");
        }
        else if (!same)
        { _cmdHint.Text = Lang.S("settings.command.restart"); _cmdHint.Foreground = Sub; }
        else { _cmdHint.Text = Lang.S("settings.command.hint"); _cmdHint.Foreground = Sub; }
    }

    void AddDir()
    {
#if NETFRAMEWORK
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = Lang.S("settings.folders.add.title") };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        var path = dlg.SelectedPath;
#else
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Lang.S("settings.folders.add.title") };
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
            if (FileIn(dir) is var f && File.Exists(f)) return f;
        return "";
    }

    /// <summary>Opis zmian w folderze: po angielsku CHANGES.txt, a gdy go nie ma (starsze wydanie) — ZMIANY.txt.</summary>
    public static string FileIn(string dir)
    {
        var en = Path.Combine(dir, "CHANGES.txt");
        return Lang.Current != "pl" && File.Exists(en) ? en : Path.Combine(dir, "ZMIANY.txt");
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
                if (take) { if (sb.Length > 0 && !sb.ToString().EndsWith("\n\n") && !sb.ToString().EndsWith("\r\n\r\n")) sb.AppendLine(); sb.AppendLine(Lang.S("settings.whatsNew.version", m.Groups[1].Value)); }
                continue;
            }
            if (take && sb.Length > 0) sb.AppendLine(line);
        }
        return sb.ToString().Trim();
    }

    public static void Show(Window? owner, string from, bool dark, string? file = null)
    {
        var text = Text(from, file);
        if (text == "") { MessageBox.Show(owner!, Lang.S("settings.whatsNew.missing"), "TableUp"); return; }
        Brush fg = B(dark ? "#ECEEF2" : "#222222"), bg = B(dark ? "#1E2129" : "#FFFFFF");
        var w = new Window
        {
            Title = from != "" ? Lang.S("settings.whatsNew.titleSince", from) : Lang.S("settings.whatsNew.title"),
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
