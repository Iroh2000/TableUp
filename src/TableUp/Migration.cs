namespace TableUp;

/// <summary>
/// Przejście z poprzedniego programu (UPDTABLE) na TableUp — same przekształcenia tekstu, bez plików i rejestru
/// (sprawdzane w TableUp.Tests). Pliki, rejestr i AutoCAD: Setup.Old.cs.
/// </summary>
public static class Migration
{
    /// <summary>Usuwa blok od znacznika begin do end włącznie (z końcem wiersza). Bez bloku — tekst bez zmian.
    /// Bez znacznika końca nic nie usuwa: dalej może być cudzy kod LISP.</summary>
    public static string RemoveBlock(string text, string begin, string end)
    {
        int a = text.IndexOf(begin, StringComparison.Ordinal);
        if (a < 0) return text;
        int b = text.IndexOf(end, a, StringComparison.Ordinal);
        if (b < 0) return text;
        b += end.Length;
        if (b < text.Length && text[b] == '\r') b++;
        if (b < text.Length && text[b] == '\n') b++;
        return text.Remove(a, b - a);
    }

    /// <summary>settings.txt poprzedniego programu -> TableUp: obraz tła skopiowany z folderu programu wskazuje na nowy folder.</summary>
    public static string[] Settings(IEnumerable<string> lines, string oldDir, string newDir)
    {
        const string key = "headerimage=";
        var prefix = key + oldDir.TrimEnd('\\') + "\\";
        return lines.Select(l => l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                     ? key + newDir.TrimEnd('\\') + "\\" + l.Substring(prefix.Length) : l).ToArray();
    }

    /// <summary>trusted_added.txt ("profil|folder"): wpisy poprzedniego programu, które przejmuje TableUp — foldery support LT
    /// są potrzebne obu, więc nie usuwamy ich z TRUSTEDPATHS, tylko zapisujemy jako swoje. Własne foldery starego programu odpadają.</summary>
    public static string[] Trusted(IEnumerable<string> oldLines, IEnumerable<string> newLines, params string[] oldDirs) =>
        newLines.Concat(oldLines.Where(l =>
            {
                int i = l.LastIndexOf('|');
                if (i <= 0) return false;
                var dir = l.Substring(i + 1).TrimEnd('\\');
                return !oldDirs.Any(d => dir.Equals(d.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                                      || dir.StartsWith(d.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
            }))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}
