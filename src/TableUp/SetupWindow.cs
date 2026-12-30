using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TableUp;

/// <summary>Okno instalatora (dwuklik na TableUp.exe albo --setup): samo rozpoznaje, czy instalować, aktualizować czy usuwać.</summary>
public sealed class SetupWindow : Window
{
    readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
    readonly TextBlock _sub = new() { FontSize = 12, Foreground = B("#C9C5F0") };
    readonly TextBlock _msg = new() { FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Foreground = B("#333"), LineHeight = 20 };
    readonly TextBlock _status = new() { FontSize = 12, Foreground = B("#8A8A96"), Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
    readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    readonly TextBlock _logLink = new() { FontSize = 11.5, Foreground = B("#8A8A96"),
                                          Cursor = System.Windows.Input.Cursors.Hand, TextDecorations = TextDecorations.Underline,
                                          Margin = new Thickness(0, 14, 0, 0) };

    // komenda w AutoCAD (domyślnie TU) — widoczna przy instalacji / aktualizacji
    readonly StackPanel _cmdPanel = new() { Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed };
    readonly TextBox _cmdBox = new() { FontSize = 15, Padding = new Thickness(8, 5, 8, 5), Width = 220, HorizontalAlignment = HorizontalAlignment.Left,
                                       CharacterCasing = CharacterCasing.Upper, MaxLength = 30 };
    readonly TextBlock _cmdHint = new() { FontSize = 11.5, Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap };

    // pełny AutoCAD 2021+: wbudowany w AutoCAD albo osobne okno (jak w LT) — widoczne tylko, gdy jest wybór
    readonly StackPanel _modePanel = new() { Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed };
    readonly RadioButton _modeCad = new() { FontSize = 12.5, Margin = new Thickness(0, 0, 0, 6) };
    readonly RadioButton _modeWin = new() { FontSize = 12.5 };

    // język: zmienia od razu to okno, a po instalacji także program; bez wyboru zostaje dotychczasowy (przy pierwszej instalacji "auto")
    readonly ComboBox _lang = new() { MinWidth = 84, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
    bool _langPicked;

    // nagłówki pól; teksty stałe okna ustawia ApplyTexts
    readonly TextBlock _cmdHead = new() { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = B("#9A9AA6"), Margin = new Thickness(0, 0, 0, 5) };
    readonly TextBlock _modeHead = new() { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = B("#9A9AA6"), Margin = new Thickness(0, 0, 0, 6) };

    static SolidColorBrush B(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;

    // --update-wait (przycisk "Aktualizuj…" w programie): instalator czeka, aż użytkownik zamknie AutoCAD, i sam aktualizuje
    readonly bool _waitForCad;
    System.Windows.Threading.DispatcherTimer? _waitTimer;

    public SetupWindow(bool waitForCad = false)
    {
        _waitForCad = waitForCad;
        Width = 560; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = new FontFamily("Segoe UI");
        Background = Brushes.White;

        var header = new Border { Background = B("#3B3486"), Padding = new Thickness(22, 16, 22, 16) };
        var hs = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new Image { Width = 40, Height = 40, Margin = new Thickness(0, 0, 14, 0),
                               Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/icon_3x3.png")) };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/app.ico"));
        hs.Children.Add(icon);
        var ht = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        ht.Children.Add(_title);
        ht.Children.Add(_sub);
        hs.Children.Add(ht);
        var hd = new DockPanel();
        DockPanel.SetDock(_lang, Dock.Right);
        hd.Children.Add(_lang);
        hd.Children.Add(hs);
        header.Child = hd;
        foreach (var (code, name) in new[] { ("pl", "Polski"), ("en", "English") }) _lang.Items.Add(new ComboBoxItem { Content = name, Tag = code });
        _lang.SelectedIndex = Lang.Current == "pl" ? 0 : 1;
        _lang.SelectionChanged += (_, _) =>
        {
            _langPicked = true;
            Lang.Set((string)((ComboBoxItem)_lang.SelectedItem).Tag);
            ApplyTexts();
            Refresh();
        };

        var body = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        body.Children.Add(_msg);
        _cmdPanel.Children.Add(_cmdHead);
        _cmdPanel.Children.Add(_cmdBox);
        _cmdPanel.Children.Add(_cmdHint);
        _cmdBox.TextChanged += (_, _) => UpdateCmdHint();
        body.Children.Add(_cmdPanel);
        _modePanel.Children.Add(_modeHead);
        _modePanel.Children.Add(_modeCad);
        _modePanel.Children.Add(_modeWin);
        body.Children.Add(_modePanel);
        body.Children.Add(_status);
        _buttons.Margin = new Thickness(0, 22, 0, 0);
        body.Children.Add(_buttons);
        _logLink.MouseLeftButtonUp += (_, _) => SaveLog();
        body.Children.Add(_logLink);

        var root = new StackPanel();
        root.Children.Add(header);
        root.Children.Add(body);
        Content = root;

        ApplyTexts();
        Refresh();
    }

    /// <summary>Stałe napisy okna w bieżącym języku. Można wywołać ponownie po zmianie języka, a potem Refresh() — resztę tekstów
    /// (tytuł, opis, przyciski, podpowiedź komendy) ustawia ono; wpisana komenda i wybrany wariant zostają.</summary>
    void ApplyTexts()
    {
        Title = Lang.S("setup.windowTitle");
        _sub.Text = AppInfo.IsTest ? Lang.S("setup.subtitleTest", AppInfo.Label) : Lang.S("setup.subtitle", AppInfo.Label);
        _cmdHead.Text = Lang.S("setup.command.head");
        _modeHead.Text = Lang.S("setup.mode.head");
        _modeCad.Content = Lang.S("setup.mode.builtIn");
        _modeWin.Content = Lang.S("setup.mode.window");
        _logLink.Text = Lang.S("setup.report.link");
    }

    public void Shot(string png) => Dispatcher.BeginInvoke(() =>
    {
        var r = (FrameworkElement)Content;
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)r.ActualWidth, (int)r.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(r);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using (var f = System.IO.File.Create(png)) enc.Save(f);
        Close();
    }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

    Button Btn(string text, bool primary, Action click)
    {
        var b = new Button
        {
            Content = text, Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(10, 0, 0, 0), FontSize = 13,
            Background = primary ? B("#1E9E75") : Brushes.White, Foreground = primary ? Brushes.White : B("#222"),
            BorderBrush = primary ? B("#1E9E75") : B("#D6D6DE"), Cursor = System.Windows.Input.Cursors.Hand
        };
        b.Click += (_, _) => click();
        return b;
    }

    void SaveLog()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = Diagnostics.DefaultFileName(),
            Filter = Lang.S("setup.report.fileType") + "|*.txt",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            System.IO.File.WriteAllText(dlg.FileName, Diagnostics.Build());
            MessageBox.Show(this, Lang.S("setup.report.saved", dlg.FileName),
                            "TableUp", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Lang.S("setup.report.saveError", ex.Message), "TableUp", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void UpdateCmdHint()
    {
        var err = Setup.CheckCommand(_cmdBox.Text);
        var name = _cmdBox.Text.Trim().ToUpperInvariant();
        var pgp = err == "" ? Setup.PgpConflict(name) : "";
        _cmdHint.Text = err != "" ? "⚠ " + err
                      : pgp != "" ? Lang.S("setup.command.conflict", name, pgp)
                      : Lang.S("setup.command.hint", name, Setup.DefaultCommand);
        _cmdHint.Foreground = err != "" ? B("#C0392B") : pgp != "" ? B("#B07A00") : B("#8A8A96");
    }

    void ShowCommand(bool on)
    {
        _cmdPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on && _cmdBox.Text == "") _cmdBox.Text = Setup.InstalledCommand();
        bool choice = on && Setup.PluginAvailable();
        _modePanel.Visibility = choice ? Visibility.Visible : Visibility.Collapsed;
        if (on && Setup.PluginFilesMissing())
            _status.Text = (_status.Text == "" ? "" : _status.Text + "\n") + Lang.S("setup.pluginMissing");
        // Domyślnie zawsze "wbudowany" (karta TABLEUP na wstążce), także przy aktualizacji:
        // wcześniej domyślny był poprzedni wybór, a "Osobne okno" z dawnej instalacji przechodziło po cichu na nowe wersje (u kolegi brak karty).
        if (choice && _modeCad.IsChecked != true && _modeWin.IsChecked != true)
            _modeCad.IsChecked = true;
        UpdateCmdHint();
    }

    /// <summary>Rozpoznanie sytuacji na komputerze i odpowiednie przyciski.</summary>
    void Refresh()
    {
        _buttons.Children.Clear();
        _status.Text = "";
        _lang.Visibility = Lang.ChoiceEnabled ? Visibility.Visible : Visibility.Collapsed;
        ShowCommand(false);
        var lt = Setup.InstalledLt().Concat(Setup.InstalledFull()).ToList();
        var ok = Setup.SupportedCads();   // LT 2024+ i pełny AutoCAD 2015+
        var inst = Setup.InstalledVersion();
        var mine = Setup.ThisVersion;

        if (ok.Count == 0 && inst == null)
        {
            _title.Text = Lang.S("setup.unsupported.title");
            _msg.Text = Lang.S("setup.unsupported.requires") + "\n\n" +
                        (lt.Count > 0 ? Lang.S("setup.unsupported.found", string.Join(", ", lt.Select(x => x.name))) : Lang.S("setup.unsupported.notFound")) + "\n\n" +
                        Lang.S("setup.unsupported.advice");
            _buttons.Children.Add(Btn(Lang.S("setup.close"), true, Close));
            return;
        }

        if (inst == null)
        {
            _title.Text = Lang.S("setup.install.title");
            _msg.Text = Lang.S("setup.install.target", Setup.ThisLabel, string.Join(", ", ok)) + "\n\n" +
                        (Setup.OldInstalled()
                            ? Lang.S("setup.install.replacesOld", Setup.OldCommand())
                            : Lang.S("setup.install.everyDrawing")) + "\n" +
                        Lang.S("setup.install.noAdmin");
            if (!Setup.HasProfiles())
                _status.Text = Lang.S("setup.install.noProfile");
            ShowCommand(true);
            _buttons.Children.Add(Btn(Lang.S("setup.cancel"), false, Close));
            _buttons.Children.Add(Btn(Lang.S("setup.install"), true, () => Run(install: true)));
            return;
        }

        if (Setup.RunningFromInstallDir || inst == mine)
        {
            _title.Text = Lang.S("setup.installed.title");
            _msg.Text = Lang.S("setup.installed.text", Setup.InstalledLabel(inst), Setup.InstalledCommand()) + "\n\n" +
                        (Setup.RunningFromInstallDir ? Lang.S("setup.installed.canRemove")
                                                     : Lang.S("setup.installed.canReinstall"));
            if (!Setup.RunningFromInstallDir) ShowCommand(true);
            _buttons.Children.Add(Btn(Lang.S("setup.uninstall"), false, () => Run(install: false)));
            if (!Setup.RunningFromInstallDir) _buttons.Children.Add(Btn(Lang.S("setup.reinstall"), true, () => Run(install: true)));
            _buttons.Children.Add(Btn(Lang.S("setup.close"), Setup.RunningFromInstallDir, Close));
            return;
        }

        if (inst < mine)
        {
            _title.Text = Lang.S("setup.update.title");
            _msg.Text = Lang.S("setup.update.text", Setup.InstalledLabel(inst), Setup.ThisLabel);
            ShowCommand(true);
            if (_waitForCad) { StartWaiting(inst); return; }
            _buttons.Children.Add(Btn(Lang.S("setup.uninstall"), false, () => Run(install: false)));
            _buttons.Children.Add(Btn(Lang.S("setup.cancel"), false, Close));
            _buttons.Children.Add(Btn(Lang.S("setup.update"), true, () => Run(install: true)));
            return;
        }

        _title.Text = Lang.S("setup.older.title");
        _msg.Text = Lang.S("setup.older.text", Setup.InstalledLabel(inst), Setup.ThisLabel);
        ShowCommand(true);
        _buttons.Children.Add(Btn(Lang.S("setup.uninstall"), false, () => Run(install: false)));
        _buttons.Children.Add(Btn(Lang.S("setup.installOlder"), false, () => Run(install: true)));
        _buttons.Children.Add(Btn(Lang.S("setup.close"), true, Close));
        // Tu "Zamknij" zostaje zielony: zainstalowanie starszej wersji to rzadki, celowy wybór,
        // a nie coś, co zwykle chce się zrobić szybkim kliknięciem.
    }

    /// <summary>Aktualizacja z programu ("Aktualizuj…"): czekamy, aż AutoCAD i okna TABLEUP z folderu instalacji się zamkną,
    /// potem instalacja sama — bez drugiego kliknięcia. AutoCAD nie zamykamy sami (mogą być niezapisane rysunki).</summary>
    void StartWaiting(Version inst)
    {
        _lang.Visibility = Visibility.Collapsed;   // Refresh() w trakcie czekania uruchomiłoby drugi zegar
        _title.Text = Lang.S("setup.wait.title");
        _msg.Text = Lang.S("setup.wait.text", Setup.InstalledLabel(inst), Setup.ThisLabel);
        _buttons.Children.Clear();
        _buttons.Children.Add(Btn(Lang.S("setup.cancelUpdate"), false, () => { _waitTimer?.Stop(); Close(); }));
        Topmost = true;   // ma być widać, że instalator czeka (AutoCAD zwykle zasłania resztę ekranu)
        int calm = 0;
        _waitTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _waitTimer.Tick += (_, _) =>
        {
            if (Setup.CadRunning()) { calm = 0; _status.Text = Lang.S("setup.wait.cad"); return; }
            if (Setup.ProgramRunning() || Setup.OldRunning()) { calm = 0; _status.Text = Lang.S("setup.wait.window"); return; }
            // AutoCAD przy wyjściu zapisuje ustawienia profilu — chwila zapasu po zniknięciu procesu
            if (++calm < 3) { _status.Text = Lang.S("setup.wait.soon"); return; }
            _waitTimer!.Stop();
            Topmost = false;
            Activate();
            Run(install: true, auto: true);
        };
        _waitTimer.Start();
        Closed += (_, _) => _waitTimer?.Stop();
    }

    async void Run(bool install, bool auto = false)
    {
        var cmd = _cmdBox.Text.Trim().ToUpperInvariant();
        bool plugin = _modePanel.Visibility == Visibility.Visible && _modeCad.IsChecked == true;
        if (install && Setup.CheckCommand(cmd) is var bad && bad != "")
        {
            MessageBox.Show(this, bad, "TableUp", MessageBoxButton.OK, MessageBoxImage.Warning);
            _cmdBox.Focus();
            return;
        }
        // automatyczna aktualizacja z tą samą komendą co dotąd — użytkownik wybrał ją już kiedyś świadomie, bez pytania o pgp
        bool sameCmd = auto && string.Equals(cmd, Setup.InstalledCommand(), StringComparison.OrdinalIgnoreCase);
        if (install && !sameCmd && Setup.PgpConflict(cmd) is var pgp && pgp != "" &&
            MessageBox.Show(this, Lang.S("setup.command.conflictAsk", cmd, pgp),
                            "TableUp", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            _cmdBox.Focus();
            _cmdBox.SelectAll();
            return;
        }
        if (Setup.CadRunning())
        {
            MessageBox.Show(this, Lang.S("setup.closeCad"),
                            "TableUp", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (install && Setup.OldRunning())
        {
            MessageBox.Show(this, Lang.S("setup.closeOld"),
                            "TableUp", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!install && MessageBox.Show(this, Lang.S("setup.uninstall.ask"),
                                        "TableUp", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        IsEnabled = false;
        _lang.Visibility = Visibility.Collapsed;   // na ekranie wyniku zmiana języka cofnęłaby okno na początek
        var language = _langPicked ? Lang.Current : Lang.ReadChoice();
        Cursor = System.Windows.Input.Cursors.Wait;
        void Progress(string s) => Dispatcher.Invoke(() => _status.Text = s);
        string? error = null;
        bool hadOld = install && Setup.OldInstalled();
        string oldCmd = hadOld ? Setup.OldCommand() : "", oldError = "";
        await Task.Run(() =>
        {
            try { if (install) oldError = Setup.Install(Progress, cmd, plugin, language); else Setup.Uninstall(Progress); }
            catch (System.IO.FileNotFoundException ex) when (install) { error = ex.Message; }   // brak pliku obok instalatora — nie "okno otwarte"
            catch (System.IO.IOException ex) when (install)
            {
                error = Lang.S("setup.error.copy", ex.Message);
            }
            catch (Exception ex) { error = ex.Message; }
        });
        Cursor = null;
        IsEnabled = true;
        _buttons.Children.Clear();
        _status.Text = "";
        ShowCommand(false);
        if (error != null)
        {
            _title.Text = Lang.S("setup.error.title");
            _msg.Text = error;
            _buttons.Children.Add(Btn(Lang.S("setup.retry"), false, Refresh));
            _buttons.Children.Add(Btn(Lang.S("setup.close"), true, Close));
            return;
        }
        _title.Text = install ? Lang.S("setup.done.title") : Lang.S("setup.removed.title");
        _msg.Text = install
            ? Lang.S("setup.done.text", Setup.ThisLabel) + "\n\n" + (auto ? Lang.S("setup.done.startCad") : Lang.S("setup.done.typeCommand", cmd))
            : Lang.S("setup.removed.text");
        if (hadOld && oldError == "")
            _msg.Text += "\n\n" + (oldCmd.Equals(cmd, StringComparison.OrdinalIgnoreCase) ? Lang.S("setup.done.oldRemoved") : Lang.S("setup.done.oldRemovedCommand", oldCmd, cmd));
        else if (hadOld)
            _status.Text = Lang.S("setup.done.oldNotRemoved", oldError);
        if (auto) { Topmost = true; Activate(); Topmost = false; }
        _buttons.Children.Add(Btn(Lang.S("setup.close"), true, Close));
    }
}
