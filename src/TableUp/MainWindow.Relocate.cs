using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace TableUp;

// Zmiana lokalizacji / nazwy pliku Excel — dla wszystkich tabel z tego pliku naraz.
public partial class MainWindow
{
    /// <summary>brakujący plik (SourceKey) -> znaleziony zamiennik z tymi samymi arkuszami</summary>
    readonly Dictionary<string, string> _found = new();

    /// <summary>Po otwarciu okna: dla plików, których nie ma, szukamy w tle pliku z tymi samymi arkuszami
    /// (zmieniona nazwa, przeniesiony do innego podfolderu).</summary>
    void FindMissingInBackground()
    {
        var groups = _items.Where(i => i.Remove == "" && !i.Delete && !i.IsNew && i.Path == "" && SourceKey(i) != "")
                           .GroupBy(SourceKey)
                           .Select(g => (key: g.Key, raw: RawSource(g.First()),
                                         sheets: (ICollection<string>)g.Select(i => i.Sheet).Where(s => s != "").Distinct().ToList()))
                           .ToList();
        if (groups.Count == 0) return;
        var dwgDir = _args.DwgDir;
        Task.Run(() =>
        {
            foreach (var g in groups)
            {
                string f;
                try { f = Relocate.Find(g.raw, g.sheets, dwgDir); } catch { continue; }
                if (f == "") continue;
                Dispatcher.BeginInvoke(() =>
                {
                    _found[g.key] = f;
                    RebuildList();
                    UpdateFoundBanner();
                });
            }
        });
    }

    void UpdateFoundBanner()
    {
        var it = _current;
        string key = it != null && it.Path == "" ? SourceKey(it) : "";
        if (key == "" || !_found.TryGetValue(key, out var f))
        {
            FoundBanner.Visibility = Visibility.Collapsed;
            return;
        }
        int n = Users(key).Count;
        var rel = Args.RelativeTo(f, _args.DwgDir);
        var where = System.IO.Path.GetDirectoryName(rel != "" && !rel.StartsWith("..") ? rel : f);
        var file = System.IO.Path.GetFileName(f);
        FoundText.Text = (string.IsNullOrEmpty(where) ? Lang.S("main.found.text", file) : Lang.S("main.found.textFolder", file, where)) +
                         (n > 1 ? " " + Lang.N("main.found.usedBy", n) : "");
        FoundBanner.ToolTip = f;
        FoundBtn.Content = n > 1 ? Lang.S("main.found.connectAll") : Lang.S("main.found.connect");
        FoundOneBtn.Visibility = n > 1 ? Visibility.Visible : Visibility.Collapsed;
        FoundBanner.Visibility = Visibility.Visible;
    }

    void UseFound_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        var key = SourceKey(_current);
        if (_found.TryGetValue(key, out var f)) ApplyRelocation(key, f, null);
    }

    /// <summary>Znaleziony plik tylko w bieżącej tabeli; pozostałe tabele starego pliku dalej pokazują "znaleziono plik".</summary>
    void UseFoundOne_Click(object sender, RoutedEventArgs e)
    {
        var it = _current;
        if (it == null || !_found.TryGetValue(SourceKey(it), out var f)) return;
        try
        {
            if (!LinkItem.SheetNames(f).Contains(it.Sheet))
            {
                MessageBox.Show(this, Lang.S("main.move.noSheet", System.IO.Path.GetFileName(f), it.Sheet),
                                Lang.S("main.move.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Lang.S("main.file.readFailed", ex.Message), "TableUp", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        it.Path = f; it.File = f; it.Rel = Args.RelativeTo(f, _args.DwgDir);
        it.Changed = true; it.SrcChanged = true;
        it.Check(_books, _args.DwgDir, growth: false);
        LoadIntoEditor(it.Path, it.Rel, it.Sheet, it.Range);
        RebuildList();
        UpdateCounts();
        UpdateFoundBanner();
        CheckGrowthInBackground();
    }

    /// <summary>Ścieżka pliku połączenia z oryginalną wielkością liter (SourceKey jest małymi literami).</summary>
    string RawSource(LinkItem it)
    {
        try
        {
            if (it.Path != "") return it.Path;
            if (it.Rel != "" && _args.DwgDir != "") return System.IO.Path.GetFullPath(System.IO.Path.Combine(_args.DwgDir, it.Rel));
            return it.File;
        }
        catch { return it.File; }
    }

    /// <summary>Połączenia (tabele i łącza bez tabel), które biorą dane z danego pliku.</summary>
    List<LinkItem> Users(string key) =>
        _items.Where(i => i.Remove == "" && !i.Delete && !(i.IsNew && i.Path == "") && SourceKey(i) == key).ToList();

    /// <summary>Podmienia plik we wszystkich połączeniach starego pliku (oprócz <paramref name="except"/>).
    /// Arkusze i zakresy bez zmian; połączenia, których arkusza nie ma w nowym pliku — zostają.</summary>
    int ApplyRelocation(string oldKey, string newPath, LinkItem? except, bool ask = true)
    {
        HashSet<string> names;
        try { names = LinkItem.SheetNames(newPath); }
        catch (Exception ex)
        {
            MessageBox.Show(this, Lang.S("main.file.readFailed", ex.Message), "TableUp", MessageBoxButton.OK, MessageBoxImage.Warning);
            return 0;
        }
        var users = Users(oldKey).Where(i => i != except).ToList();
        var ok = users.Where(i => names.Contains(i.Sheet)).ToList();
        var bad = users.Where(i => !names.Contains(i.Sheet)).ToList();
        if (bad.Count > 0)
        {
            var missing = string.Join("\n", bad.Select(i => i.Sheet).Distinct().Select(s => "  • " + s));
            if (ok.Count == 0)
            {
                MessageBox.Show(this, Lang.S("main.move.noSheets", System.IO.Path.GetFileName(newPath), missing),
                                Lang.S("main.move.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return 0;
            }
            if (ask && MessageBox.Show(this,
                    Lang.S("main.move.missingSheets", System.IO.Path.GetFileName(newPath), missing) + "\n\n" +
                    Lang.N("main.move.keep", bad.Count) + "\n" + Lang.N("main.move.askRest", ok.Count),
                    Lang.S("main.move.title"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return 0;
        }
        var rel = Args.RelativeTo(newPath, _args.DwgDir);
        foreach (var o in ok)
        {
            o.Path = newPath; o.File = newPath; o.Rel = rel;
            o.Changed = true; o.SrcChanged = true;
            o.Check(_books, _args.DwgDir, growth: false);
        }
        if (bad.Count == 0) _found.Remove(oldKey);
        if (_current != null && ok.Contains(_current))
            LoadIntoEditor(_current.Path, _current.Rel, _current.Sheet, _current.Range);
        RebuildList();
        UpdateCounts();
        UpdateFoundBanner();
        CheckGrowthInBackground();
        return ok.Count;
    }

    // ---------- okno "Zmień lokalizację pliku…" ----------

    void Relocate_Click(object sender, RoutedEventArgs e)
    {
        KeepEdits();
        var dlg = new Window
        {
            Owner = this, Title = Lang.S("main.files.title"), Width = 720, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            Background = Brushes.White, FontFamily = FontFamily, ShowInTaskbar = false
        };
        var root = new StackPanel { Margin = new Thickness(18) };
        var rows = new StackPanel();
        root.Children.Add(new TextBlock
        {
            Text = Lang.S("main.files.intro"),
            TextWrapping = TextWrapping.Wrap, Foreground = B("#555"), FontSize = 12.5, Margin = new Thickness(0, 0, 0, 12)
        });
        root.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 520, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var close = new Button { Content = Lang.S("main.files.close"), Style = (Style)FindResource("BtnWhite"), HorizontalAlignment = HorizontalAlignment.Right,
                                 Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        close.Click += (_, _) => dlg.Close();
        root.Children.Add(close);
        dlg.Content = root;

        void Fill()
        {
            rows.Children.Clear();
            int marked = _items.Count(i => i.Orphan && i.Delete);
            if (marked > 0)
                rows.Children.Add(new TextBlock { Text = Lang.N("main.files.marked", marked),
                                                  Foreground = B("#C0392B"), FontSize = 12, Margin = new Thickness(2, 0, 0, 8) });
            var groups = _items.Where(i => i.Remove == "" && !i.Delete && !(i.IsNew && i.Path == "") && SourceKey(i) != "")
                               .GroupBy(SourceKey).OrderBy(g => g.First().Path != "").ThenBy(g => g.Key).ToList();
            if (groups.Count == 0)
                rows.Children.Add(new TextBlock { Text = Lang.S("main.files.none"), Foreground = B("#888") });
            foreach (var g in groups)
            {
                var first = g.First();
                bool exists = first.Path != "";
                string shown = RawSource(first);
                _found.TryGetValue(g.Key, out var found);

                var card = new Border { BorderBrush = B("#E4E4EA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                                        Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 8),
                                        Background = exists ? Brushes.White : B("#FFF7F7") };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var info = new StackPanel();
                info.Children.Add(new TextBlock { Text = (exists ? "✓  " : "✗  ") + System.IO.Path.GetFileName(shown), FontSize = 13.5, FontWeight = FontWeights.SemiBold,
                                                  Foreground = exists ? B("#1E7A57") : B("#C0392B"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = shown });
                info.Children.Add(new TextBlock { Text = exists ? System.IO.Path.GetDirectoryName(shown) : Lang.S("main.files.notFound", System.IO.Path.GetDirectoryName(shown)),
                                                  FontSize = 11.5, Foreground = B("#8A8A96"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = shown });
                var names = string.Join(", ", g.Select(i => i.Title));
                int nt = g.Count(i => !i.Orphan), no = g.Count(i => i.Orphan);
                var cnt = (nt > 0 ? Lang.N("main.tables", nt) : "") + (nt > 0 && no > 0 ? " + " : "") + (no > 0 ? Lang.N("main.orphans", no) : "");
                info.Children.Add(new TextBlock { Text = $"{cnt}: {names}", FontSize = 11.5, Foreground = B("#555"),
                                                  TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = names, Margin = new Thickness(0, 2, 0, 0) });
                if (!string.IsNullOrEmpty(found))
                    info.Children.Add(new TextBlock { Text = Lang.S("main.files.found", System.IO.Path.GetFileName(found), System.IO.Path.GetDirectoryName(found)),
                                                      FontSize = 11.5, Foreground = B("#145C43"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = found,
                                                      Margin = new Thickness(0, 3, 0, 0) });
                grid.Children.Add(info);

                var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                Grid.SetColumn(btns, 1);
                var key = g.Key;
                if (!string.IsNullOrEmpty(found))
                {
                    var use = new Button { Content = Lang.S("main.files.useFound"), Style = (Style)FindResource("BtnWhite"), Padding = new Thickness(10, 4, 10, 4),
                                           Margin = new Thickness(0, 0, 8, 0), Foreground = B("#145C43") };
                    use.Click += (_, _) => { ApplyRelocation(key, found!, null); Fill(); };
                    btns.Children.Add(use);
                }
                var change = new Button { Content = Lang.S("main.files.change"), Style = (Style)FindResource("BtnWhite"), Padding = new Thickness(12, 4, 12, 4) };
                change.Click += (_, _) =>
                {
                    var dir = System.IO.Path.GetDirectoryName(shown);
                    while (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir)) dir = System.IO.Path.GetDirectoryName(dir);
                    var od = new OpenFileDialog
                    {
                        Title = Lang.S("main.files.newPlace", System.IO.Path.GetFileName(shown)),
                        Filter = Lang.S("main.file.type") + " (*.xlsx;*.xlsm)|*.xlsx;*.xlsm",
                        InitialDirectory = !string.IsNullOrEmpty(dir) ? dir : _args.DwgDir
                    };
                    if (od.ShowDialog(dlg) != true || string.Equals(od.FileName, key, StringComparison.OrdinalIgnoreCase)) return;
                    ApplyRelocation(key, od.FileName, null);
                    Fill();
                };
                btns.Children.Add(change);
                var orphans = g.Where(i => i.Orphan).ToList();
                if (orphans.Count > 0)
                {
                    var del = new Button { Content = Lang.N("main.files.deleteOrphans", orphans.Count), Style = (Style)FindResource("BtnWhite"),
                                           Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0), Foreground = B("#C0392B"),
                                           ToolTip = Lang.S("main.files.deleteOrphans.tip") };
                    del.Click += (_, _) =>
                    {
                        foreach (var o in orphans) o.Delete = true;
                        RebuildList();
                        UpdateCounts();
                        Fill();
                    };
                    btns.Children.Add(del);
                }
                grid.Children.Add(btns);
                card.Child = grid;
                rows.Children.Add(card);
            }
        }

        Fill();
        dlg.ShowDialog();
    }
}
