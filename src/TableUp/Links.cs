using System.IO;
using System.Text;
using ClosedXML.Excel;

namespace TableUp;

/// <summary>Jedna tabela rysunku połączona z Excelem.</summary>
public sealed class LinkItem
{
    public string Id = "", Handle = "", Name = "", File = "", Rel = "", Sheet = "", Range = "";
    public bool Orphan;           // łącze DATALINK bez tabeli w rysunku (śmieć po kopiowaniu tabel)
    public string Path = "";      // znaleziony plik ("" = nie znaleziono)
    public string Problem = "";   // "" = w porządku
    public string ProblemHint = ""; // co zrobić z problemem (podpowiedź w liście / panelu), patrz ExcelError
    public bool Changed;          // zmieniono w oknie, do zapisania w CAD
    public bool Delete;           // nieużywane łącze oznaczone do usunięcia
    public string Remove = "";    // tabela: "table" = usuń z rysunku, "unlink" = tylko odłącz od Excela
    public bool IsNew;            // nowe połączenie utworzone w oknie (DATALINK powstanie po Zapisz, tabela po "Wstaw")
    public bool SrcChanged;       // zmieniono plik / arkusz / zakres -> w CAD nowe łącze DATALINK (i tabela od nowa)
    public string Grown = "";     // tabela w Excelu urosła / zmalała: zakres dopasowany do tabeli ("" = bez zmian)

    // ---- czy tabela w rysunku ma aktualne dane z Excela ----
    public string Hash = "";      // odcisk danych zapisanych ostatnio przez TABLEUP (XDATA tabeli), "" = brak
    public int DwgRows = -1, DwgCols = -1;                       // tabela bez odcisku: jej rozmiar i treść z rysunku
    public Dictionary<(int, int), string>? DwgCells;
    public bool Stale;            // w Excelu są inne dane niż w tabeli rysunku
    public string Shifted = "";   // tabela przesunęła się w arkuszu: zakres, pod którym jest teraz ("" = nie)
    public int StaleCount = -1;   // ile komórek się różni (-1 = nie wiadomo, porównanie po odcisku)
    public int? Updated;          // wynik ostatniego zapisu w CAD: ile komórek zmieniono (-1 = tabela utworzona od nowa)

    public string Title => Name != "" ? Name : "tabela " + Handle;

    /// <summary>Ranga do sortowania listy: 0 = wymaga uwagi (problem z plikiem, łącze DATALINK bez tabeli, zakres urósł, Excel zmieniony), 1 = w porządku.</summary>
    public int Severity => Problem != "" || Orphan || Grown != "" || Stale ? 0 : 1;

    /// <summary>Plik listy z LISP-a (UTF-8): id \t uchwyt \t nazwa \t plik \t rel \t arkusz \t zakres \t table|orphan [\t odcisk].</summary>
    public static List<LinkItem> ReadList(string fn)
    {
        var list = new List<LinkItem>();
        foreach (var line in ReadShared(fn))
        {
            var p = line.Split('\t');
            if (p.Length < 7) continue;
            // nazwa/rel/arkusz mogą przyjść zakodowane jako hex (patrz Hex.cs) — spoza ASCII litery z LISP-a
            list.Add(new LinkItem { Id = p[0], Handle = p[1], Name = Hex.Decode(p[2]), File = p[3], Rel = Hex.Decode(p[4]), Sheet = Hex.Decode(p[5]), Range = p[6],
                                    Orphan = p.Length > 7 && p[7] == "orphan", Hash = p.Length > 8 ? p[8].Trim() : "" });
        }
        return list;
    }

    /// <summary>Treść tabel bez odcisku (z LISP-a): uchwyt \t SIZE \t wiersze \t kolumny  /  uchwyt \t w \t k \t tekst.</summary>
    public static void ReadCells(string fn, List<LinkItem> items)
    {
        if (fn == "" || !System.IO.File.Exists(fn)) return;
        var byHandle = items.Where(i => i.Handle != "").GroupBy(i => i.Handle, StringComparer.OrdinalIgnoreCase)
                            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var line in ReadShared(fn))
        {
            var p = line.Split('\t');
            if (p.Length < 4 || !byHandle.TryGetValue(p[0], out var it)) continue;
            it.DwgCells ??= new();
            if (p[1] == "SIZE") { int.TryParse(p[2], out it.DwgRows); int.TryParse(p[3], out it.DwgCols); }
            // treść komórki: może być zakodowana jako hex (patrz Hex.cs) — spoza ASCII litery z LISP-a (tup:dumpcells)
            // vla-GetText komórki wypełnionej przez DATALINK oddaje nową linię jako zwykłe \n, a Exporter.Cells pisze \P (MText) —
            // ten sam tekst wyglądał na zmieniony (tytuł w dwóch liniach). Wtyczka robi to samo w Dwg.Raw.
            else if (int.TryParse(p[1], out int r) && int.TryParse(p[2], out int c))
                it.DwgCells[(r, c)] = Hex.Decode(string.Join("\t", p.Skip(3))).Replace("\r\n", "\\P").Replace("\n", "\\P").Replace("\r", "\\P");
        }
    }

    /// <summary>Porównanie danych Excela z tabelą w rysunku (odcisk albo treść komórek).</summary>
    public (bool stale, int count) CompareWithDwg(SheetModel m)
    {
        var rg = CellRange.Parse(Range);
        if (rg == null) return (false, -1);
        if (Hash != "")
        {
            if (Exporter.Fingerprint(m, rg.Value) == Hash) return (false, -1);
            // odcisk się różni — jeśli mamy treść komórek z rysunku, rozstrzyga porównanie komórka po komórce
            // (odcisk bywa różny bez widocznej zmiany tekstu = fałszywy alarm, w oknie nie byłoby czego podświetlić)
            if (DwgCells == null) return (true, -1);
        }
        if (DwgCells == null) return (false, -1);
        int diff = 0;
        foreach (var (r, c, text) in Exporter.Cells(m, rg.Value))
            if (Hex.Comparable(DwgCells.GetValueOrDefault((r, c), "")) != Hex.Comparable(text)) diff++;
        bool resized = DwgRows >= 0 && (DwgRows != rg.Value.RowCount || DwgCols != rg.Value.ColCount);
        return (diff > 0 || resized, diff);
    }

    /// <summary>Zakres, pod którym leży teraz tabela z rysunku, gdy przesunęła się w arkuszu ("" = nie przesunęła się).</summary>
    public string FindShift(SheetModel m)
    {
        var rg = CellRange.Parse(Range);
        if (rg == null || DwgCells == null || DwgRows <= 0 || DwgCols <= 0) return "";
        int r1 = rg.Value.R1, c1 = rg.Value.C1;
        var p = ShiftFinder.Find(DwgCells.ToDictionary(x => x.Key, x => Hex.Comparable(x.Value)), DwgRows, DwgCols, r1, c1, m.Rows, m.Cols, (r, c) =>
            r < m.Rows && c < m.Cols && m.IsHiddenByMerge(r, c) ? null : Hex.Comparable(Exporter.MText(m.TextAt(r, c))));
        return p == null ? "" : new CellRange(p.Value.r, p.Value.c, p.Value.r + DwgRows - 1, p.Value.c + DwgCols - 1).ToString();
    }

    /// <summary>Wynik zapisu z LISP-a (po "Zapisz" / ⟳): uchwyt \t liczba zmienionych komórek (-1 = tabela od nowa).</summary>
    public static void ReadResults(string fn, List<LinkItem> items)
    {
        try
        {
            if (!System.IO.File.Exists(fn)) return;
            foreach (var line in ReadShared(fn))
            {
                var p = line.Split('\t');
                if (p.Length < 2 || !int.TryParse(p[1], out int n)) continue;
                var it = items.FirstOrDefault(i => string.Equals(i.Handle, p[0], StringComparison.OrdinalIgnoreCase));
                if (it != null) it.Updated = n;
            }
        }
        catch { }
    }

    /// <summary>Czyta plik, nawet gdy AutoCAD trzyma go otwartego; kilka prób, jeśli jest akurat zapisywany.</summary>
    static string[] ReadShared(string fn)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                using var fs = new FileStream(fn, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var rd = new StreamReader(fs, Encoding.UTF8);
                return rd.ReadToEnd().Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            }
            catch (IOException) when (i < 20) { Thread.Sleep(150); }
        }
    }

    /// <param name="growth">false = bez sprawdzania wzrostu tabeli (wolne: czyta cały arkusz) — okno robi to w tle</param>
    public void Check(Books books, string dwgDir, bool growth = true)
    {
        Path = Args.Resolve(File, Rel, dwgDir);
        ProblemHint = "";
        if (Path == "") { SetProblem(MissingInfo(File, Rel, dwgDir)); return; }
        try
        {
            if (SheetNames(Path).Contains(Sheet)) Problem = "";
            else { Problem = "brak arkusza"; ProblemHint = $"W pliku nie ma arkusza „{Sheet}” (zmieniono nazwę albo usunięto). Otwórz tabelę w edytorze i wybierz arkusz."; }
        }
        catch (Exception ex) { SetProblem(ExcelError.Describe(ex, Path)); }
        if (growth) CheckGrowth(books);
    }

    public void SetProblem(ExcelError.Info e) { Problem = e.Short; ProblemHint = e.Action; }

    /// <summary>Czemu pliku nie ma (dysk / sieć / plik obok w innym formacie) — po ścieżce pełnej i względnej od rysunku.</summary>
    public static ExcelError.Info MissingInfo(string file, string rel, string dwgDir)
    {
        string relFull = "";
        try { if (rel != "" && dwgDir != "") relFull = System.IO.Path.GetFullPath(System.IO.Path.Combine(dwgDir, rel)); } catch { }
        return file != "" ? ExcelError.Missing(file, relFull) : ExcelError.Missing(relFull);
    }

    static readonly Dictionary<string, HashSet<string>> _sheetNames = new(StringComparer.OrdinalIgnoreCase);

    public static void ForgetSheetNames(string path) { lock (_sheetNames) _sheetNames.Remove(path); }

    /// <summary>Nazwy arkuszy prosto z xl/workbook.xml (milisekundy; pełne wczytanie ClosedXML trwa sekundy).</summary>
    public static HashSet<string> SheetNames(string path)
    {
        lock (_sheetNames)
        {
            if (_sheetNames.TryGetValue(path, out var hs)) return hs;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var zip = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Read);
            var entry = zip.GetEntry("xl/workbook.xml") ?? throw new InvalidDataException("to nie jest plik .xlsx");
            using var es = entry.Open();
            var doc = System.Xml.Linq.XDocument.Load(es);
            hs = new HashSet<string>(doc.Descendants().Where(e => e.Name.LocalName == "sheet")
                                        .Select(e => (string?)e.Attribute("name") ?? ""), StringComparer.Ordinal);
            return _sheetNames[path] = hs;
        }
    }

    /// <summary>Czy w Excelu przybyło wierszy / kolumn tuż za zakresem.</summary>
    public void CheckGrowth(Books books)
    {
        Grown = "";
        if (Problem != "" || Path == "") return;
        var rg = CellRange.Parse(Range);
        if (rg == null) return;
        try
        {
            var g = books.Model(Path, Sheet).FitTable(rg.Value);
            if (g != rg.Value) Grown = g.ToString();
        }
        catch { }
    }

    public void Export(StringBuilder sb, Books books, string dwgDir)
    {
        var path = Path != "" ? Path : Args.Resolve(File, Rel, dwgDir);
        if (path == "")
        {
            var mi = MissingInfo(File, Rel, dwgDir);
            Exporter.WriteStatus(sb, Id, "error", mi.Short + ": " + (File != "" ? File : Rel) + " — " + mi.Action);
            return;
        }
        try
        {
            if (!books.Get(path).TryGetWorksheet(Sheet, out _)) { Exporter.WriteStatus(sb, Id, "error", "brak arkusza: " + Sheet); return; }
            var rg = CellRange.Parse(Range);
            if (rg == null) { Exporter.WriteStatus(sb, Id, "error", "zły zakres: " + Range); return; }
            Exporter.WriteBlock(sb, Id, books.Model(path, Sheet), rg.Value, path, Args.RelativeTo(path, dwgDir), Name, SrcChanged || IsNew);
        }
        catch (Exception ex) { Exporter.WriteStatus(sb, Id, "error", ExcelError.Describe(ex, path).Line); }
    }
}

/// <summary>Otwarte skoroszyty i przeliczone arkusze — każdy plik czytany raz.</summary>
public sealed class Books : IDisposable
{
    readonly Dictionary<string, XLWorkbook> _books = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, SheetModel> _models = new(StringComparer.OrdinalIgnoreCase);

    // okno wczytuje pierwszy plik w tle -> dostęp z dwóch wątków
    readonly object _lock = new();

    public XLWorkbook Get(string path) { lock (_lock) return GetCore(path); }

    XLWorkbook GetCore(string path)
    {
        if (_books.TryGetValue(path, out var wb)) return wb;
        _stamps[path] = File.GetLastWriteTimeUtc(path);
        // FileShare.ReadWrite — plik może być w tej chwili otwarty w Excelu
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var ms = new MemoryStream();
        fs.CopyTo(ms);
        ms.Position = 0;
        return _books[path] = new XLWorkbook(ms);
    }

    public SheetModel Model(string path, string sheet)
    {
        lock (_lock)
        {
            // separatory w kluczu: po zmianie w ustawieniach (także z innego procesu) arkusz przelicza się od nowa
            var sep = Settings.Separators();
            var key = path + "|" + sheet + "|" + sep.dec + sep.grp;
            if (!_models.TryGetValue(key, out var m))
                _models[key] = m = SheetModel.Load(GetCore(path).Worksheet(sheet));
            return m;
        }
    }

    public void Forget(string path)
    {
        lock (_lock) ForgetCore(path);
    }

    readonly Dictionary<string, DateTime> _stamps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Plik zapisano (np. w Excelu) po tym, jak go wczytaliśmy.</summary>
    public bool IsStale(string path)
    {
        lock (_lock)
        {
            try { return _stamps.TryGetValue(path, out var t) && File.Exists(path) && File.GetLastWriteTimeUtc(path) != t; }
            catch { return false; }
        }
    }

    void ForgetCore(string path)
    {
        if (_books.Remove(path, out var wb)) wb.Dispose();
        _stamps.Remove(path);
        foreach (var k in _models.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList())
            _models.Remove(k);
    }

    public void Dispose()
    {
        foreach (var wb in _books.Values) wb.Dispose();
        _books.Clear();
        _models.Clear();
    }
}
