using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using TableUp;

/// <summary>
/// Słowniki interfejsu: działanie Lang.cs oraz zgodność plików lang\pl, lang\en i kodu.
/// Kod przeglądany jest jako tekst, stąd wymaganie: klucz jako pełny literał w Lang.S / Lang.N / Lang.Key / {local:Tr …}.
/// </summary>
static class LangTests
{
    public static void Run(Action<string, string, string> check)
    {
        Engine(check);
        Choice(check);
        Files(check);
    }

    static Lang.Pack Pack(string code, string text) => new(code, Lang.Parse(text).ToDictionary(k => k.Key, k => k.Value));

    // ---------- działanie ----------

    static void Engine(Action<string, string, string> check)
    {
        var pl = Pack("pl", """
            # komentarz
            a.save = Zapisz
            a.multi = pierwszy\n„drugi” = %TEMP%\\nowy\s
            a.two = {1} i {0:0.0}
            a.click = Kliknij „{@a.save}” ({0})
            a.onlyPl = tylko polski, {@a.save}
            a.brace = {{0}}
            a.loop = {@a.loop}
            a.tables[one] = {0} tabela{1}
            a.tables[few] = {0} tabele{1}
            a.tables[many] = {0} tabel{1}
            a.rows[one] = {0} wiersz
            a.rows[few] = {0} wiersze
            a.rows[many] = {0} wierszy
            """);
        var en = Pack("en", """
            a.save = Save
            a.click = Click “{@a.save}” ({0})
            a.tables[one] = {0} table{1}
            a.tables[other] = {0} tables{1}
            """);
        Lang.Pack[] onlyPl = [pl], both = [en, pl];

        check("Lang: znaki specjalne", "pierwszy\n„drugi” = %TEMP%\\nowy ", Lang.Text(onlyPl, "a.multi", []));
        check("Lang: nawias klamrowy", "{0}", Lang.Text(onlyPl, "a.brace", []));
        check("Lang: przycisk w tekście", "Kliknij „Zapisz” (x)", Lang.Text(onlyPl, "a.click", ["x"]));
        check("Lang: przycisk w tekście en", "Click “Save” (x)", Lang.Text(both, "a.click", ["x"]));
        check("Lang: brak tłumaczenia -> polski", "tylko polski, Save", Lang.Text(both, "a.onlyPl", []));
        check("Lang: brak tłumaczenia liczby -> polski", "3 wiersze", Lang.Plural(both, "a.rows", 3, []));
        check("Lang: brak klucza -> klucz", "a.nic", Lang.Text(both, "a.nic", []));
        check("Lang: brak klucza liczby -> klucz", "a.nic", Lang.Plural(both, "a.nic", 1, []));
        check("Lang: za mało parametrów — bez wyjątku", "{1} i {0:0.0}", Lang.Text(onlyPl, "a.two", [1]));
        check("Lang: parametr null", "Kliknij „Zapisz” ()", Lang.Text(onlyPl, "a.click", null));
        check("Lang: zapętlone odwołanie — bez wyjątku", "True", (Lang.Text(onlyPl, "a.loop", []).Length > 0).ToString());

        // te same formy co dotychczasowe Pl() w MainWindow.xaml.cs i Notify.cs
        foreach (var (n, word) in new[] { (0, "tabel"), (1, "tabela"), (2, "tabele"), (4, "tabele"), (5, "tabel"), (12, "tabel"), (14, "tabel"),
                                          (21, "tabel"), (22, "tabele"), (112, "tabel"), (122, "tabele") })
            check($"Lang.N pl {n}", $"{n} {word}!", Lang.Plural(onlyPl, "a.tables", n, ["!"]));
        foreach (var (n, word) in new[] { (0, "tables"), (1, "table"), (2, "tables"), (21, "tables") })
            check($"Lang.N en {n}", $"{n} {word}!", Lang.Plural(both, "a.tables", n, ["!"]));

        // format liczb: z kultury Windows, jak $"…" — nie z języka napisów; sam Lang kultury nie zmienia
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pl-PL");
            var ui = CultureInfo.CurrentUICulture;
            check("Lang: liczby wg Windows", "x i 1,5", Lang.Text(both, "a.two", [1.5, "x"]));
            Lang.Text(Lang.MakeChain("en"), "ribbon.new", []);
            Lang.Set("en");
            check("Lang: kultura bez zmian", $"pl-PL {ui.Name}", $"{CultureInfo.CurrentCulture.Name} {CultureInfo.CurrentUICulture.Name}");
        }
        finally { CultureInfo.CurrentCulture = was; Lang.Set(Lang.Default); }

        check("Lang: wstążka pl z zasobów", "Zmienione w Excelu: 4", Lang.Text(Lang.MakeChain("pl"), "ribbon.status.changed", [4]));
        check("Lang: wstążka en z zasobów", "Changed in Excel: 4", Lang.Text(Lang.MakeChain("en"), "ribbon.status.changed", [4]));
    }

    // ---------- wybór języka ----------

    static void Choice(Action<string, string, string> check)
    {
        const int PL = 0x415, EN = 0x409, RU = 0x419;
        void Pick(string name, string expected, string? choice, int windows, params int[] cads) =>
            check("Język: " + name, expected, Lang.Pick(choice, windows, cads));

        Pick("wybór en przy polskim Windows i CAD", "en", "en", PL, PL);
        Pick("wybór pl przy angielskim Windows i CAD", "pl", "pl", EN, EN);
        Pick("auto: Windows pl, CAD en", "pl", "auto", PL, EN);
        Pick("auto: Windows en, CAD pl", "pl", "auto", EN, PL);
        Pick("auto: Windows ru, jeden z kilku CAD pl", "pl", "auto", RU, RU, EN, PL);
        Pick("auto: Windows ru, CAD ru", "en", "auto", RU, RU);
        Pick("auto: Windows en, bez CAD", "en", "auto", EN);
        Pick("auto: Windows pl, bez CAD", "pl", "auto", PL);
        Pick("auto: nic nie wiadomo", "en", "auto", 0);
        Pick("bez wyboru = auto", "pl", null, PL);
        Pick("nieznany wpis = auto", "en", "de", RU);
        check("Język CAD: ACAD-4101:415", "415", Lang.ProductLcid("ACAD-4101:415").ToString("X"));
        check("Język CAD: LT, ACADLT-E001:419", "419", Lang.ProductLcid("ACADLT-E001:419").ToString("X"));
        check("Język CAD: inny klucz", "0", (Lang.ProductLcid("InstalledProducts") + Lang.ProductLcid("ACAD-1:xyz")).ToString());

        // własny folder tymczasowy, nie %LOCALAPPDATA%\TABLEUP
        var dir = Path.Combine(Path.GetTempPath(), "tableup_test_lang_" + Guid.NewGuid().ToString("N"));
        try
        {
            check("language.txt: nie ma pliku", "auto", Lang.ReadChoice(dir));
            check("language.txt: zapis", "True", Lang.SaveChoice("en", dir).ToString());
            check("language.txt: odczyt", "en", Lang.ReadChoice(dir));
            check("language.txt: samo słowo, bez BOM (czyta go LISP)", "656E", Convert.ToHexString(File.ReadAllBytes(Path.Combine(dir, "language.txt"))));
            check("language.txt: tylko nasze pliki", "language.txt,language_auto.txt", string.Join(",", Directory.GetFiles(dir).Select(Path.GetFileName)));
            Lang.SaveChoice("auto", dir);
            check("language.txt: auto", "auto", File.ReadAllText(Path.Combine(dir, "language.txt")));
            File.WriteAllText(Path.Combine(dir, "language.txt"), " PL\r\n");
            check("language.txt: spacje i wielkie litery", "pl", Lang.ReadChoice(dir));
            File.WriteAllText(Path.Combine(dir, "language.txt"), "de");
            check("language.txt: nieznany język = auto", "auto", Lang.ReadChoice(dir));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        if (!Lang.ChoiceEnabled)
        {
            Lang.Set("en");
            check("Wybór wyłączony: zawsze polski", "pl Nowa tabela", Lang.Current + " " + Lang.S("ribbon.new"));
        }
    }

    // ---------- pliki słownika i kod ----------

    sealed record Entry(string Part, string Key, string Form, string Text);

    static string SrcDir([CallerFilePath] string me = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(me)!, ".."));

    static void Files(Action<string, string, string> check)
    {
        var src = SrcDir();
        var errors = new List<string>();
        var pl = ReadFiles(src, "pl", errors);
        var en = ReadFiles(src, "en", errors);
        Compare(pl, en, errors);
        var used = Usage(src, pl, errors);
        foreach (var k in pl.Select(e => e.Key).Distinct().Where(k => !used.Contains(k)))
            errors.Add($"{k}: nieużywany klucz");

        foreach (var e in errors) check("Słownik: " + e, "", "błąd");
        if (errors.Count == 0) check($"Słownik: {pl.Count} tekstów pl, {en.Count} en, kluczy w kodzie {used.Count}", "", "");
    }

    static List<Entry> ReadFiles(string src, string code, List<string> errors)
    {
        var all = new List<Entry>();
        foreach (var f in Directory.GetFiles(Path.Combine(src, "TableUp", "lang", code), "*.txt").OrderBy(f => f))
        {
            var part = Path.GetFileNameWithoutExtension(f);
            var bad = new List<string>();
            foreach (var kv in Lang.Parse(File.ReadAllText(f), bad))
            {
                var m = Regex.Match(kv.Key, @"^([a-z][A-Za-z0-9]*(?:\.[a-z][A-Za-z0-9]*)+)(?:\[([a-z]+)\])?$");
                if (!m.Success) { bad.Add($"{kv.Key}: zły zapis klucza"); continue; }
                var e = new Entry(part, m.Groups[1].Value, m.Groups[2].Value, kv.Value);
                // klucz zaczyna się od nazwy pliku — dwie osoby nie użyją tego samego klucza w różnych plikach
                if (!e.Key.StartsWith(part + ".", StringComparison.Ordinal)) bad.Add($"{kv.Key}: klucz musi zaczynać się od \"{part}.\"");
                if (all.Any(x => x.Key == e.Key && x.Form == e.Form)) bad.Add($"{kv.Key}: powtórzony klucz");
                if (e.Text == "") bad.Add($"{kv.Key}: pusty tekst");
                if (code != "pl" && Regex.IsMatch(e.Text, "[ąćęłńóśźżĄĆĘŁŃÓŚŹŻ„]")) bad.Add($"{kv.Key}: polskie znaki w tłumaczeniu");
                all.Add(e);
            }
            errors.AddRange(bad.Select(b => $"{code}\\{part}.txt: {b}"));
        }
        var chain = new[] { new Lang.Pack(code, all.GroupBy(Full).ToDictionary(g => g.Key, g => g.First().Text)) };
        foreach (var e in all)
        {
            foreach (Match m in Lang.Ref.Matches(e.Text))
            {
                var target = all.FirstOrDefault(x => x.Key == m.Groups[1].Value && x.Form == "");
                if (target == null) errors.Add($"{code}: {Full(e)}: nie ma klucza {m.Value}");
                else if (target.Text.Contains('{') || target.Text.Contains('\n')) errors.Add($"{code}: {Full(e)}: {m.Value} musi być prostym napisem (bez parametrów, odwołań i \\n)");
            }
            try { _ = string.Format(Lang.Expand(chain, e.Text), Enumerable.Repeat((object)"x", 10).ToArray()); }
            catch (FormatException) { errors.Add($"{code}: {Full(e)}: zły zapis {{0}} (nawias w tekście piszemy podwójnie)"); }
        }
        foreach (var g in all.GroupBy(e => e.Key))
        {
            var forms = g.Select(e => e.Form).ToList();
            if (forms.All(f => f == "")) continue;
            if (!forms.OrderBy(f => f).SequenceEqual(Lang.Forms(code).OrderBy(f => f)))
                errors.Add($"{code}: {g.Key}: formy liczby [{string.Join(", ", forms)}], a mają być [{string.Join(", ", Lang.Forms(code))}]");
        }
        return all;
    }

    static string Full(Entry e) => e.Form == "" ? e.Key : $"{e.Key}[{e.Form}]";

    /// <summary>Numery parametrów klucza; przy odmianie — ze wszystkich form razem ("jedna tabela" może nie mieć {0}).</summary>
    static SortedSet<int> Params(IEnumerable<Entry> entries, string key) =>
        new(entries.Where(e => e.Key == key).SelectMany(e => Regex.Matches(e.Text.Replace("{{", "").Replace("}}", ""), @"\{(\d+)[^{}]*\}")).Select(m => int.Parse(m.Groups[1].Value)));

    static void Compare(List<Entry> pl, List<Entry> en, List<string> errors)
    {
        // część bez pliku en = jeszcze nietłumaczona (krok 1); po włączeniu wyboru języka musi być wszystko
        var parts = en.Select(e => e.Part).ToHashSet();
        foreach (var p in pl.Select(e => e.Part).Distinct().Where(p => !parts.Contains(p)))
        {
            if (Lang.ChoiceEnabled) errors.Add($"brak en\\{p}.txt, a wybór języka jest włączony");
            else Console.WriteLine($"UWAGA słownik: {p} — jeszcze bez angielskiego");
        }
        var enKeys = en.Select(e => e.Key).ToHashSet();
        var plKeys = pl.Select(e => e.Key).ToHashSet();
        foreach (var k in pl.Where(e => parts.Contains(e.Part)).Select(e => e.Key).Distinct().Where(k => !enKeys.Contains(k))) errors.Add($"{k}: brak w en");
        foreach (var k in enKeys.Where(k => !plKeys.Contains(k))) errors.Add($"{k}: jest w en, nie ma w pl");
        foreach (var k in enKeys.Where(plKeys.Contains))
        {
            string a = string.Join(",", Params(pl, k)), b = string.Join(",", Params(en, k));
            if (a != b) errors.Add($"{k}: inne parametry, pl {{{a}}}, en {{{b}}}");
            if (pl.Any(e => e.Key == k && e.Form == "") != en.Any(e => e.Key == k && e.Form == "")) errors.Add($"{k}: odmiana przez liczbę tylko w jednym języku");
            // Glyphs.Inline zamienia pierwszy znak ⟳ / ✓ na ikonę
            foreach (var c in "⟳✓")
                if (pl.Any(e => e.Key == k && e.Text.StartsWith(c)) != en.Any(e => e.Key == k && e.Text.StartsWith(c)))
                    errors.Add($"{k}: znak {c} musi być pierwszy w obu językach");
        }
    }

    /// <summary>Klucze użyte w kodzie, XAML i odwołaniach {@…}; przy okazji: czy są w słowniku i czy zgadza się liczba parametrów.</summary>
    static HashSet<string> Usage(string src, List<Entry> pl, List<string> errors)
    {
        var used = pl.SelectMany(e => Lang.Ref.Matches(e.Text)).Select(m => m.Groups[1].Value).ToHashSet();
        var plain = pl.Where(e => e.Form == "").Select(e => e.Key).ToHashSet();
        var plural = pl.Where(e => e.Form != "").Select(e => e.Key).ToHashSet();

        var sep = Path.DirectorySeparatorChar;
        foreach (var f in new[] { "TableUp", "TableUp.Cad", "TableUp.Cad.Loader", "tools" }
                     .SelectMany(d => Directory.GetFiles(Path.Combine(src, d), "*.*", SearchOption.AllDirectories))
                     .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains($"{sep}bin{sep}") && !f.Contains($"{sep}obj{sep}")
                                 && Path.GetFileName(f) is not ("Lang.cs" or "Tr.cs")))
        {
            var where = Path.GetFileName(f);
            var text = File.ReadAllText(f);
            if (f.EndsWith(".xaml"))
            {
                foreach (Match m in Regex.Matches(text, @"\{local:Tr\b\s*([^}]*)\}"))
                {
                    var k = m.Groups[1].Value.Trim();
                    used.Add(k);
                    if (!plain.Contains(k)) errors.Add($"{where}: nie ma klucza {k}");
                    else if (Params(pl, k).Count > 0) errors.Add($"{where}: {k} ma parametry — ustaw tekst w kodzie");
                }
                continue;
            }
            text = string.Join("\n", text.Split('\n').Select(l => l.TrimStart().StartsWith("//") ? "" : l));
            foreach (Match m in Regex.Matches(text, @"\bLang\.(S|N|Key)\s*\("))
            {
                var kind = m.Groups[1].Value;
                int line = text.AsSpan(0, m.Index).Count('\n') + 1;
                var args = Arguments(text, m.Index + m.Length);
                var lit = Regex.Match(args.Count > 0 ? args[0] : "", "^\"([^\"\\\\]+)\"$");
                if (!lit.Success)
                {
                    // Lang.S(zmienna) wolno — jej klucze są zaznaczone Lang.Key("…")
                    if (kind == "Key" || args.Count == 0 || args[0].Contains('"')) errors.Add($"{where}:{line}: klucz musi być pełnym literałem \"…\"");
                    continue;
                }
                var k = lit.Groups[1].Value;
                used.Add(k);
                bool known = kind == "N" ? plural.Contains(k) : kind == "S" ? plain.Contains(k) : plain.Contains(k) || plural.Contains(k);
                if (!known)
                {
                    errors.Add($"{where}:{line}: " + (plain.Contains(k) || plural.Contains(k) ? $"{k}: Lang.S jest dla zwykłego tekstu, Lang.N dla odmiany przez liczbę" : $"nie ma klucza {k}"));
                    continue;
                }
                if (kind == "Key") continue;
                // S: {0}…; N: {0} to sama liczba, dalsze parametry od {1}
                var want = Params(pl, k);
                if (kind == "N") want.Add(0);
                int given = args.Count - 1;
                if (!want.SequenceEqual(Enumerable.Range(0, given))) errors.Add($"{where}:{line}: {k}: podano parametrów {given}, w słowniku {{{string.Join(",", want)}}}");
            }
        }
        return used;
    }

    /// <summary>Argumenty wywołania od pozycji za "(": podział po przecinkach poza nawiasami i napisami.</summary>
    static List<string> Arguments(string s, int i)
    {
        var res = new List<string>();
        int depth = 0, start = i;
        for (; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '"')
            {
                bool verbatim = s[i - 1] == '@' || (i > 1 && s[i - 1] == '$' && s[i - 2] == '@');
                for (i++; i < s.Length && s[i] != '"'; i++) if (s[i] == '\\' && !verbatim) i++;
            }
            else if (c == '\'') { for (i++; i < s.Length && s[i] != '\''; i++) if (s[i] == '\\') i++; }
            else if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}')
            {
                if (depth-- > 0) continue;
                if (s[start..i].Trim() != "") res.Add(s[start..i].Trim());
                return res;
            }
            else if (c == ',' && depth == 0) { res.Add(s[start..i].Trim()); start = i + 1; }
        }
        return res;
    }
}
