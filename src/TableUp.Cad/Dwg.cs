using System.IO;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using AcRange = Autodesk.AutoCAD.DatabaseServices.CellRange;

namespace TableUp.Cad;

/// <summary>
/// Rysunek <-> okno: to samo, co robi tableup.lsp w LT, ale przez .NET API w procesie AutoCAD.
/// Formaty są wspólne z LISP-em (XDATA "TABLEUP" / "TABLEUP_H", łańcuch DATALINK "rel!arkusz!zakres"),
/// więc rysunek działa tak samo w obu wariantach i bez programu.
/// </summary>
public static class Dwg
{
    public static string Tmp(string name) => Path.Combine(Path.GetTempPath(), name);

    /// <summary>Dziennik diagnostyczny — ten sam plik co w LISP: %TEMP%\tableup_log.txt.</summary>
    public static void Log(string s)
    {
        try { File.AppendAllText(Tmp("tableup_log.txt"), s + "\r\n", new UTF8Encoding(false)); } catch { }
    }

    // ---------- tekst komórki (MText) ----------

    /// <summary>Prefiks formatowania MText z istniejącego tekstu, np. "{\fArial|b0|i0|c0;400.0}" -> "\fArial|b0|i0|c0;".</summary>
    public static string Prefix(string? s)
    {
        var pre = new StringBuilder();
        if (string.IsNullOrEmpty(s)) return "";
        if (s[0] == '{') s = s[1..];
        while (s.Length > 1 && s[0] == '\\')
        {
            char ch = s[1];
            int p;
            if ("fFHCcQTWA".IndexOf(ch) >= 0 && (p = s.IndexOf(';')) >= 0) { pre.Append(s, 0, p + 1); s = s[(p + 1)..]; }
            else if ("LlOoKk".IndexOf(ch) >= 0) { pre.Append(s, 0, 2); s = s[2..]; }
            else break;
        }
        return pre.ToString();
    }

    /// <summary>Sama treść komórki: bez "{", kodów formatowania z początku i końcowego "}".</summary>
    public static string Content(string? s)
    {
        s ??= "";
        var pre = Prefix(s);
        if (s.StartsWith('{')) s = s[1..];
        s = s[Math.Min(pre.Length, s.Length)..];
        if (s.EndsWith('}')) s = s[..^1];
        return s;
    }

    /// <summary>Tekst komórki z kodami MText. Komórki wypełnione przez DATALINK oddają nową linię jako znak "\n",
    /// a Excel (Exporter.MText) i nasz zapis — jako "\P"; ujednolicamy, inaczej każda taka komórka byłaby "zmieniona".</summary>
    static string Raw(Table tb, int r, int c)
    {
        try { return (tb.TextString(r, c, FormatOption.FormatOptionNone) ?? "").Replace("\r\n", "\\P").Replace("\n", "\\P"); }
        catch { return ""; }
    }

    // ---------- powiązanie tabeli ----------

    /// <summary>Plik, ścieżka względna, arkusz, zakres, nazwa łącza.</summary>
    public sealed record Link(string File, string Rel, string Sheet, string Range, string Name);

    /// <summary>Wszystkie łącza DATALINK: (klucz słownika, id).</summary>
    static List<(string key, ObjectId id)> DataLinks(Transaction tr, Database db)
    {
        var res = new List<(string, ObjectId)>();
        var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
        if (!nod.Contains("ACAD_DATALINK")) return res;
        var d = (DBDictionary)tr.GetObject(nod.GetAt("ACAD_DATALINK"), OpenMode.ForRead);
        foreach (DBDictionaryEntry e in d) res.Add((e.Key, e.Value));
        return res;
    }

    static DBDictionary DlDict(Transaction tr, Database db, bool create = false)
    {
        var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
        if (!nod.Contains("ACAD_DATALINK"))
        {
            if (!create) return null!;
            nod.UpgradeOpen();
            var nd = new DBDictionary();
            nod.SetAt("ACAD_DATALINK", nd);
            tr.AddNewlyCreatedDBObject(nd, true);
            return nd;
        }
        return (DBDictionary)tr.GetObject(nod.GetAt("ACAD_DATALINK"), OpenMode.ForRead);
    }

    static IEnumerable<ObjectId> Targets(Transaction tr, ObjectId dlId)
    {
        ObjectIdCollection? t = null;
        try { t = ((DataLink)tr.GetObject(dlId, OpenMode.ForRead)).GetTargets(); } catch { }
        if (t != null) foreach (ObjectId id in t) yield return id;
    }

    static bool IsTable(Transaction tr, ObjectId id) =>
        id.IsValid && !id.IsErased && id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Table)));

    /// <summary>".\05 Zestawienia\plik.xlsx!Arkusz!a1:l160" — arkusz i zakres to dwa ostatnie pola.</summary>
    static (string rel, string sheet, string range)? ParseConn(string? s)
    {
        var p = (s ?? "").Split('!');
        if (p.Length < 3) return null;
        return (string.Join("!", p.Take(p.Length - 2)), p[^2], p[^1].ToUpperInvariant());
    }

    static string Conn(string file, string rel, string sheet, string rng)
    {
        var src = rel != "" ? (rel.StartsWith('.') ? rel : ".\\" + rel) : file;
        return src + "!" + sheet + "!" + rng.ToLowerInvariant();
    }

    static string Conn(Block b) => Conn(b.Get("FILE"), b.Get("REL"), b.Get("SHEET"), b.Get("RANGE"));

    /// <summary>Nasze stare XDATA "TABLEUP" (tabele z wersji bez DATALINK).</summary>
    static Link? XLink(Entity en)
    {
        using var rb = en.GetXDataForApplication("TABLEUP");
        if (rb == null) return null;
        var v = rb.AsArray().Skip(1).Select(t => t.Value as string ?? "").Select(s => s == "-" ? "" : s).ToList();
        while (v.Count < 5) v.Add("");
        return new Link(v[0], v[1], v[2], v[3], v[4]);
    }

    static string Hash(Entity en)
    {
        using var rb = en.GetXDataForApplication("TABLEUP_H");
        return rb?.AsArray().Skip(1).FirstOrDefault(t => t.TypeCode == 1000).Value as string ?? "";
    }

    static void RegApp(Transaction tr, Database db, string name)
    {
        var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
        if (rat.Has(name)) return;
        rat.UpgradeOpen();
        var r = new RegAppTableRecord { Name = name };
        rat.Add(r);
        tr.AddNewlyCreatedDBObject(r, true);
    }

    static void SetHash(Transaction tr, Database db, ObjectId id, string? h)
    {
        if (string.IsNullOrEmpty(h) || id.IsNull) return;
        RegApp(tr, db, "TABLEUP_H");
        var en = (Entity)tr.GetObject(id, OpenMode.ForWrite);
        en.XData = new ResultBuffer(new TypedValue(1001, "TABLEUP_H"), new TypedValue(1000, h));
    }

    static void SetXLink(Transaction tr, Database db, Entity en, Block b)
    {
        RegApp(tr, db, "TABLEUP");
        var v = new[] { b.Get("FILE"), b.Get("REL"), b.Get("SHEET"), b.Get("RANGE"), b.Get("NAME") }.Select(s => s == "" ? "-" : s);
        en.XData = new ResultBuffer(new[] { new TypedValue(1001, "TABLEUP") }.Concat(v.Select(s => new TypedValue(1000, s))).ToArray());
    }

    /// <summary>Tabele we wszystkich arkuszach (model + układy), jak ssget "_X".</summary>
    static List<ObjectId> AllTables(Transaction tr, Database db)
    {
        var res = new List<ObjectId>();
        var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        foreach (ObjectId btrId in bt)
        {
            var btr = (BlockTableRecord)tr.GetObject(btrId, OpenMode.ForRead);
            if (!btr.IsLayout) continue;
            foreach (ObjectId id in btr) if (IsTable(tr, id)) res.Add(id);
        }
        return res;
    }

    /// <summary>tabela -> (klucz łącza, id łącza) dla wszystkich tabel z DATALINK.</summary>
    static Dictionary<ObjectId, (string key, ObjectId dl)> TableLinks(Transaction tr, Database db)
    {
        var map = new Dictionary<ObjectId, (string, ObjectId)>();
        foreach (var (key, dl) in DataLinks(tr, db))
            foreach (var t in Targets(tr, dl))
                map.TryAdd(t, (key, dl));
        return map;
    }

    // ---------- lista dla okna ----------

    /// <summary>Plik listy dla okna (format jak z LISP-a); zwraca id -> tabela / łącze.
    /// "1".."n" = tabele (z DATALINK albo starym XDATA), "d1".."dn" = łącza DATALINK bez tabeli.</summary>
    public static Dictionary<string, ObjectId> WriteList(Database db, string fn, bool withFree, string? cellsFn, bool allCells = false)
    {
        var map = new Dictionary<string, ObjectId>();
        var sb = new StringBuilder();
        var cells = withFree && cellsFn != null ? new StringBuilder() : null;
        using (var tr = db.TransactionManager.StartOpenCloseTransaction())
        {
            var links = TableLinks(tr, db);
            int i = 0;
            foreach (var id in AllTables(tr, db))
            {
                i++;
                var tb = (Table)tr.GetObject(id, OpenMode.ForRead);
                Link? link = null;
                if (links.TryGetValue(id, out var dl))
                {
                    var c = ParseConn(((DataLink)tr.GetObject(dl.dl, OpenMode.ForRead)).ConnectionString);
                    if (c != null) link = new Link("", c.Value.rel, c.Value.sheet, c.Value.range, dl.key);
                }
                link ??= XLink(tb);
                if (link == null) continue;
                var key = i.ToString();
                map[key] = id;
                var hash = Hash(tb);
                if (cells != null && (allCells || hash == "")) DumpCells(cells, tb);   // allCells: duże okno pokazuje zmienione komórki
                sb.Append(string.Join("\t", key, tb.Handle.ToString(), link.Name, link.File, link.Rel, link.Sheet, link.Range, "table", hash)).Append('\n');
            }
            if (withFree)
            {
                int k = 0;
                foreach (var (key, dl) in DataLinks(tr, db))
                {
                    if (Targets(tr, dl).Any(t => IsTable(tr, t))) continue;
                    k++;
                    var id = "d" + k;
                    map[id] = dl;
                    var c = ParseConn(((DataLink)tr.GetObject(dl, OpenMode.ForRead)).ConnectionString) ?? ("", "", "");
                    sb.Append(string.Join("\t", id, dl.Handle.ToString(), key, "", c.rel, c.sheet, c.range, "orphan")).Append('\n');
                }
            }
            tr.Commit();
        }
        File.WriteAllText(fn, sb.ToString(), new UTF8Encoding(false));
        if (cells != null) File.WriteAllText(cellsFn!, cells.ToString(), new UTF8Encoding(false));
        return map;
    }

    /// <summary>Treść tabeli bez odcisku (okno porówna ją z Excelem): uchwyt SIZE w k / uchwyt w k tekst.</summary>
    static void DumpCells(StringBuilder sb, Table tb)
    {
        var h = tb.Handle.ToString();
        int nr = tb.Rows.Count, nc = tb.Columns.Count;
        sb.Append(h).Append("\tSIZE\t").Append(nr).Append('\t').Append(nc).Append('\n');
        for (int r = 0; r < nr; r++)
            for (int c = 0; c < nc; c++)
            {
                var s = Content(Raw(tb, r, c));
                if (s != "") sb.Append(h).Append('\t').Append(r).Append('\t').Append(c).Append('\t').Append(s).Append('\n');
            }
    }

    // ---------- plik wynikowy okna ----------

    /// <summary>Blok wyniku: linie BEGIN..END, linia = pola rozdzielone tabulatorem.</summary>
    public sealed class Block
    {
        public readonly List<string[]> Lines = new();
        public string Id => Lines.Count > 0 && Lines[0].Length > 1 ? Lines[0][1] : "";
        public string[]? Line(string key) => Lines.FirstOrDefault(l => l[0] == key);
        public string Get(string key, int i = 1) { var l = Line(key); return l != null && l.Length > i ? l[i] : ""; }
        public IEnumerable<string[]> All(string key) => Lines.Where(l => l[0] == key);
    }

    public static List<Block> Read(string fn)
    {
        var blocks = new List<Block>();
        Block? cur = null;
        foreach (var raw in File.ReadAllText(fn, Encoding.UTF8).Replace("\r\n", "\n").Split('\n'))
        {
            if (raw == "") continue;
            var l = raw.Split('\t');
            if (l[0] == "BEGIN") { cur = new Block(); cur.Lines.Add(l); }
            else if (l[0] == "END") { if (cur != null) blocks.Add(cur); cur = null; }
            else cur?.Lines.Add(l);
        }
        return blocks;
    }

    // ---------- zapis do tabeli ----------

    static double?[] Margins(Table tb, int r, int c) =>
        new[] { CellMargins.Top, CellMargins.Left, CellMargins.Bottom, CellMargins.Right }
            .Select(m => { try { return (double?)tb.GetMargin(r, c, m); } catch { return null; } }).ToArray();

    static void SetMargins(Table tb, int r, int c, double?[] v)
    {
        var ms = new[] { CellMargins.Top, CellMargins.Left, CellMargins.Bottom, CellMargins.Right };
        for (int i = 0; i < 4; i++)
            if (v[i] is double d) try { tb.SetMargin(r, c, ms[i], d); } catch { }
    }

    /// <summary>Blok z okna -> tabela. Zmieniamy tylko treść: styl, marginesy, scalenia i blokady istniejących komórek zostają.
    /// Zwraca liczbę zmienionych komórek.</summary>
    static int Apply(Table tb, Block b, Action<string>? err)
    {
        int nr = int.Parse(b.Get("SIZE", 1)), nc = int.Parse(b.Get("SIZE", 2));
        int changed = 0, bad = 0;
        Log($"=== tabela {tb.Handle}  {b.Get("SHEET")} {b.Get("RANGE")}");
        double hm = tb.HorizontalCellMargin, vm = tb.VerticalCellMargin;
        tb.SuppressRegenerateTable(true);
        int cr = tb.Rows.Count, cc = tb.Columns.Count;
        Log($"rozmiar: {cr}x{cc} -> {nr}x{nc}");
        try
        {
            if (cr < nr) tb.InsertRows(cr, tb.RowHeight(cr - 1), nr - cr);
            if (cr > nr) tb.DeleteRows(nr, cr - nr);
            if (cc < nc) tb.InsertColumns(cc, tb.ColumnWidth(cc - 1), nc - cc);
            if (cc > nc) tb.DeleteColumns(nc, cc - nc);
        }
        catch (Exception ex) { Log("zmiana rozmiaru: " + ex.Message); }
        // scalenia z Excela — tylko w nowo dodanych wierszach
        foreach (var m in b.All("MERGE"))
        {
            int r1 = int.Parse(m[1]), c1 = int.Parse(m[2]), r2 = int.Parse(m[3]), c2 = int.Parse(m[4]);
            if (r1 < cr) continue;
            try
            {
                var cur = tb.GetMergeRange(r1, c1);
                if (cur != null && cur.TopRow == r1 && cur.LeftColumn == c1 && cur.BottomRow == r2 && cur.RightColumn == c2) continue;
                tb.MergeCells(AcRange.Create(tb, r1, c1, r2, c2));
            }
            catch (Exception ex) { Log("scalenie: " + ex.Message); }
        }
        // teksty — format (czcionka itd.) zostaje z istniejącej komórki albo z komórki wyżej w kolumnie
        var colpre = new Dictionary<int, string>();
        foreach (var l in b.All("CELL"))
        {
            int r = int.Parse(l[1]), c = int.Parse(l[2]);
            var txt = l.Length > 3 ? string.Join("\t", l.Skip(3)) : "";
            var old = Raw(tb, r, c);
            var pre = Prefix(old);
            if (pre == "") pre = colpre.GetValueOrDefault(c, ""); else colpre[c] = pre;
            var nw = pre != "" && txt != "" ? "{" + pre + txt + "}" : txt;
            // porównujemy samą treść: AutoCAD zapisuje tekst tabel DATALINK bez końcowego "}"
            if (Content(old) == txt) continue;
            CellStates? st = null;
            try { st = tb.GetCellState(r, c); } catch { }
            var mg = Margins(tb, r, c);
            try { tb.SetCellState(r, c, CellStates.None); } catch { }   // odblokuj na chwilę (DATALINK blokuje komórki)
            try { tb.SetTextString(r, c, nw); changed++; }
            catch (Exception ex) { bad++; Log($"komorka {r},{c}: {ex.Message}"); }
            if (st is CellStates s) try { tb.SetCellState(r, c, s); } catch { }
            if (!mg.SequenceEqual(Margins(tb, r, c))) SetMargins(tb, r, c, mg);
            Log($"zmiana {r},{c}: {old} -> {nw}");
        }
        if (Math.Abs(tb.HorizontalCellMargin - hm) > 1e-9) tb.HorizontalCellMargin = hm;
        if (Math.Abs(tb.VerticalCellMargin - vm) > 1e-9) tb.VerticalCellMargin = vm;
        tb.SuppressRegenerateTable(false);
        tb.RecomputeTableBlock(true);
        Log($"zmienionych: {changed}  bledow: {bad}");
        if (bad > 0) err?.Invoke("  " + Lang.N("cad.cellsFailed", bad));
        return changed;
    }

    // ---------- DATALINK ----------

    static string UniqName(Transaction tr, Database db, string? name)
    {
        if (string.IsNullOrEmpty(name)) name = Lang.S("cad.defaultLinkName");   // tylko nowe łącza; istniejących nie zmieniamy
        var d = DlDict(tr, db);
        var t = name;
        for (int n = 2; d != null && d.Contains(t); n++) t = $"{name} ({n})";
        return t;
    }

    /// <summary>Nowe łącze DATALINK do Excela (jak zakładka "łącze danych" AutoCAD).</summary>
    static ObjectId MakeLink(Transaction tr, Database db, string name, string conn)
    {
        DlDict(tr, db, create: true);
        var dl = new DataLink
        {
            DataAdapterId = "AcExcel",
            ConnectionString = conn,
            Name = name,
            Description = "TABLEUP\n" + name,
            UpdateOption = 68943873,   // jak łącza tworzone przez AutoCAD (to samo co w LISP)
        };
        var id = db.DataLinkManager.AddDataLink(dl);
        tr.AddNewlyCreatedDBObject(dl, true);
        return id;
    }

    static string? LinkName(Transaction tr, Database db, ObjectId dl) =>
        DataLinks(tr, db).Where(x => x.id == dl).Select(x => x.key).FirstOrDefault();

    static void RenameLink(Transaction tr, Database db, ObjectId dl, string? nw)
    {
        var old = LinkName(tr, db, dl);
        var d = DlDict(tr, db);
        if (old == null || string.IsNullOrEmpty(nw) || nw == old || d.Contains(nw)) return;
        d.UpgradeOpen();
        d.SetName(old, nw);
    }

    /// <summary>Czerwony krzyżyk w panelu: łącze bez tabeli; false = łącze ma już tabelę (lista się zestarzała), nic nie usunięto.</summary>
    public static bool DeleteOrphanLink(Database db, ObjectId dl)
    {
        using var tr = db.TransactionManager.StartTransaction();
        if (Targets(tr, dl).Any(t => IsTable(tr, t))) return false;
        DeleteLink(tr, db, dl);
        tr.Commit();
        return true;
    }

    static void DeleteLink(Transaction tr, Database db, ObjectId dl)
    {
        var key = LinkName(tr, db, dl);
        if (key == null) return;
        var d = DlDict(tr, db);
        d.UpgradeOpen();
        d.Remove(key);
        var o = tr.GetObject(dl, OpenMode.ForWrite);
        if (!o.IsErased) o.Erase();
    }

    static ObjectId TableLink(Transaction tr, Database db, ObjectId table) =>
        DataLinks(tr, db).Where(x => Targets(tr, x.id).Contains(table)).Select(x => x.id).FirstOrDefault();

    static ObjectId FirstTable(Transaction tr, ObjectId dl) => Targets(tr, dl).FirstOrDefault(t => IsTable(tr, t));

    /// <summary>Standardowa tabela AutoCAD z łącza DATALINK (formatowanie z Excela robi AutoCAD) — jak -TABLE w LISP.
    /// Punkt w WCS. Zwraca id tabeli albo Null.</summary>
    static ObjectId InsertTable(Editor ed, Database db, string name, Point3d wcs)
    {
        var ucs = wcs.TransformBy(ed.CurrentUserCoordinateSystem.Inverse());
        // "_non" — bez lokalizacji obiektów (punkt "przyciągnąłby" się do starej tabeli)
        try { ed.Command("_.-TABLE", "_L", name, "_non", ucs); }
        catch (Exception ex) { Log("-TABLE: " + ex.Message); return ObjectId.Null; }
        using var tr = db.TransactionManager.StartTransaction();
        var d = DlDict(tr, db);
        var res = d != null && d.Contains(name) ? FirstTable(tr, d.GetAt(name)) : ObjectId.Null;
        tr.Commit();
        return res;
    }

    /// <summary>Po odtworzeniu tabeli: szerokości kolumn, wysokości wierszy, marginesy tabeli i pojedynczych komórek ze starej.
    /// Nowe wiersze / kolumny dostają wygląd ostatniego starego wiersza / kolumny.</summary>
    static void CopyFormat(Table o, Table n)
    {
        int orows = o.Rows.Count, ocols = o.Columns.Count, nrows = n.Rows.Count, ncols = n.Columns.Count;
        n.SuppressRegenerateTable(true);
        double hm = o.HorizontalCellMargin, vm = o.VerticalCellMargin;
        n.HorizontalCellMargin = hm;
        n.VerticalCellMargin = vm;
        for (int c = 0; c < ncols; c++) try { n.SetColumnWidth(c, o.ColumnWidth(Math.Min(c, ocols - 1))); } catch { }
        var ms = new[] { CellMargins.Top, CellMargins.Left, CellMargins.Bottom, CellMargins.Right };
        for (int r = 0; r < nrows; r++)
        {
            int sr = Math.Min(r, orows - 1);
            try { n.SetRowHeight(r, o.RowHeight(sr)); } catch { }
            for (int c = 0; c < ncols; c++)
            {
                int sc = Math.Min(c, ocols - 1);
                foreach (var m in ms)
                {
                    double d = m is CellMargins.Left or CellMargins.Right ? hm : vm;
                    try { var v = o.GetMargin(sr, sc, m); if (Math.Abs(v - d) > 1e-9) n.SetMargin(r, c, m, v); } catch { }
                }
            }
        }
        n.SuppressRegenerateTable(false);
        n.RecomputeTableBlock(true);
    }

    /// <summary>Zmiana pliku/arkusza/zakresu tabeli z DATALINK: nowe łącze + nowa tabela w tym samym miejscu i warstwie
    /// (AutoCAD nie przyjmuje zmiany źródła w łączu, które ma tabelę).</summary>
    static ObjectId Recreate(Editor ed, Database db, ObjectId en, string name, string conn)
    {
        Point3d ins; string lay; ObjectId olddl; string tmp;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var tb = (Table)tr.GetObject(en, OpenMode.ForRead);
            ins = tb.Position; lay = tb.Layer;
            olddl = TableLink(tr, db, en);
            tmp = UniqName(tr, db, "TUP_TMP");
            MakeLink(tr, db, tmp, conn);
            tr.Commit();
        }
        var nt = InsertTable(ed, db, tmp, ins);
        using (var tr = db.TransactionManager.StartTransaction())
        {
            if (nt.IsNull)
            {
                var d = DlDict(tr, db);
                if (d != null && d.Contains(tmp)) DeleteLink(tr, db, d.GetAt(tmp));
                tr.Commit();
                ed.WriteMessage("\n  " + Lang.S("cad.recreateFailed", name));
                return ObjectId.Null;
            }
            var n = (Table)tr.GetObject(nt, OpenMode.ForWrite);
            var o = (Table)tr.GetObject(en, OpenMode.ForWrite);
            try { n.Layer = lay; } catch { }
            try { CopyFormat(o, n); } catch (Exception ex) { Log("kopiowanie formatu: " + ex.Message); }
            o.Erase();
            if (!olddl.IsNull) DeleteLink(tr, db, olddl);
            RenameLink(tr, db, DlDict(tr, db).GetAt(tmp), name);
            tr.Commit();
        }
        return nt;
    }

    /// <summary>Tabela zostaje jako zwykła tabela: bez naszego XDATA, bez DATALINK, komórki odblokowane.</summary>
    static void Unlink(Transaction tr, Database db, ObjectId en)
    {
        var tb = (Table)tr.GetObject(en, OpenMode.ForWrite);
        if (tb.GetXDataForApplication("TABLEUP") != null) tb.XData = new ResultBuffer(new TypedValue(1001, "TABLEUP"));
        var dl = TableLink(tr, db, en);
        if (!dl.IsNull) DeleteLink(tr, db, dl);
        for (int r = 0; r < tb.Rows.Count; r++)
            for (int c = 0; c < tb.Columns.Count; c++)
                try { tb.SetCellState(r, c, CellStates.None); } catch { }
    }

    // ---------- wyniki okna -> rysunek ----------

    /// <summary>Wynik zapisu: akcja okna i uchwyt, na którym okno ma się otworzyć ponownie.</summary>
    public sealed record Outcome(string Action, string Target, string? ReopenHandle);

    /// <summary>progress: dla panelu (konsola ma własne komunikaty przez ed.WriteMessage) — "i z n" + nazwa tabeli, jak w LT.</summary>
    public static Outcome ApplyAll(Editor ed, Database db, string outFn, Dictionary<string, ObjectId> tables, Action<string>? progress = null)
    {
        var blocks = Read(outFn);
        var data = blocks.Where(b => b.Id != "action").ToList();
        var action = blocks.FirstOrDefault(b => b.Id == "action");
        int ok = 0, bad = 0, n = 0, rec = 0, i = 0;
        var newmap = new Dictionary<string, ObjectId>();
        var recmap = new Dictionary<string, ObjectId>();
        var results = new List<(string h, int k)>();
        using var pm = data.Count > 1 ? new Autodesk.AutoCAD.Runtime.ProgressMeter() : null;
        pm?.Start(Lang.S("cad.progressMeter"));
        pm?.SetLimit(data.Count);
        foreach (var b in data)
        {
            i++;
            pm?.MeterProgress();
            var st = b.Line("STATUS");
            var name = b.Get("NAME");
            if (data.Count > 1 && progress != null)
            {
                progress(name != "" ? Lang.S("cad.writing.named", i, data.Count, name) : Lang.S("cad.writing", i, data.Count));
                // pętla jest synchroniczna (API AutoCAD) — bez tego panel nie przemalowałby się przed końcem
                System.Windows.Forms.Application.DoEvents();
            }
            bool src = b.Get("SRC") == "1";
            var hash = b.Get("HASH");
            var id = b.Id;
            try
            {
                if (st == null || st[1] != "ok")
                {
                    if (st != null && st[1] != "cancel") { bad++; ed.WriteMessage($"\n  {(name != "" ? name : id)}: {(st.Length > 2 ? st[2] : Lang.S("cad.error"))}"); }
                }
                else if (id.StartsWith('n'))          // nowe połączenie z okna -> nowy DATALINK (tabela dopiero po "Wstaw")
                {
                    using var tr = db.TransactionManager.StartTransaction();
                    newmap[id] = MakeLink(tr, db, UniqName(tr, db, name), Conn(b));
                    tr.Commit();
                    ok++;
                }
                else if (id.StartsWith('d'))          // łącze bez tabeli
                {
                    if (!tables.TryGetValue(id, out var dl)) continue;
                    using var tr = db.TransactionManager.StartTransaction();
                    if (src) ((DataLink)tr.GetObject(dl, OpenMode.ForWrite)).ConnectionString = Conn(b);
                    RenameLink(tr, db, dl, name);
                    tr.Commit();
                    ok++;
                }
                else if (tables.TryGetValue(id, out var en))
                {
                    ObjectId dl;
                    using (var tr = db.TransactionManager.StartTransaction()) { dl = TableLink(tr, db, en); tr.Commit(); }
                    if (!dl.IsNull && src)
                    {
                        string lname;
                        using (var tr = db.TransactionManager.StartTransaction()) { lname = name != "" ? name : LinkName(tr, db, dl) ?? ""; tr.Commit(); }
                        var tb = Recreate(ed, db, en, lname, Conn(b));
                        if (tb.IsNull) { bad++; continue; }
                        using var tr2 = db.TransactionManager.StartTransaction();
                        SetHash(tr2, db, tb, hash);
                        results.Add((tb.Handle.ToString(), -1));
                        tr2.Commit();
                        rec++; ok++; recmap[id] = tb;
                    }
                    else
                    {
                        using var tr = db.TransactionManager.StartTransaction();
                        var tb = (Table)tr.GetObject(en, OpenMode.ForWrite);
                        if (!dl.IsNull) RenameLink(tr, db, dl, name);
                        int k = Apply(tb, b, s => ed.WriteMessage("\n" + s));
                        if (dl.IsNull) SetXLink(tr, db, tb, b);   // stare tabele bez DATALINK: wartości + XDATA
                        SetHash(tr, db, en, hash);
                        results.Add((tb.Handle.ToString(), k));
                        tr.Commit();
                        n += k; ok++;
                    }
                }
            }
            catch (Exception ex) { bad++; Log($"blad {id}: {ex}"); ed.WriteMessage($"\n  {(name != "" ? name : id)}: {ex.Message}"); }
        }
        pm?.Stop();

        // wynik dla okna (po ponownym otwarciu: "✓ zaktualizowano · N") — zawsze świeży plik
        var resFn = Tmp("tableup_result.txt");
        try { File.Delete(resFn); } catch { }
        if (results.Count > 0) File.WriteAllLines(resFn, results.Select(r => $"{r.h}\t{r.k}"), new UTF8Encoding(false));

        // usuwanie
        int dels = 0, rems = 0;
        if (action != null)
        {
            using var tr = db.TransactionManager.StartTransaction();
            foreach (var d in action.All("DELETE"))
                if (d.Length > 1 && tables.TryGetValue(d[1], out var e) && !e.IsErased) { DeleteLink(tr, db, e); dels++; }
            foreach (var d in action.All("REMOVE"))
            {
                if (d.Length < 3 || !tables.TryGetValue(d[1], out var e) || e.IsErased) continue;
                switch (d[2])
                {
                    case "table":
                        var dl = TableLink(tr, db, e);
                        if (!dl.IsNull) DeleteLink(tr, db, dl);
                        tr.GetObject(e, OpenMode.ForWrite).Erase();
                        break;
                    case "unlink": Unlink(tr, db, e); break;
                    case "link": DeleteLink(tr, db, e); break;
                }
                rems++;
            }
            tr.Commit();
        }
        if (ok + bad > 0)
            ed.WriteMessage("\n" + Lang.S("cad.saved", ok, n) +
                            (rec > 0 ? ", " + Lang.S("cad.saved.recreated", rec) : "") +
                            (bad > 0 ? ", " + Lang.S("cad.saved.errors", bad) : ""));
        if (dels > 0) ed.WriteMessage("\n" + Lang.S("cad.deletedLinks", dels));
        if (rems > 0) ed.WriteMessage("\n" + Lang.S("cad.removed", rems));

        var act = action?.Line("ACTION");
        string kind = act != null && act.Length > 1 ? act[1] : "none", tid = act != null && act.Length > 2 ? act[2] : "";
        string? reopen = null;
        ObjectId target = ObjectId.Null;
        if (tid != "" && !(recmap.TryGetValue(tid, out target) || newmap.TryGetValue(tid, out target) || tables.TryGetValue(tid, out target)))
            target = ObjectId.Null;
        if (!target.IsNull && !target.IsErased) reopen = target.Handle.ToString();

        // wstawienie tabeli dla łącza bez tabeli albo nowego
        if (kind == "insert" && !target.IsNull && !target.IsErased)
        {
            string lname;
            using (var tr = db.TransactionManager.StartTransaction()) { lname = LinkName(tr, db, target) ?? ""; tr.Commit(); }
            var pr = ed.GetPoint("\n" + Lang.S("cad.insertPoint", lname));
            if (pr.Status == PromptStatus.OK)
            {
                var wcs = pr.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                var tb = InsertTable(ed, db, lname, wcs);
                if (!tb.IsNull) { reopen = tb.Handle.ToString(); ed.WriteMessage("\n" + Lang.S("cad.inserted")); }
                else ed.WriteMessage("\n" + Lang.S("cad.insertFailed"));
            }
        }
        return new Outcome(kind, tid, reopen);
    }
}
