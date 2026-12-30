using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TableUp;

/// <summary>
/// Zaokrąglanie liczb tak samo jak Excel. Osobny plik bez WPF i bez ClosedXML — żeby dało się go
/// podpiąć do TableUp.Tests (jak Hex.cs) i sprawdzać bez CAD-a i bez pliku Excel.
/// </summary>
public static class ExcelNumber
{
    /// <summary>Sama liczba w tekście: "1 234.5" (ewentualne spacje tysięcy), bez prefiksów i sufiksów formatu.</summary>
    static readonly Regex Core =
        new(@"^[0-9]{1,3}( [0-9]{3})*(\.[0-9]+)?$|^[0-9]+(\.[0-9]+)?$", RegexOptions.Compiled);

    /// <summary>
    /// Excel zaokrągla połówki „w górę” (32.25 → 32.3), ClosedXML pod .NET 8 — „do parzystej”
    /// (32.25 → 32.2), i liczy na surowej liczbie zmiennoprzecinkowej, a Excel na jej zapisie
    /// dziesiętnym (0.15 → 0.2, 2.675 → 2.68). Przez to podgląd i zapis do tabeli różniły się od
    /// Excela na ostatniej cyfrze — tu doprowadzamy je do zgody (błąd znaleziony 03.12.2026,
    /// komórka =645*5/100 = 32.25 pokazywana jako 32.2).
    ///
    /// Format .NET "0.0…" zaokrągla dokładnie tak jak Excel, więc wystarczy podmienić samą liczbę
    /// w gotowym tekście komórki: <paramref name="s"/> to wynik ClosedXML, <paramref name="v"/> to
    /// wartość komórki. Pomijamy notację naukową, ułamki i formaty z zerami wiodącymi ("000"),
    /// bo tam podmiana mogłaby zepsuć wygląd. Pod net48 ClosedXML liczy już jak Excel — funkcja
    /// nic wtedy nie zmienia.
    /// </summary>
    public static string HalfUp(string s, double v)
    {
        if (s.Length == 0) return s;
        if (s.IndexOf('E') >= 0 || s.IndexOf('e') >= 0 || s.IndexOf('/') >= 0) return s;

        int last = -1;
        for (int i = s.Length - 1; i >= 0; i--) if (s[i] >= '0' && s[i] <= '9') { last = i; break; }
        if (last < 0) return s;

        int start = last;
        while (start > 0)
        {
            char p = s[start - 1];
            if ((p >= '0' && p <= '9') || p == '.' || p == ' ') { start--; continue; }
            break;
        }
        while (start < last && (s[start] == ' ' || s[start] == '.')) start++;

        string core = s.Substring(start, last - start + 1);
        if (!Core.IsMatch(core)) return s;

        int dot = core.LastIndexOf('.');
        int d = dot < 0 ? 0 : core.Length - dot - 1;
        if (d > 15) return s;

        double val = Math.Abs(v);
        if (s.IndexOf('%') >= 0) val *= 100;
        if (double.IsNaN(val) || double.IsInfinity(val) || val >= 1e15) return s;

        string expected = val.ToString(d == 0 ? "0" : "0." + new string('0', d), CultureInfo.InvariantCulture);
        string plain = core.Replace(" ", "");
        if (expected == plain) return s;

        int eDot = expected.IndexOf('.');
        int pDot = plain.IndexOf('.');
        int eInt = eDot >= 0 ? eDot : expected.Length;
        int pInt = pDot >= 0 ? pDot : plain.Length;
        if (eInt < pInt || eInt > pInt + 1) return s;   // format z zerami wiodącymi ("000") — zostawiamy

        string ip = expected.Substring(0, eInt);
        if (core.IndexOf(' ') >= 0)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < ip.Length; i++)
            {
                if (i > 0 && (ip.Length - i) % 3 == 0) sb.Append(' ');
                sb.Append(ip[i]);
            }
            ip = sb.ToString();
        }
        return s.Substring(0, start) + ip + (d > 0 ? expected.Substring(eInt) : "") + s.Substring(last + 1);
    }

    static readonly Regex Runs = new(@"[0-9]{1,3}(?: [0-9]{3})+(?![0-9])(?:\.[0-9]+)?|[0-9]+(?:\.[0-9]+)?", RegexOptions.Compiled);
    static readonly Regex DotInNumber = new(@"(?<=[0-9])\.(?=[0-9])", RegexOptions.Compiled);

    /// <summary>
    /// Separatory według ustawień: gotowy tekst komórki liczbowej (kropka, tysiące po spacji) -> znak dziesiętny <paramref name="dec"/>
    /// i separator tysięcy <paramref name="grp"/>. Zmieniana jest tylko sama liczba (ta, która zgadza się z wartością komórki
    /// <paramref name="v"/>), nie dopisek z formatu (np. 0.0" v1.2"). Notacja naukowa i formaty skalowane — tylko znak dziesiętny.
    /// </summary>
    public static string Localize(string s, double v, string dec, string grp)
    {
        if (s.Length == 0 || (dec == "." && grp == " ")) return s;
        double target = Math.Abs(v) * (s.IndexOf('%') >= 0 ? 100 : 1);
        foreach (Match m in Runs.Matches(s))
        {
            int dot = m.Value.IndexOf('.');
            int d = dot < 0 ? 0 : m.Length - dot - 1;
            if (!double.TryParse(m.Value.Replace(" ", ""), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double x)) continue;
            if (Math.Abs(x - target) > 0.5000001 * Math.Pow(10, -d) + target * 1e-12) continue;
            string ip = (dot < 0 ? m.Value : m.Value.Substring(0, dot)).Replace(" ", grp);
            return s.Substring(0, m.Index) + ip + (dot < 0 ? "" : dec + m.Value.Substring(dot + 1)) + s.Substring(m.Index + m.Length);
        }
        return DotInNumber.Replace(s, dec);
    }

    /// <summary>Separator tysięcy z Windows tak, jak pisze go DATALINK w tabeli: twarda spacja -> zwykła
    /// (sprawdzone 2026-12-30, AutoCAD 2021, Windows ru-RU: "12 345,6" z U+0020).</summary>
    public static string Group(string windows) => windows is "\u00A0" or "\u202F" ? " " : windows;
}
