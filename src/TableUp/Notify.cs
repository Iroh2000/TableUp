using System.IO;
using System.Runtime.InteropServices;

namespace TableUp;

/// <summary>
/// Powiadomienie po otwarciu rysunku: czy tabele mają nowe dane w Excelu albo problem z plikiem.
/// LT: LISP przy wczytaniu rysunku zapisuje listę tabel (bez treści komórek) i uruchamia "TableUp.exe --notify <lista>"
/// bez czekania — CAD pracuje dalej, Excel czytany w osobnym procesie. Wtyczka: to samo w tle w procesie AutoCAD.
/// Porównanie tylko po odcisku (tabele zapisane już przez TABLEUP); tabel bez odcisku tu nie sprawdzamy (trzeba by czytać komórki z rysunku).
/// </summary>
public static class Notify
{
    public sealed class Result
    {
        public int Tables, Stale, Problems;
        public readonly List<string> Names = new();
        public bool Any => Stale + Problems > 0;
    }

    public static Result Check(IEnumerable<LinkItem> items, string dwgDir)
    {
        var r = new Result();
        using var books = new Books();
        foreach (var it in items.Where(i => !i.Orphan))
        {
            r.Tables++;
            try
            {
                it.Check(books, dwgDir, growth: false);
                if (it.Problem != "") { r.Problems++; r.Names.Add(it.Title + " — " + it.Problem); continue; }
                if (it.Hash == "" && it.DwgCells == null) continue;
                var (stale, _) = it.CompareWithDwg(books.Model(it.Path, it.Sheet));
                if (stale) { r.Stale++; r.Names.Add(it.Title); }
            }
            catch { }
        }
        return r;
    }

    public static string Text(Result r)
    {
        var parts = new List<string>();
        if (r.Stale > 0) parts.Add(Pl(r.Stale, "tabela ma", "tabele mają", "tabel ma") + " nowe dane w Excelu");
        if (r.Problems > 0) parts.Add(Pl(r.Problems, "tabela ma", "tabele mają", "tabel ma") + " problem z plikiem Excel");
        var s = string.Join(", ", parts) + ".";
        var shown = r.Names.Take(4).ToList();
        if (shown.Count > 0) s += "\n• " + string.Join("\n• ", shown) + (r.Names.Count > shown.Count ? $"\n… i {r.Names.Count - shown.Count} więcej" : "");
        return s;
    }

    static string Pl(int n, string one, string few, string many) =>
        $"{n} " + (n == 1 ? one : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? few : many);

    // ---------- nowa wersja w folderze instalacji (zwykle serwer) ----------

    /// <summary>Numer nowszej wersji w folderze, z którego zainstalowano program (Settings.Source), albo null.
    /// Czyta tylko numer wersji TableUp.exe; serwer niedostępny / wolny — null po timeoutMs, bez czekania dłużej.</summary>
    public static string? NewerVersion(int timeoutMs = 4000)
    {
        var src = Settings.Source;
        if (src == "") return null;
        var exe = Path.Combine(src, "TableUp.exe");
        var job = Task.Run(() =>
        {
            try
            {
                if (!File.Exists(exe)) return null;
                var fv = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe);
                return new[] { fv.FileVersion ?? "", fv.ProductVersion ?? "" };
            }
            catch { return null; }
        });
        if (!job.Wait(timeoutMs) || job.Result is not { } r || !Version.TryParse(r[0], out var v)) return null;
        var nv = new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        if (nv <= AppInfo.Number) return null;
        var label = r[1].Split('+')[0];
        return label != "" ? label : $"{nv.Major}.{nv.Minor}.{nv.Build}";
    }

    public static string UpdateExe => Path.Combine(Settings.Source, "TableUp.exe");

    /// <summary>Sprawdzenie przy otwarciu rysunku: włączone w ustawieniach i dziś jeszcze nie było.</summary>
    public static bool UpdateDue() { Settings.Reload(); return Settings.UpdateCheck && Settings.Source != "" && Settings.UpdateChecked != Settings.Today; }

    public static string UpdateText(string label) =>
        $"Na serwerze jest nowa wersja TableUp {label} (masz {AppInfo.Label}).\nZamknij AutoCAD (zapisz rysunki) i kliknij „Aktualizuj…”.";

    public static void RunInstaller()
    {
        // --update-wait: instalator czeka, aż użytkownik zamknie AutoCAD, i sam aktualizuje (SetupWindow.StartWaiting)
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(UpdateExe, "--update-wait") { UseShellExecute = true }); }
        catch (Exception ex) { System.Windows.MessageBox.Show("Nie można uruchomić instalatora:\n" + ex.Message, "TableUp"); }
    }

    /// <summary>Motyw okienka: ustawienie użytkownika, przy "auto" — motyw CAD (0 = ciemny), a bez niego — Windows.</summary>
    public static bool Dark(int cadTheme)
    {
        return Skins.Current(cadTheme).Dark;   // skórka (motyw) z ustawień; "auto" — jak AutoCAD / Windows
    }

    public static bool WindowsDark()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    // ---------- LT: TableUp.exe --notify <lista> ----------

    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, ref COPYDATASTRUCT l, uint flags, uint timeout, out IntPtr result);
    [StructLayout(LayoutKind.Sequential)] struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

    /// <summary>Komenda wpisana do linii poleceń CAD (jak przyciski panelu LT) — tylko gdy CAD nie wykonuje teraz polecenia.</summary>
    public static bool SendCommand(IntPtr cad, string s)
    {
        if (cad == IntPtr.Zero || !IsWindow(cad)) return false;
        try
        {
            var busy = Path.Combine(Path.GetTempPath(), "tableup_ltpanel_busy.txt");
            if (File.Exists(busy) && File.ReadAllText(busy).Trim() == "1") return false;
        }
        catch { }
        var p = Marshal.StringToHGlobalUni(s);
        try
        {
            var cds = new COPYDATASTRUCT { dwData = new IntPtr(1), cbData = (s.Length + 1) * 2, lpData = p };
            return SendMessageTimeout(cad, 0x004A, IntPtr.Zero, ref cds, 0x0002, 5000, out _) != IntPtr.Zero;
        }
        finally { Marshal.FreeHGlobal(p); }
    }
}
