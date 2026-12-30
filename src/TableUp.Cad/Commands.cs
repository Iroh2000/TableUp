using System.IO;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace TableUp.Cad;

/// <summary>Komendy wywoływane przez TableUp.Cad.Loader (przez refleksję — inny AssemblyLoadContext).</summary>
public static class Commands
{
    public const string Version = "2.0-dev";

    static string DwgDir() => ((AcApp.GetSystemVariable("DWGPREFIX") as string) ?? "").TrimEnd('\\');

    static int CadThemeValue() { try { return Convert.ToInt32(AcApp.GetSystemVariable("COLORTHEME")); } catch { return -1; } }

    /// <summary>
    /// Okno działa w wątku AutoCAD: nieobsłużony wyjątek w przycisku okna trafiłby do AutoCAD i mógł go zamknąć.
    /// Na czas okna — jak DispatcherUnhandledException w TableUp.exe: komunikat + %TEMP%\tableup_error.txt.
    /// </summary>
    static void ShowGuarded(System.Windows.Window w)
    {
        void Handler(object? s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            try { File.AppendAllText(Dwg.Tmp("tableup_error.txt"), DateTime.Now + "\n" + e.Exception + "\n\n"); } catch { }
            System.Windows.MessageBox.Show(w, "Wystąpił błąd:\n" + e.Exception.Message + "\n\nSzczegóły: %TEMP%\\tableup_error.txt", "TableUp",
                                           System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            e.Handled = true;
        }
        w.Dispatcher.UnhandledException += Handler;
        try { AcApp.ShowModalWindow(AcApp.MainWindow.Handle, w, false); }
        finally { w.Dispatcher.UnhandledException -= Handler; }
    }

    /// <summary>TU / TABLEUP: zaznaczona jedna tabela -> duże okno od razu na niej; kilka zaznaczonych -> aktualizacja tylko ich
    /// (bez okna, jak w LT); bez zaznaczenia -> panel boczny.</summary>
    public static void Main()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var ed = doc.Editor;
        var sel = ed.SelectImplied();
        var handles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (sel.Status == PromptStatus.OK)
        {
            using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
            foreach (var id in sel.Value.GetObjectIds())
                if (tr.GetObject(id, OpenMode.ForRead) is Table t) handles.Add(t.Handle.ToString());
            tr.Commit();
        }
        ed.SetImpliedSelection(Array.Empty<ObjectId>());
        if (handles.Count == 1) Editor(handles.First(), collapsed: true);
        else if (handles.Count > 1) UpdateTables(handles);
        else Panel.Show();
    }

    /// <summary>TABLEUPPANEL: panel boczny (tę komendę AutoCAD wywołuje też, przywracając panel przy starcie).</summary>
    public static void ShowPanel() => Panel.Show();

    /// <summary>TABLEUPEDIT ("Edytuj wybraną"): zaznaczona tabela (pierwsza, jeśli kilka) -> duże okno od razu na niej,
    /// jak w LT (tup:seltables + car); bez zaznaczenia -> duże okno z listą wszystkich tabel.</summary>
    public static void Edit()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        string? selh = null;
        if (doc != null)
        {
            var ed = doc.Editor;
            var sel = ed.SelectImplied();
            if (sel.Status == PromptStatus.OK)
            {
                using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
                foreach (var id in sel.Value.GetObjectIds())
                    if (tr.GetObject(id, OpenMode.ForRead) is Table t) { selh = t.Handle.ToString(); break; }
                tr.Commit();
            }
            ed.SetImpliedSelection(Array.Empty<ObjectId>());
        }
        Editor(selh, collapsed: selh != null);
    }

    /// <summary>TABLEUPLIST ("Edytor tabel"): duże okno z listą wszystkich tabel — zawsze, niezależnie od zaznaczenia.</summary>
    public static void EditList()
    {
        AcApp.DocumentManager.MdiActiveDocument?.Editor.SetImpliedSelection(Array.Empty<ObjectId>());
        Editor(null, collapsed: false);
    }

    /// <summary>Duże okno (podgląd Excela, zakres, nowe połączenie). selh — tabela / łącze na start, collapsed — lista schowana.
    /// "Zapisz" i "Wstaw" zamykają okno na chwilę: zmiany idą do rysunku i okno otwiera się ponownie.
    /// Wywoływać w kontekście komendy (komenda albo ExecuteInCommandContextAsync z panelu).</summary>
    public static void Editor(string? selh, bool collapsed, string start = "")
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var ed = doc.Editor;
        var db = doc.Database;
        Dwg.Log($"--- TU (wtyczka {Version}) {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        // komenda Modal i tak blokuje dokument; jawna blokada — zabezpieczenie (wywołanie z panelu)
        using var lk = doc.LockDocument();
        bool restore = false;

        string listFn = Dwg.Tmp("tableup_list.txt"), outFn = Dwg.Tmp("tableup_out.txt"), cellsFn = Dwg.Tmp("tableup_cells.txt");
        for (bool again = true; again;)
        {
            again = false;
            var tables = Dwg.WriteList(db, listFn, true, cellsFn, allCells: true);
            try { File.Delete(outFn); } catch { }
            var args = new Args
            {
                List = listFn, Out = outFn, Cells = cellsFn, DwgDir = DwgDir(),
                SelectHandle = selh ?? "", Collapsed = collapsed, Restore = restore,
                StartAction = restore ? "" : start,   // tylko przy pierwszym otwarciu, nie po "Zapisz"
                CadTheme = CadThemeValue(), DwgName = Path.GetFileName(doc.Name),   // 1.5: motyw "jak w AutoCAD"
            };
            var w = new MainWindow(args);
            ShowGuarded(w);
            if (!File.Exists(outFn)) { ed.WriteMessage("\nBrak odpowiedzi z okna TableUp."); break; }

            var res = Dwg.ApplyAll(ed, db, outFn, tables);
            if (res.Action is "apply" or "insert")
            {
                again = true; selh = res.ReopenHandle; restore = true;
            }
            else if (res.Action == "zoom" && tables.TryGetValue(res.Target, out var en) && !en.IsErased)
            {
                ed.Command("_.ZOOM", "_O", en, "");
                ed.SetImpliedSelection(new[] { en });
                // Enter = wróć do okna na tej tabeli, Esc = koniec
                var pr = ed.GetString(new PromptStringOptions("\nTabela pokazana. <Enter> = wróć do okna TableUp, Esc = koniec: ") { AllowSpaces = true });
                ed.SetImpliedSelection(Array.Empty<ObjectId>());
                if (pr.Status == PromptStatus.OK) { again = true; selh = en.Handle.ToString(); restore = true; }
            }
        }
        Panel.Recheck();
    }

    /// <summary>TABLEUPNEW: duże okno od razu z nowym połączeniem (wybór pliku Excel).</summary>
    public static void NewLink() => Editor(null, collapsed: false, start: "new");

    /// <summary>TABLEUPRELINK: duże okno od razu z "Zmień lokalizację pliku…" (plik Excel przeniesiony / zmieniona nazwa).</summary>
    public static void Relocate() => Editor(null, collapsed: false, start: "relocate");

    /// <summary>TABLEUPALL: wszystkie tabele danymi z Excela, bez okna (format tabel zostaje).</summary>
    public static void UpdateAll() => UpdateTables(null);

    /// <summary>TABLEUPSEL: tylko zaznaczone tabele — w rysunku, a jeśli tam pusto (np. przycisk na wstążce
    /// czyści PICKFIRST przez Esc Esc) to zaznaczone w panelu; inaczej wskazane teraz.</summary>
    public static void UpdateSelected()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var handles = PickTables(doc.Editor, "", single: false, allowInteractive: false);
        if (handles.Count == 0) handles = new HashSet<string>(Panel.SelectedHandles(), StringComparer.OrdinalIgnoreCase);
        if (handles.Count == 0) handles = PickTables(doc.Editor, "\nWybierz tabele do aktualizacji: ", single: false);
        if (handles.Count > 0) UpdateTables(handles);
    }

    /// <summary>Tabele z zaznaczenia (PICKFIRST) albo (allowInteractive) wskazane po komendzie -> uchwyty.</summary>
    static HashSet<string> PickTables(Editor ed, string prompt, bool single, bool allowInteractive = true)
    {
        var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "ACAD_TABLE") });
        var res = ed.SelectImplied();
        if (res.Status != PromptStatus.OK && allowInteractive)
            res = ed.GetSelection(new PromptSelectionOptions { MessageForAdding = prompt, SingleOnly = single }, filter);
        var hs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (res.Status != PromptStatus.OK) return hs;
        using (var tr = ed.Document.Database.TransactionManager.StartOpenCloseTransaction())
        {
            foreach (var id in res.Value.GetObjectIds())
                if (tr.GetObject(id, OpenMode.ForRead) is Table t) hs.Add(t.Handle.ToString());
            tr.Commit();
        }
        ed.SetImpliedSelection(Array.Empty<ObjectId>());
        return hs;
    }

    /// <summary>Aktualizacja bez okna: wszystkie tabele (only = null) albo tylko o tych uchwytach.</summary>
    static void UpdateTables(HashSet<string>? only)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var ed = doc.Editor;
        var db = doc.Database;
        using var lk = doc.LockDocument();
        string listFn = Dwg.Tmp("tableup_list.txt"), outFn = Dwg.Tmp("tableup_out.txt");
        var tables = Dwg.WriteList(db, listFn, false, null);
        var items = LinkItem.ReadList(listFn).Where(i => only == null || only.Contains(i.Handle)).ToList();
        if (items.Count == 0)
        {
            ed.WriteMessage(only == null ? "\nBrak tabel połączonych z Excelem." : "\nZaznaczone tabele nie są połączone z Excelem.");
            return;
        }
        ed.WriteMessage($"\nOdświeżanie {items.Count} tabel...");
        var dir = DwgDir();
        var sb = new StringBuilder();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using (var books = new Books())
            foreach (var it in items) it.Export(sb, books, dir);
        long exportMs = sw.ElapsedMilliseconds;
        Exporter.Save(outFn, sb);
        sw.Restart();
        Dwg.ApplyAll(ed, db, outFn, tables);
        long applyMs = sw.ElapsedMilliseconds;
        // tymczasowe: szukamy, która faza jest wolna na .NET Framework 4.8 (zgłoszone jako dużo wolniejsze niż na .NET 8)
        ed.WriteMessage($"\nTUPBENCH Excel: {exportMs} ms, Zapis: {applyMs} ms, razem: {exportMs + applyMs} ms ({items.Count} tabel)");
        Panel.Recheck();
    }

    /// <summary>Start wtyczki: stan tabel w tle (wskaźnik na wstążce), bez otwierania panelu.</summary>
    public static void Monitor() => Panel.Monitor();

    /// <summary>TABLEUPSTATUS (wskaźnik na wstążce): duże okno od razu na pierwszej tabeli z problemem / zmienionej w Excelu
    /// (lista widoczna — kolorowe plakietki pokazują resztę). Stan jeszcze nieznany -> sprawdzenie w panelu.</summary>
    public static void Status()
    {
        var h = Panel.Attention(out bool known);
        if (!known) { Check(); return; }
        Editor(h, collapsed: false);
    }

    /// <summary>TABLEUPCHECK: panel + ponowne sprawdzenie wszystkich tabel z Excelem (pliki czytane od nowa).</summary>
    public static void Check()
    {
        Panel.Show();
        Panel.Recheck(reread: true);
    }

    /// <summary>Tymczasowe: TABLEUPBENCH — porównanie szybkości natywnego DataLinkManager.Update
    /// (ten sam silnik co DATALINKUPDATE) z TABLEUPALL na tych samych łączach. Wynik też w %TEMP%\tableup_bench.txt.</summary>
    public static void Bench()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var ed = doc.Editor;
        var db = doc.Database;
        using var lk = doc.LockDocument();

        var ids = new ObjectIdCollection();
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
            if (nod.Contains("ACAD_DATALINK"))
            {
                var d = (DBDictionary)tr.GetObject(nod.GetAt("ACAD_DATALINK"), OpenMode.ForRead);
                foreach (DBDictionaryEntry e in d) ids.Add(e.Value);
            }
            tr.Commit();
        }
        ed.WriteMessage($"\nTUPBENCH: znaleziono {ids.Count} łączy DATALINK.");

        var sw1 = System.Diagnostics.Stopwatch.StartNew();
        db.DataLinkManager.Update(ids, UpdateDirection.SourceToData, UpdateOption.None);
        sw1.Stop();
        ed.WriteMessage($"\nTUPBENCH natywny DataLinkManager.Update: {sw1.ElapsedMilliseconds} ms");

        var sw2 = System.Diagnostics.Stopwatch.StartNew();
        UpdateTables(null);
        sw2.Stop();
        ed.WriteMessage($"\nTUPBENCH TableUp UpdateAll: {sw2.ElapsedMilliseconds} ms");

        try
        {
            File.WriteAllText(Dwg.Tmp("tableup_bench.txt"),
                $"links={ids.Count}\nnative_ms={sw1.ElapsedMilliseconds}\ntableup_ms={sw2.ElapsedMilliseconds}\n");
        }
        catch { }
    }

    /// <summary>TABLEUPOPEN: plik Excel wskazanej tabeli — tej z rysunku, a jeśli tam nic nie jest zaznaczone
    /// (np. przycisk na wstążce czyści PICKFIRST przez Esc Esc) to zaznaczonej w panelu; inaczej wskazanej teraz.</summary>
    public static void OpenExcel()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var ed = doc.Editor;
        var h = PickTables(ed, "", single: true, allowInteractive: false).FirstOrDefault()
                ?? Panel.SelectedHandles().FirstOrDefault()
                ?? PickTables(ed, "\nWybierz tabelę, której plik Excel otworzyć: ", single: true).FirstOrDefault();
        if (h == null) return;
        var listFn = Dwg.Tmp("tableup_list.txt");
        Dwg.WriteList(doc.Database, listFn, false, null);
        var it = LinkItem.ReadList(listFn).FirstOrDefault(i => string.Equals(i.Handle, h, StringComparison.OrdinalIgnoreCase));
        if (it == null) { ed.WriteMessage("\nTa tabela nie jest połączona z Excelem."); return; }
        var path = Args.Resolve(it.File, it.Rel, DwgDir());
        if (path == "") { ed.WriteMessage($"\nNie znaleziono pliku: {(it.File != "" ? it.File : it.Rel)}. Użyj „Zmień lokalizację pliku…”."); return; }
        var err = ExcelOpen.Open(path, it.Sheet, it.Range);
        if (err != "") ed.WriteMessage("\n" + err);
    }
}
