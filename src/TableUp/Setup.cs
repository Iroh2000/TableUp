using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace TableUp;

/// <summary>
/// Instalacja / aktualizacja / usuwanie na komputerze użytkownika (bez praw administratora):
///  - pliki do %LOCALAPPDATA%\TABLEUP,
///  - AutoCAD LT 2024+: folder w TRUSTEDPATHS + ładowanie tableup.lsp w acadltdoc.lsp (LT nie czyta Startup Suite),
///  - pełny AutoCAD 2015+: pakiet autoloadera %APPDATA%\Autodesk\ApplicationPlugins\TABLEUP.bundle + foldery w TRUSTEDPATHS,
///  - wpis w "Aplikacje i funkcje" Windows (odinstalowanie jak zwykły program).
/// AutoCAD musi być zamknięty — zapisuje profil do rejestru przy wyjściu i nadpisałby zmiany.
/// </summary>
public static partial class Setup
{
    public const int MinRelease = 30;   // R30 = AutoCAD LT 2024 (pierwsza wersja LT z AutoLISP); R33 = LT 2027
    const string LtRoot = @"Software\Autodesk\AutoCAD LT";
    // pełny AutoCAD: LISP od zawsze; command-s (używane w tableup.lsp) od R20 = AutoCAD 2015. Sprawdzone na 2026 (R25.1)
    public const int MinReleaseFull = 20;
    const string FullRoot = @"Software\Autodesk\AutoCAD";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\TABLEUP";
    // instrukcja: przycisk "Instrukcja" we wtyczce; cuix: karta wstążki i pasek narzędzi w LT (LISP wczytuje go przez vla-Load)
    static readonly string[] Files = ["TableUp.exe", "tableup.lsp", "INSTRUKCJA.txt", "ZMIANY.txt", "MANUAL.txt", "CHANGES.txt", "TABLEUP_LT.cuix"];

    /// <summary>Menu (cuix) w języku instalacji: obok pliku polskiego leży wersja "_en" z tymi samymi identyfikatorami.
    /// W folderze instalacji zawsze pod nazwą podstawową — inaczej AutoCAD miałby dwa menu.</summary>
    static string MenuSource(string path)
    {
        var en = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "_en.cuix");
        return Lang.Current != "pl" && File.Exists(en) ? en : path;
    }

    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TABLEUP");
    public static string SourceDir => AppContext.BaseDirectory.TrimEnd('\\');
    public static bool RunningFromInstallDir => string.Equals(Path.GetFullPath(SourceDir), Path.GetFullPath(InstallDir), StringComparison.OrdinalIgnoreCase);

    public static Version ThisVersion => Norm(typeof(Setup).Assembly.GetName().Version ?? new Version(0, 0));

    public static Version? InstalledVersion()
    {
        try
        {
            var f = Path.Combine(InstallDir, "version.txt");
            return File.Exists(f) && Version.TryParse(File.ReadAllText(f).Trim(), out var v) ? Norm(v) : null;
        }
        catch { return null; }
    }

    // "1.0" i "1.0.0.0" to ta sama wersja (Version uważa 1.0 < 1.0.0)
    static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>"1.0", a poprawki "1.0.1" (trzecia liczba tylko gdy niezerowa).</summary>
    /// <summary>Ta wersja do pokazania: wydanie testowe wyraźnie oznaczone także w treści okna (nie tylko w nagłówku).</summary>
    public static string ThisLabel => Pretty(AppInfo.Label);

    /// <summary>Zainstalowana wersja do pokazania: label.txt (z dopiskiem "-test"), jeśli pasuje do version.txt; inaczej sam numer.
    /// Starszy instalator nie pisze label.txt i nie kasuje go — dlatego sprawdzamy, czy numer się zgadza.</summary>
    public static string InstalledLabel(Version inst)
    {
        try
        {
            var l = File.ReadAllText(Path.Combine(InstallDir, "label.txt")).Trim();
            if (Version.TryParse(l.Split('-')[0], out var v) && Norm(v) == inst) return Pretty(l);
        }
        catch { }
        return Show(inst);
    }

    static string Pretty(string label) =>
        label.IndexOf("test", StringComparison.OrdinalIgnoreCase) >= 0
            ? Lang.S("setup.testLabel", label.Substring(0, label.IndexOf('-')) + " " + label.Substring(label.IndexOf('-') + 1).ToUpperInvariant())   // 1.5.0-test-skorki -> 1.5.0 TEST-SKORKI
            : label;

    public static string Show(Version v) => v.Build > 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}";

    public const string DefaultCommand = "TU";
    static string CommandFile => Path.Combine(InstallDir, "command.txt");

    /// <summary>Komenda wybrana przy poprzedniej instalacji (do podpowiedzi przy aktualizacji) albo domyślna.</summary>
    public static string InstalledCommand()
    {
        try { if (File.Exists(CommandFile)) { var s = File.ReadAllText(CommandFile).Trim(); if (s != "") return s; } } catch { }
        return DefaultCommand;
    }

    // sprawdzanie nazwy komendy — w CommandName (Settings.cs): to samo w instalatorze i w ustawieniach (⚙), także we wtyczce
    public static string PgpConflict(string cmd) => CommandName.PgpConflict(cmd);
    public static string CheckCommand(string s) => CommandName.Check(s);

    /// <summary>Zainstalowane AutoCAD LT: (release np. 33, nazwa np. "AutoCAD LT 2027 — polski").</summary>
    public static List<(int release, string name)> InstalledLt() => Installed(LtRoot, "AutoCAD LT");

    /// <summary>Zainstalowany pełny AutoCAD (także branżowe, np. Architecture — ta sama gałąź rejestru): (25, "AutoCAD 2026 — Русский (Russian)").</summary>
    public static List<(int release, string name)> InstalledFull() => Installed(FullRoot, "AutoCAD");

    /// <summary>Obsługiwane CAD na komputerze (LT 2024+, pełny 2015+) — nazwy do okna instalatora.</summary>
    public static List<string> SupportedCads() =>
        InstalledLt().Where(x => x.release >= MinRelease).Select(x => x.name)
            .Concat(InstalledFull().Where(x => x.release >= MinReleaseFull).Select(x => x.name)).ToList();

    static List<(int release, string name)> Installed(string rootKey, string label)
    {
        var res = new List<(int, string)>();
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var root = hive.OpenSubKey(rootKey);
            if (root == null) continue;
            foreach (var rel in root.GetSubKeyNames())
            {
                if (!int.TryParse(rel.TrimStart('R').Split('.')[0], out int r)) continue;
                using var rk = root.OpenSubKey(rel);
                if (rk == null) continue;
                foreach (var prod in rk.GetSubKeyNames().Where(p => p.Contains(':')))
                {
                    using var pk = rk.OpenSubKey(prod);
                    var name = pk?.GetValue("ProductName") as string;
                    if (string.IsNullOrEmpty(name)) name = $"{label} (R{r})";
                    if (!res.Any(x => x.Item1 == r)) res.Add((r, name));
                }
            }
        }
        return res.OrderBy(x => x.Item1).ToList();
    }

    /// <summary>acadlt = AutoCAD LT, acad = pełny AutoCAD.</summary>
    public static bool CadRunning() => Process.GetProcessesByName("acadlt").Length > 0 || Process.GetProcessesByName("acad").Length > 0;

    /// <summary>Działa TableUp.exe z folderu instalacji (okno, panel, powiadomienie) — plik zajęty, kopiowanie by się nie udało.</summary>
    public static bool ProgramRunning()
    {
        var mine = Environment.ProcessId;
        var target = Path.GetFullPath(Path.Combine(InstallDir, "TableUp.exe"));
        foreach (var p in Process.GetProcessesByName("TableUp"))
            try
            {
                if (p.Id != mine && string.Equals(p.MainModule?.FileName, target, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
        return false;
    }

    /// <summary>Profile użytkownika we wszystkich LT 2024+ (klucze HKCU ...\Profiles\&lt;nazwa&gt;).</summary>
    static IEnumerable<string> ProfileKeys() => ProfileKeys(LtRoot, MinRelease);

    /// <summary>Profile użytkownika w pełnym AutoCAD 2015+.</summary>
    static IEnumerable<string> FullProfileKeys() => ProfileKeys(FullRoot, MinReleaseFull);

    static IEnumerable<string> ProfileKeys(string rootKey, int minRelease)
    {
        using var root = Registry.CurrentUser.OpenSubKey(rootKey);
        if (root == null) yield break;
        foreach (var rel in root.GetSubKeyNames())
        {
            if (!int.TryParse(rel.TrimStart('R').Split('.')[0], out int r) || r < minRelease) continue;
            using var rk = root.OpenSubKey(rel);
            if (rk == null) continue;
            foreach (var prod in rk.GetSubKeyNames())
            {
                using var profs = rk.OpenSubKey(prod + @"\Profiles");
                if (profs == null) continue;
                foreach (var p in profs.GetSubKeyNames())
                    yield return $@"{rootKey}\{rel}\{prod}\Profiles\{p}";
            }
        }
    }

    /// <summary>Czy AutoCAD LT 2024+ / pełny AutoCAD był już choć raz uruchomiony (ma profil w rejestrze użytkownika).</summary>
    public static bool HasProfiles() => ProfileKeys().Any() || FullProfileKeys().Any();

    // ---------- instalacja ----------

    // ---------- wariant dla pełnego AutoCAD ----------

    /// <summary>Wtyczka .NET 8 (TableUp.Cad) działa w AutoCAD 2025+ (R25); wtyczka .NET Framework 4.8 — w AutoCAD 2021–2024 (R24).
    /// Starsze pełne AutoCAD — zawsze LISP + okno exe.</summary>
    public const int MinReleasePlugin = 25;
    public const int MinReleasePlugin48 = 24;
    const string PluginDir = "cad";       // w folderze wydania: TableUp.Cad.Loader.dll, TableUp.Cad.dll, ClosedXML… (.NET 8)
    const string PluginDir48 = "cad48";   // to samo dla .NET Framework 4.8
    const string Sub48 = "net48";         // podfolder w pakiecie (Contents)
    static string ModeFile => Path.Combine(InstallDir, "mode.txt");

    static bool Has8() => InstalledFull().Any(x => x.release >= MinReleasePlugin) && File.Exists(Path.Combine(SourceDir, PluginDir, "TableUp.Cad.Loader.dll"));
    static bool Has48() => InstalledFull().Any(x => x.release >= MinReleasePlugin48 && x.release < MinReleasePlugin) && File.Exists(Path.Combine(SourceDir, PluginDir48, "TableUp.Cad.Loader.dll"));

    /// <summary>Czy można wybrać wariant wbudowany: jest pełny AutoCAD 2021+ i pliki wtyczki dla niego obok instalatora.</summary>
    public static bool PluginAvailable() => Has8() || Has48();

    /// <summary>Jest pełny AutoCAD 2021+, a obok instalatora brak folderu wtyczki dla niego (np. skopiowano sam TableUp.exe) —
    /// wtedy ten AutoCAD dostanie tylko osobne okno, bez karty na wstążce. Instalator mówi o tym wprost (wcześniej po cichu).</summary>
    public static bool PluginFilesMissing() =>
        (InstalledFull().Any(x => x.release >= MinReleasePlugin) && !File.Exists(Path.Combine(SourceDir, PluginDir, "TableUp.Cad.Loader.dll"))) ||
        (InstalledFull().Any(x => x.release >= MinReleasePlugin48 && x.release < MinReleasePlugin) && !File.Exists(Path.Combine(SourceDir, PluginDir48, "TableUp.Cad.Loader.dll")));

    /// <summary>Wariant z poprzedniej instalacji: true = wbudowany w AutoCAD (domyślnie), false = osobne okno.</summary>
    public static bool InstalledPlugin()
    {
        try { if (File.Exists(ModeFile)) return File.ReadAllText(ModeFile).Trim() != "window"; } catch { }
        return true;
    }

    /// <param name="plugin">pełny AutoCAD 2021+: wtyczka w procesie AutoCAD zamiast LISP + okna exe (LT bez zmian)</param>
    /// <returns>"" albo co się nie udało przy usuwaniu poprzedniego programu (TableUp jest wtedy zainstalowany)</returns>
    public static string Install(Action<string> progress, string command, bool plugin, string language)
    {
        // pierwsza instalacja (także bez poprzedniego programu): pasek narzędzi przy wstążce schowany — FirstRunToolbar we wtyczce
        bool fresh = InstalledVersion() == null && !OldInstalled();
        Directory.CreateDirectory(InstallDir);
        if (fresh)
        {
            File.WriteAllText(Path.Combine(InstallDir, "hide_toolbar.txt"), "");
            // nowy użytkownik: liczby jak w Windows, czyli jak w tabelach z DATALINK, które już ma w rysunkach
            var settings = Path.Combine(InstallDir, "settings.txt");
            if (!File.Exists(settings)) File.WriteAllText(settings, "decimal=windows\r\n");
        }
        File.WriteAllText(CommandFile, command.Trim().ToUpperInvariant());
        Lang.SaveChoice(language);
        // aktualizacja: zapamiętaj, z której wersji — okno "Co nowego" pokaże zmiany od niej (Settings.UpdatedFrom)
        var before = InstalledVersion();
        if (before != null && before < ThisVersion) File.WriteAllText(Path.Combine(InstallDir, "updated_from.txt"), Show(before));
        // skąd instalowano (zwykle folder na serwerze) — tam program sprawdza, czy jest nowsza wersja (Settings.Source)
        if (!RunningFromInstallDir) File.WriteAllText(Path.Combine(InstallDir, "source.txt"), SourceDir);
        foreach (var f in Files)
        {
            progress(Lang.S("setup.progress.copy", f));
            var src = Path.Combine(SourceDir, f);
            if (!File.Exists(src)) throw new FileNotFoundException(Lang.S("setup.error.missingFile", src));
            CopyClean(f.EndsWith(".cuix") ? MenuSource(src) : src, Path.Combine(InstallDir, f));
        }
        File.WriteAllText(Path.Combine(InstallDir, "version.txt"), Show(ThisVersion));
        File.WriteAllText(Path.Combine(InstallDir, "label.txt"), AppInfo.Label);   // np. "1.5.0-test" — do pokazania (InstalledLabel)

        progress(Lang.S("setup.progress.cadSettings"));
        var lsp = Path.Combine(InstallDir, "tableup.lsp");
        foreach (var pk in ProfileKeys())
        {
            AddTrusted(pk, InstallDir);
            RemoveStartup(pk, lsp);   // Startup Suite: LT go nie czyta (wersja 1.0.0 tam pisała) — sprzątamy
        }
        // LT wczytuje do każdego rysunku acadltdoc.lsp z folderu support użytkownika -> dopisujemy tam ładowanie.
        // Folder support też musi być zaufany, inaczej LT pyta o "niepodpisany plik wykonywalny" przy każdym starcie.
        var added = new List<string>();
        foreach (var doc in DocLspFiles())
        {
            AddDocLoad(doc, lsp);
            var sup = Path.GetDirectoryName(doc)!;
            foreach (var pk in ProfileKeys())
                if (AddTrusted(pk, sup)) added.Add(pk + "|" + sup);
        }
        // co sami dodaliśmy do TRUSTEDPATHS (przy usuwaniu zdejmujemy tylko to)
        var addedFile = Path.Combine(InstallDir, "trusted_added.txt");
        var prev = File.Exists(addedFile) ? File.ReadAllLines(addedFile) : [];
        File.WriteAllLines(addedFile, prev.Concat(added).Distinct());

        // Pełny AutoCAD: pakiet autoloadera (ApplicationPlugins) wczytuje lsp do każdego rysunku.
        // Startup Suite AutoCAD 2026 pomija (sprawdzone), a acaddoc.lsp w support użytkownika
        // przesłoniłby firmowy acaddoc.lsp dalej na ścieżce wyszukiwania.
        if (InstalledFull().Any(x => x.release >= MinReleaseFull))
        {
            plugin = plugin && PluginAvailable();
            File.WriteAllText(ModeFile, plugin ? "cad" : "window");
            try { File.Delete(Path.Combine(InstallDir, "ribbon_shown.txt")); } catch { }   // karta TABLEUP raz aktywna po instalacji
            bool p8 = plugin && Has8(), p48 = plugin && Has48();
            if (plugin) progress(Lang.S("setup.progress.plugin"));
            if (p8) CopyPlugin(PluginDir, BundleContents);
            if (p48) CopyPlugin(PluginDir48, Path.Combine(BundleContents, Sub48));
            // pasek narzędzi dla R20-R23 (2015-2020, zawsze LISP, bez wtyczki) — ten sam plik co dla wtyczki 2021+;
            // kopiowany PO WriteBundle, żeby czyszczenie starych plików wtyczki tam (gdy !p8) go nie usunęło
            var cui20Src = Path.Combine(SourceDir, PluginDir, "TABLEUP.cuix");
            bool cui20 = File.Exists(cui20Src);
            cui20Src = MenuSource(cui20Src);
            WriteBundle(p8, p48, cui20);
            if (cui20 && !p8) CopyClean(cui20Src, Path.Combine(BundleContents, "TABLEUP.cuix"));
            foreach (var pk in FullProfileKeys())
            {
                AddTrusted(pk, InstallDir);
                AddTrusted(pk, BundleContents);
                if (p48) AddTrusted(pk, Path.Combine(BundleContents, Sub48));
                RemoveStartup(pk, lsp);   // wcześniejsza próba ze Startup Suite — sprzątamy
            }
        }

        RefreshMenus();
        progress(Lang.S("setup.progress.register"));
        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            var exe = Path.Combine(InstallDir, "TableUp.exe");
            k.SetValue("DisplayName", Lang.S("setup.appsEntry"));
            k.SetValue("DisplayVersion", Show(ThisVersion));
            k.SetValue("Publisher", "TableUp");
            k.SetValue("DisplayIcon", exe);
            k.SetValue("InstallLocation", InstallDir);
            k.SetValue("UninstallString", $"\"{exe}\" --setup");
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            k.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
        }
        return RemoveOld(progress);   // UPDTABLE -> TableUp (Setup.Old.cs)
    }

    /// <summary>TABLEUP*.mnr — ikony menu skompilowane przez AutoCAD obok pliku cuix. AutoCAD 2015 po podmianie cuix dalej bierze
    /// stare ikony z tego pliku (sprawdzone 2026-12-30), więc go usuwamy; AutoCAD tworzy nowy przy starcie. Sam mnr nie wystarcza:
    /// AutoCAD wczytuje najpierw swoją kopię cuix z folderu Support (i z niej robi ikony), a dopiero potem podmienia ją na tę z pakietu —
    /// dlatego istniejącą kopię podmieniamy tu od razu. Tylko nasze pliki.</summary>
    static void RefreshMenus()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk");
        var dirs = new List<string> { InstallDir };   // LT wczytuje cuix prosto z folderu instalacji
        try
        {
            if (Directory.Exists(root))
                foreach (var cad in Directory.GetDirectories(root, "AutoCAD *"))
                    foreach (var rel in Directory.GetDirectories(cad, "R*"))
                        dirs.AddRange(Directory.GetDirectories(rel).Select(l => Path.Combine(l, "Support")).Where(Directory.Exists));
        }
        catch { }
        var cui = MenuSource(Path.Combine(SourceDir, PluginDir, "TABLEUP.cuix"));
        foreach (var d in dirs)
        {
            try { var copy = Path.Combine(d, "TABLEUP.cuix"); if (File.Exists(copy) && File.Exists(cui)) CopyClean(cui, copy); } catch { }
            try { foreach (var f in Directory.GetFiles(d, "TABLEUP*.mnr")) File.Delete(f); } catch { }
        }
    }

    static void CopyPlugin(string srcDir, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(Path.Combine(SourceDir, srcDir)))
            if (!f.EndsWith("_en.cuix", StringComparison.OrdinalIgnoreCase))
                CopyClean(f.EndsWith(".cuix", StringComparison.OrdinalIgnoreCase) ? MenuSource(f) : f, Path.Combine(dst, Path.GetFileName(f)));
    }

    /// <summary>Kopiuje plik programu bez znacznika „pobrano z internetu” (strumień Zone.Identifier): File.Copy przenosi go z rozpakowanego zip,
    /// a .NET Framework w AutoCAD 2021-2024 nie wczytuje oznaczonych dll. Dotyczy tylko plików, które użytkownik właśnie instaluje.</summary>
    static void CopyClean(string src, string dst)
    {
        File.Copy(src, dst, true);
        try { File.Delete(dst + ":Zone.Identifier"); } catch { }   // brak znacznika albo dysk bez strumieni (FAT) — nic do zrobienia
    }

    // ---------- usuwanie ----------

    public static void Uninstall(Action<string> progress)
    {
        progress(Lang.S("setup.progress.cadSettings"));
        var lsp = Path.Combine(InstallDir, "tableup.lsp");
        foreach (var pk in ProfileKeys())
        {
            RemoveTrusted(pk, InstallDir);
            RemoveStartup(pk, lsp);
        }
        foreach (var pk in FullProfileKeys())
        {
            RemoveTrusted(pk, InstallDir);
            RemoveTrusted(pk, BundleContents);
            RemoveTrusted(pk, Path.Combine(BundleContents, Sub48));
            RemoveStartup(pk, lsp);
        }
        try { if (Directory.Exists(BundleDir)) Directory.Delete(BundleDir, true); } catch { }
        foreach (var doc in DocLspFiles()) RemoveDocLoad(doc);
        try
        {
            var addedFile = Path.Combine(InstallDir, "trusted_added.txt");
            if (File.Exists(addedFile))
                foreach (var line in File.ReadAllLines(addedFile))
                {
                    var i = line.LastIndexOf('|');
                    if (i > 0) RemoveTrusted(line[..i], line[(i + 1)..]);
                }
        }
        catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }

        progress(Lang.S("setup.progress.removeFiles"));
        if (RunningFromInstallDir)
        {
            // uruchomione z "Aplikacje i funkcje": exe nie usunie sam siebie — usuwa go cmd po zamknięciu programu
            // (próbuje co ~1 s przez pół minuty, aż okno instalatora zostanie zamknięte)
            Process.Start(new ProcessStartInfo("cmd.exe",
                $"/c for /l %i in (1,1,30) do (ping -n 2 127.0.0.1 >nul & rmdir /s /q \"{InstallDir}\" 2>nul & if not exist \"{InstallDir}\" exit)")
                { CreateNoWindow = true, UseShellExecute = false });
        }
        else if (Directory.Exists(InstallDir))
            Directory.Delete(InstallDir, true);
    }

    // ---------- rejestr AutoCAD ----------

    /// <returns>true = dopisano (wcześniej folderu nie było na liście)</returns>
    static bool AddTrusted(string profileKey, string dir)
    {
        using var k = Registry.CurrentUser.CreateSubKey(profileKey + @"\Variables");
        var list = Split(k.GetValue("TRUSTEDPATHS") as string);
        if (list.Any(p => SamePath(p, dir))) return false;
        list.Add(dir);
        k.SetValue("TRUSTEDPATHS", string.Join(";", list));
        return true;
    }

    static void RemoveTrusted(string profileKey, string dir)
    {
        using var k = Registry.CurrentUser.OpenSubKey(profileKey + @"\Variables", true);
        if (k == null) return;
        var list = Split(k.GetValue("TRUSTEDPATHS") as string);
        if (list.RemoveAll(p => SamePath(p, dir)) > 0) k.SetValue("TRUSTEDPATHS", string.Join(";", list));
    }

    // Startup Suite (APPLOAD -> "Zawartość…"): NumStartup = "n", "1Startup" .. "nStartup" = pełne ścieżki
    static List<string> ReadStartup(RegistryKey k)
    {
        int.TryParse(k.GetValue("NumStartup") as string ?? "0", out int n);
        var list = new List<string>();
        for (int i = 1; i <= n; i++)
            if (k.GetValue(i + "Startup") is string s && s != "") list.Add(s);
        return list;
    }

    static void WriteStartup(RegistryKey k, List<string> list)
    {
        int.TryParse(k.GetValue("NumStartup") as string ?? "0", out int old);
        for (int i = 1; i <= Math.Max(old, list.Count); i++) k.DeleteValue(i + "Startup", false);
        for (int i = 0; i < list.Count; i++) k.SetValue((i + 1) + "Startup", list[i]);
        k.SetValue("NumStartup", list.Count.ToString());
    }

    static void AddStartup(string profileKey, string lsp)
    {
        using var k = Registry.CurrentUser.CreateSubKey(profileKey + @"\Dialogs\Appload\Startup");
        var list = ReadStartup(k);
        // stare wpisy tableup.lsp z innych miejsc (np. z pulpitu) — zastępujemy naszym
        list.RemoveAll(p => string.Equals(Path.GetFileName(p), "tableup.lsp", StringComparison.OrdinalIgnoreCase));
        list.Add(lsp);
        WriteStartup(k, list);
    }

    static void RemoveStartup(string profileKey, string lsp)
    {
        using var k = Registry.CurrentUser.OpenSubKey(profileKey + @"\Dialogs\Appload\Startup", true);
        if (k == null) return;
        var list = ReadStartup(k);
        if (list.RemoveAll(p => SamePath(p, lsp)) > 0) WriteStartup(k, list);
    }

    // ---------- pakiet autoloadera (pełny AutoCAD) ----------

    static string BundleDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                            "Autodesk", "ApplicationPlugins", "TABLEUP.bundle");
    static string BundleContents => Path.Combine(BundleDir, "Contents");

    /// <summary>Platform="AutoCAD" — tylko pełny AutoCAD (LT ładuje przez acadltdoc.lsp i tego folderu nie ma w zaufanych).
    /// PerDocument — lsp w każdym rysunku. Ładowacz sięga do tableup.lsp w folderze instalacji (jedna kopia dla LT i pełnego).
    /// p8 / p48: AutoCAD 2025+ / 2021–2024 ładuje wtyczkę zamiast LISP, pozostałe dalej LISP — nigdy oba naraz (te same nazwy komend).</summary>
    /// <summary>cui20: pasek narzędzi (bez wtyczki) dla R20-R23 (2015-2020, zawsze LISP) — ten sam plik TABLEUP.cuix
    /// co dla wtyczki 2021+ (sprawdzone na żywym AutoCAD 2015: wczytuje się i działa bez zmian — te same nazwy
    /// komend LISP). Kopiowany osobno do BundleContents przez wywołującego, PO tej funkcji (patrz niżej) —
    /// czyszczenie plików wtyczki poniżej (gdy !p8) nie może go usunąć.</summary>
    static void WriteBundle(bool p8, bool p48, bool cui20)
    {
        Directory.CreateDirectory(BundleContents);
        // pliki wtyczki z poprzedniej instalacji, gdy ten wariant już niepotrzebny
        if (!p8)
            foreach (var f in Directory.GetFiles(BundleContents).Where(f => !f.EndsWith(".lsp", StringComparison.OrdinalIgnoreCase)))
                try { File.Delete(f); } catch { }
        if (!p48)
            try { var d = Path.Combine(BundleContents, Sub48); if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
        var utf8 = new System.Text.UTF8Encoding(false);
        const string lspEntry = """<ComponentEntry AppName="TABLEUP" ModuleName="./Contents/tableup_load.lsp" LoadOnAutoCADStartup="True" PerDocument="True" />""";
        const string cui20Entry = """<ComponentEntry AppName="TABLEUP_CUI20" ModuleName="./Contents/TABLEUP.cuix" />""";
        static string Dll(string sub) => $"""
                    <ComponentEntry AppName="TABLEUP_CAD" ModuleName="./Contents/{sub}TableUp.Cad.Loader.dll" LoadOnAutoCADStartup="True" />
                    <ComponentEntry AppName="TABLEUP_CUI" ModuleName="./Contents/{sub}TABLEUP.cuix" />
            """;
        // zakresy wersji: R20–R23 zawsze LISP (+ pasek narzędzi, gdy cui20), R24 (2021–2024) i R25+ — wtyczka albo LISP
        var components = $"""
                  <Components>
                    <RuntimeRequirements OS="Win64" Platform="AutoCAD" SeriesMin="R{MinReleaseFull}.0" SeriesMax="R{MinReleasePlugin48 - 1}.9" />
                    {lspEntry}
                    {(cui20 ? cui20Entry : "")}
                  </Components>
                  <Components>
                    <RuntimeRequirements OS="Win64" Platform="AutoCAD" SeriesMin="R{MinReleasePlugin48}.0" SeriesMax="R{MinReleasePlugin - 1}.9" />
                    {(p48 ? Dll(Sub48 + "/").Trim() : lspEntry)}
                  </Components>
                  <Components>
                    <RuntimeRequirements OS="Win64" Platform="AutoCAD" SeriesMin="R{MinReleasePlugin}.0" />
                    {(p8 ? Dll("").Trim() : lspEntry)}
                  </Components>
              """;
        File.WriteAllText(Path.Combine(BundleDir, "PackageContents.xml"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <ApplicationPackage SchemaVersion="1.0" AppVersion="{Show(ThisVersion)}" Name="TABLEUP" Description="Tabele Excel w AutoCAD"
                                Author="TableUp" ProductCode="{"{"}23A7CB9D-5EF7-4967-AF18-A71BE10FB13D{"}"}" AutodeskProduct="AutoCAD" ProductType="Application">
              <CompanyDetails Name="TableUp" />
            {components}
            </ApplicationPackage>
            """, utf8);
        File.WriteAllText(Path.Combine(BundleContents, "tableup_load.lsp"),
            ";; TABLEUP: ładowanie do każdego rysunku pełnego AutoCAD (plik tworzy instalator)\r\n" +
            "(if (findfile (strcat (getenv \"LOCALAPPDATA\") \"\\\\TABLEUP\\\\tableup.lsp\"))\r\n" +
            "  (load (strcat (getenv \"LOCALAPPDATA\") \"\\\\TABLEUP\\\\tableup.lsp\")))\r\n", utf8);
    }

    // ---------- acadltdoc.lsp ----------

    const string DocBegin = ";; >>> TABLEUP (dopisane przez instalator TABLEUP — nie zmieniać)";
    const string DocEnd = ";; <<< TABLEUP";

    /// <summary>acadltdoc.lsp w folderach support użytkownika LT 2024+ (%APPDATA%\Autodesk\AutoCAD LT 20xx\R3x\&lt;język&gt;\support).
    /// Ten folder jest pierwszy na ścieżce wyszukiwania, więc LT znajdzie nasz plik (także gdy go jeszcze nie ma).</summary>
    static IEnumerable<string> DocLspFiles()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk");
        if (!Directory.Exists(root)) yield break;
        foreach (var ltDir in Directory.GetDirectories(root, "AutoCAD LT *"))
            foreach (var relDir in Directory.GetDirectories(ltDir, "R*"))
            {
                if (!int.TryParse(Path.GetFileName(relDir).TrimStart('R').Split('.')[0], out int r) || r < MinRelease) continue;
                foreach (var lang in Directory.GetDirectories(relDir))
                {
                    var sup = Path.Combine(lang, "support");
                    if (Directory.Exists(sup)) yield return Path.Combine(sup, "acadltdoc.lsp");
                }
            }
    }

    static void AddDocLoad(string doc, string lsp)
    {
        RemoveDocLoad(doc);   // stary blok (np. inna ścieżka) -> nowy
        var p = lsp.Replace('\\', '/');
        var block = $"{DocBegin}\r\n(if (findfile \"{p}\") (load \"{p}\"))\r\n{DocEnd}\r\n";
        var old = File.Exists(doc) ? File.ReadAllText(doc) : "";
        if (old != "" && !old.EndsWith("\n")) old += "\r\n";
        File.WriteAllText(doc, old + block, new System.Text.UTF8Encoding(false));
    }

    static void RemoveDocLoad(string doc)
    {
        if (!File.Exists(doc)) return;
        var text = File.ReadAllText(doc);
        int a = text.IndexOf(DocBegin, StringComparison.Ordinal);
        if (a < 0) return;
        int b = text.IndexOf(DocEnd, a, StringComparison.Ordinal);
        b = b < 0 ? text.Length : b + DocEnd.Length;
        while (b < text.Length && (text[b] == '\r' || text[b] == '\n')) b++;
        text = text.Remove(a, b - a);
        // plik był tylko nasz -> usuwamy go całkiem
        if (text.Trim() == "") File.Delete(doc);
        else File.WriteAllText(doc, text, new System.Text.UTF8Encoding(false));
    }

    static List<string> Split(string? s) =>
        (s ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a.Replace('/', '\\')).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }
}
