using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TableUp;

/// <summary>
/// Teksty interfejsu w języku użytkownika. Słowniki: lang\pl\*.txt i lang\en\*.txt, wbudowane w każdy zestaw (lang\Lang.props),
/// więc bez osobnych plików obok programu i tak samo w TableUp.exe, wtyczce i jej ładowaczu (net8 i net48).
///
///   Lang.S("main.save")                 — tekst
///   Lang.S("main.found", file, count)   — z parametrami {0}, {1}…
///   Lang.N("main.tables", n)            — odmiana przez liczbę ({0} = n, dalsze parametry od {1})
///   {local:Tr main.save}                — w XAML (Tr.cs)
///
/// Klucz zawsze jako pełny literał — testy (LangTests.cs) szukają kluczy w kodzie. Brak tłumaczenia = tekst polski, brak i jego = sam klucz.
/// CurrentCulture / CurrentUICulture nie ruszamy: od nich zależy format liczb w tabelach, a we wtyczce to wątek samego AutoCAD.
/// Plik nie zależy od reszty programu (w TableUp.Cad.Loader nie ma np. Settings.cs i Setup.cs) ani od WPF.
/// </summary>
public static class Lang
{
    /// <summary>Wybór języka włączony? Dopóki tłumaczenie niepełne — false: program zawsze po polsku, bez względu na language.txt i Windows
    /// (inaczej byłaby mieszanka języków). Po włączeniu testy wymagają pełnego słownika angielskiego.</summary>
    public static readonly bool ChoiceEnabled = true;

    public const string Default = "pl";
    public const string Auto = "auto";
    const string ResourcePrefix = "TABLEUP.lang.";

    // ---------- teksty ----------

    public static string S(string key, params object?[] args) => Text(Chain, key, args);

    /// <summary>Tekst odmieniany przez liczbę: w słowniku klucz[one], klucz[few], klucz[many] (angielski: [one], [other]).</summary>
    public static string N(string key, int n, params object?[] args) => Plural(Chain, key, n, args);

    /// <summary>Klucz zapamiętany w danych (np. tablica kolorów), a tekst brany dopiero przy pokazaniu: Lang.S(zmienna).
    /// Nic nie robi — zaznacza literał jako klucz słownika, żeby testy go znalazły.</summary>
    public static string Key(string key) => key;

    // ---------- język ----------

    static volatile Pack[]? _chain;

    /// <summary>Język w użyciu: "pl" / "en".</summary>
    public static string Current => Chain[0].Code;

    static Pack[] Chain => _chain ??= MakeChain(ChoiceEnabled ? Resolve(Forced ?? ReadChoice()) : Default);

    /// <summary>Zmiana języka od razu w tym procesie ("auto" / "pl" / "en"). Nie zapisuje pliku — SaveChoice.
    /// Przy wyłączonym wyborze nic nie robi.</summary>
    public static void Set(string choice)
    {
        if (ChoiceEnabled) _chain = MakeChain(Resolve(choice));
    }

    /// <summary>Język wymuszony na czas testów i zrzutów ekranu: zmienna środowiskowa TABLEUP_LANG (pl / en).</summary>
    static string? Forced => Environment.GetEnvironmentVariable("TABLEUP_LANG") is { Length: > 0 } v ? Valid(v) : null;

    /// <summary>"auto" -> język komputera (sprawdzany raz na proces), wybór użytkownika bez zmian.</summary>
    static string Resolve(string choice) => Valid(choice) is var c && c == Auto ? AutoLanguage.Value : c;

    static readonly Lazy<string> AutoLanguage = new(() => Pick(Auto, UserUiLanguage(), CadLanguages()));

    /// <summary>Zasada wyboru, bez czytania systemu. Wybór użytkownika pl / en jest zawsze główny; inaczej polski, gdy polski jest Windows
    /// albo choć jeden zainstalowany AutoCAD, w pozostałych przypadkach angielski. Języki jako LCID (0x415 = polski).</summary>
    internal static string Pick(string? choice, int windowsLcid, IEnumerable<int> cadLcids) =>
        Valid(choice) is var c && c != Auto ? c : IsPolish(windowsLcid) || cadLcids.Any(IsPolish) ? "pl" : "en";

    static bool IsPolish(int lcid) => (lcid & 0x3FF) == 0x15;   // LANG_POLISH

    static string Valid(string? choice) => (choice ?? "").Trim().ToLowerInvariant() is "pl" or "en" ? choice!.Trim().ToLowerInvariant() : Auto;

    // osobny plik, nie settings.txt: Setup.Old.cs przenosi ustawienia UPDTABLE tylko wtedy, gdy settings.txt jeszcze nie ma
    static string ChoiceFile(string? dir) =>
        Path.Combine(dir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TABLEUP"), "language.txt");

    /// <summary>Zapisany wybór: "auto" / "pl" / "en"; bez pliku albo z nieznanym wpisem — "auto".</summary>
    public static string ReadChoice(string? dir = null)
    {
        try { var f = ChoiceFile(dir); return File.Exists(f) ? Valid(File.ReadAllText(f)) : Auto; }
        catch { return Auto; }
    }

    /// <summary>Zapis samego słowa, bez BOM — plik czyta też LISP.</summary>
    /// <returns>false = nie udało się zapisać</returns>
    public static bool SaveChoice(string choice, string? dir = null)
    {
        try
        {
            var f = ChoiceFile(dir);
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, Valid(choice));
            // wynik "auto" dla LISP: tableup.lsp nie powtarza zasady (Windows, rejestr), tylko czyta gotowe słowo
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(f)!, "language_auto.txt"), AutoLanguage.Value);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Język samego Windows (nie CurrentUICulture — tę AutoCAD może zmienić); 0 = nie wiadomo.</summary>
    static int UserUiLanguage()
    {
        try { return GetUserDefaultUILanguage(); } catch { return 0; }
    }

    [DllImport("kernel32.dll")]
    static extern ushort GetUserDefaultUILanguage();

    /// <summary>Języki zainstalowanych AutoCAD, które TableUp obsługuje (LT 2024+ = R30, pełny 2015+ = R20 — jak w Setup.cs).
    /// Klucz produktu kończy się językiem: HKLM\SOFTWARE\Autodesk\AutoCAD\R24.0\ACAD-4101:415. Błąd rejestru = brak wpisów.</summary>
    static List<int> CadLanguages()
    {
        var res = new List<int>();
        foreach (var (key, min) in new[] { (@"SOFTWARE\Autodesk\AutoCAD", 20), (@"SOFTWARE\Autodesk\AutoCAD LT", 30) })
            try
            {
                using var root = Registry.LocalMachine.OpenSubKey(key);
                if (root == null) continue;
                foreach (var rel in root.GetSubKeyNames())
                {
                    if (!int.TryParse(rel.TrimStart('R').Split('.')[0], out int r) || r < min) continue;
                    using var rk = root.OpenSubKey(rel);
                    if (rk != null) res.AddRange(rk.GetSubKeyNames().Select(ProductLcid).Where(l => l != 0));
                }
            }
            catch { }
        return res;
    }

    /// <summary>"ACAD-4101:415" -> 0x415; inny klucz -> 0.</summary>
    internal static int ProductLcid(string product)
    {
        int i = product.LastIndexOf(':');
        return i > 0 && int.TryParse(product.Substring(i + 1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int l) ? l : 0;
    }

    // ---------- słownik (internal: sprawdzane w TableUp.Tests) ----------

    internal sealed class Pack(string code, Dictionary<string, string> texts)
    {
        public readonly string Code = code;
        public readonly Dictionary<string, string> Texts = texts;
    }

    static readonly ConcurrentDictionary<string, Pack> Packs = new();

    /// <summary>Wybrany język, za nim polski — na wypadek braku tłumaczenia.</summary>
    internal static Pack[] MakeChain(string code)
    {
        var first = Packs.GetOrAdd(code, Load);
        return code == Default ? [first] : [first, Packs.GetOrAdd(Default, Load)];
    }

    static Pack Load(string code)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        var asm = typeof(Lang).Assembly;
        foreach (var name in asm.GetManifestResourceNames())
        {
            if (!name.StartsWith(ResourcePrefix + code + ".", StringComparison.Ordinal)) continue;
            using var r = new StreamReader(asm.GetManifestResourceStream(name)!, Encoding.UTF8);
            foreach (var kv in Parse(r.ReadToEnd())) d[kv.Key] = kv.Value;
        }
        return new Pack(code, d);
    }

    /// <summary>Wiersze "klucz = tekst"; # na początku = komentarz. W tekście: \n nowy wiersz, \s spacja (na brzegu), \\ ukośnik.
    /// Powtórzone klucze zwraca wszystkie — wykrywa je test.</summary>
    internal static List<KeyValuePair<string, string>> Parse(string text, List<string>? errors = null)
    {
        var res = new List<KeyValuePair<string, string>>();
        int no = 0;
        foreach (var raw in text.Split('\n'))
        {
            no++;
            var line = raw.Trim();
            if (line == "" || line[0] == '#') continue;
            int i = line.IndexOf('=');
            if (i <= 0) { errors?.Add($"wiersz {no}: brak \"klucz = tekst\""); continue; }
            res.Add(new(line.Substring(0, i).TrimEnd(), Unescape(line.Substring(i + 1).TrimStart(), no, errors)));
        }
        return res;
    }

    static string Unescape(string s, int no, List<string>? errors)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\') { sb.Append(s[i]); continue; }
            char c = i + 1 < s.Length ? s[i + 1] : '\0';
            if (c is 'n' or 's' or '\\') { sb.Append(c == 'n' ? '\n' : c == 's' ? ' ' : '\\'); i++; }
            else { sb.Append('\\'); errors?.Add($"wiersz {no}: nieznany znak po \\ (ukośnik w tekście piszemy podwójnie)"); }
        }
        return sb.ToString();
    }

    internal static string Text(Pack[] chain, string key, object?[]? args)
    {
        foreach (var p in chain)
            if (p.Texts.TryGetValue(key, out var t)) return Format(Expand(chain, t), args);
        return key;
    }

    internal static string Plural(Pack[] chain, string key, int n, object?[]? args)
    {
        var all = new object?[] { n }.Concat(args ?? [null]).ToArray();
        foreach (var p in chain)
            if (p.Texts.TryGetValue(key + "[" + Form(p.Code, n) + "]", out var t)) return Format(Expand(chain, t), all);
        return key;
    }

    /// <summary>Formy liczby w języku — każda musi być w słowniku.</summary>
    internal static string[] Forms(string code) => code == "pl" ? ["one", "few", "many"] : ["one", "other"];

    /// <summary>Polski: 1 tabela, 2–4 tabele, 5+ tabel (12–14 też "tabel"). Pozostałe: 1 / reszta.</summary>
    internal static string Form(string code, int n) =>
        n == 1 ? "one" : code != "pl" ? "other" : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? "few" : "many";

    internal static readonly Regex Ref = new(@"\{@([^{}]*)\}");

    /// <summary>{@klucz} = tekst innego klucza, zwykle napis przycisku: tekst i przycisk zawsze się zgadzają.</summary>
    internal static string Expand(Pack[] chain, string text, int depth = 0)
    {
        if (depth > 4 || text.IndexOf("{@", StringComparison.Ordinal) < 0) return text;
        return Ref.Replace(text, m =>
        {
            foreach (var p in chain)
                if (p.Texts.TryGetValue(m.Groups[1].Value, out var t)) return Expand(chain, t, depth + 1);
            return m.Groups[1].Value;
        });
    }

    /// <summary>Liczby formatowane jak w $"…" (kultura Windows), niezależnie od języka napisów. Nawias { w tekście piszemy {{.</summary>
    static string Format(string text, object?[]? args)
    {
        if (text.IndexOf('{') < 0 && text.IndexOf('}') < 0) return text;
        try { return string.Format(text, args ?? [null]); }
        catch (FormatException) { return text; }
    }
}
