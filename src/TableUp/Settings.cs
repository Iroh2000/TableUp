using System.IO;
using System.Windows;

namespace TableUp;

/// <summary>
/// Ustawienia użytkownika: %LOCALAPPDATA%\TABLEUP\settings.txt, linie "klucz=wartość".
/// Wspólne dla programu (LT) i wtyczki (pełny AutoCAD) — ten sam plik, ten sam folder co command.txt / mode.txt.
/// LISP czyta stąd tylko "notify" (powiadomienie przy otwarciu rysunku), patrz tup:setting.
/// </summary>
public static class Settings
{
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TABLEUP");
    static string FileName => Path.Combine(Dir, "settings.txt");

    static Dictionary<string, string>? _cache;

    static Dictionary<string, string> Load()
    {
        if (_cache != null) return _cache;
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(FileName))
                foreach (var line in File.ReadAllLines(FileName))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
        }
        catch { }
        // motyw sprzed 1.5 (theme.txt) — przejmujemy jednorazowo
        if (!d.ContainsKey("theme"))
            try { var t = File.ReadAllText(Path.Combine(Dir, "theme.txt")).Trim(); if (t is "dark" or "light") d["theme"] = t; } catch { }
        return _cache = d;
    }

    static string Get(string key, string def) => Load().TryGetValue(key, out var v) && v != "" ? v : def;

    static void Set(string key, string value)
    {
        _cache = null;       // plik mógł zmienić inny proces (panel LT, okno, wtyczka) — nie nadpisujemy jego zmian starą kopią
        var d = Load();
        d[key] = value;
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllLines(FileName, d.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value));
        }
        catch { }
    }

    /// <summary>Odczyt od nowa (np. okno ustawień zapisało plik z innego procesu).</summary>
    public static void Reload() => _cache = null;

    /// <summary>Dawny jeden klucz motywu (1.4 / 1.5.0-test-skorki): light / dark / auto albo nazwa koloru — tylko do przejęcia.</summary>
    static string OldTheme => Get("theme", "light");
    static readonly string[] OldDarkColors = ["grafit", "granat", "lesny"];

    /// <summary>Kolor motywu (Skins.Colors: fiolet, grafit, granat, lesny, morski, piaskowy, malinowy).</summary>
    public static string ThemeColor
    {
        get { var c = Get("themecolor", ""); if (c != "") return c; var o = OldTheme; return o is "light" or "dark" or "auto" ? "fiolet" : o; }
        set => Set("themecolor", value);
    }

    /// <summary>"light" / "dark" / "auto" (auto = jak motyw AutoCAD, a bez niego — jak Windows).</summary>
    public static string ThemeMode
    {
        get { var m = Get("thememode", ""); if (m != "") return m; var o = OldTheme; return o is "light" or "dark" or "auto" ? o : OldDarkColors.Contains(o) ? "dark" : "light"; }
        set => Set("thememode", value);
    }

    /// <summary>Obraz w tle okna: "wbudowany:&lt;klucz&gt;" (obrazy zaszyte w programie — Wallpapers.cs),
    /// ścieżka własnego pliku (kopia w %LOCALAPPDATA%\TABLEUP\header.*) albo "" = bez obrazu.
    /// Świeża instalacja (brak klucza w settings.txt): obraz wbudowany, żeby program od razu wyglądał jak trzeba.</summary>
    /// W pliku "bez obrazu" to NoImage: pusta wartość znaczy "nie ustawiono" (Get) i wracał obraz domyślny.
    public static string HeaderImage
    {
        get { var v = Get("headerimage", Wallpapers.DefaultSetting); return v == NoImage ? "" : v; }
        set => Set("headerimage", value == "" ? NoImage : value);
    }
    const string NoImage = "brak";

    /// <summary>Gdzie obraz: "header" (nagłówek), "window" (tło całego okna, za mgłą), "both".</summary>
    public static string ImageMode { get => Get("imagemode", "window"); set => Set("imagemode", value); }


    /// <summary>Kadr obrazu ustawiony ramką (okno "Kadr"): część obrazu x;y;w;h w ułamkach 0–1, "" = środek.
    /// Osobno dla nagłówka i dla tła okna (inne proporcje).</summary>
    public static Rect? Crop(string target)
    {
        var p = Get("crop" + target, "").Split(';');
        if (p.Length != 4) return null;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var v = new double[4];
        for (int i = 0; i < 4; i++) if (!double.TryParse(p[i], System.Globalization.NumberStyles.Float, ci, out v[i])) return null;
        return v[2] > 0.01 && v[3] > 0.01 ? new Rect(v[0], v[1], v[2], v[3]) : null;
    }

    public static void SetCrop(string target, Rect? r)
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        Set("crop" + target, r is { } x ? string.Join(";", new[] { x.X, x.Y, x.Width, x.Height }.Select(d => d.ToString("0.####", ci))) : "");
    }

    /// <summary>Mgła na obrazie w tle okna: ile koloru tła przykrywa obraz (procent, 60–95).</summary>
    public static int ImageFog
    {
        get => int.TryParse(Get("imagefog", "85"), out int f) && f >= 50 && f <= 97 ? f : 85;
        set => Set("imagefog", value.ToString());
    }

    /// <summary>Skala interfejsu w procentach (90–150).</summary>
    public static int Scale
    {
        get => int.TryParse(Get("scale", "100"), out int s) && s >= 80 && s <= 175 ? s : 100;
        set => Set("scale", value.ToString());
    }

    /// <summary>Znak dziesiętny w tabelach: "dot", "comma" albo "windows" (jak DATALINK). Bez wpisu — kropka: tak pisał program do 1.5.9,
    /// a zmiana sama z siebie oznaczyłaby wszystkie tabele jako "Excel zmieniony". Pierwsza instalacja zapisuje "windows" (Setup).</summary>
    public static string Decimal
    {
        get => Get("decimal", "dot") is "comma" or "windows" ? Get("decimal", "dot") : "dot";
        set => Set("decimal", value);
    }

    static DateTime _sepStamp = DateTime.MinValue;
    static (string dec, string grp) _sep = (".", " ");

    /// <summary>Znak dziesiętny i separator tysięcy do tekstów komórek. Czyta settings.txt od nowa, gdy plik się zmienił —
    /// panel LT i okno to osobne procesy, a wszystkie muszą porównywać i zapisywać tak samo.</summary>
    public static (string dec, string grp) Separators()
    {
        DateTime stamp;
        try { stamp = File.Exists(FileName) ? File.GetLastWriteTimeUtc(FileName) : DateTime.MaxValue; } catch { return _sep; }
        if (stamp == _sepStamp) return _sep;
        Reload();
        _sep = SeparatorsFor(Decimal);
        _sepStamp = stamp;
        return _sep;
    }

    public static (string dec, string grp) SeparatorsFor(string mode)
    {
        if (mode == "comma") return (",", " ");
        if (mode != "windows") return (".", " ");
        try
        {
            // z rejestru, nie z CultureInfo: AutoCAD może mieć w swoim procesie inną kulturę niż Windows
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\International");
            var dec = k?.GetValue("sDecimal") as string;
            var grp = k?.GetValue("sThousand") as string;
            return (string.IsNullOrEmpty(dec) ? "." : dec!, ExcelNumber.Group(grp ?? " "));
        }
        catch { return (".", " "); }
    }

    /// <summary>Żółte podświetlenie zmienionych komórek włączone na starcie.</summary>
    public static bool ShowChanges { get => Get("showchanges", "1") == "1"; set => Set("showchanges", value ? "1" : "0"); }

    /// <summary>Sprawdzanie przy starcie, czy w folderze instalacyjnym (serwer) jest nowsza wersja.</summary>
    public static bool UpdateCheck { get => Get("updatecheck", "1") == "1"; set => Set("updatecheck", value ? "1" : "0"); }

    /// <summary>Powiadomienie po otwarciu rysunku, gdy tabele mają zmiany w Excelu (także przy zamkniętym panelu).</summary>
    public static bool Notify { get => Get("notify", "1") == "1"; set => Set("notify", value ? "1" : "0"); }

    /// <summary>Dzień ostatniego sprawdzenia nowej wersji przy otwarciu rysunku ("yyyy-MM-dd") — najwyżej raz dziennie.
    /// LISP (tup:notify) porównuje to samo z dzisiejszą datą, zanim uruchomi TableUp.exe.</summary>
    public static string UpdateChecked { get => Get("updatechecked", ""); set { Reload(); Set("updatechecked", value); } }

    public static string Today => DateTime.Now.ToString("yyyy-MM-dd");

    /// <summary>Położenie okienka powiadomienia ("x;y"), gdy użytkownik je przesunął; "" = prawy dolny róg okna AutoCAD.</summary>
    public static string NotifyPos { get => Get("notifypos", ""); set { Reload(); Set("notifypos", value); } }

    /// <summary>Dodatkowe foldery do szukania przeniesionych plików Excel (np. folder projektu na serwerze).</summary>
    public static List<string> SearchDirs
    {
        get => Get("searchdirs", "").Split('|').Select(s => s.Trim()).Where(s => s != "").ToList();
        set => Set("searchdirs", string.Join("|", value.Where(s => s.Trim() != "")));
    }

    // ---------- ostatnio używane pliki Excel ----------

    static string RecentFile => Path.Combine(Dir, "recent.txt");
    public const int RecentMax = 10;

    public static List<string> Recent()
    {
        try { return File.Exists(RecentFile) ? File.ReadAllLines(RecentFile).Where(l => l.Trim() != "").Take(RecentMax).ToList() : new(); }
        catch { return new(); }
    }

    public static void AddRecent(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var list = Recent().Where(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase)).ToList();
            list.Insert(0, path);
            Directory.CreateDirectory(Dir);
            File.WriteAllLines(RecentFile, list.Take(RecentMax));
        }
        catch { }
    }

    // ---------- aktualizacje ----------

    /// <summary>Folder, z którego zainstalowano program (zapisuje instalator) — tam szukamy nowszej wersji.</summary>
    public static string Source
    {
        get { try { return File.ReadAllText(Path.Combine(Dir, "source.txt")).Trim(); } catch { return ""; } }
    }

    /// <summary>Wersja sprzed ostatniej aktualizacji (zapisuje instalator) — okno "Co nowego" pokazuje zmiany od niej.</summary>
    public static string UpdatedFrom
    {
        get { try { return File.ReadAllText(Path.Combine(Dir, "updated_from.txt")).Trim(); } catch { return ""; } }
    }

    public static void ClearUpdatedFrom() { try { File.Delete(Path.Combine(Dir, "updated_from.txt")); } catch { } }
}

/// <summary>Nazwa krótkiej komendy (command.txt, domyślnie TU): sprawdzanie i zmiana — instalator i ustawienia (⚙).
/// LISP i wtyczka czytają command.txt przy wczytaniu, więc nowa nazwa działa po ponownym uruchomieniu AutoCAD.</summary>
public static class CommandName
{
    public const string Default = "TU";
    static string FileName => Path.Combine(Settings.Dir, "command.txt");

    public static string Current
    {
        get { try { var s = File.ReadAllText(FileName).Trim(); return s != "" ? s : Default; } catch { return Default; } }
    }

    public static void Save(string s)
    {
        Directory.CreateDirectory(Settings.Dir);
        File.WriteAllText(FileName, s.Trim().ToUpperInvariant());
    }

    // popularne komendy / skróty AutoCAD — nasza komenda LISP by ich nie zastąpiła (wbudowane mają pierwszeństwo)
    static readonly HashSet<string> Builtin = new(StringComparer.OrdinalIgnoreCase)
    {
        "L","LINE","C","CIRCLE","CO","CP","COPY","M","MOVE","E","ERASE","TR","TRIM","EX","EXTEND","O","OFFSET","RO","ROTATE",
        "SC","SCALE","MI","MIRROR","F","FILLET","CHA","CHAMFER","AR","ARRAY","X","EXPLODE","PL","PLINE","REC","RECTANG",
        "A","ARC","T","MT","MTEXT","DT","TEXT","H","HATCH","B","BLOCK","I","INSERT","LA","LAYER","D","DIMSTYLE","DLI","Z","ZOOM",
        "P","PAN","PR","PROPERTIES","MA","MATCHPROP","S","STRETCH","U","UNDO","RE","REGEN","TB","TABLE","TS","TABLESTYLE",
        "DATALINK","DL","DATALINKUPDATE","DLU","OPEN","SAVE","QSAVE","PLOT","PRINT","LI","LIST","DI","DIST","ST","STYLE",
        "TABLEUP","TABLEUPALL","QUIT","EXIT","CLOSE","NEW","HELP"
    };

    /// <summary>Własne skróty użytkownika z acadlt.pgp (LT 2024+) i acad.pgp (pełny AutoCAD): czy nazwa jest już skrótem innej komendy.
    /// Zwraca komendę, na którą wskazuje skrót (np. "UTNIJ"), albo "".</summary>
    public static string PgpConflict(string cmd)
    {
        cmd = cmd.Trim();
        if (cmd == "") return "";
        try
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk");
            if (!Directory.Exists(root)) return "";
            foreach (var cadDir in Directory.GetDirectories(root, "AutoCAD *"))
                foreach (var relDir in Directory.GetDirectories(cadDir, "R*"))
                {
                    bool lt = Path.GetFileName(cadDir).StartsWith("AutoCAD LT ", StringComparison.OrdinalIgnoreCase);
                    if (!int.TryParse(Path.GetFileName(relDir).TrimStart('R').Split('.')[0], out int r) || r < (lt ? 30 : 20)) continue;
                    foreach (var pgp in Directory.GetFiles(relDir, lt ? "acadlt.pgp" : "acad.pgp", SearchOption.AllDirectories))
                        foreach (var line in File.ReadLines(pgp))
                        {
                            var t = line.Trim();
                            if (t.StartsWith(';')) continue;
                            int comma = t.IndexOf(',');
                            if (comma <= 0) continue;
                            if (!string.Equals(t.Substring(0, comma).Trim(), cmd, StringComparison.OrdinalIgnoreCase)) continue;
                            var target = t.Substring(comma + 1).Trim().TrimStart('*');
                            if (target != "") return target;
                        }
                }
        }
        catch { }
        return "";
    }

    /// <summary>"" = poprawna nazwa komendy, inaczej opis problemu.</summary>
    public static string Check(string s)
    {
        s = s.Trim();
        if (s == "") return "Wpisz nazwę komendy.";
        if (s.Length > 30) return "Za długa nazwa (maks. 30 znaków).";
        if (!System.Text.RegularExpressions.Regex.IsMatch(s, "^[A-Za-z][A-Za-z0-9_]*$"))
            return "Tylko litery łacińskie (bez ą, ę…), cyfry i _ ; na początku litera.";
        if (Builtin.Contains(s)) return $"„{s.ToUpperInvariant()}” to już komenda AutoCAD — wybierz inną nazwę.";
        return "";
    }

}

/// <summary>Numer wersji do pokazania (z dopiskiem "test" w wydaniu testowym — patrz InformationalVersion w csproj).</summary>
public static class AppInfo
{
    public static string Label
    {
        get
        {
            var asm = typeof(AppInfo).Assembly;
            var info = (System.Reflection.AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(asm, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
            var s = info?.InformationalVersion ?? "";
            int plus = s.IndexOf('+');   // SDK dokleja "+<commit>"
            if (plus >= 0) s = s.Substring(0, plus);
            if (s != "") return s;
            var v = asm.GetName().Version ?? new Version(0, 0);
            return v.Build > 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}";
        }
    }

    public static bool IsTest => Label.IndexOf("test", StringComparison.OrdinalIgnoreCase) >= 0;

    public static Version Number
    {
        get { var v = typeof(AppInfo).Assembly.GetName().Version ?? new Version(0, 0); return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }
    }
}
