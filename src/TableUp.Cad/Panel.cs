using System.IO;
using System.Windows;
using System.Windows.Threading;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using AcDoc = Autodesk.AutoCAD.ApplicationServices.Document;

namespace TableUp.Cad;

/// <summary>
/// Panel boczny AutoCAD (PaletteSet — jak "Właściwości" czy "Warstwy"): lista tabel rysunku, stan względem Excela,
/// ⟳ / ⌖ / "Aktualizuj wszystko" bez zamykania. Duże okno (podgląd, zakres) otwiera się z panelu na żądanie.
/// Zawartość panelu (TablesView) jest wspólna z panelem AutoCAD LT (TableUp.exe --panel); tu tylko dostęp do rysunku.
/// Panel jest niemodalny: kliknięcia przychodzą w kontekście aplikacji, więc każdy zapis do rysunku idzie przez
/// ExecuteInCommandContextAsync (kontekst komendy + blokada dokumentu), a Excel czytamy wcześniej w tle.
/// </summary>
public static class Panel
{
    static Autodesk.AutoCAD.Windows.PaletteSet? _ps;
    static TablesView? _view;
    static readonly Guid PaletteId = new("2B66F141-3991-4D95-82D7-32C3D2E0F552");   // stały: AutoCAD pamięta położenie panelu

    public static bool Visible => _ps?.Visible == true;

    /// <summary>Po zapisie z komendy (TABLEUPALL, edytor…) — lista i stan od nowa, jeśli panel już był otwarty.
    /// reread: pliki Excel czytane od nowa (TABLEUPCHECK).</summary>
    public static void Recheck(bool reread = false) => _view?.Reload(reread);

    /// <summary>Pisanie w polu szukania: bez KeepFocus klawisze trafiają do linii poleceń AutoCAD.</summary>
    public static void KeepFocus(bool on) { if (_ps != null) _ps.KeepFocus = on; }

    /// <summary>Tabele zaznaczone teraz w panelu — do komend z wstążki (TABLEUPOPEN, TABLEUPSEL), gdy w rysunku
    /// nic nie jest zaznaczone (przycisk na wstążce najpierw czyści PICKFIRST przez Esc Esc). Tylko gdy panel widoczny.</summary>
    public static IReadOnlyCollection<string> SelectedHandles() => Visible ? _view?.SelectedHandles ?? Array.Empty<string>() : Array.Empty<string>();

    /// <summary>Stan rysunku w tle (wskaźnik na wstążce), także gdy panel jest zamknięty: lista przy otwarciu / zmianie rysunku,
    /// porównanie z Excelem po zapisie pliku xlsx. Woła to loader przy starcie AutoCAD.</summary>
    public static void Monitor()
    {
        EnsureView();
        _view!.Schedule(0);
        CheckUpdateOnStart();
    }

    /// <summary>1.5: nowa wersja w folderze instalacji (serwer) — raz dziennie przy starcie AutoCAD, w tle; jest — okienko "Aktualizuj…".
    /// LT robi to samo w TableUp.exe --notify (tup:notify).</summary>
    static void CheckUpdateOnStart()
    {
        try
        {
            if (!Notify.UpdateDue()) return;
            Settings.UpdateChecked = Settings.Today;
            var disp = _view!.Dispatcher;
            Task.Run(() => Notify.NewerVersion()).ContinueWith(t =>
            {
                var label = t.Result;
                Dwg.Log("nowa wersja na serwerze: " + (label ?? "brak"));
                if (label == null) return;
                disp.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        new NotifyWindow("TableUp — nowa wersja", Notify.UpdateText(label), AcApp.MainWindow.Handle, _view!.Dark,
                                         Toast.Kind.Ok, Notify.RunInstaller, "Aktualizuj…").Show();
                    }
                    catch (Exception ex) { Dwg.Log("nowa wersja: " + ex.Message); }
                }));
            });
        }
        catch (Exception ex) { Dwg.Log("nowa wersja: " + ex.Message); }
    }

    /// <summary>Tabela, którą trzeba się zająć: najpierw problem (brak pliku / arkusza), potem zmieniona w Excelu.
    /// known = false — stan jeszcze nie sprawdzony.</summary>
    public static string? Attention(out bool known)
    {
        known = _view?.Checked == true;
        return _view?.Attention();
    }

    static void EnsureView()
    {
        if (_view != null) return;
        _view = new TablesView(new CadPanelHost());
        var dm = AcApp.DocumentManager;
        dm.DocumentActivated += (_, e) => { _view.Schedule(0); if (Visible) ReportSelection(e.Document); };
        dm.DocumentToBeDestroyed += (_, _) => _view.Schedule(200);
        dm.DocumentCreated += (_, e) => { Hook(e.Document); _notifyPending.Add(e.Document.Name); };
        foreach (AcDoc d in dm) { Hook(d); _notifyPending.Add(d.Name); }
        _view.CheckDone += NotifyIfNeeded;
        AcApp.SystemVariableChanged += (_, e) => { if (e.Name.Equals("COLORTHEME", StringComparison.OrdinalIgnoreCase)) _view.ApplyTheme(); };
        AcApp.Idle += (_, _) => HideWithoutDrawing();
        GuardDispatcher();
    }

    // 1.5: powiadomienie po otwarciu rysunku — raz na rysunek, po pierwszym porównaniu z Excelem (to samo, co liczy wskaźnik
    // na wstążce), tylko przy zamkniętym panelu i włączonym ustawieniu (⚙ "powiadamiaj…"). Jak w LT (TableUp.exe --notify).
    static readonly HashSet<string> _notifyPending = new(StringComparer.OrdinalIgnoreCase);

    static void NotifyIfNeeded()
    {
        try
        {
            var d = AcApp.DocumentManager.MdiActiveDocument;
            if (d == null || !_notifyPending.Remove(d.Name)) return;
            Settings.Reload();
            if (!Settings.Notify || Visible || _view == null) return;
            var r = _view.Summary();
            if (!r.Any) return;
            var w = new NotifyWindow("TableUp — " + System.IO.Path.GetFileName(d.Name), Notify.Text(r), AcApp.MainWindow.Handle,
                                     _view.Dark, r.Problems > 0 && r.Stale == 0 ? Toast.Kind.Warn : Toast.Kind.Info, Show);
            w.Show();
            Dwg.Log($"powiadomienie: {d.Name}: zmienione {r.Stale}, problemy {r.Problems}");
        }
        catch (Exception ex) { Dwg.Log("powiadomienie: " + ex.Message); }
    }

    static bool _hiddenNoDoc;

    /// <summary>Jak panele AutoCAD: na karcie "Start" (i bez żadnego rysunku) panel schowany, z rysunkiem — wraca.
    /// Na karcie Start MdiActiveDocument = null. Zamknięty przez użytkownika — zostaje zamknięty.</summary>
    static void HideWithoutDrawing()
    {
        if (_ps == null) return;
        bool doc = AcApp.DocumentManager.MdiActiveDocument != null;
        try
        {
            if (!doc && _ps.Visible) { _hiddenNoDoc = true; _ps.Visible = false; }
            else if (doc && _hiddenNoDoc) { _hiddenNoDoc = false; _ps.Visible = true; }
        }
        catch { }
    }

    public static void Show()
    {
        EnsureView();
        if (_ps == null)
        {
            _ps = new Autodesk.AutoCAD.Windows.PaletteSet("TABLEUP", "TABLEUPPANEL", PaletteId)
            {
                Style = Autodesk.AutoCAD.Windows.PaletteSetStyles.ShowCloseButton | Autodesk.AutoCAD.Windows.PaletteSetStyles.ShowAutoHideButton |
                        Autodesk.AutoCAD.Windows.PaletteSetStyles.ShowPropertiesMenu | Autodesk.AutoCAD.Windows.PaletteSetStyles.UsePaletteNameAsTitleForSingle |
                        Autodesk.AutoCAD.Windows.PaletteSetStyles.Snappable,
                MinimumSize = new System.Drawing.Size(250, 260),
                DockEnabled = Autodesk.AutoCAD.Windows.DockSides.Left | Autodesk.AutoCAD.Windows.DockSides.Right,
            };
            try
            {
                var ico = Application.GetResourceStream(new Uri("pack://application:,,,/TableUp.Cad;component/Assets/app.ico"))?.Stream;
                if (ico != null) { var i = new System.Drawing.Icon(ico); _ps.LightThemedIcon = i; _ps.DarkThemedIcon = i; }
            }
            catch { }
            _ps.AddVisual("Tabele Excel", _view, true);
            _ps.StateChanged += (_, e) =>
            {
                if (e.NewState != Autodesk.AutoCAD.Windows.StateEventIndex.Show) return;
                _view!.Schedule(0);
                var d = AcApp.DocumentManager.MdiActiveDocument;
                if (d != null) ReportSelection(d);
            };
        }
        // przywracanie panelu przy starcie AutoCAD (karta Start, bez rysunku): pokaże się z pierwszym rysunkiem
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc == null) { _hiddenNoDoc = true; _ps.Visible = false; }
        else { _hiddenNoDoc = false; _ps.Visible = true; ReportSelection(doc); }
        _view!.Schedule(0);
    }

    /// <summary>Zaznaczenie w rysunku (PICKFIRST) -> panel podświetla te tabele ("Aktualizuj zaznaczone").
    /// Tylko tabele; tylko gdy panel widoczny (jak w LT: reaktor działa tylko przy otwartym panelu).</summary>
    static void ReportSelection(AcDoc d)
    {
        if (_view == null) return;
        try
        {
            var sel = d.Editor.SelectImplied();
            var handles = new List<string>();
            if (sel.Status == PromptStatus.OK)
            {
                using var tr = d.Database.TransactionManager.StartOpenCloseTransaction();
                foreach (var id in sel.Value.GetObjectIds())
                    if (!id.IsErased && tr.GetObject(id, OpenMode.ForRead) is Table t) handles.Add(t.Handle.ToString());
                tr.Commit();
            }
            _view.SetCadSelection(handles);
        }
        catch { }
    }

    /// <summary>Po komendach, które mogły zmienić tabele (kopiowanie, usuwanie, cofanie…) — odśwież listę, gdy panel widać.
    /// Przy zamkniętym panelu nie (czytanie wszystkich tabel po każdej komendzie spowalniałoby duże rysunki).</summary>
    static void Hook(AcDoc d)
    {
        d.CommandEnded += (_, e) => { if (Visible && !e.GlobalCommandName.StartsWith("TABLEUP", StringComparison.OrdinalIgnoreCase)) _view?.Schedule(400); };
        d.CommandCancelled += (_, _) => { if (Visible) _view?.Schedule(400); };
        // zmiana zaznaczenia w rysunku (PICKFIRST): nie ma ImpliedSelectionChanged w API, więc SelectionAdded/Removed
        d.Editor.SelectionAdded += (_, _) => { if (Visible && AcApp.DocumentManager.MdiActiveDocument == d) ReportSelection(d); };
        d.Editor.SelectionRemoved += (_, _) => { if (Visible && AcApp.DocumentManager.MdiActiveDocument == d) ReportSelection(d); };
    }

    /// <summary>Panel żyje cały czas w wątku AutoCAD: nieobsłużony wyjątek z naszego kodu zamknąłby AutoCAD.
    /// Przechwytujemy tylko nasze (stos z TableUp.*); cudze zostawiamy AutoCAD-owi.</summary>
    static void GuardDispatcher()
    {
        Dispatcher.CurrentDispatcher.UnhandledException += (_, e) =>
        {
            var st = e.Exception.ToString();
            if (!st.Contains("TableUp.", StringComparison.Ordinal)) return;
            try { File.AppendAllText(Dwg.Tmp("tableup_error.txt"), DateTime.Now + " panel\n" + e.Exception + "\n\n"); } catch { }
            e.Handled = true;
            _view?.SetStatus("Błąd: " + e.Exception.Message + " (szczegóły: %TEMP%\\tableup_error.txt)", true);
        };
    }
}

/// <summary>Dostęp panelu do rysunku przez .NET API AutoCAD.</summary>
sealed class CadPanelHost : IPanelHost
{
    Dictionary<string, ObjectId> _map = new();

    public bool Dark
    {
        get
        {
            try { return Convert.ToInt32(AcApp.GetSystemVariable("COLORTHEME")) == 0; } catch { return true; }
        }
    }

    static string DwgDir() => ((AcApp.GetSystemVariable("DWGPREFIX") as string) ?? "").TrimEnd('\\');

    public PanelList? LoadList()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc == null) { _map = new(); return null; }
        string lf = Dwg.Tmp("tableup_panel_list.txt"), cf = Dwg.Tmp("tableup_panel_cells.txt");
        _map = Dwg.WriteList(doc.Database, lf, true, cf, allCells: true);   // treść także tabel z odciskiem: bez niej fałszywe "Excel zmieniony"
        var items = LinkItem.ReadList(lf);
        LinkItem.ReadCells(cf, items);
        return new PanelList { Items = items, DwgDir = DwgDir(), Key = doc.Database };
    }

    public void RequestFresh() { }

    /// <summary>Czy można teraz pisać do rysunku: jest aktywny rysunek i AutoCAD nie jest w trakcie innej komendy.</summary>
    public string? NotReady()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return "Brak otwartego rysunku.";
        if (!doc.Editor.IsQuiescent) return "Zakończ najpierw bieżące polecenie AutoCAD (Esc).";
        return null;
    }

    public object WriteToken() => AcApp.DocumentManager.MdiActiveDocument!;

    public async Task<Dictionary<string, int>> Write(object token, string outFn, Action<string> progress)
    {
        var doc = (AcDoc)token;
        // w międzyczasie przełączono rysunek — nie piszemy do innego niż ten, z którego była lista
        if (AcApp.DocumentManager.MdiActiveDocument != doc) throw new PanelException("Zmieniono rysunek — nic nie zapisano.");
        var map = _map;
        await AcApp.DocumentManager.ExecuteInCommandContextAsync(_ =>
        {
            Dwg.ApplyAll(doc.Editor, doc.Database, outFn, map, progress);
            return Task.CompletedTask;
        }, null);
        return PanelTheme.ReadResults(Dwg.Tmp("tableup_result.txt"));
    }

    /// <summary>Klik w panelu -> te tabele zaznaczone w rysunku (pusto = odznacz); Ctrl+klik dodaje/usuwa — to już robi panel.</summary>
    public Task Select(IReadOnlyCollection<string> handles)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return Task.CompletedTask;
        var ids = handles.Select(h => _map.TryGetValue(h, out var id) ? id : ObjectId.Null)
                          .Where(id => !id.IsNull && !id.IsErased).ToArray();
        try { doc.Editor.SetImpliedSelection(ids); } catch { }
        return Task.CompletedTask;
    }

    public async Task Zoom(LinkItem it)
    {
        if (!_map.TryGetValue(it.Id, out var id) || id.IsErased) return;
        var doc = AcApp.DocumentManager.MdiActiveDocument!;
        await AcApp.DocumentManager.ExecuteInCommandContextAsync(_ =>
        {
            // bez "Wybierz obiekty: znaleziono: 1" w linii poleceń
            var echo = AcApp.GetSystemVariable("CMDECHO");
            AcApp.SetSystemVariable("CMDECHO", 0);
            try { doc.Editor.Command("_.ZOOM", "_O", id, ""); }
            finally { AcApp.SetSystemVariable("CMDECHO", echo); }
            doc.Editor.SetImpliedSelection(new[] { id });
            return Task.CompletedTask;
        }, null);
    }

    public async Task<int> DeleteOrphans(IReadOnlyList<LinkItem> items)
    {
        var ids = items.Select(it => _map.TryGetValue(it.Id, out var id) ? id : ObjectId.Null).Where(id => !id.IsNull && !id.IsErased).ToList();
        if (ids.Count == 0) return 0;
        var doc = AcApp.DocumentManager.MdiActiveDocument!;
        int skipped = 0;
        await AcApp.DocumentManager.ExecuteInCommandContextAsync(_ =>
        {
            foreach (var id in ids) if (!Dwg.DeleteOrphanLink(doc.Database, id)) skipped++;
            return Task.CompletedTask;
        }, null);
        return skipped;
    }

    public async Task Edit(LinkItem? it)
    {
        await AcApp.DocumentManager.ExecuteInCommandContextAsync(_ =>
        {
            Commands.Editor(it?.Handle, collapsed: it != null);
            return Task.CompletedTask;
        }, null);
    }

    public async Task NewLink()
    {
        await AcApp.DocumentManager.ExecuteInCommandContextAsync(_ =>
        {
            Commands.NewLink();
            return Task.CompletedTask;
        }, null);
    }

    public void KeepFocus(bool on) => Panel.KeepFocus(on);

    static System.Reflection.MethodInfo? _ribbonStatus;

    /// <summary>Liczniki na karcie wstążki (grupa "Stan"). Wstążka jest w TableUp.Cad.Loader (domyślny kontekst ładowania) —
    /// wołamy po nazwie, bez zależności od tego projektu.</summary>
    public void Report(int tables, int stale, int bad)
    {
        try
        {
            _ribbonStatus ??= Type.GetType("TableUp.Loader.Ribbon, TableUp.Cad.Loader")?.GetMethod("SetStatus");
            _ribbonStatus?.Invoke(null, new object[] { tables, stale, bad });
        }
        catch { }
    }

    public void FocusDrawing()
    {
        try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch { }
    }

    public void Log(string s) => Dwg.Log(s);
}
