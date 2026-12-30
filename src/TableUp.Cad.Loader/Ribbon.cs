using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.AutoCAD.Ribbon;
using Autodesk.Windows;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace TableUp.Loader;

/// <summary>
/// Własna karta "TABLEUP" na wstążce (jak karty dużych dodatków), tworzona kodem przy starcie.
/// Wstążka może jeszcze nie istnieć przy wczytaniu wtyczki (albo być zamknięta w widoku klasycznym) i jest tworzona
/// od nowa przy zmianie obszaru roboczego / CUILOAD — wtedy dodajemy kartę jeszcze raz (zawsze bez duplikatów).
/// Przyciski wysyłają komendy (jak makra CUI), nie wołają kodu bezpośrednio.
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
        if (t != null) r!.Tabs.Remove(t);
        Add();
    }

    // ---------- układ karty: duże przyciski = częste czynności, małe w kolumnach po 2–3 ----------

    static RibbonTab BuildTab()
    {
        var tab = new RibbonTab { Title = "TableUp", Id = TabId, KeyTip = "U" };

        tab.Panels.Add(Panel("Tabele",
            Large("Menedżer\ntabel", "TABLEUPPANEL", Icons.Panel(), "Menedżer tabel Excel",
                  "Lista tabel rysunku połączonych z Excelem: co zmieniło się w Excelu, aktualizacja jednej albo wszystkich, pokazanie tabeli w rysunku."),
            Large("Nowa\ntabela", "TABLEUPNEW", Icons.New(), "Nowa tabela z Excela",
                  "Wybierz plik Excel, arkusz i zakres — powstaje łącze danych (DATALINK) i tabela w rysunku."),
            Column(Small("Edytuj wybraną", "TABLEUPEDIT", Icons.Editor(), "Edytuj wybraną",
                         "Duże okno na zaznaczonej tabeli: podgląd arkusza, zmiana pliku, arkusza i zakresu. Bez zaznaczenia — lista wszystkich tabel.", keepSelection: true),
                   Small("Edytor tabel", "TABLEUPLIST", Icons.List(), "Edytor tabel",
                         "Duże okno z listą wszystkich tabel rysunku: podgląd arkusza Excel, zmiana pliku, arkusza i zakresu, nowe połączenia."))));

        tab.Panels.Add(Panel("Aktualizacja",
            Large("Aktualizuj\nwszystko", "TABLEUPALL", Icons.Refresh(), "Aktualizuj wszystko",
                  "Wszystkie tabele rysunku dostają dane z Excela. Format tabel zostaje."),
            Small("Aktualizuj zaznaczone", "TABLEUPSEL", Icons.Selected(), "Aktualizuj zaznaczone",
                  "Tylko wskazane tabele (zaznacz przed kliknięciem albo wskaż potem).", keepSelection: true)));

        // wskaźnik: zielony = wszystko aktualne, żółty = Excel zmieniony, czerwony = zerwane połączenie; klik -> okno na problemie
        _status = Large("Stan", "TABLEUPSTATUS", Icons.Status(0), "Stan tabel",
                        "Zielony — wszystkie tabele mają aktualne dane z Excela.\nŻółty — w Excelu zmieniły się dane części tabel.\n" +
                        "Czerwony — nie znaleziono pliku albo arkusza Excel.\nKliknij — okno TableUp od razu na pierwszej takiej tabeli.");
        _shownKind = -1;   // nowa karta (np. zmiana motywu) — ikona od nowa
        ShowStatus();
        tab.Panels.Add(Panel("Stan", _status));

        tab.Panels.Add(Panel("Excel",
            Column(Small("Otwórz w Excelu", "TABLEUPOPEN", Icons.Excel(), "Otwórz w Excelu",
                         "Plik Excel wskazanej tabeli — na jej arkuszu, z zaznaczonym zakresem. Po poprawkach zapisz plik (Ctrl+S).", keepSelection: true),
                   Small("Zmień lokalizację pliku…", "TABLEUPRELINK", Icons.Folder(), "Zmień lokalizację pliku",
                         "Plik Excel przeniesiono albo zmieniono jego nazwę: wskaż nowe miejsce — dla wszystkich tabel z tego pliku naraz."))));

        tab.Panels.Add(Panel("Pomoc",
            Column(Small("Instrukcja", "TABLEUPHELP", Icons.Help(), "Instrukcja", "Krótka instrukcja TableUp."),
                   Small("O programie", "TABLEUPABOUT", Icons.About(), "O programie", "Wersja i folder programu."),
                   Small("Zapisz raport", "TABLEUPLOG", Icons.Log(), "Zapisz raport diagnostyczny",
                         "Gdy coś nie działa: jeden plik z dziennikami programu (%TEMP%) do przesłania osobie, która pomaga."))));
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

    static RibbonButton Large(string text, string cmd, (ImageSource big, ImageSource small) img, string title, string help)
    {
        var b = Make(text, cmd, img, title, help);
        b.Size = RibbonItemSize.Large;
        b.Orientation = System.Windows.Controls.Orientation.Vertical;
        return b;
    }

    static RibbonButton Small(string text, string cmd, (ImageSource big, ImageSource small) img, string title, string help, bool keepSelection = false)
    {
        var b = Make(text, cmd, img, title, help, keepSelection);
        b.Size = RibbonItemSize.Standard;
        b.Orientation = System.Windows.Controls.Orientation.Horizontal;
        return b;
    }

    /// <summary>keepSelection — bez ^C^C: komenda czyta zaznaczenie (PICKFIRST) sprzed kliknięcia w przycisk,
    /// Esc Esc by je wyczyścił (TABLEUPOPEN, TABLEUPSEL). Inne komendy go nie potrzebują — ^C^C przerywa
    /// ewentualną inną komendę w toku.</summary>
    static RibbonButton Make(string text, string cmd, (ImageSource big, ImageSource small) img, string title, string help, bool keepSelection = false) => new()
    {
        Text = text, ShowText = true, ShowImage = true, LargeImage = img.big, Image = img.small, Id = "TABLEUP_" + cmd + "_" + text.GetHashCode(),
        CommandParameter = (keepSelection ? "" : "\x1B\x1B") + "_" + cmd + " ",
        CommandHandler = Handler.Instance,
        ToolTip = new RibbonToolTip { Title = title, Content = help, Command = cmd },
    };

    // ---------- liczniki "Stan" (z panelu tabel, przez refleksję z TableUp.Cad) ----------

    static RibbonButton? _status;
    static int _nTables = -1, _nStale, _nBad, _shownKind = -1;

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
        // 0 = nieznany / sprawdzanie (szary), 1 = aktualne (zielony), 2 = zmienione (żółty), 3 = problemy (czerwony)
        (int kind, string text) = _nTables switch
        {
            -2 => (0, "Sprawdzanie\nExcela…"),
            < 0 => (0, "Stan\nnieznany"),
            0 => (0, "Brak tabel\nz Excelem"),
            _ when _nBad > 0 => (3, $"Problemy: {_nBad}" + (_nStale > 0 ? $"\nzmienione: {_nStale}" : "\nz plikiem")),
            _ when _nStale > 0 => (2, $"Zmienione\nw Excelu: {_nStale}"),
            _ => (1, "Wszystko\naktualne"),
        };
        _status.Text = text;
        if (kind != _shownKind)   // ikony tylko przy zmianie koloru
        {
            var (big, small) = Icons.Status(kind);
            _status.LargeImage = big;
            _status.Image = small;
            _shownKind = kind;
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

/// <summary>Ikony 32/16 px rysowane w kodzie — kolor pod motyw AutoCAD (jasne na ciemnej wstążce, ciemne na jasnej).</summary>
public static class Icons
{
    static bool Dark
    {
        get { try { return Convert.ToInt32(AcApp.GetSystemVariable("COLORTHEME")) == 0; } catch { return true; } }
    }

    static Color Ink => Dark ? Color.FromRgb(0xE8, 0xEB, 0xF0) : Color.FromRgb(0x3A, 0x3F, 0x4A);

    /// <summary>Ikony do CUIx (narzędzia tools/MakeCui i tools/MakeCuiLt): tup_{panel,all,edit,new,sel,excel,relink}_{16,32}.png.</summary>
    public static void SaveToolbarPngs(string dir) => CuiIcons.Save(dir);

    static readonly Color Green = Color.FromRgb(0x1E, 0x9E, 0x75);
    static readonly Color Blue = Color.FromRgb(0x2B, 0x8F, 0xD6);

    static (ImageSource, ImageSource) Both(Action<DrawingContext, double> draw) => (Render(32, draw), Render(16, draw));

    static ImageSource Render(int px, Action<DrawingContext, double> draw)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) draw(dc, px / 32.0);
        var bmp = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Tabela 3×3 z zieloną kolumną — jak ikona programu.</summary>
    static void Grid(DrawingContext dc, double k, double x, double y, double w, double h)
    {
        var pen = new Pen(new SolidColorBrush(Ink), Math.Max(1, 1.6 * k));
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x40, Green.R, Green.G, Green.B)), null, new Rect(x * k, y * k, w / 3 * k, h * k));
        dc.DrawRectangle(null, pen, new Rect(x * k, y * k, w * k, h * k));
        for (int i = 1; i < 3; i++)
        {
            dc.DrawLine(pen, new Point((x + w * i / 3) * k, y * k), new Point((x + w * i / 3) * k, (y + h) * k));
            dc.DrawLine(pen, new Point(x * k, (y + h * i / 3) * k), new Point((x + w) * k, (y + h * i / 3) * k));
        }
    }

    public static (ImageSource, ImageSource) Panel() => Both((dc, k) => Grid(dc, k, 4, 6, 24, 20));

    public static (ImageSource, ImageSource) Refresh() => Both((dc, k) =>
    {
        Grid(dc, k, 2, 2, 18, 16);
        // strzałka w kółko (aktualizacja) w prawym dolnym rogu
        var pen = new Pen(new SolidColorBrush(Blue), 2.6 * k) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var c = new Point(22 * k, 22 * k);
        double r = 7.5 * k;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(c.X + r, c.Y), false, false);
            ctx.ArcTo(new Point(c.X, c.Y - r), new Size(r, r), 0, true, SweepDirection.Clockwise, true, true);
        }
        dc.DrawGeometry(null, pen, g);
        var head = new StreamGeometry();
        using (var ctx = head.Open())
        {
            ctx.BeginFigure(new Point(c.X - 0.5 * k, c.Y - r - 4 * k), true, true);
            ctx.LineTo(new Point(c.X + 4.5 * k, c.Y - r), true, false);
            ctx.LineTo(new Point(c.X - 0.5 * k, c.Y - r + 4 * k), true, false);
        }
        dc.DrawGeometry(new SolidColorBrush(Blue), null, head);
    });

    public static (ImageSource, ImageSource) Editor() => Both((dc, k) =>
    {
        Grid(dc, k, 2, 4, 20, 18);
        // ołówek (edycja zakresu)
        var body = new StreamGeometry();
        using (var ctx = body.Open())
        {
            ctx.BeginFigure(new Point(14 * k, 28 * k), true, true);
            ctx.LineTo(new Point(15 * k, 23 * k), true, false);
            ctx.LineTo(new Point(26 * k, 12 * k), true, false);
            ctx.LineTo(new Point(30 * k, 16 * k), true, false);
            ctx.LineTo(new Point(19 * k, 27 * k), true, false);
        }
        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0xE0, 0x8A, 0x2A)), new Pen(new SolidColorBrush(Ink), Math.Max(1, 1.2 * k)), body);
    });

    /// <summary>Lista tabel: kreski (wiersze listy) po lewej, siatka tabeli po prawej.</summary>
    public static (ImageSource, ImageSource) List() => Both((dc, k) =>
    {
        var pen = new Pen(new SolidColorBrush(Ink), Math.Max(1, 1.8 * k));
        for (int i = 0; i < 3; i++)
        {
            double y = (6 + i * 7) * k;
            dc.DrawLine(pen, new Point(2 * k, y), new Point(12 * k, y));
        }
        Grid(dc, k, 16, 4, 14, 18);
    });

    // ---------- pozostałe ikony karty: siatka tabeli + kolorowy znak w prawym dolnym rogu ----------

    static readonly Color Red = Color.FromRgb(0xE0, 0x48, 0x48);
    static readonly Color Amber = Color.FromRgb(0xE5, 0xB3, 0x00);

    /// <summary>Ścieżka w układzie 32×32 (skalowana do 16 px).</summary>
    static void Geo(DrawingContext dc, double k, string data, Color? stroke, Color? fill = null, double width = 2.6)
    {
        var g = Geometry.Parse(data).Clone();
        g.Transform = new ScaleTransform(k, k);
        var pen = stroke is Color s ? new Pen(new SolidColorBrush(s), Math.Max(1.1, width * k)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round } : null;
        dc.DrawGeometry(fill is Color f ? new SolidColorBrush(f) : null, pen, g);
    }

    /// <summary>Znak w kółku (?, i, +) — tekst rysowany w kółku koloru c.</summary>
    static void Badge(DrawingContext dc, double k, Color c, string glyph, double cx = 23, double cy = 23, double r = 8)
    {
        dc.DrawEllipse(new SolidColorBrush(c), null, new Point(cx * k, cy * k), r * k, r * k);
        var ft = new FormattedText(glyph, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                                   new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), r * 1.55 * k, Brushes.White, 1.0);
        dc.DrawText(ft, new Point(cx * k - ft.Width / 2, cy * k - ft.Height / 2));
    }

    public static (ImageSource, ImageSource) New() => Both((dc, k) =>
    {
        Grid(dc, k, 2, 3, 20, 18);
        Badge(dc, k, Green, "+");
    });

    /// <summary>Tabela z zaznaczonym wierszem + strzałka aktualizacji.</summary>
    public static (ImageSource, ImageSource) Selected() => Both((dc, k) =>
    {
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x90, Blue.R, Blue.G, Blue.B)), null, new Rect(2 * k, 8 * k, 20 * k, 6 * k));
        Grid(dc, k, 2, 2, 20, 18);
        Geo(dc, k, "M 30,23 A 6.5,6.5 0 1 1 25.5,16.8", Blue);
        Geo(dc, k, "M 24.5,13.5 L 26.5,17 L 22.8,18.6", Blue);
    });

    public static (ImageSource, ImageSource) Check() => Both((dc, k) =>
    {
        Grid(dc, k, 2, 2, 20, 18);
        Geo(dc, k, "M 29,21.5 A 6,6 0 1 1 29,21.49 Z", Blue, Color.FromArgb(0x30, Blue.R, Blue.G, Blue.B));
        Geo(dc, k, "M 27.4,25.6 L 31,29.2", Blue, null, 3.2);
    });

    /// <summary>Arkusz (zielona kartka z siatką) — "plik Excel", bez logo producenta.</summary>
    public static (ImageSource, ImageSource) Excel() => Both((dc, k) =>
    {
        Geo(dc, k, "M 6,3 H 20 L 26,9 V 29 H 6 Z", null, Green);
        Geo(dc, k, "M 20,3 V 9 H 26", Color.FromRgb(0xBF, 0xE8, 0xD9), null, 1.6);
        Geo(dc, k, "M 10,14 H 22 M 10,19 H 22 M 10,24 H 22 M 16,12 V 26", Colors.White, null, 1.6);
    });

    public static (ImageSource, ImageSource) Folder() => Both((dc, k) =>
    {
        Geo(dc, k, "M 3,9 H 12 L 15,12 H 29 V 27 H 3 Z", Ink, Amber, 1.6);
        Geo(dc, k, "M 16,19 H 25 M 21.5,15.5 L 25,19 L 21.5,22.5", Color.FromRgb(0x3A, 0x3F, 0x4A), null, 2.2);
    });

    public static (ImageSource, ImageSource) Help() => Both((dc, k) => Badge(dc, k, Blue, "?", 16, 16, 12));
    public static (ImageSource, ImageSource) About() => Both((dc, k) => Badge(dc, k, Color.FromRgb(0x6A, 0x74, 0x86), "i", 16, 16, 12));

    /// <summary>Kartka z żółtym konturem i czerwonym znakiem zapytania — "zapisz dziennik" (ta sama kolorystyka
    /// co w panelu, Glyphs.Log w TableUp/Glyphs.cs — żeby ikona rzucała się w oczy obok szarych pozostałych).</summary>
    public static (ImageSource, ImageSource) Log() => Both((dc, k) =>
    {
        Geo(dc, k, "M 6,3 H 20 L 26,9 V 29 H 6 Z", Amber, Color.FromRgb(0xFB, 0xF3, 0xDC), 2.2);
        Geo(dc, k, "M 20,3 V 9 H 26", Color.FromRgb(0xE8, 0xC9, 0x5A), null, 1.4);
        var ft = new FormattedText("?", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                                   new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                                   15 * k, new SolidColorBrush(Red), 1.0);
        dc.DrawText(ft, new Point(16 * k - ft.Width / 2, 18 * k - ft.Height / 2));
    });

    /// <summary>Wskaźnik stanu: duże kółko w kolorze stanu ze znakiem. 0 szary ?, 1 zielony ✓, 2 żółty ↻, 3 czerwony !.</summary>
    public static (ImageSource, ImageSource) Status(int kind) => Both((dc, k) =>
    {
        var c = kind switch { 1 => Green, 2 => Amber, 3 => Red, _ => Color.FromRgb(0x7A, 0x84, 0x96) };
        dc.DrawEllipse(new SolidColorBrush(c), null, new Point(16 * k, 16 * k), 13 * k, 13 * k);
        var w = Colors.White;
        switch (kind)
        {
            case 1: Geo(dc, k, "M 9.5,16.5 L 14,21 L 23,11", w, null, 3.4); break;
            case 2:
                Geo(dc, k, "M 22.6,18.6 A 7,7 0 1 1 20.8,11", w, null, 3);
                Geo(dc, k, "M 20.3,6.6 L 21.2,11.2 L 16.6,12", w, null, 3);
                break;
            case 3: Geo(dc, k, "M 16,8.5 V 18 M 16,22.6 V 22.8", w, null, 3.6); break;
            default: Badge(dc, k, c, "?", 16, 16, 13); break;
        }
    });
}
