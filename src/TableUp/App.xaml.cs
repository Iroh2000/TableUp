using System.Text;
using System.Windows;

namespace TableUp;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        T("--- start");
        base.OnStartup(e);
        // błąd w oknie = komunikat + dziennik w %TEMP%\tableup_error.txt zamiast "Program przestał działać"
        DispatcherUnhandledException += (_, ex) =>
        {
            try { System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tableup_error.txt"),
                                               DateTime.Now + "\n" + ex.Exception + "\n\n"); } catch { }
            MessageBox.Show("Wystąpił błąd:\n" + ex.Exception.Message + "\n\nSzczegóły: %TEMP%\\tableup_error.txt", "TableUp",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
            ex.Handled = true;
        };
        // instalator: dwuklik na TableUp.exe albo "Aplikacje i funkcje" (--setup).
        // LISP zawsze podaje --out (okno) albo --batch — bez nich to nie wywołanie z AutoCAD.
        bool Has(string a) => e.Args.Any(x => x.Equals(a, StringComparison.OrdinalIgnoreCase));
        if (Has("--panel")) { StartPanel(Args.Parse(e.Args)); return; }
        if (Has("--excel")) { OpenInExcel(Args.Parse(e.Args)); return; }
        if (Has("--notify")) { RunNotify(Args.Parse(e.Args)); return; }
        if (Has("--setup") || (!Has("--out") && !Has("--batch") && !Has("--list")))
        {
            var sw = new SetupWindow(waitForCad: Has("--update-wait"));   // "Aktualizuj…" w programie: czekaj na zamknięcie AutoCAD
            MainWindow = sw;
            sw.Show();
            int i = Array.FindIndex(e.Args, a => a.Equals("--shot", StringComparison.OrdinalIgnoreCase));
            if (i >= 0 && i + 1 < e.Args.Length) sw.Shot(e.Args[i + 1]);   // tryb testowy: zrzut okna i wyjście
            return;
        }
        var args = Args.Parse(e.Args);
        StartPulse(args.Alive);
        if (args.Batch != "")
        {
            RunBatch(args);
            return;
        }
        var w = new MainWindow(args);
        MainWindow = w;
        w.Show();
    }

    System.Threading.Timer? _pulse;
    Mutex? _panelMutex;

    /// <summary>TABLEUPOPEN w LT: plik Excel tabeli, bez okna programu. LISP nie ma dostępu do Excela (w LT brak zewnętrznego COM).</summary>
    void OpenInExcel(Args a)
    {
        string err;
        try
        {
            var path = Args.Resolve(a.File, a.Rel, a.DwgDir);
            err = path == "" ? "Nie znaleziono pliku Excel:\n" + (a.File != "" ? a.File : a.Rel) : ExcelOpen.Open(path, a.Sheet, a.Range);
        }
        catch (Exception ex) { err = "Nie można otworzyć pliku w Excelu:\n" + ex.Message; }
        if (err != "")
            MessageBox.Show(err, "TableUp", MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK, MessageBoxOptions.DefaultDesktopOnly);
        Shutdown();
    }

    /// <summary>Powiadomienie po otwarciu rysunku (LT): sprawdza Excel w tle; są zmiany / problemy — okienko obok CAD, inaczej nic.
    /// Uruchamiane przez LISP bez czekania (CAD pracuje dalej).</summary>
    void RunNotify(Args a)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var owner = new IntPtr(a.Owner);
        string? newer = null;
        Task.Run(() =>
        {
            // nowa wersja na serwerze: raz dziennie; mutex — przy starcie AutoCAD z kilkoma rysunkami LISP uruchamia nas kilka razy naraz
            using (var mx = new Mutex(true, @"Local\TABLEUP_UPDATECHECK", out bool first))
                if (first && Notify.UpdateDue())
                {
                    Settings.UpdateChecked = Settings.Today;
                    newer = Notify.NewerVersion();
                    T("nowa wersja na serwerze: " + (newer ?? "brak"));
                }
            if (a.Notify == "" || !System.IO.File.Exists(a.Notify)) return new Notify.Result();
            try
            {
                var items = LinkItem.ReadList(a.Notify);
                LinkItem.ReadCells(a.Cells, items);   // tabele bez odcisku: porównanie komórek
                return Notify.Check(items, a.DwgDir);
            }
            catch (Exception ex) { T("powiadomienie: " + ex.Message); return new Notify.Result(); }
            finally
            {
                if (a.Shot == "") { try { System.IO.File.Delete(a.Notify); } catch { } try { if (a.Cells != "") System.IO.File.Delete(a.Cells); } catch { } }
            }
        }).ContinueWith(t =>
        {
            var r = t.Result;
            T($"powiadomienie: tabel {r.Tables}, zmienione {r.Stale}, problemy {r.Problems}");
            if (!r.Any && newer == null) { Shutdown(); return; }
            bool dark = Notify.Dark(a.CadTheme);
            NotifyWindow w;
            if (r.Any)
            {
                // tabele + ewentualnie nowa wersja — jedno okienko, nie dwa
                var title = "TableUp" + (a.DwgName != "" ? " — " + a.DwgName : "");
                var text = Notify.Text(r) + (newer != null ? $"\n\nNa serwerze jest nowa wersja TableUp {newer} — zobacz w oknie TableUp." : "");
                w = new NotifyWindow(title, text, owner, dark, r.Problems > 0 && r.Stale == 0 ? Toast.Kind.Warn : Toast.Kind.Info,
                    () => { if (!Notify.SendCommand(owner, "TABLEUPPANEL\n"))
                                MessageBox.Show("Zakończ bieżące polecenie AutoCAD (Esc) i wpisz komendę TableUp (np. TU).", "TableUp"); });
            }
            else
                w = new NotifyWindow("TableUp — nowa wersja", Notify.UpdateText(newer!), owner, dark, Toast.Kind.Ok, Notify.RunInstaller, "Aktualizuj…");
            w.Closed += (_, _) => Shutdown();
            MainWindow = w;
            w.Show();
            if (a.Shot != "") Dispatcher.BeginInvoke(() => ShotWindow(w, a.Shot), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Tryb testowy --shot dla okienek bez własnego zrzutu.</summary>
    static void ShotWindow(Window w, string file)
    {
        w.UpdateLayout();
        var root = (FrameworkElement)w.Content;
        double dpi = System.Windows.Media.VisualTreeHelper.GetDpi(w).PixelsPerInchX;
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(root.ActualWidth * dpi / 96) + 1, (int)(root.ActualHeight * dpi / 96) + 1, dpi, dpi, System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using (var f = System.IO.File.Create(file)) enc.Save(f);
        w.Close();
    }

    /// <summary>Panel dla AutoCAD LT (TU bez zaznaczenia): jeden na sesję Windows — drugie uruchomienie tylko pokazuje pierwszy.</summary>
    void StartPanel(Args a)
    {
        _panelMutex = new Mutex(true, @"Local\TABLEUP_PANEL", out bool first);
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\TABLEUP_PANEL_SHOW");
        if (!first) { show.Set(); Shutdown(); return; }
        var w = new PanelWindow(a);
        MainWindow = w;
        w.Show();
        if (a.Shot != "") { w.Shot(a.Shot); return; }
        new Thread(() => { while (show.WaitOne()) Dispatcher.BeginInvoke(w.Reveal); }) { IsBackground = true }.Start();
    }

    /// <summary>Czas od startu procesu -> %TEMP%\tableup_timing.txt (diagnostyka wolnego otwierania okna).</summary>
    public static void T(string what)
    {
        try
        {
            var ms = (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds;
            System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tableup_timing.txt"), $"{ms,7:0} ms  {what}\n");
        }
        catch { }
    }

    /// <summary>Co sekundę zapis znacznika czasu — LISP widzi, że program żyje i czeka (zamiast "zawieszać" CAD).</summary>
    void StartPulse(string file)
    {
        if (file == "") return;
        _pulse = new System.Threading.Timer(_ =>
        {
            try { System.IO.File.WriteAllText(file, DateTime.Now.Ticks.ToString()); } catch { }
        }, null, 0, 1000);
        Exit += (_, _) => { if (_pulse == null) return; _pulse.Dispose(); try { System.IO.File.Delete(file); } catch { } };
    }

    /// <summary>
    /// Wynik już oddany LISP-owi, a proces dalej żyje (pasek postępu): bez pulsu —
    /// następne okno TU używa tego samego pliku pulsu, a my nie możemy go nadpisywać ani usuwać.
    /// </summary>
    public static void StopPulse()
    {
        var app = (App)Current;
        app._pulse?.Dispose();
        app._pulse = null;
    }

    /// <summary>Odświeżanie bez okna listy; plik listy w tym samym formacie co dla okna listy.
    /// Przy 2+ tabelach — pasek postępu: najpierw czytanie Excela, potem zapis w CAD.</summary>
    void RunBatch(Args a)
    {
        var items = LinkItem.ReadList(a.Batch);
        if (items.Count < 2 || a.Progress == "")
        {
            var sb = new StringBuilder();
            using (var books = new Books())
                foreach (var it in items) it.Export(sb, books, a.DwgDir);
            Exporter.Save(a.Out, sb);
            Shutdown();
            return;
        }
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var pw = new ProgressWindow(a.Owner);
        MainWindow = pw;
        pw.Set("Czytanie danych z Excela…", 0, items.Count, items[0].Name);
        pw.Show();
        Task.Run(() =>
        {
            var sb = new StringBuilder();
            using (var books = new Books())
                for (int i = 0; i < items.Count; i++)
                {
                    int k = i;
                    Dispatcher.Invoke(() => pw.Set("Czytanie danych z Excela…", k, items.Count, items[k].Name));
                    items[i].Export(sb, books, a.DwgDir);
                }
            ProgressWindow.Reset(a.Progress);
            Exporter.Save(a.Out, sb);
        }).ContinueWith(t =>
        {
            if (t.IsFaulted)
            {
                try { System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tableup_error.txt"),
                                                   DateTime.Now + "\n" + t.Exception + "\n\n"); } catch { }
                Shutdown();
                return;
            }
            StopPulse();
            pw.Follow(a.Progress, items.Count);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
}
