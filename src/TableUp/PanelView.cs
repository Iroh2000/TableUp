using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace TableUp;

/// <summary>
/// Panel z listą tabel — wspólny dla wtyczki pełnego AutoCAD (PaletteSet) i AutoCAD LT (osobne okno TableUp.exe --panel).
/// Wszystko, co dotyczy rysunku (lista, zapis, pokaż, edytor), robi gospodarz: wtyczka przez .NET API,
/// LT — przez pliki w %TEMP% i komendę LISP wysłaną do okna CAD.
/// </summary>
public interface IPanelHost
{
    bool Dark { get; }
    /// <summary>Lista tabel aktywnego rysunku; null = brak otwartego rysunku.</summary>
    PanelList? LoadList();
    /// <summary>↻: lista od nowa z rysunku (wtyczka czyta rysunek przy każdym LoadList; LT prosi LISP).</summary>
    void RequestFresh();
    /// <summary>null = można teraz działać na rysunku; inaczej komunikat dla użytkownika.</summary>
    string? NotReady();
    /// <summary>Znacznik rysunku, z którego jest lista (Write sprawdza, że to dalej on).</summary>
    object WriteToken();
    /// <summary>Plik wyniku (dane z Excela) -> rysunek; zwraca uchwyt -> liczba zmienionych komórek (-1 = tabela od nowa).
    /// PanelException = komunikat bez "Błąd zapisu:".</summary>
    Task<Dictionary<string, int>> Write(object token, string outFile, Action<string> progress);
    Task Zoom(LinkItem it);
    /// <summary>Klik w panelu -> te tabele zaznaczone w rysunku (pusto = odznacz).</summary>
    Task Select(IReadOnlyCollection<string> handles);
    /// <summary>Usuwa łącza DATALINK bez tabeli (jednym poleceniem CAD). Łącze, które w międzyczasie dostało tabelę, zostaje.
    /// Zwraca liczbę takich pominiętych łączy.</summary>
    Task<int> DeleteOrphans(IReadOnlyList<LinkItem> items);
    Task Edit(LinkItem? it);
    /// <summary>"+": duże okno od razu w trybie nowego połączenia (plik, arkusz, zakres -> Wstaw do rysunku).</summary>
    Task NewLink();
    void KeepFocus(bool on);
    /// <summary>Liczniki dla wskaźnika na wstążce: tables -1 = brak rysunku, -2 = sprawdzanie.</summary>
    void Report(int tables, int stale, int bad);
    void FocusDrawing();
    void Log(string s);
}

public sealed class PanelList
{
    public List<LinkItem> Items = new();
    public string DwgDir = "";
    /// <summary>Rysunek (Database / ścieżka): wyniki ostatniego zapisu ("✓ …") tylko dla tego samego rysunku.</summary>
    public object? Key;
}

/// <summary>Komunikat dla użytkownika (np. "Zmieniono rysunek — nic nie zapisano."), nie błąd programu.</summary>
public sealed class PanelException(string message) : Exception(message);

/// <summary>Kolory panelu wg motywu CAD (COLORTHEME: 0 = ciemny, 1 = jasny).</summary>
public sealed class PanelTheme
{
    public Brush Back = null!, Row = null!, RowHover = null!, RowSel = null!, Text = null!, Dim = null!, Border = null!,
                 Input = null!, Button = null!, ButtonText = null!, Accent = null!, ChipBack = null!;
    public bool Dark;

    static SolidColorBrush B(string hex) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }

    public static PanelTheme For(bool dark) => dark
        ? new PanelTheme { Dark = true, Back = B("#3B4453"), Row = B("#3B4453"), RowHover = B("#465062"), RowSel = B("#506078"), Text = B("#EEF1F5"),
                           Dim = B("#A9B3C2"), Border = B("#566175"), Input = B("#2F3642"), Button = B("#4A5568"), ButtonText = B("#EEF1F5"),
                           Accent = B("#1E9E75"), ChipBack = B("#2F3642") }
        : new PanelTheme { Dark = false, Back = B("#F5F6F8"), Row = B("#F5F6F8"), RowHover = B("#E8EBF0"), RowSel = B("#DCE3EE"), Text = B("#222222"),
                           Dim = B("#6A6A76"), Border = B("#D0D4DC"), Input = B("#FFFFFF"), Button = B("#FFFFFF"), ButtonText = B("#222222"),
                           Accent = B("#1E9E75"), ChipBack = B("#E6E8ED") };

    /// <summary>Wynik zapisu z CAD (%TEMP%\tableup_result.txt): uchwyt \t liczba zmienionych komórek.</summary>
    public static Dictionary<string, int> ReadResults(string fn)
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(fn))
                foreach (var l in File.ReadAllLines(fn))
                {
                    var p = l.Split('\t');
                    if (p.Length >= 2 && int.TryParse(p[1], out int n)) d[p[0]] = n;
                }
        }
        catch { }
        return d;
    }
}

/// <summary>Zawartość panelu.</summary>
public sealed class TablesView : UserControl
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);

    readonly IPanelHost _host;
    readonly Books _books = new();
    List<LinkItem> _items = new();
    readonly Dictionary<LinkItem, RowUi> _rows = new();
    readonly Dictionary<string, int> _updated = new(StringComparer.OrdinalIgnoreCase);   // uchwyt -> wynik ostatniego zapisu
    object? _updatedKey;
    string _dwgDir = "";
    LinkItem? _sel;
    // tabele zaznaczone w rysunku (uchwyty) — podświetlone w liście, "Aktualizuj zaznaczone"
    HashSet<string> _cadSel = new(StringComparer.OrdinalIgnoreCase);
    int _gen;            // pokolenie listy: wyniki z tła dla starej listy są pomijane
    bool _busy, _compact, _hasDoc;
    PanelTheme _t;

    readonly DockPanel _root = new();
    readonly Grid _bar = new() { Margin = new Thickness(10, 0, 10, 4) };
    readonly TextBox _search = new() { FontSize = 12.5, Padding = new Thickness(6, 4, 6, 4), BorderThickness = new Thickness(1) };
    readonly TextBlock _searchHint = new() { Text = Lang.S("panel.search.hint"), FontSize = 12.5, Margin = new Thickness(9, 5, 0, 0), IsHitTestVisible = false };
    readonly Button _allBtn = new() { Content = Glyphs.Label(Glyphs.Refresh(), Lang.S("panel.updateAll")), ToolTip = Lang.S("panel.updateAll.tip") };
    readonly Button _editBtn = new() { ToolTip = Lang.S("panel.editor.tip") };
    readonly Button _reloadBtn = new() { Content = "↻", ToolTip = Lang.S("panel.reload.tip") };
    readonly Button _logBtn = new() { ToolTip = Lang.S("panel.report.tip") };
    readonly Button _newBtn = new() { Content = "+", FontWeight = FontWeights.Bold, ToolTip = Lang.S("panel.new.tip") };
    readonly Button _selBtn = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(10, 0, 10, 4),
                                      ToolTip = Lang.S("panel.updateSelected.tip") };
    readonly Button _orphBtn = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(10, 0, 10, 4),
                                       ToolTip = Lang.S("panel.deleteLinks.tip") };
    readonly TextBlock _status = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 2, 10, 6) };
    readonly StackPanel _list = new();
    readonly DispatcherTimer _refresh = new(DispatcherPriority.Background);
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(2) };

    sealed class RowUi
    {
        public Border Row = null!;
        public Ellipse Dot = null!;
        public TextBlock Name = null!;
        public Border Chip = null!;
        public TextBlock ChipText = null!;
        public Button Refresh = null!, Zoom = null!;
    }

    public TablesView(IPanelHost host)
    {
        _host = host;
        _t = PanelTheme.For(host.Dark);
        FontFamily = new FontFamily("Segoe UI");
        var top = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var sg = new Grid { Margin = new Thickness(10, 0, 10, 6) };
        sg.Children.Add(_search);
        sg.Children.Add(_searchHint);
        top.Children.Add(sg);
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto })
            _bar.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        _bar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _bar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(_newBtn, 1); Grid.SetColumn(_editBtn, 2); Grid.SetColumn(_reloadBtn, 3); Grid.SetColumn(_logBtn, 4);
        _bar.Children.Add(_allBtn); _bar.Children.Add(_newBtn); _bar.Children.Add(_editBtn); _bar.Children.Add(_reloadBtn); _bar.Children.Add(_logBtn);
        // napis znika z przycisku w wąskim panelu — nazwa zostaje dla czytników ekranu
        System.Windows.Automation.AutomationProperties.SetName(_editBtn, Lang.S("panel.editor"));
        System.Windows.Automation.AutomationProperties.SetName(_logBtn, Lang.S("panel.report"));
        _bar.SizeChanged += (_, e) => { if (e.WidthChanged) FitBar(); };
        top.Children.Add(_bar);
        top.Children.Add(_selBtn);
        top.Children.Add(_orphBtn);
        top.Children.Add(_status);
        DockPanel.SetDock(top, Dock.Top);
        _root.Children.Add(top);
        _root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Content = _root;

        _search.GotKeyboardFocus += (_, _) => _host.KeepFocus(true);
        _search.LostKeyboardFocus += (_, _) => _host.KeepFocus(false);
        _search.TextChanged += (_, _) => { _searchHint.Visibility = _search.Text == "" ? Visibility.Visible : Visibility.Collapsed; Filter(); };
        _allBtn.Click += (_, _) => UpdateItems(_items.Where(i => !i.Orphan && i.Problem == "").ToList());
        _selBtn.Click += (_, _) => UpdateItems(SelectedForUpdate());
        _orphBtn.Click += (_, _) => DeleteOrphans(_items.Where(i => i.Orphan).ToList());
        _editBtn.Click += (_, _) => Edit(_sel);
        _newBtn.Click += (_, _) => NewLink();
        _reloadBtn.Click += (_, _) => { _host.RequestFresh(); Reload(true); };
        _logBtn.Click += (_, _) => SaveLog();
        _refresh.Tick += (_, _) => { _refresh.Stop(); Safe(Refresh); };
        // plik Excel zapisany (np. poprawki w Excelu) -> sprawdź tabele jeszcze raz, bez odświeżania listy z rysunku
        _watch.Tick += (_, _) => Safe(() =>
        {
            if (_busy) return;
            if (_items.Select(i => i.Path).Where(p => p != "").Distinct(StringComparer.OrdinalIgnoreCase).Any(_books.IsStale)) Compare(++_gen);
        });
        _watch.Start();
        // wąski panel: krótkie plakietki ("⟳ 4"), żeby nazwy tabel się mieściły; pełny opis w podpowiedzi
        SizeChanged += (_, e) =>
        {
            bool c = e.NewSize.Width < 360;
            if (c == _compact) return;
            _compact = c;
            foreach (var (it, ui) in _rows) Paint(it, ui);
        };
        ApplyTheme();
    }

    public static string ErrorFile => Path.Combine(Path.GetTempPath(), "tableup_error.txt");

    static void Safe(Action a)
    {
        try { a(); }
        catch (Exception ex) { try { File.AppendAllText(ErrorFile, DateTime.Now + " panel\n" + ex + "\n\n"); } catch { } }
    }

    public void SetStatus(string s, bool error = false)
    {
        _status.Text = s;
        _status.Foreground = error ? new SolidColorBrush(Color.FromRgb(0xE0, 0x48, 0x48)) : _t.Dim;
    }

    /// <summary>Porównanie z Excelem już raz zakończone (dla wskaźnika na wstążce).</summary>
    public bool Checked { get; private set; }

    /// <summary>Porównanie z Excelem zakończone (wtyczka: powiadomienie po otwarciu rysunku, Notify).</summary>
    public event Action? CheckDone;

    void SetChecked() { Checked = true; CheckDone?.Invoke(); }

    /// <summary>Ile tabel ma nowe dane w Excelu / problem z plikiem — treść powiadomienia (Notify.Text).</summary>
    public Notify.Result Summary()
    {
        var r = new Notify.Result();
        foreach (var it in _items.Where(i => !i.Orphan))
        {
            r.Tables++;
            if (it.Problem != "") { r.Problems++; r.Names.Add(it.Title + " — " + it.Problem); }
            else if (it.Stale) { r.Stale++; r.Names.Add(it.Title); }
        }
        return r;
    }

    /// <summary>Trwa zapis / otwieranie edytora.</summary>
    public bool Busy => _busy;

    /// <summary>Zaznaczone teraz w panelu (uchwyty) — gdy w rysunku akurat nic nie jest zaznaczone,
    /// np. przycisk na wstążce najpierw czyści PICKFIRST przez Esc Esc.</summary>
    public IReadOnlyCollection<string> SelectedHandles => _cadSel;

    /// <summary>Pierwsza tabela do zajęcia się: problem z plikiem, potem zmieniona w Excelu, potem zakres za mały.</summary>
    public string? Attention() =>
        (_items.FirstOrDefault(i => !i.Orphan && i.Problem != "") ?? _items.FirstOrDefault(i => i.Stale) ?? _items.FirstOrDefault(i => i.Grown != ""))?.Handle;

    public void Reload(bool reread)
    {
        if (reread) _books.Dispose();
        Schedule(reread ? 0 : 300);
    }

    /// <summary>Gdy coś nie działa u kolegi: jeden plik z dziennikami programu (%TEMP%) do przesłania —
    /// bez szukania plików ręcznie ani otwierania instalatora. Nie dotyka rysunku, więc działa tak samo
    /// w panelu LT (osobny proces) i w panelu wtyczki pełnego AutoCAD.</summary>
    void SaveLog()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = Diagnostics.DefaultFileName(),
            Filter = Lang.S("panel.report.textFiles") + "|*.txt",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            File.WriteAllText(dlg.FileName, Diagnostics.Build());
            MessageBox.Show(Lang.S("panel.report.saved", dlg.FileName), "TableUp", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Lang.S("panel.report.error", ex.Message), "TableUp", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Odświeżenie listy z małym opóźnieniem (kilka zdarzeń naraz = jedno odświeżenie).</summary>
    public void Schedule(int ms)
    {
        _refresh.Stop();
        _refresh.Interval = TimeSpan.FromMilliseconds(Math.Max(ms, 1));
        _refresh.Start();
    }

    // ---------- motyw ----------

    public void ApplyTheme()
    {
        _t = PanelTheme.For(_host.Dark);
        Background = _t.Back;
        _search.Background = _t.Input; _search.Foreground = _t.Text; _search.BorderBrush = _t.Border; _search.CaretBrush = _t.Text;
        _searchHint.Foreground = _t.Dim;
        foreach (var b in new[] { _newBtn, _editBtn, _reloadBtn, _logBtn, _orphBtn }) StyleButton(b, false);
        // "+" duży, gruby i zielony — od razu widać, że dodaje nową tabelę (tło zwykłe: obok jest zielone "Aktualizuj wszystko")
        _newBtn.Content = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M6,0 L6,12 M0,6 L12,6"), Width = 12, Height = 12, StrokeThickness = 3,
            Stroke = new SolidColorBrush(_t.Dark ? Color.FromRgb(0x3C, 0xD0, 0x9A) : Color.FromRgb(0x16, 0x8A, 0x62)),
            VerticalAlignment = VerticalAlignment.Center
        };
        StyleButton(_allBtn, true);
        StyleButton(_selBtn, true);
        FitBar();
        _status.Foreground = _t.Dim;
        Render();
    }

    int _barMode = -1;   // układ górnych przycisków, patrz FitBar

    /// <summary>Górne przyciski w dostępnej szerokości: "Aktualizuj wszystko" zawsze z całym napisem. Gdy brakuje miejsca,
    /// najpierw "Raport", potem "Edytor…" to sama ikona (opis w podpowiedzi), a w najwęższym panelu te przyciski schodzą
    /// do drugiego wiersza. Szerokości zmierzone, nie na stałe — napisy zależą od języka.</summary>
    void FitBar()
    {
        const double gap = 6;
        object Edit(bool text) => text ? Lang.S("panel.editor") : EditIcon();
        FrameworkElement Log(bool text) => text ? (FrameworkElement)Glyphs.Label(Glyphs.Log(), Lang.S("panel.report")) : Glyphs.Log();
        // mierzymy osobną kopię treści: przycisk w oknie po zmianie Content oddaje starą szerokość aż do następnego układu okna
        double Need(Button b, object content)
        {
            var c = content as FrameworkElement ?? new TextBlock { Text = content as string ?? "" };
            System.Windows.Documents.TextElement.SetFontFamily(c, FontFamily);
            System.Windows.Documents.TextElement.SetFontSize(c, b.FontSize);
            c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(c.DesiredSize.Width + b.Padding.Left + b.Padding.Right + b.BorderThickness.Left + b.BorderThickness.Right);
        }
        double width = _bar.ActualWidth;
        int mode = 0;   // 0 = wszystkie napisy, 1 = "Raport" jako ikona, 2 = także "Edytor…"; +3 = drugi wiersz
        if (width > 0)
        {
            double all = Need(_allBtn, Glyphs.Label(Glyphs.Refresh(), Lang.S("panel.updateAll")));
            double plus = Need(_newBtn, new Border { Width = 12 }) + Need(_reloadBtn, _reloadBtn.Content) + 4 * gap;
            double[] rest = [plus + Need(_editBtn, Edit(true)) + Need(_logBtn, Log(true)),
                             plus + Need(_editBtn, Edit(true)) + Need(_logBtn, Log(false)),
                             plus + Need(_editBtn, Edit(false)) + Need(_logBtn, Log(false))];
            mode = Array.FindIndex(rest, r => all + r <= width);
            if (mode < 0) { mode = Array.FindIndex(rest, r => r <= width); mode = mode < 0 ? 5 : mode + 3; }
        }
        if (mode == _barMode) return;
        _barMode = mode;
        bool twoRows = mode >= 3;
        _editBtn.Content = Edit(mode % 3 < 2);
        _logBtn.Content = Log(mode % 3 < 1);
        Grid.SetColumnSpan(_allBtn, twoRows ? 5 : 1);
        foreach (var b in new[] { _newBtn, _editBtn, _reloadBtn, _logBtn })
        {
            Grid.SetRow(b, twoRows ? 1 : 0);
            b.Margin = new Thickness(gap, twoRows ? 4 : 0, 0, 0);
        }
    }

    /// <summary>Ołówek — "Edytor…" bez napisu; kolor z przycisku (także wyszarzonego), wielkość jak Glyphs.</summary>
    static System.Windows.Shapes.Path EditIcon()
    {
        var p = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M1.6,12.4 L2.4,9.2 L9.8,1.8 L12.2,4.2 L4.8,11.6 Z M8,3.6 L10.4,6"), Width = 14, Height = 14, StrokeThickness = 1.4,
            StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center
        };
        p.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("(TextElement.Foreground)") { RelativeSource = System.Windows.Data.RelativeSource.Self });
        return p;
    }

    public bool Dark => _t.Dark;

    void StyleButton(Button b, bool primary)
    {
        b.Padding = new Thickness(10, 4, 10, 4);
        b.FontSize = 12;
        b.Cursor = Cursors.Hand;
        b.Background = primary ? _t.Accent : _t.Button;
        b.Foreground = primary ? Brushes.White : _t.ButtonText;
        b.BorderBrush = primary ? _t.Accent : _t.Border;
    }

    // ---------- lista ----------

    void Refresh()
    {
        if (_busy) { Schedule(500); return; }
        var gen = ++_gen;
        Checked = false;
        var pl = _host.LoadList();
        if (pl == null) { _hasDoc = false; _items = new(); Render(); SetStatus(Lang.S("panel.status.noDrawing")); return; }
        _hasDoc = true;
        if (!Equals(_updatedKey, pl.Key)) { _updated.Clear(); _updatedKey = pl.Key; }
        _dwgDir = pl.DwgDir;
        foreach (var it in pl.Items)
        {
            if (_updated.TryGetValue(it.Handle, out var n)) it.Updated = n;
            it.Check(_books, _dwgDir, growth: false);
        }
        var selHandle = _sel?.Handle;
        _items = Sorted(pl.Items);
        _sel = _items.FirstOrDefault(i => i.Handle == selHandle);
        Render();
        Compare(gen);
    }

    /// <summary>Wymagające uwagi (problem, zakres, zmiana w Excelu) najpierw, potem reszta — w obu grupach alfabetycznie.</summary>
    List<LinkItem> Sorted(IEnumerable<LinkItem> items) =>
        items.OrderBy(i => i.Severity).ThenBy(i => i.Title, Comparer<string>.Create(StrCmpLogicalW)).ToList();

    /// <summary>Status którejś tabeli (Compare, w tle) wszedł do innej grupy (np. Excel właśnie się zmienił) — lista
    /// od nowa posortowana, nie tylko przemalowana, inaczej kolejność z czasem staje się przypadkowa.</summary>
    void Resort()
    {
        var selHandle = _sel?.Handle;
        _items = Sorted(_items);
        _sel = _items.FirstOrDefault(i => i.Handle == selHandle);
        Render();
    }

    /// <summary>W tle: Excel vs tabela w rysunku (odcisk albo treść) i czy tabela w Excelu urosła.</summary>
    void Compare(int gen)
    {
        var jobs = _items.Where(i => !i.Orphan && i.Problem == "" && i.Path != "").ToList();
        UpdateStatus(checking: jobs.Count > 0);
        if (jobs.Count == 0) { SetChecked(); return; }
        Task.Run(() =>
        {
            foreach (var it in jobs)
            {
                if (gen != _gen) return;
                if (_books.IsStale(it.Path)) { _books.Forget(it.Path); LinkItem.ForgetSheetNames(it.Path); }
                (bool stale, int count) cmp = (false, -1);
                string grown = "";
                try
                {
                    var m = _books.Model(it.Path, it.Sheet);
                    cmp = it.CompareWithDwg(m);
                    var rg = CellRange.Parse(it.Range);
                    if (rg != null) { var g = m.FitTable(rg.Value); if (g != rg.Value) grown = g.ToString(); }
                }
                catch { }
                Dispatcher.BeginInvoke(() => Safe(() =>
                {
                    if (gen != _gen) return;
                    var before = it.Severity;
                    it.Stale = cmp.stale; it.StaleCount = cmp.count; it.Grown = grown;
                    if (it.Severity != before) Resort();
                    else if (_rows.TryGetValue(it, out var ui)) Paint(it, ui);
                }));
            }
            Dispatcher.BeginInvoke(() => Safe(() => { if (gen == _gen) { UpdateStatus(checking: false); SetChecked(); } }));
        });
    }

    void UpdateStatus(bool checking)
    {
        // "stale" = wymaga uwagi, ale nie jest zerwane: Excel zmieniony ALBO zakres urósł — inaczej "zakres" nie ruszał
        // wskaźnika na wstążce (zielone "Wszystko aktualne" mimo tabel do poprawienia).
        int tables = _items.Count(i => !i.Orphan), stale = _items.Count(i => i.Grown != "" || i.Stale), bad = _items.Count(i => i.Problem != "");
        var s = tables == 0 ? Lang.S("panel.status.noTables") : Lang.S("panel.status.tables", tables);
        if (stale > 0) s += " · " + Lang.S("panel.status.changed", stale);
        if (bad > 0) s += " · " + Lang.S("panel.status.problems", bad);
        int orphans = _items.Count(i => i.Orphan);
        if (orphans > 0) s += " · " + Lang.S("panel.status.noTable", orphans);
        _orphBtn.Visibility = orphans > 0 ? Visibility.Visible : Visibility.Collapsed;
        _orphBtn.Content = Glyphs.Label(Glyphs.Cross(new SolidColorBrush(Color.FromRgb(0xF0, 0x55, 0x55))), Lang.S("panel.deleteLinks", orphans));
        _orphBtn.IsEnabled = !_busy;
        if (checking) s += " · " + Lang.S("panel.status.checking");
        SetStatus(s);
        _allBtn.IsEnabled = !_busy && tables > 0;
        _editBtn.IsEnabled = _newBtn.IsEnabled = !_busy && _hasDoc;
        UpdateSelButton();
        _host.Report(!_hasDoc ? -1 : checking ? -2 : tables, stale, bad);
    }

    Border? _headerAttn, _headerRest;

    void Render()
    {
        _list.Children.Clear();
        _rows.Clear();
        _headerAttn = _headerRest = null;
        int attn = _items.Count(i => i.Severity == 0);
        // nagłówek tylko gdy obie grupy niepuste — inaczej "Pozostałe" nad całą listą byłoby zbędnym szumem
        bool grouped = attn > 0 && attn < _items.Count;
        bool addedRest = false;
        if (grouped) _list.Children.Add(_headerAttn = GroupHeader(Lang.S("panel.group.attention", attn)));
        foreach (var it in _items)
        {
            if (grouped && !addedRest && it.Severity > 0) { _list.Children.Add(_headerRest = GroupHeader(Lang.S("panel.group.rest"))); addedRest = true; }
            var ui = MakeRow(it); _rows[it] = ui; _list.Children.Add(ui.Row); Paint(it, ui);
        }
        Filter();
        UpdateStatus(checking: false);
    }

    Border GroupHeader(string text) => new()
    {
        BorderBrush = _t.Border, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(10, 6, 10, 3),
        Child = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = _t.Dim },
    };

    /// <summary>Szukanie po nazwie tabeli, arkuszu i nazwie pliku Excel (jak w dużym oknie).</summary>
    static bool Matches(LinkItem it, string q) =>
        (it.Title + " " + it.Sheet + " " + System.IO.Path.GetFileName(it.File != "" ? it.File : it.Rel)).Contains(q, StringComparison.OrdinalIgnoreCase);

    void Filter()
    {
        var q = _search.Text.Trim();
        foreach (var (it, ui) in _rows)
            ui.Row.Visibility = q == "" || Matches(it, q) ? Visibility.Visible : Visibility.Collapsed;
        if (_headerAttn != null) _headerAttn.Visibility = _items.Any(i => i.Severity == 0 && _rows.TryGetValue(i, out var u) && u.Row.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
        if (_headerRest != null) _headerRest.Visibility = _items.Any(i => i.Severity > 0 && _rows.TryGetValue(i, out var u) && u.Row.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Przycisk wiersza: jedna wielkość dla wszystkich, ikona wektorowa 14 px (Glyphs, jak w dużym oknie).</summary>
    Button RowButton(UIElement icon, string tip, string name)
    {
        var b = new Button
        {
            Content = icon, ToolTip = tip, Width = 28, Height = 24, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(0),
            Cursor = Cursors.Hand, Background = _t.Button, Foreground = _t.ButtonText, BorderBrush = _t.Border
        };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        return b;
    }

    RowUi MakeRow(LinkItem it)
    {
        var ui = new RowUi
        {
            Dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center },
            Name = new TextBlock { Text = it.Title, FontSize = 12.5, Foreground = _t.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center },
            ChipText = new TextBlock { FontSize = 11 },
        };
        ui.Chip = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(6, 0, 0, 0), Child = ui.ChipText, VerticalAlignment = VerticalAlignment.Center };
        // ⟳ tylko przy zmienionych, ale miejsce zawsze zarezerwowane — przyciski nie "skaczą" pod myszką
        ui.Refresh = RowButton(Glyphs.Refresh(), Lang.S("panel.row.update.tip"), Lang.S("panel.row.update"));
        // to samo miejsce co lupa: łącze bez tabeli nie ma czego pokazać, ma krzyżyk "usuń"
        ui.Zoom = it.Orphan
            ? RowButton(Glyphs.Cross(new SolidColorBrush(Color.FromRgb(0xF0, 0x55, 0x55))), Lang.S("panel.row.delete.tip"), Lang.S("panel.row.delete"))
            : RowButton(Glyphs.Magnifier(), Lang.S("panel.row.show.tip"), Lang.S("panel.row.show"));
        ui.Refresh.Click += (_, e) => { e.Handled = true; UpdateItems(new List<LinkItem> { it }); };
        ui.Zoom.Click += (_, e) => { e.Handled = true; if (it.Orphan) DeleteOrphans(new List<LinkItem> { it }); else Zoom(it); };
        var g = new Grid();
        foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        Grid.SetColumn(ui.Name, 1); Grid.SetColumn(ui.Chip, 2); Grid.SetColumn(ui.Refresh, 3); Grid.SetColumn(ui.Zoom, 4);
        g.Children.Add(ui.Dot); g.Children.Add(ui.Name); g.Children.Add(ui.Chip); g.Children.Add(ui.Refresh); g.Children.Add(ui.Zoom);
        ui.Row = new Border { Padding = new Thickness(10, 4, 8, 4), Child = g, Background = RowBack(it), Cursor = Cursors.Arrow };
        ui.Row.ToolTip = (it.Orphan ? Lang.S("panel.row.noTable") + "\n" : "") + Lang.S("panel.row.tip", it.File != "" ? it.File : it.Rel, it.Sheet, it.Range);
        ui.Row.MouseEnter += (_, _) => { if (!IsSel(it)) ui.Row.Background = _t.RowHover; };
        ui.Row.MouseLeave += (_, _) => ui.Row.Background = RowBack(it);
        ui.Row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { Edit(it); return; }
            ClickRow(it, (Keyboard.Modifiers & ModifierKeys.Control) != 0);
        };
        return ui;
    }

    // ---------- zaznaczenie (rysunek <-> lista) ----------

    bool IsSel(LinkItem it) => it == _sel || (!it.Orphan && _cadSel.Contains(it.Handle));
    Brush RowBack(LinkItem it) => IsSel(it) ? _t.RowSel : _t.Row;

    void RepaintSelection()
    {
        foreach (var (it, ui) in _rows) ui.Row.Background = RowBack(it);
        UpdateSelButton();
    }

    /// <summary>Zaznaczone tabele, które da się zaktualizować (plik Excel na miejscu).</summary>
    List<LinkItem> SelectedForUpdate() => _items.Where(i => !i.Orphan && i.Problem == "" && _cadSel.Contains(i.Handle)).ToList();

    void UpdateSelButton()
    {
        int sel = _items.Count(i => !i.Orphan && _cadSel.Contains(i.Handle)), ok = SelectedForUpdate().Count;
        // nic do zaktualizowania (np. brak pliku Excel) — bez przycisku: wyłączony WPF maluje go na biało, w ciemnym motywie razi
        _selBtn.Visibility = ok > 0 ? Visibility.Visible : Visibility.Collapsed;
        _selBtn.Content = Glyphs.Label(Glyphs.Refresh(), ok == sel ? Lang.S("panel.updateSelected", ok) : Lang.S("panel.updateSelected.part", ok, sel));
        _selBtn.IsEnabled = !_busy && ok > 0;
    }

    /// <summary>Gospodarz: w rysunku zmieniło się zaznaczenie — podświetl te tabele i pokaż pierwszą z nich.</summary>
    public void SetCadSelection(IEnumerable<string> handles)
    {
        var s = new HashSet<string>(handles.Where(h => h != ""), StringComparer.OrdinalIgnoreCase);
        if (s.SetEquals(_cadSel)) return;
        bool added = s.Except(_cadSel).Any();
        _cadSel = s;
        var first = _items.FirstOrDefault(i => !i.Orphan && s.Contains(i.Handle));
        _sel = first;   // Esc w rysunku = nic podświetlone; Edytor otwiera pierwszą zaznaczoną
        RepaintSelection();
        if (added && first != null && _rows.TryGetValue(first, out var ui) && ui.Row.Visibility == Visibility.Visible) ui.Row.BringIntoView();
    }

    /// <summary>Klik w wierszu: ta tabela zaznaczona w rysunku; Ctrl+klik — dodaj / usuń z zaznaczenia.</summary>
    async void ClickRow(LinkItem it, bool add)
    {
        _sel = it;
        if (!it.Orphan)
        {
            var s = add ? new HashSet<string>(_cadSel, StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (add && s.Contains(it.Handle)) s.Remove(it.Handle); else s.Add(it.Handle);
            _cadSel = s;
            RepaintSelection();
            // CAD zajęty (komenda w toku) — tylko podświetlenie w panelu, bez komunikatu
            if (!_busy && _host.NotReady() == null)
                try { await _host.Select(s.ToList()); }
                catch (PanelException ex) { SetStatus(ex.Message, true); }
                catch (Exception ex) { _host.Log("panel zaznaczenie: " + ex); }
        }
        else RepaintSelection();
    }

    void Paint(LinkItem it, RowUi ui)
    {
        Brush dot, chipBack, chipFore;
        string text, tip;
        var blue = new SolidColorBrush(Color.FromRgb(0x2B, 0x8F, 0xD6));
        if (it.Problem != "") { dot = Brushes.IndianRed; text = it.Problem; tip = Lang.S("panel.chip.problem.tip", it.Problem) + (it.ProblemHint != "" ? "\n" + it.ProblemHint : ""); chipBack = _t.ChipBack; chipFore = Brushes.IndianRed; }
        else if (it.Orphan) { dot = new SolidColorBrush(Color.FromRgb(0xE5, 0xB3, 0x00)); text = Lang.S("panel.chip.noTable"); tip = Lang.S("panel.chip.noTable.tip"); chipBack = _t.ChipBack; chipFore = dot; }
        else if (it.Grown != "") { dot = new SolidColorBrush(Color.FromRgb(0xE5, 0xB3, 0x00)); text = Lang.S("panel.chip.grown", it.Range); tip = Lang.S("panel.chip.grown.tip", it.Grown); chipBack = _t.ChipBack; chipFore = dot; }
        else if (it.Stale) { dot = blue; text = it.StaleCount > 0 ? Lang.S("panel.chip.changedCells", it.StaleCount) : Lang.S("panel.chip.changed"); tip = Lang.S("panel.chip.changed.tip"); chipBack = _t.Dark ? new SolidColorBrush(Color.FromRgb(0x23, 0x3F, 0x5A)) : new SolidColorBrush(Color.FromRgb(0xE1, 0xEE, 0xFA)); chipFore = blue; }
        else if (it.Updated is int n) { dot = _t.Accent; text = n < 0 ? Lang.S("panel.chip.recreated") : n == 0 ? Lang.S("panel.chip.noChanges") : Lang.S("panel.chip.updated", n); tip = Lang.S("panel.chip.updated.tip"); chipBack = _t.Dark ? new SolidColorBrush(Color.FromRgb(0x1F, 0x4A, 0x3D)) : new SolidColorBrush(Color.FromRgb(0xE3, 0xF4, 0xEE)); chipFore = _t.Dark ? new SolidColorBrush(Color.FromRgb(0x7F, 0xD8, 0xB5)) : new SolidColorBrush(Color.FromRgb(0x16, 0x7A, 0x5B)); }
        else { dot = _t.Accent; text = it.Range; tip = Lang.S("panel.chip.ok.tip"); chipBack = _t.ChipBack; chipFore = _t.Dim; }
        ui.Dot.Fill = dot;
        ui.Chip.Background = chipBack;
        if (_compact && !it.Orphan && it.Problem == "")
            text = it.Grown != "" ? Lang.S("panel.chip.grown.short") : it.Stale ? (it.StaleCount > 0 ? $"⟳ {it.StaleCount}" : "⟳") :
                   it.Updated is int u ? (u > 0 ? $"✓ {u}" : "✓") : text;
        // nowy TextBlock za każdym razem: Glyphs.Inline wkłada go do własnego StackPanel ("⟳ …" -> ikona + tekst)
        ui.ChipText = new TextBlock { FontSize = 11.5, Foreground = chipFore, Text = text };
        ui.Chip.Child = Glyphs.Inline(ui.ChipText);
        ui.Chip.ToolTip = tip;
        bool canRefresh = !it.Orphan && it.Problem == "" && it.Path != "";
        ui.Refresh.Visibility = it.Stale && canRefresh ? Visibility.Visible : Visibility.Hidden;
        ui.Refresh.IsEnabled = !_busy;
    }

    // ---------- akcje ----------

    bool Ready()
    {
        var err = _host.NotReady();
        if (err == null) return true;
        SetStatus(err, true);
        return false;
    }

    /// <summary>⟳ i "Aktualizuj wszystko": Excel czytany w tle, zapis robi gospodarz (w kontekście komendy CAD).</summary>
    async void UpdateItems(List<LinkItem> list)
    {
        if (_busy || list.Count == 0 || !Ready()) return;
        var token = _host.WriteToken();
        _busy = true;
        foreach (var (it, ui) in _rows) ui.Refresh.IsEnabled = false;
        _allBtn.IsEnabled = _editBtn.IsEnabled = _selBtn.IsEnabled = false;
        try
        {
            SetStatus(list.Count > 1 ? Lang.N("panel.readingTables", list.Count) : Lang.S("panel.reading"));
            var dir = _dwgDir;
            var outFn = Path.Combine(Path.GetTempPath(), "tableup_panel_out.txt");
            var sb = new StringBuilder();
            await Task.Run(() =>
            {
                foreach (var p in list.Select(i => i.Path).Where(p => p != "").Distinct(StringComparer.OrdinalIgnoreCase))
                    if (_books.IsStale(p)) { _books.Forget(p); LinkItem.ForgetSheetNames(p); }
                foreach (var it in list) it.Export(sb, _books, dir);
            });
            Exporter.Save(outFn, sb);
            SetStatus(Lang.S("panel.writing"));
            var res = await _host.Write(token, outFn, s => SetStatus(s));
            foreach (var (h, n) in res) _updated[h] = n;
        }
        catch (PanelException ex) { SetStatus(ex.Message, true); _busy = false; return; }
        catch (Exception ex)
        {
            _host.Log("panel zapis: " + ex);
            SetStatus(Lang.S("panel.error.write", ex.Message), true);
            _busy = false;
            return;
        }
        finally { _busy = false; _host.FocusDrawing(); }
        Refresh();
    }

    /// <summary>⌖: tabela na ekranie i zaznaczona — panel zostaje, rysunek wolny.</summary>
    async void Zoom(LinkItem it)
    {
        try
        {
            if (_busy || it.Orphan || !Ready()) return;
            await _host.Zoom(it);
            _host.FocusDrawing();
        }
        catch (PanelException ex) { SetStatus(ex.Message, true); }
        catch (Exception ex) { _host.Log("panel zoom: " + ex); SetStatus(Lang.S("panel.error.show", ex.Message), true); }
    }

    /// <summary>Czerwony krzyżyk / "Usuń łącza bez tabeli": łącza DATALINK bez tabeli znikają z rysunku
    /// (z pytaniem — nazwa, plik i zakres łącza przepadają).</summary>
    async void DeleteOrphans(List<LinkItem> list)
    {
        int skipped = 0;
        try
        {
            if (_busy || list.Count == 0 || !Ready()) return;
            var msg = list.Count == 1
                ? Lang.S("panel.delete.askOne", list[0].Title)
                : Lang.S("panel.delete.askAll", list.Count);
            var owner = Window.GetWindow(this);
            var r = owner != null ? MessageBox.Show(owner, msg, "TableUp", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
                                  : MessageBox.Show(msg, "TableUp", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (r != MessageBoxResult.Yes) return;
            _busy = true;
            _orphBtn.IsEnabled = false;
            skipped = await _host.DeleteOrphans(list);
        }
        catch (PanelException ex) { SetStatus(ex.Message, true); _busy = false; return; }
        catch (Exception ex) { _host.Log("panel usuwanie łącza: " + ex); SetStatus(Lang.S("panel.error.delete", ex.Message), true); _busy = false; return; }
        finally { _busy = false; }
        Refresh();
        if (skipped > 0)
            SetStatus(list.Count == 1 ? Lang.S("panel.delete.hasTable")
                                      : Lang.S("panel.delete.skipped", skipped), true);
    }

    /// <summary>"+": nowa tabela — duże okno od razu w trybie nowego połączenia; po zamknięciu — lista od nowa.</summary>
    async void NewLink()
    {
        try
        {
            if (_busy || !Ready()) return;
            _busy = true;
            await _host.NewLink();
        }
        catch (PanelException ex) { SetStatus(ex.Message, true); }
        catch (Exception ex) { _host.Log("panel nowa tabela: " + ex); SetStatus(Lang.S("panel.error.new", ex.Message), true); }
        finally { _busy = false; }
        Refresh();
    }

    /// <summary>Duże okno (podgląd, zakres, nowe połączenie) na tej tabeli; po zamknięciu — lista od nowa.</summary>
    async void Edit(LinkItem? it)
    {
        try
        {
            if (_busy || !Ready()) return;
            _busy = true;
            await _host.Edit(it);
        }
        catch (PanelException ex) { SetStatus(ex.Message, true); }
        catch (Exception ex) { _host.Log("panel edytor: " + ex); SetStatus(Lang.S("panel.error.editor", ex.Message), true); }
        finally { _busy = false; }
        Refresh();
    }
}
