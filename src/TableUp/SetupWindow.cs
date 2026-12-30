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
    readonly TextBlock _logLink = new() { Text = "Zapisz raport diagnostyczny (do wysłania, gdy coś nie działa)", FontSize = 11.5, Foreground = B("#8A8A96"),
                                          Cursor = System.Windows.Input.Cursors.Hand, TextDecorations = TextDecorations.Underline,
                                          Margin = new Thickness(0, 14, 0, 0) };

    // komenda w AutoCAD (domyślnie TU) — widoczna przy instalacji / aktualizacji
    readonly StackPanel _cmdPanel = new() { Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed };
    readonly TextBox _cmdBox = new() { FontSize = 15, Padding = new Thickness(8, 5, 8, 5), Width = 220, HorizontalAlignment = HorizontalAlignment.Left,
                                       CharacterCasing = CharacterCasing.Upper, MaxLength = 30 };
    readonly TextBlock _cmdHint = new() { FontSize = 11.5, Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap };

    // pełny AutoCAD 2021+: wbudowany w AutoCAD albo osobne okno (jak w LT) — widoczne tylko, gdy jest wybór
    readonly StackPanel _modePanel = new() { Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed };
    readonly RadioButton _modeCad = new() { Content = "Wbudowany w AutoCAD (zalecane) — okno działa wewnątrz AutoCAD, szybszy zapis", FontSize = 12.5, Margin = new Thickness(0, 0, 0, 6) };
    readonly RadioButton _modeWin = new() { Content = "Osobne okno — tak jak w AutoCAD LT", FontSize = 12.5 };

    static SolidColorBrush B(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;

    // --update-wait (przycisk "Aktualizuj…" w programie): instalator czeka, aż użytkownik zamknie AutoCAD, i sam aktualizuje
    readonly bool _waitForCad;
    System.Windows.Threading.DispatcherTimer? _waitTimer;

    public SetupWindow(bool waitForCad = false)
    {
        _waitForCad = waitForCad;
        Title = "TableUp — instalacja";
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
        header.Child = hs;

        var body = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        body.Children.Add(_msg);
        _cmdPanel.Children.Add(new TextBlock { Text = "KOMENDA W AUTOCAD", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = B("#9A9AA6"),
                                               Margin = new Thickness(0, 0, 0, 5) });
        _cmdPanel.Children.Add(_cmdBox);
        _cmdPanel.Children.Add(_cmdHint);
        _cmdBox.TextChanged += (_, _) => UpdateCmdHint();
        body.Children.Add(_cmdPanel);
        _modePanel.Children.Add(new TextBlock { Text = "PEŁNY AUTOCAD", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = B("#9A9AA6"),
                                                Margin = new Thickness(0, 0, 0, 6) });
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

        _sub.Text = "tabele Excel w AutoCAD · wersja " + AppInfo.Label + (AppInfo.IsTest ? "  (WERSJA TESTOWA)" : "");
        Refresh();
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
            Filter = "Pliki tekstowe (*.txt)|*.txt",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            System.IO.File.WriteAllText(dlg.FileName, Diagnostics.Build());
            MessageBox.Show(this, "Zapisano:\n" + dlg.FileName + "\n\nTen plik można wysłać osobie, która pomaga z problemem.",
                            "TableUp", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Nie można zapisać pliku:\n" + ex.Message, "TableUp", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void UpdateCmdHint()
    {
        var err = Setup.CheckCommand(_cmdBox.Text);
        var name = _cmdBox.Text.Trim().ToUpperInvariant();
        var pgp = err == "" ? Setup.PgpConflict(name) : "";
        _cmdHint.Text = err != "" ? "⚠ " + err
                      : pgp != "" ? $"⚠ W Twoich skrótach AutoCAD (pgp) {name} = {pgp}. Po instalacji {name} otworzy TableUp, a {pgp} trzeba będzie wpisywać pełną nazwą. Wybierz inną nazwę albo zostaw świadomie."
                      : $"W AutoCAD wpiszesz {name} i otworzy się okno TableUp. Domyślnie: {Setup.DefaultCommand}.";
        _cmdHint.Foreground = err != "" ? B("#C0392B") : pgp != "" ? B("#B07A00") : B("#8A8A96");
    }

    void ShowCommand(bool on)
    {
        _cmdPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on && _cmdBox.Text == "") _cmdBox.Text = Setup.InstalledCommand();
        bool choice = on && Setup.PluginAvailable();
        _modePanel.Visibility = choice ? Visibility.Visible : Visibility.Collapsed;
        if (on && Setup.PluginFilesMissing())
            _status.Text = (_status.Text == "" ? "" : _status.Text + "\n") +
                           "⚠ Obok TableUp.exe brakuje folderu „cad” / „cad48”. Pełny AutoCAD dostanie tylko osobne okno — bez karty TableUp na wstążce. " +
                           "Skopiuj cały folder TableUp i uruchom instalację z niego.";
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
        ShowCommand(false);
        var lt = Setup.InstalledLt().Concat(Setup.InstalledFull()).ToList();
        var ok = Setup.SupportedCads();   // LT 2024+ i pełny AutoCAD 2015+
        var inst = Setup.InstalledVersion();
        var mine = Setup.ThisVersion;

        if (ok.Count == 0 && inst == null)
        {
            _title.Text = "Wymagany nowszy AutoCAD";
            _msg.Text = "TableUp działa w AutoCAD LT 2024 lub nowszym (od tej wersji LT obsługuje programy LISP) i w pełnym AutoCAD 2015 lub nowszym.\n\n" +
                        (lt.Count > 0 ? "Na tym komputerze: " + string.Join(", ", lt.Select(x => x.name)) + ".\n\n" : "Na tym komputerze nie znaleziono AutoCAD.\n\n") +
                        "Zaktualizuj AutoCAD (np. z konta Autodesk) i uruchom instalację ponownie.";
            _buttons.Children.Add(Btn("Zamknij", true, Close));
            return;
        }

        if (inst == null)
        {
            _title.Text = "Instalacja TableUp";
            _msg.Text = $"Zostanie zainstalowany TableUp {Setup.ThisLabel} dla: {string.Join(", ", ok)}.\n\n" +
                        (Setup.OldInstalled()
                            ? $"Zastąpi poprzedni program UPDTABLE: ustawienia zostaną przeniesione, a stary program usunięty. Zamiast {Setup.OldCommand()} wpiszesz nową komendę.\n"
                            : "Komenda działa w każdym rysunku od razu po uruchomieniu AutoCAD — bez przeciągania plików.\n") +
                        "Prawa administratora nie są potrzebne.";
            if (!Setup.HasProfiles())
                _status.Text = "⚠ AutoCAD nie był jeszcze uruchamiany na tym koncie — uruchom go raz, zamknij i dopiero wtedy instaluj.";
            ShowCommand(true);
            _buttons.Children.Add(Btn("Anuluj", false, Close));
            _buttons.Children.Add(Btn("Zainstaluj", true, () => Run(install: true)));
            return;
        }

        if (Setup.RunningFromInstallDir || inst == mine)
        {
            _title.Text = "TableUp jest zainstalowany";
            _msg.Text = $"Na tym komputerze jest TableUp {Setup.InstalledLabel(inst)} (aktualna wersja).\nKomenda w AutoCAD: {Setup.InstalledCommand()}.\n\n" +
                        (Setup.RunningFromInstallDir ? "Możesz usunąć program z komputera."
                                                     : "Możesz usunąć program albo zainstalować ponownie — np. żeby zmienić komendę albo gdy przestała działać.");
            if (!Setup.RunningFromInstallDir) ShowCommand(true);
            _buttons.Children.Add(Btn("Usuń", false, () => Run(install: false)));
            if (!Setup.RunningFromInstallDir) _buttons.Children.Add(Btn("Zainstaluj ponownie", true, () => Run(install: true)));
            _buttons.Children.Add(Btn("Zamknij", Setup.RunningFromInstallDir, Close));
            return;
        }

        if (inst < mine)
        {
            _title.Text = "Dostępna nowa wersja";
            _msg.Text = $"Zainstalowana wersja: {Setup.InstalledLabel(inst)}\nNowa wersja na serwerze: {Setup.ThisLabel}\n\nZaktualizować TableUp na tym komputerze?";
            ShowCommand(true);
            if (_waitForCad) { StartWaiting(inst); return; }
            _buttons.Children.Add(Btn("Usuń", false, () => Run(install: false)));
            _buttons.Children.Add(Btn("Anuluj", false, Close));
            _buttons.Children.Add(Btn("Aktualizuj", true, () => Run(install: true)));
            return;
        }

        _title.Text = "Zainstalowana jest nowsza wersja";
        _msg.Text = $"Na komputerze jest TableUp {Setup.InstalledLabel(inst)}, a tutaj starsza wersja {Setup.ThisLabel}.\n\nMożesz usunąć program albo zainstalować tę starszą wersję.";
        ShowCommand(true);
        _buttons.Children.Add(Btn("Usuń", false, () => Run(install: false)));
        _buttons.Children.Add(Btn("Zainstaluj starszą", false, () => Run(install: true)));
        _buttons.Children.Add(Btn("Zamknij", true, Close));
        // Tu "Zamknij" zostaje zielony: zainstalowanie starszej wersji to rzadki, celowy wybór,
        // a nie coś, co zwykle chce się zrobić szybkim kliknięciem.
    }

    /// <summary>Aktualizacja z programu ("Aktualizuj…"): czekamy, aż AutoCAD i okna TABLEUP z folderu instalacji się zamkną,
    /// potem instalacja sama — bez drugiego kliknięcia. AutoCAD nie zamykamy sami (mogą być niezapisane rysunki).</summary>
    void StartWaiting(Version inst)
    {
        _title.Text = "Aktualizacja czeka na zamknięcie AutoCAD";
        _msg.Text = $"Zainstalowana wersja: {Setup.InstalledLabel(inst)}\nNowa wersja: {Setup.ThisLabel}\n\n" +
                    "Zapisz rysunki i zamknij AutoCAD. Nowa wersja zainstaluje się sama — nie trzeba nic więcej klikać.\n" +
                    "Potem uruchom AutoCAD jak zwykle.";
        _buttons.Children.Clear();
        _buttons.Children.Add(Btn("Anuluj aktualizację", false, () => { _waitTimer?.Stop(); Close(); }));
        Topmost = true;   // ma być widać, że instalator czeka (AutoCAD zwykle zasłania resztę ekranu)
        int calm = 0;
        _waitTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _waitTimer.Tick += (_, _) =>
        {
            if (Setup.CadRunning()) { calm = 0; _status.Text = "⏳ Czekam: AutoCAD jest uruchomiony…"; return; }
            if (Setup.ProgramRunning() || Setup.OldRunning()) { calm = 0; _status.Text = "⏳ Czekam: okno TableUp jest otwarte — zamknij je."; return; }
            // AutoCAD przy wyjściu zapisuje ustawienia profilu — chwila zapasu po zniknięciu procesu
            if (++calm < 3) { _status.Text = "AutoCAD zamknięty — za chwilę aktualizacja…"; return; }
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
            MessageBox.Show(this, $"W Twoich skrótach AutoCAD (pgp) „{cmd}” uruchamia {pgp}.\n\n" +
                                  $"Po instalacji „{cmd}” otworzy TableUp, a {pgp} będzie trzeba wpisywać pełną nazwą.\n\nZostawić „{cmd}”?",
                            "TableUp", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            _cmdBox.Focus();
            _cmdBox.SelectAll();
            return;
        }
        if (Setup.CadRunning())
        {
            MessageBox.Show(this, "Zamknij AutoCAD (zapisz rysunki) i kliknij jeszcze raz.\n\nAutoCAD przy zamykaniu zapisuje swoje ustawienia i nadpisałby zmiany instalatora.",
                            "TableUp", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (install && Setup.OldRunning())
        {
            MessageBox.Show(this, "Otwarte jest okno poprzedniego programu (UPDTABLE). Zamknij je i kliknij jeszcze raz.",
                            "TableUp", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!install && MessageBox.Show(this, "Usunąć TableUp z tego komputera?\n\nRysunki zostają bez zmian — tabele są zwykłymi łączami DATALINK.",
                                        "TableUp", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        IsEnabled = false;
        Cursor = System.Windows.Input.Cursors.Wait;
        void Progress(string s) => Dispatcher.Invoke(() => _status.Text = s);
        string? error = null;
        bool hadOld = install && Setup.OldInstalled();
        string oldCmd = hadOld ? Setup.OldCommand() : "", oldError = "";
        await Task.Run(() =>
        {
            try { if (install) oldError = Setup.Install(Progress, cmd, plugin); else Setup.Uninstall(Progress); }
            catch (System.IO.IOException ex) when (install)
            {
                error = "Nie można skopiować plików — prawdopodobnie okno TableUp jest otwarte. Zamknij je i spróbuj ponownie.\n\n" + ex.Message;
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
            _title.Text = "Błąd";
            _msg.Text = error;
            _buttons.Children.Add(Btn("Spróbuj ponownie", false, Refresh));
            _buttons.Children.Add(Btn("Zamknij", true, Close));
            return;
        }
        _title.Text = install ? "Gotowe" : "Usunięto";
        _msg.Text = install
            ? $"TableUp {Setup.ThisLabel} jest zainstalowany.\n\n" + (auto ? "Możesz uruchomić AutoCAD." : $"Uruchom AutoCAD, otwórz rysunek i wpisz {cmd}.")
            : "TableUp został usunięty z tego komputera.";
        if (hadOld && oldError == "")
            _msg.Text += "\n\nPoprzedni program UPDTABLE został usunięty." + (oldCmd.Equals(cmd, StringComparison.OrdinalIgnoreCase) ? "" : $" Zamiast {oldCmd} wpisuj {cmd}.");
        else if (hadOld)
            _status.Text = "⚠ Nie udało się całkiem usunąć poprzedniego programu UPDTABLE: " + oldError +
                           "\nUsuń go w Ustawieniach Windows -> Aplikacje albo uruchom ten instalator jeszcze raz.";
        if (auto) { Topmost = true; Activate(); Topmost = false; }
        _buttons.Children.Add(Btn("Zamknij", true, Close));
    }
}
