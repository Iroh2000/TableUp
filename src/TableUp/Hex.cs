using System.Text;
using System.Text.RegularExpressions;

namespace TableUp;

/// <summary>Odkodowanie pól z LISP-a zapisanych jako cyfry szesnastkowe (patrz tup:hexenc w tableup.lsp) —
/// obejście utraty znaków spoza ASCII (np. polskich "ż", "ą") w AutoLISP na starszym AutoCAD (2015, rosyjska
/// lokalizacja): AutoLISP trzyma je poprawnie jako bajty kodowania RYSUNKU ($DWGCODEPAGE), ale traci je przy
/// każdym wyjściu na zewnątrz (plik, wiersz poleceń exe) — bo tam konwertowane są przez kodowanie SYSTEMU,
/// nie rysunku. LISP koduje takie pola jako hex (czysty ASCII, nic go nie psuje), tu dekodujemy z powrotem,
/// znając właściwą stronę kodową (patrz Codepage).
/// Wtyczka .NET dla pełnego AutoCAD 2021+ (TableUp.Cad) nic nie koduje — jej pola to już poprawny Unicode,
/// dlatego dekodujemy tylko to, co faktycznie wygląda jak taki hex (same cyfry 0-9A-F, długość podzielna przez 4).</summary>
public static class Hex
{
    static bool _registered;

    /// <summary>Strona kodowa rysunku (z $DWGCODEPAGE, np. "ANSI_1250" -&gt; 1250) — LISP podaje ją raz na uruchomienie
    /// (--codepage / nagłówek panelu); dopóki nie przyjdzie, dekodowanie i tak nic nie zepsuje (patrz Looks).</summary>
    public static int Codepage = 1252;

    /// <summary>Znacznik pola zakodowanego przez LISP (tup:hexf). Bez niego pole jest zwykłym tekstem — np. z wtyczki
    /// pełnego AutoCAD, gdzie arkusz "2024" czy "BEEF" też wygląda jak cyfry szesnastkowe i nie może być dekodowany.</summary>
    public const string Mark = "@h:";

    /// <summary>T, gdy LISP po drugiej stronie to stary, bajtowy AutoLISP (pełny AutoCAD 2015-2020, R20-R23) —
    /// patrz tup:oldlisp. Ustawiane z argumentu --legacy. Gdy fałsz (LT, pełny AutoCAD 2021+ — zawsze Unicode
    /// AutoLISP), Encode nic nie robi: (open ... "utf8") po stronie LISP tam i tak poprawnie dekoduje zwykły tekst.</summary>
    public static bool Legacy;

    /// <summary>Koduje pole, które LISP odczyta z powrotem (NAME/FILE/REL/SHEET w pliku wynikowym) — odwrotność
    /// Decode, dla starego bajtowego AutoLISP (patrz Legacy). Bez tego pole wraca do LISP jako zwykły UTF-8,
    /// a stary AutoLISP czyta go bajt po bajcie przez stronę kodową systemu -> mojibake (sprawdzone na AutoCAD 2015,
    /// pole NAME przy odtwarzaniu tabeli: "Murek żelbetowy" -> "Murek Ĺ»elbetowyâ€Ź", -TABLE nie przyjmował nazwy łącza).</summary>
    public static string Encode(string s)
    {
        if (!Legacy || string.IsNullOrEmpty(s)) return s;
        if (!_registered) { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); _registered = true; }
        var enc = Encoding.GetEncoding(Codepage);
        var bytes = enc.GetBytes(s);
        // da się bezstratnie zapisać jako pojedyncze bajty strony kodowej rysunku (zwykły przypadek dla
        // tekstu w języku rysunku) -> dokładnie to, czego potrzebuje bajtowy AutoLISP jako kod znaku (chr).
        // Gdy nie (znak spoza strony kodowej) -> prawdziwy punkt kodowy Unicode jako zapasowe wyjście
        // (bajtowy (chr) go nie przyjmie, ale to rzadki przypadek — degradacja taka sama jak przed 1.4.4).
        int[] units = enc.GetString(bytes) == s
            ? Array.ConvertAll(bytes, b => (int)b)
            : Array.ConvertAll(s.ToCharArray(), c => (int)c);
        var sb = new StringBuilder(Mark);
        foreach (var u in units) sb.Append(u.ToString("X4"));
        return sb.ToString();
    }

    static Encoding Page()
    {
        if (!_registered) { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); _registered = true; }
        return Encoding.GetEncoding(Codepage);
    }

    /// <summary>Treść komórki dla starego AutoLISP: znak spoza strony kodowej rysunku idzie jako escape MText "\U+XXXX".
    /// Zwykły Encode dawał dla takich znaków kod Unicode, a tup:hexdec-cell kod do FF bierze za bajt strony —
    /// "ø12" lądowało w rysunku jako "ř12" (AutoCAD 2015, strona 1250, do 1.5.2).</summary>
    public static string EncodeCell(string s)
    {
        if (!Legacy || string.IsNullOrEmpty(s)) return s;
        var enc = Page();
        var sb = new StringBuilder();
        foreach (var ch in s)
            if (ch < 128 || enc.GetString(enc.GetBytes(new[] { ch })) == ch.ToString()) sb.Append(ch);
            else sb.Append("\\U+").Append(((int)ch).ToString("X4"));
        return Encode(sb.ToString());
    }

    static readonly Regex MTextUnicode = new(@"\\U\+([0-9A-Fa-f]{4})");

    /// <summary>Tekst do porównania rysunek ↔ Excel: "\U+XXXX" jako zwykły znak, a przy starym AutoLISP także zamiana,
    /// jaką robi on przy czytaniu komórki (znak spoza strony kodowej -> podobny, np. "ø" -> "o").</summary>
    public static string Comparable(string s)
    {
        s = MTextUnicode.Replace(s, m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
        if (!Legacy) return s;
        var enc = Page();
        return enc.GetString(enc.GetBytes(s));
    }

    public static bool Looks(string s) => s.StartsWith(Mark, StringComparison.Ordinal) && (s.Length - Mark.Length) % 4 == 0 &&
        s.Skip(Mark.Length).All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F'));

    static readonly UTF8Encoding StrictUtf8 = new(false, true);   // throwOnInvalidBytes — odróżnia prawdziwy UTF-8 od bajtów strony kodowej

    public static string Decode(string s)
    {
        if (!Looks(s)) return s;
        s = s.Substring(Mark.Length);
        try
        {
            var units = new int[s.Length / 4];
            for (int i = 0; i < units.Length; i++) units[i] = Convert.ToInt32(s.Substring(i * 4, 4), 16);
            // AutoLISP z Unicode (LT 2024+, AutoCAD 2021+) daje kody znaków Unicode, np. "Ł" = 0141 — jest kod powyżej FF,
            // więc to już gotowe znaki, nie bajty strony kodowej (bez tego w LT 2027 1.4.4 zwracała sam hex zamiast
            // "Ława P1" / "Płyta przejściowa": Convert.ToByte(0141) -> wyjątek -> brak arkusza, folderu, nazwy łącza).
            // Bez Legacy (LT, AutoCAD 2021+) to ZAWSZE kody Unicode, także gdy żaden nie przekracza FF: "ø25" = 00F8 0032 0035
            // brane za bajty dawało przez stronę 1250 "ř25" (1.4.13: fałszywie "zmienione" komórki z Ø w każdej tabeli).
            if (!Legacy || units.Any(u => u > 0xFF)) return new string(units.Select(u => (char)u).ToArray());
            var bytes = units.Select(u => (byte)u).ToArray();
            // AutoLISP nie jest spójny: nazwy kluczy słownika (kod DXF 3, np. nazwa łącza) trzyma jako
            // prawdziwy UTF-8, a ścieżki/connection stringi (getvar, kod 301/302) jako bajty strony kodowej
            // rysunku — rozróżniamy próbując najpierw ścisłego UTF-8 (bajty spoza ASCII rzadko akurat są
            // poprawnym UTF-8 przez przypadek), dopiero potem stronę kodową.
            try { return StrictUtf8.GetString(bytes); } catch (DecoderFallbackException) { }
            if (!_registered) { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); _registered = true; }
            return Encoding.GetEncoding(Codepage).GetString(bytes);
        }
        catch { return s; }
    }
}
