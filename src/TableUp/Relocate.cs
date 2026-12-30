using System.IO;

namespace TableUp;

/// <summary>Szukanie pliku Excel, który zniknął (przeniesiony / zmieniona nazwa):
/// plik pasuje, jeśli ma wszystkie arkusze używane przez tabele; z kilku pasujących — najbardziej podobna nazwa.</summary>
public static class Relocate
{
    const int MaxFiles = 3000;   // nie przeszukujemy w nieskończoność dużych dysków
    const int MaxDepth = 3;

    public static string Find(string missingPath, ICollection<string> sheets, string dwgDir)
    {
        if (sheets.Count == 0) return "";
        var oldName = Path.GetFileNameWithoutExtension(missingPath).ToLowerInvariant();
        var roots = new List<string>();
        // folder starego pliku (albo najbliższy istniejący folder nad nim) + folder rysunku
        var d = Path.GetDirectoryName(missingPath);
        for (int i = 0; i < 3 && !string.IsNullOrEmpty(d) && !Directory.Exists(d); i++) d = Path.GetDirectoryName(d);
        if (!string.IsNullOrEmpty(d) && Directory.Exists(d)) roots.Add(d);
        if (dwgDir != "" && Directory.Exists(dwgDir)) roots.Add(dwgDir);
        // foldery dodane przez użytkownika w ustawieniach (np. folder projektu na serwerze)
        foreach (var sd in Settings.SearchDirs)
            try { if (Directory.Exists(sd)) roots.Add(sd); } catch { }

        string best = ""; double bestScore = double.MaxValue;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            int seen = 0;   // limit na każdy folder osobno — dodatkowe foldery z ustawień też dostają swoją kolejkę
            foreach (var f in Files(root, 0, visited))
            {
                if (++seen > MaxFiles) break;
                if (string.Equals(f, missingPath, StringComparison.OrdinalIgnoreCase)) continue;
                HashSet<string> names;
                try { names = LinkItem.SheetNames(f); } catch { continue; }
                if (!sheets.All(names.Contains)) continue;
                var n = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                // podobieństwo nazwy; ten sam folder co stary plik = mały bonus
                double score = (double)Distance(oldName, n) / Math.Max(1, Math.Max(oldName.Length, n.Length));
                if (string.Equals(Path.GetDirectoryName(f), Path.GetDirectoryName(missingPath), StringComparison.OrdinalIgnoreCase)) score -= 0.05;
                if (score < bestScore) { bestScore = score; best = f; }
            }
        }
        return best;
    }

    static IEnumerable<string> Files(string dir, int depth, HashSet<string> visited)
    {
        if (!visited.Add(dir)) yield break;
        string[] files = [], dirs = [];
        try
        {
            files = Directory.GetFiles(dir, "*.xls?");
            if (depth < MaxDepth) dirs = Directory.GetDirectories(dir);
        }
        catch { }
        foreach (var f in files)
        {
            var name = Path.GetFileName(f);
            var ext = Path.GetExtension(f).ToLowerInvariant();
            if (name.StartsWith("~$") || (ext != ".xlsx" && ext != ".xlsm")) continue;   // pliki blokady Excela
            yield return f;
        }
        foreach (var sub in dirs)
            foreach (var f in Files(sub, depth + 1, visited)) yield return f;
    }

    /// <summary>Odległość Levenshteina (ile liter trzeba zmienić).</summary>
    static int Distance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
