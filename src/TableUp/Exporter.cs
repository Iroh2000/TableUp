using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace TableUp;

/// <summary>Zakres komórek, indeksy od 0, włącznie.</summary>
public readonly record struct CellRange(int R1, int C1, int R2, int C2)
{
    public int RowCount => R2 - R1 + 1;
    public int ColCount => C2 - C1 + 1;

    public static string ColName(int c)
    {
        var s = "";
        for (c++; c > 0; c = (c - 1) / 26) s = (char)('A' + (c - 1) % 26) + s;
        return s;
    }

    public override string ToString() => $"{ColName(C1)}{R1 + 1}:{ColName(C2)}{R2 + 1}";

    public static CellRange? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var m = Regex.Match(s.Trim().ToUpperInvariant(), @"^\$?([A-Z]{1,3})\$?(\d+)(?::\$?([A-Z]{1,3})\$?(\d+))?$");
        if (!m.Success) return null;
        int c1 = ColIndex(m.Groups[1].Value), r1 = int.Parse(m.Groups[2].Value) - 1;
        int c2 = m.Groups[3].Success ? ColIndex(m.Groups[3].Value) : c1;
        int r2 = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) - 1 : r1;
        if (r1 < 0 || r2 < 0) return null;
        return new CellRange(Math.Min(r1, r2), Math.Min(c1, c2), Math.Max(r1, r2), Math.Max(c1, c2));
    }

    static int ColIndex(string s)
    {
        int n = 0;
        foreach (var ch in s) n = n * 26 + (ch - 'A' + 1);
        return n - 1;
    }
}

/// <summary>
/// Plik wymiany z LISP-em (UTF-8, tabulatory). Jeden blok na tabelę:
/// BEGIN id / STATUS ok|cancel|error [msg] / FILE / REL / SHEET / RANGE / SIZE r c / COLW c px /
/// MERGE r1 c1 r2 c2 / CELL r c tekst / END. Indeksy względem początku zakresu, od 0.
/// </summary>
public static class Exporter
{
    public static void WriteBlock(StringBuilder sb, string id, SheetModel m, CellRange rg, string file, string rel, string name = "", bool srcChanged = false)
    {
        sb.Append("BEGIN\t").Append(id).Append('\n');
        sb.Append("STATUS\tok\n");
        // NAME/FILE/REL/SHEET: Hex.Encode (bez wpływu, gdy LISP po drugiej stronie ma Unicode AutoLISP — patrz Hex.Legacy)
        sb.Append("NAME\t").Append(Hex.Encode(Clean(name))).Append('\n');
        sb.Append("SRC\t").Append(srcChanged ? 1 : 0).Append('\n');
        sb.Append("FILE\t").Append(Hex.Encode(Clean(file))).Append('\n');
        sb.Append("REL\t").Append(Hex.Encode(Clean(rel))).Append('\n');
        sb.Append("SHEET\t").Append(Hex.Encode(Clean(m.Name))).Append('\n');
        sb.Append("RANGE\t").Append(rg.ToString()).Append('\n');
        sb.Append("SIZE\t").Append(rg.RowCount).Append('\t').Append(rg.ColCount).Append('\n');
        for (int c = rg.C1; c <= rg.C2; c++)
            sb.Append("COLW\t").Append(c - rg.C1).Append('\t').Append(c < m.Cols ? m.ColW[c] : 64).Append('\n');
        foreach (var (r1, c1, r2, c2) in m.Merges)
        {
            int a = Math.Max(r1, rg.R1), b = Math.Max(c1, rg.C1), x = Math.Min(r2, rg.R2), y = Math.Min(c2, rg.C2);
            if (a > x || b > y || (a == x && b == y)) continue;
            sb.Append("MERGE\t").Append(a - rg.R1).Append('\t').Append(b - rg.C1).Append('\t')
              .Append(x - rg.R1).Append('\t').Append(y - rg.C1).Append('\n');
        }
        // Hex.Encode: treść komórki (nagłówki, uwagi itd. z Excela) — ten sam kierunek i powód co NAME/FILE/REL/SHEET (patrz Hex.cs)
        foreach (var (r, c, text) in Cells(m, rg))
            sb.Append("CELL\t").Append(r).Append('\t').Append(c).Append('\t').Append(Hex.EncodeCell(text)).Append('\n');
        // odcisk zapisanych danych — LISP zapisuje go przy tabeli; później porównanie z Excelem = "Excel zmieniony?"
        sb.Append("HASH\t").Append(Fingerprint(m, rg)).Append('\n');
        sb.Append("END\n");
    }

    /// <summary>Komórki do zapisu w tabeli (indeksy względem zakresu, tekst w formacie MText) — bez komórek ukrytych pod scaleniem.</summary>
    public static IEnumerable<(int r, int c, string text)> Cells(SheetModel m, CellRange rg)
    {
        for (int r = rg.R1; r <= rg.R2; r++)
            for (int c = rg.C1; c <= rg.C2; c++)
            {
                if (r < m.Rows && c < m.Cols && m.IsHiddenByMerge(r, c)) continue;
                yield return (r - rg.R1, c - rg.C1, MText(m.TextAt(r, c)));
            }
    }

    /// <summary>Odcisk treści tabeli (rozmiar + teksty komórek): ten sam = w rysunku są aktualne dane.</summary>
    public static string Fingerprint(SheetModel m, CellRange rg)
    {
        var sb = new StringBuilder().Append(rg.RowCount).Append('x').Append(rg.ColCount).Append('\n');
        foreach (var (r, c, text) in Cells(m, rg)) sb.Append(r).Append('\t').Append(c).Append('\t').Append(text).Append('\n');
        using var sha = System.Security.Cryptography.SHA1.Create();
        var h = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
        return BitConverter.ToString(h, 0, 10).Replace("-", "");
    }

    public static void WriteStatus(StringBuilder sb, string id, string status, string msg = "")
    {
        sb.Append("BEGIN\t").Append(id).Append('\n');
        sb.Append("STATUS\t").Append(status).Append('\t').Append(Hex.Encode(Clean(msg))).Append('\n');
        sb.Append("END\n");
    }

    /// <summary>Zapis atomowy: LISP nie zobaczy pliku w połowie zapisu.</summary>
    public static void Save(string path, StringBuilder sb)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
#if NETFRAMEWORK
        if (File.Exists(path)) File.Delete(path);
        File.Move(tmp, path);
#else
        File.Move(tmp, path, true);
#endif
    }

    /// <summary>Blok akcji dla CAD: co zrobić po zamknięciu okna + nieużywane łącza do usunięcia.</summary>
    public static void WriteAction(StringBuilder sb, string action, string id, IEnumerable<string> delete, IEnumerable<(string id, string mode)> remove)
    {
        sb.Append("BEGIN\taction\n");
        sb.Append("ACTION\t").Append(action).Append('\t').Append(id).Append('\n');
        foreach (var d in delete) sb.Append("DELETE\t").Append(d).Append('\n');
        foreach (var (rid, mode) in remove) sb.Append("REMOVE\t").Append(rid).Append('\t').Append(mode).Append('\n');
        sb.Append("END\n");
    }

    static string Clean(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>Tekst do komórki tabeli AutoCAD (format MText).</summary>
    internal static string MText(string s) =>
        s.Replace("\\", "\\\\").Replace("{", "\\{").Replace("}", "\\}")
         .Replace("\t", " ").Replace("\r\n", "\\P").Replace("\n", "\\P").Replace("\r", "\\P");
}
