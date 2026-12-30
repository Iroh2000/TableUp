using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace TableUp;

/// <summary>
/// Panel z listą tabel dla AutoCAD LT (i pełnego AutoCAD w wariancie "Osobne okno"): LT nie ma .NET API ani PaletteSet,
/// więc panel to osobne, stale otwarte okno TableUp.exe --panel obok CAD. Zawartość ta sama co w panelu wtyczki (TablesView).
///
/// Wymiana z LISP przez pliki w %TEMP% (tableup_ltpanel_*.txt):
///   list / cells — lista tabel rysunku (LISP zapisuje po komendach, zmianie rysunku, na prośbę panelu); 1. linia: #DWG \t rysunek \t folder \t COLORTHEME
///   req          — prośba panelu: rodzaj \t id \t argument \t rysunek; panel wysyła do okna CAD komendę TABLEUPPANELDO (WM_COPYDATA)
///   done         — id \t start | done | other (other = inny rysunek aktywny — nic nie zrobiono)
///   busy         — 1 = w CAD trwa komenda (panel nie wysyła wtedy nic)
///   on           — puls panelu (co sekundę), show — LISP prosi o pokazanie panelu
/// </summary>
public sealed class PanelWindow : Window, IPanelHost
{
    static string Tmp(string n) => Path.Combine(Path.GetTempPath(), "tableup_ltpanel_" + n + ".txt");
    static readonly string ListFn = Tmp("list"), CellsFn = Tmp("cells"), ReqFn = Tmp("req"), DoneFn = Tmp("done"),
                           BusyFn = Tmp("busy"), OnFn = Tmp("on"), ShowFn = Tmp("show"), SelFn = Tmp("sel");
    static readonly string ProgressFn = Path.Combine(Path.GetTempPath(), "tableup_progress.txt");
    static readonly string ResultFn = Path.Combine(Path.GetTempPath(), "tableup_result.txt");
    static string PosFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TABLEUP", "ltpanel.txt");

    readonly IntPtr _cad;
    readonly uint _cadPid;
    readonly TablesView _view;
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(400) };
    bool _dark = true;
    string _dwg = "";
    DateTime _listStamp, _showStamp, _selStamp;
    int _tick, _req;

    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, ref COPYDATASTRUCT l, uint flags, uint timeout, out IntPtr result);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

    public PanelWindow(Args a)
    {
        _cad = new IntPtr(a.Owner);
        if (_cad != IntPtr.Zero) GetWindowThreadProcessId(_cad, out _cadPid);
        Title = "TableUp — tabele Excel";
        WindowStyle = WindowStyle.ToolWindow;
        ShowInTaskbar = false;
        Width = 340; Height = 560; MinWidth = 250; MinHeight = 260;
        try { Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/app.ico")); } catch { }
        ReadHeader();
        _view = new TablesView(this);
        Content = _view;
        Background = _view.Background;
        // wielkość interfejsu z ustawień (⚙ w dużym oknie)
        double sc = Settings.Scale / 100.0;
        if (Math.Abs(sc - 1) > 0.01) { _view.LayoutTransform = new System.Windows.Media.ScaleTransform(sc, sc); Width *= sc; }
        LoadPos();

        Loaded += (_, _) =>
        {
            Topmost = true;
            _poll.Tick += (_, _) => Poll();
            _poll.Start();
            Pulse();
            _view.Schedule(0);
        };
        Closing += (_, _) => SavePos();
        Closed += (_, _) =>
        {
            _poll.Stop();
            try { File.Delete(OnFn); } catch { }
        };
    }

    /// <summary>Tryb testowy --shot: zrzut panelu do PNG, bez CAD (lista pusta — brak plików wymiany w %TEMP%).</summary>
    public void Shot(string png) => Dispatcher.BeginInvoke(() =>
    {
        UpdateLayout();
        var r = (FrameworkElement)Content;
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)r.ActualWidth, (int)r.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(r);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using (var f = File.Create(png)) enc.Save(f);
        Close();
    }, DispatcherPriority.ApplicationIdle);

    /// <summary>Drugie uruchomienie (TU przy otwartym panelu) albo prośba z LISP: panel na wierzch, lista od nowa.</summary>
    public void Reveal()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Topmost = true;
        _view.Schedule(0);
    }

    // ---------- okno obok CAD ----------

    void Poll()
    {
        try
        {
            if (_cad != IntPtr.Zero && !IsWindow(_cad)) { Close(); return; }   // CAD zamknięty -> panel też
            // CAD zminimalizowany -> panel schowany (jak panele wewnątrz CAD)
            bool iconic = _cad != IntPtr.Zero && IsIconic(_cad);
            if (iconic && IsVisible) Hide();
            else if (!iconic && !IsVisible) Show();
            // nad CAD, gdy CAD (albo panel) na wierzchu; przy innych programach — zwykłe okno
            var fg = GetForegroundWindow();
            if (fg != IntPtr.Zero)
            {
                GetWindowThreadProcessId(fg, out uint pid);
                if (pid != (uint)Environment.ProcessId)
                {
                    bool onCad = _cadPid != 0 && pid == _cadPid;
                    if (Topmost != onCad) Topmost = onCad;
                }
            }
            var ls = Stamp(ListFn);
            if (ls != _listStamp)
            {
                _listStamp = ls;
                bool dark = _dark;
                ReadHeader();
                if (dark != _dark) { _view.ApplyTheme(); Background = _view.Background; }
                _view.Schedule(150);
            }
            // zaznaczenie w rysunku (LISP: reaktor pickfirstModified): rysunek \t uchwyt \t …
            var sl = Stamp(SelFn);
            if (sl != _selStamp)
            {
                _selStamp = sl;
                var l = ReadLines(SelFn);
                var p = l.Length > 0 ? l[0].Split('\t') : Array.Empty<string>();
                _view.SetCadSelection(p.Length > 1 && string.Equals(p[0].Trim(), _dwg, StringComparison.OrdinalIgnoreCase) ? p.Skip(1) : Array.Empty<string>());
            }
            var ss = Stamp(ShowFn);
            if (ss != _showStamp) { bool first = _showStamp == default; _showStamp = ss; if (!first) Reveal(); }
            if (++_tick % 3 == 0) Pulse();
        }
        catch (Exception ex) { Log("panel poll: " + ex.Message); }
    }

    static DateTime Stamp(string fn)
    {
        try { return File.Exists(fn) ? File.GetLastWriteTimeUtc(fn) : default; } catch { return default; }
    }

    void Pulse()
    {
        try { File.WriteAllText(OnFn, DateTime.Now.Ticks.ToString()); } catch { }
    }

    void LoadPos()
    {
        try
        {
            var p = File.ReadAllText(PosFile).Split(';').Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (p.Length == 4 && vs.Contains(new Point(p[0] + 40, p[1] + 10)))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = p[0]; Top = p[1]; Width = Math.Max(p[2], MinWidth); Height = Math.Max(p[3], MinHeight);
                return;
            }
        }
        catch { }
        // pierwszy raz: przy prawej krawędzi okna CAD, pod wstążką
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (_cad != IntPtr.Zero && GetWindowRect(_cad, out var r))
        {
            double k = 96.0 / Math.Max(GetDpiForWindow(_cad), 96u);
            Left = r.Right * k - Width - 30;
            Top = r.Top * k + 190;
            Height = Math.Max(MinHeight, Math.Min(Height, (r.Bottom - r.Top) * k - 260));
        }
        else { Left = SystemParameters.WorkArea.Right - Width - 30; Top = SystemParameters.WorkArea.Top + 150; }
    }

    void SavePos()
    {
        try
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            Directory.CreateDirectory(Path.GetDirectoryName(PosFile)!);
            File.WriteAllText(PosFile, string.Join(";", new[] { Left, Top, Width, Height }.Select(v => v.ToString("0", ci))));
        }
        catch { }
    }

    // ---------- pliki LISP ----------

    static string[] ReadLines(string fn)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                if (!File.Exists(fn)) return Array.Empty<string>();
                using var fs = new FileStream(fn, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var rd = new StreamReader(fs, Encoding.UTF8);
                return rd.ReadToEnd().Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            }
            catch (IOException) when (i < 10) { Thread.Sleep(100); }
            catch { return Array.Empty<string>(); }
        }
    }

    /// <summary>Nagłówek listy: #DWG \t rysunek \t folder(hex) \t COLORTHEME \t strona kodowa \t stary AutoLISP (1/0).</summary>
    string[] ReadHeader()
    {
        var l = ReadLines(ListFn);
        var p = l.Length > 0 && l[0].StartsWith("#DWG") ? l[0].Split('\t') : new[] { "#DWG", "" };
        _dwg = p.Length > 1 ? p[1].Trim() : "";
        if (p.Length > 3) _dark = p[3].Trim() != "1";
        // strona kodowa rysunku (patrz Hex.cs) — musi być ustawiona przed odkodowaniem folderu/pól tabel poniżej
        if (p.Length > 4 && int.TryParse(p[4].Trim(), out var cp)) Hex.Codepage = cp;
        // stary bajtowy AutoLISP (AutoCAD 2015-2020) — jak --legacy dla okna; bez tego Hex.Decode brał kody z LT za bajty
        if (p.Length > 5) Hex.Legacy = p[5].Trim() == "1";
        return p;
    }

    /// <summary>Prośba do LISP: plik req + komenda TABLEUPPANELDO wpisana do linii poleceń CAD (WM_COPYDATA).</summary>
    string Send(string kind, string arg)
    {
        var id = $"{++_req}-{Environment.TickCount64}";
        try { File.Delete(DoneFn); } catch { }
        File.WriteAllText(ReqFn, $"{kind}\t{id}\t{arg}\t{_dwg}\n", new UTF8Encoding(false));
        if (!SendCommand("TABLEUPPANELDO\n"))
        {
            try { File.Delete(ReqFn); } catch { }
            throw new PanelException("Nie udało się wysłać polecenia do AutoCAD.");
        }
        return id;
    }

    bool SendCommand(string s)
    {
        if (_cad == IntPtr.Zero || !IsWindow(_cad)) return false;
        var p = Marshal.StringToHGlobalUni(s);
        try
        {
            var cds = new COPYDATASTRUCT { dwData = new IntPtr(1), cbData = (s.Length + 1) * 2, lpData = p };
            var me = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            return SendMessageTimeout(_cad, 0x004A /* WM_COPYDATA */, me, ref cds, 0x0002 /* SMTO_ABORTIFHUNG */, 5000, out _) != IntPtr.Zero;
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    string DoneState(string id)
    {
        var l = ReadLines(DoneFn);
        if (l.Length == 0) return "";
        var p = l[0].Split('\t');
        return p.Length >= 2 && p[0] == id ? p[1].Trim() : "";
    }

    /// <summary>Czeka, aż LISP przyjmie prośbę (start); bez tego — komenda nie dotarła (CAD zajęty) i prośba jest wycofana.</summary>
    async Task WaitStart(string id)
    {
        for (var t0 = DateTime.Now; DoneState(id) == ""; await Task.Delay(100))
        {
            if (_cad != IntPtr.Zero && !IsWindow(_cad)) throw new PanelException("AutoCAD został zamknięty.");
            if ((DateTime.Now - t0).TotalSeconds > 8)
            {
                try { File.Delete(ReqFn); } catch { }
                throw new PanelException("AutoCAD nie przyjął polecenia. Zakończ bieżące polecenie (Esc) i spróbuj ponownie.");
            }
        }
    }

    // ---------- IPanelHost ----------

    public bool Dark => _dark;

    public PanelList? LoadList()
    {
        var hdr = ReadHeader();
        if (_dwg == "") return null;
        var items = LinkItem.ReadList(ListFn);
        // treść tabel bez odcisku — tylko z tego samego rysunku (LISP nie zawsze zapisuje ją od nowa)
        var ch = ReadLines(CellsFn);
        if (ch.Length > 0 && ch[0].StartsWith("#DWG") && ch[0].Split('\t') is { Length: > 1 } cp && string.Equals(cp[1].Trim(), _dwg, StringComparison.OrdinalIgnoreCase))
            LinkItem.ReadCells(CellsFn, items);
        // tabele w prośbie do LISP po uchwycie (numery z listy LISP zmieniają się po każdej komendzie)
        foreach (var it in items) if (!it.Orphan) it.Id = "h:" + it.Handle;
        return new PanelList { Items = items, DwgDir = hdr.Length > 2 ? Hex.Decode(hdr[2].Trim()) : "", Key = _dwg.ToLowerInvariant() };
    }

    public void RequestFresh()
    {
        if (NotReady() != null) return;
        try { Send("list", ""); } catch { }
    }

    public string? NotReady()
    {
        if (_cad == IntPtr.Zero) return "Brak połączenia z AutoCAD — otwórz panel komendą TU.";
        if (!IsWindow(_cad)) return "AutoCAD został zamknięty.";
        if (_dwg == "") return "Brak otwartego rysunku.";
        var b = ReadLines(BusyFn);
        if (b.Length > 0 && b[0].Trim() == "1") return "Zakończ najpierw bieżące polecenie AutoCAD (Esc).";
        return null;
    }

    public object WriteToken() => _dwg;

    public async Task<Dictionary<string, int>> Write(object token, string outFile, Action<string> progress)
    {
        ReadHeader();
        if (!string.Equals((string)token, _dwg, StringComparison.OrdinalIgnoreCase)) throw new PanelException("Zmieniono rysunek — nic nie zapisano.");
        try { File.Delete(ProgressFn); } catch { }
        var id = Send("apply", outFile);
        await WaitStart(id);
        string st, prev = "";
        while ((st = DoneState(id)) == "start")
        {
            if (_cad != IntPtr.Zero && !IsWindow(_cad)) throw new PanelException("AutoCAD został zamknięty.");
            var pl = ReadLines(ProgressFn);
            if (pl.Length > 0 && pl[0] != prev)
            {
                prev = pl[0];
                var p = prev.Split('\t');
                if (p.Length >= 2 && int.TryParse(p[0], out int i) && int.TryParse(p[1], out int n))
                    progress($"Zapis w rysunku… {Math.Min(i + 1, n)} z {n}" + (p.Length > 2 && p[2] != "" ? " · " + p[2] : ""));
            }
            await Task.Delay(150);
        }
        if (st == "other") throw new PanelException("Zmieniono rysunek — nic nie zapisano.");
        if (st == "error") throw new PanelException("Zapis przerwany w AutoCAD (błąd albo Esc) — szczegóły w linii poleceń.");
        return PanelTheme.ReadResults(ResultFn);
    }

    public async Task Zoom(LinkItem it)
    {
        var id = Send("zoom", it.Handle);
        await WaitStart(id);
    }

    /// <summary>Zaznaczenie w rysunku bez czekania na LISP (klik w liście ma być natychmiastowy).</summary>
    public Task Select(IReadOnlyCollection<string> handles)
    {
        Send("select", string.Join(",", handles));
        return Task.CompletedTask;
    }

    /// <summary>Uchwyty po przecinku — LISP usuwa wszystkie jednym poleceniem (jedno U cofa całość).
    /// Odpowiedź: done albo hastable:N (N łączy ma już tabelę — zostały).</summary>
    public async Task<int> DeleteOrphans(IReadOnlyList<LinkItem> items)
    {
        var id = Send("delete", string.Join(",", items.Select(i => i.Handle)));
        await WaitStart(id);
        string st;
        while ((st = DoneState(id)) == "start")
        {
            if (_cad != IntPtr.Zero && !IsWindow(_cad)) throw new PanelException("AutoCAD został zamknięty.");
            await Task.Delay(100);
        }
        if (st == "other") throw new PanelException("Zmieniono rysunek — nic nie usunięto.");
        if (st == "error") throw new PanelException("Usuwanie przerwane w AutoCAD — szczegóły w linii poleceń.");
        if (st == "hastable") return 1;
        if (st.StartsWith("hastable:") && int.TryParse(st[9..], out int n)) return n;
        return 0;
    }

    public async Task Edit(LinkItem? it)
    {
        var id = Send("edit", it?.Handle ?? "");
        FocusDrawing();
        await WaitStart(id);
    }

    public async Task NewLink()
    {
        var id = Send("new", "");
        FocusDrawing();
        await WaitStart(id);
    }

    public void KeepFocus(bool on) { }

    public void Report(int tables, int stale, int bad) { }

    public void FocusDrawing()
    {
        try { if (_cad != IntPtr.Zero) { AllowSetForegroundWindow(-1); SetForegroundWindow(_cad); } } catch { }
    }

    public void Log(string s)
    {
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "tableup_log.txt"), DateTime.Now.ToString("HH:mm:ss ") + s + "\n"); } catch { }
    }
}
