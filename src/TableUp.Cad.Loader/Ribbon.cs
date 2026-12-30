using System.Windows.Media;
using Autodesk.AutoCAD.Ribbon;
using Autodesk.Windows;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace TableUp.Loader;

/// <summary>
/// Własna karta "TableUp" na wstążce (jak karty dużych dodatków), tworzona kodem przy starcie.
/// Wstążka może jeszcze nie istnieć przy wczytaniu wtyczki (albo być zamknięta w widoku klasycznym) i jest tworzona
/// od nowa przy zmianie obszaru roboczego / CUILOAD — wtedy dodajemy kartę jeszcze raz (zawsze bez duplikatów).
/// Przyciski wysyłają komendy (jak makra CUI), nie wołają kodu bezpośrednio.
/// Teksty — w klasie RibbonText na końcu pliku, ikony — RibbonIcons.cs.
/// </summary>
static class Ribbon
{
    const string TabId = "TABLEUP_TAB";
    static bool _hooked;

    public static void Init()
    {
        AcApp.Idle += OnIdle;
        // wstążka otwarta później (komenda RIBBON w widoku klasycznym)
        RibbonServices.RibbonPaletteSetCreated += (_, _) => AcApp.Idle += OnIdle;
        AcApp.SystemVariableChanged += (_, e) =>
        {
            if (e.Name.Equals("COLORTHEME", StringComparison.OrdinalIgnoreCase)) Safe(Rebuild);   // ikony pod nowy motyw
        };
    }

    static void OnIdle(object? s, EventArgs e)
    {
        AcApp.Idle -= OnIdle;
        Safe(() =>
        {
            if (ComponentManager.Ribbon == null) return;
            if (!_hooked && RibbonServices.RibbonPaletteSet != null)
            {
                RibbonServices.RibbonPaletteSet.WorkspaceLoaded += (_, _) => Safe(Add);
                _hooked = true;
            }
            Add();
        });
    }

    static void Safe(Action a)
    {
        try { a(); }
        catch (Exception ex)
        {
            try { System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tableup_error.txt"), DateTime.Now + " wstążka\n" + ex + "\n\n"); } catch { }
        }
    }

    /// <summary>Po instalacji (instalator usuwa ten plik) karta raz staje się aktywna — żeby od razu ją zauważyć.</summary>
    static string ShownFlag => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TABLEUP", "ribbon_shown.txt");

    static void Add()
    {
        var r = ComponentManager.Ribbon;
        if (r == null || r.FindTab(TabId) != null) return;
        PrepareIcons(r);
        var tab = BuildTab();
        r.Tabs.Add(tab);
        if (!System.IO.File.Exists(ShownFlag))
        {
            tab.IsActive = true;
            try { System.IO.File.WriteAllText(ShownFlag, DateTime.Now.ToString("s")); } catch { }
        }
    }

    static void Rebuild()
    {
        var r = ComponentManager.Ribbon;
        var t = r?.FindTab(TabId);
        bool active = t?.IsActive == true;
        if (t != null) r!.Tabs.Remove(t);
        Add();
        // zmiana motywu przy otwartej karcie TableUp — zostajemy na niej
        if (active && r!.FindTab(TabId) is { } tab) tab.IsActive = true;
    }

    /// <summary>Motyw AutoCAD i skala ekranu dla ikon rysowanych w kodzie.</summary>
    static void PrepareIcons(RibbonControl r)
    {
        try { Icons.Dark = Convert.ToInt32(AcApp.GetSystemVariable("COLORTHEME")) == 0; } catch { Icons.Dark = true; }
        try { Icons.Scale = VisualTreeHelper.GetDpi(r).DpiScaleX; } catch { Icons.Scale = 1; }
    }

    // ---------- układ karty: w każdej grupie jeden duży przycisk, reszta małe w kolumnie ----------

    static RibbonTab BuildTab()
    {
        var tab = new RibbonTab { Title = RibbonText.Tab, Id = TabId, KeyTip = "U" };

        // wskaźnik: porównanie tabel z Excelem; klik -> okno na pierwszej tabeli wymagającej uwagi
        _status = Small(RibbonText.Status, "TABLEUPSTATUS", Icons.Status(TableState.Unknown));
        _shown = null;   // nowa karta (np. zmiana motywu) — ikona od nowa
        ShowStatus();

        tab.Panels.Add(Panel(RibbonText.GroupUpdate,
            Large(RibbonText.UpdateAll, "TABLEUPALL", Icons.UpdateAll()),
            Column(_status,
                   Small(RibbonText.UpdateSelected, "TABLEUPSEL", Icons.UpdateSelected(), keepSelection: true))));

        tab.Panels.Add(Panel(RibbonText.GroupTables,
            Large(RibbonText.Manager, "TABLEUPPANEL", Icons.Panel()),
            Column(Small(RibbonText.New, "TABLEUPNEW", Icons.New()),
                   Small(RibbonText.Edit, "TABLEUPEDIT", Icons.Edit(), keepSelection: true),
                   Small(RibbonText.Editor, "TABLEUPLIST", Icons.Editor()))));

        tab.Panels.Add(Panel(RibbonText.GroupExcel,
            Large(RibbonText.OpenExcel, "TABLEUPOPEN", Icons.OpenExcel(), keepSelection: true),
            Column(Small(RibbonText.Relink, "TABLEUPRELINK", Icons.Relink()))));

        tab.Panels.Add(Panel(RibbonText.GroupHelp,
            Large(RibbonText.Help, "TABLEUPHELP", Icons.Help()),
            Column(Small(RibbonText.About, "TABLEUPABOUT", Icons.About()),
                   Small(RibbonText.Log, "TABLEUPLOG", Icons.Log()))));
        return tab;
    }

    static RibbonPanel Panel(string title, params RibbonItem[] items)
    {
        var src = new RibbonPanelSource { Title = title };
        foreach (var i in items) src.Items.Add(i);
        return new RibbonPanel { Source = src };
    }

    /// <summary>Małe przyciski jeden pod drugim (jak w kartach AutoCAD).</summary>
    static RibbonRowPanel Column(params RibbonItem[] items)
    {
        var row = new RibbonRowPanel();
        for (int i = 0; i < items.Length; i++)
        {
            if (i > 0) row.Items.Add(new RibbonRowBreak());
            row.Items.Add(items[i]);
        }
        return row;
    }

    static RibbonButton Large(ButtonText text, string cmd, (ImageSource big, ImageSource small) img, bool keepSelection = false)
    {
        var b = Make(text, cmd, img, keepSelection);
        b.Size = RibbonItemSize.Large;
        b.Orientation = System.Windows.Controls.Orientation.Vertical;
        return b;
    }

    static RibbonButton Small(ButtonText text, string cmd, (ImageSource big, ImageSource small) img, bool keepSelection = false)
    {
        var b = Make(text, cmd, img, keepSelection);
        b.Size = RibbonItemSize.Standard;
        b.Orientation = System.Windows.Controls.Orientation.Horizontal;
        return b;
    }

    /// <summary>keepSelection — bez ^C^C: komenda czyta zaznaczenie (PICKFIRST) sprzed kliknięcia w przycisk,
    /// Esc Esc by je wyczyścił (TABLEUPOPEN, TABLEUPSEL, TABLEUPEDIT). Inne komendy go nie potrzebują — ^C^C przerywa
    /// ewentualną inną komendę w toku. Id z samej komendy — nie zależy od języka napisu.</summary>
    static RibbonButton Make(ButtonText text, string cmd, (ImageSource big, ImageSource small) img, bool keepSelection) => new()
    {
        Text = text.Label, ShowText = true, ShowImage = true, LargeImage = img.big, Image = img.small, Id = "TABLEUP_" + cmd,
        CommandParameter = (keepSelection ? "" : "\x1B\x1B") + "_" + cmd + " ",
        CommandHandler = Handler.Instance,
        ToolTip = new RibbonToolTip { Title = text.Title, Content = text.Help, Command = cmd },
    };

    // ---------- wskaźnik stanu (liczniki z panelu tabel, przez refleksję z TableUp.Cad) ----------

    static RibbonButton? _status;
    static int _nTables = -1, _nStale, _nBad;
    static TableState? _shown;

    /// <summary>Stan z TableUp.Cad (panel tabel / sprawdzanie w tle): liczba tabel, zmienionych w Excelu, z problemami.
    /// tables = -1 — brak rysunku, -2 — trwa sprawdzanie.</summary>
    public static void SetStatus(int tables, int stale, int bad)
    {
        _nTables = tables; _nStale = stale; _nBad = bad;
        Safe(ShowStatus);
    }

    static void ShowStatus()
    {
        if (_status == null) return;
        var (state, text) = _nTables switch
        {
            -2 => (TableState.Checking, RibbonText.StatusChecking),
            < 0 => (TableState.Unknown, RibbonText.StatusUnknown),
            0 => (TableState.NoTables, RibbonText.StatusNoTables),
            _ when _nBad > 0 => (TableState.Problem, RibbonText.StatusProblems(_nBad, _nStale)),
            _ when _nStale > 0 => (TableState.Changed, RibbonText.StatusChanged(_nStale)),
            _ => (TableState.Ok, RibbonText.StatusOk),
        };
        _status.Text = text;
        if (state != _shown)   // ikony tylko przy zmianie stanu
        {
            var (big, small) = Icons.Status(state);
            _status.LargeImage = big;
            _status.Image = small;
            _shown = state;
        }
    }

    sealed class Handler : System.Windows.Input.ICommand
    {
        public static readonly Handler Instance = new();
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? p) => true;
        public void Execute(object? p)
        {
            if (p is RibbonCommandItem { CommandParameter: string s })
                AcApp.DocumentManager.MdiActiveDocument?.SendStringToExecute(s, true, false, true);
        }
    }
}

/// <summary>Teksty jednego przycisku: napis, tytuł i treść podpowiedzi.</summary>
sealed record ButtonText(string Label, string Title, string Help);

/// <summary>Wszystkie teksty karty — jedno miejsce do tłumaczenia.</summary>
static class RibbonText
{
    public const string Tab = "TableUp";
    public const string GroupUpdate = "Aktualizacja", GroupTables = "Tabele", GroupExcel = "Excel", GroupHelp = "Pomoc";

    // --- Aktualizacja ---
    public static readonly ButtonText UpdateAll = new("Aktualizuj\nwszystko", "Aktualizuj wszystko",
        "Wszystkie tabele rysunku dostają dane z Excela. Format tabel zostaje.");
    public static readonly ButtonText UpdateSelected = new("Aktualizuj zaznaczone", "Aktualizuj zaznaczone",
        "Tylko wskazane tabele (zaznacz przed kliknięciem albo wskaż potem).");

    // --- wskaźnik stanu (napis zmienia się w trakcie pracy) ---
    public static readonly ButtonText Status = new(StatusUnknown, "Stan tabel",
        "Wynik porównania tabel w rysunku z plikami Excel:\n" +
        "• zielony — wszystkie tabele mają aktualne dane,\n" +
        "• różowy wiersz — w Excelu zmieniły się dane części tabel,\n" +
        "• czerwony — nie znaleziono pliku albo arkusza Excel,\n" +
        "• szary — trwa sprawdzanie, brak tabel albo stan nieznany.\n" +
        "Kliknij, aby otworzyć tabele, które wymagają uwagi.");
    public const string StatusUnknown = "Stan nieznany";
    public const string StatusChecking = "Sprawdzanie Excela…";
    public const string StatusNoTables = "Brak tabel z Excelem";
    public const string StatusOk = "Wszystko aktualne";
    public static string StatusChanged(int changed) => $"Zmienione w Excelu: {changed}";
    public static string StatusProblems(int problems, int changed) =>
        changed > 0 ? $"Problemy: {problems}, zmienione: {changed}" : $"Problemy z plikiem: {problems}";

    // --- Tabele ---
    public static readonly ButtonText Manager = new("Menedżer\ntabel", "Menedżer tabel Excel",
        "Lista tabel rysunku połączonych z Excelem: co zmieniło się w Excelu, aktualizacja jednej albo wszystkich, pokazanie tabeli w rysunku.");
    public static readonly ButtonText New = new("Nowa tabela", "Nowa tabela z Excela",
        "Wybierz plik Excel, arkusz i zakres — powstaje łącze danych (DATALINK) i tabela w rysunku.");
    public static readonly ButtonText Edit = new("Edytuj wybraną", "Edytuj wybraną",
        "Duże okno na zaznaczonej tabeli: podgląd arkusza, zmiana pliku, arkusza i zakresu. Bez zaznaczenia — lista wszystkich tabel.");
    public static readonly ButtonText Editor = new("Edytor tabel", "Edytor tabel",
        "Duże okno z listą wszystkich tabel rysunku: podgląd arkusza Excel, zmiana pliku, arkusza i zakresu, nowe połączenia.");

    // --- Excel ---
    public static readonly ButtonText OpenExcel = new("Otwórz\nw Excelu", "Otwórz w Excelu",
        "Plik Excel wskazanej tabeli — na jej arkuszu, z zaznaczonym zakresem. Po poprawkach zapisz plik (Ctrl+S).");
    public static readonly ButtonText Relink = new("Zmień lokalizację pliku…", "Zmień lokalizację pliku",
        "Plik Excel przeniesiono albo zmieniono jego nazwę: wskaż nowe miejsce — dla wszystkich tabel z tego pliku naraz.");

    // --- Pomoc ---
    public static readonly ButtonText Help = new("Instrukcja", "Instrukcja", "Krótka instrukcja TableUp.");
    public static readonly ButtonText About = new("O programie", "O programie", "Wersja i folder programu.");
    public static readonly ButtonText Log = new("Zapisz raport", "Zapisz raport diagnostyczny",
        "Gdy coś nie działa: jeden plik z dziennikami programu (%TEMP%) do przesłania osobie, która pomaga.");
}
