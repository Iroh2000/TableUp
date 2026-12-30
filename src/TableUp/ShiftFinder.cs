namespace TableUp;

/// <summary>
/// "Tabela w Excelu się przesunęła" (wstawiono / usunięto wiersze albo kolumny przed nią): DATALINK trzyma adresy
/// komórek, więc łącze wskazuje obok i porównanie pokazuje, że zmieniło się prawie wszystko.
/// Bez WPF i ClosedXML — testowane w TableUp.Tests.
/// </summary>
public static class ShiftFinder
{
    /// <summary>Szuka, gdzie w arkuszu jest teraz to, co ma tabela w rysunku.</summary>
    /// <param name="dwg">teksty komórek tabeli w rysunku (indeksy od 0 względem tabeli, puste można pominąć)</param>
    /// <param name="r1">obecny początek zakresu łącza (indeksy arkusza od 0)</param>
    /// <param name="textAt">tekst, jaki trafiłby do tabeli z komórki arkusza; null = komórka schowana pod scaleniem</param>
    /// <returns>nowy początek zakresu albo null: tabela jest na miejscu / nie da się jej pewnie znaleźć</returns>
    public static (int r, int c)? Find(IReadOnlyDictionary<(int, int), string> dwg, int rows, int cols, int r1, int c1,
                                       int sheetRows, int sheetCols, Func<int, int, string?> textAt)
    {
        var filled = dwg.Where(p => p.Value.Trim() != "").OrderBy(p => p.Key.Item1).ThenBy(p => p.Key.Item2).ToList();
        if (filled.Count < 4) return null;   // za mało treści, żeby coś rozpoznać

        // kotwica = pierwsza niepusta komórka tabeli (zwykle tytuł). Jeśli dalej jest na swoim miejscu, tabela się
        // nie przesunęła — także wtedy, gdy gdzie indziej w arkuszu leży kopia ze starymi liczbami.
        var (ar, ac) = filled[0].Key;
        var anchor = filled[0].Value;
        if (textAt(r1 + ar, c1 + ac) == anchor) return null;

        (int r, int c)? best = null;
        double bestScore = 0;
        int bestDist = int.MaxValue;
        for (int sr = ar; sr < sheetRows; sr++)
            for (int sc = ac; sc < sheetCols; sc++)
            {
                if (textAt(sr, sc) != anchor) continue;
                int top = sr - ar, left = sc - ac;
                int same = 0, total = 0;
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < cols; c++)
                    {
                        var xls = textAt(top + r, left + c);
                        if (xls == null) continue;
                        var old = dwg.TryGetValue((r, c), out var s) ? s : "";
                        if (xls == "" && old == "") continue;
                        total++;
                        if (xls == old) same++;
                    }
                // próg 90%: kilka liczb mogło się przy okazji zmienić, ale sąsiednia podobna tabela nie przejdzie
                if (total == 0 || same * 10 < total * 9) continue;
                double score = (double)same / total;
                int dist = Math.Abs(top - r1) + Math.Abs(left - c1);
                if (score > bestScore || (score == bestScore && dist < bestDist))
                { best = (top, left); bestScore = score; bestDist = dist; }
            }
        return best;
    }
}
