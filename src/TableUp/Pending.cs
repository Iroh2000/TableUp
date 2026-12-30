using System.IO;
using System.Text;

namespace TableUp;

/// <summary>Niezapisane zmiany innych tabel, gdy ⟳ zapisuje tylko jedną: okno się zamyka (CAD aktualizuje tabelę)
/// i otwiera ponownie — zmiany wracają z %TEMP%\tableup_pending.txt.</summary>
public static class Pending
{
    static string FileName => Path.Combine(Path.GetTempPath(), "tableup_pending.txt");

    public static void Save(IEnumerable<LinkItem> items)
    {
        var sb = new StringBuilder();
        foreach (var i in items.Where(i => !i.IsNew && i.Handle != "" && (i.Changed || i.Delete || i.Remove != "")))
            sb.Append(string.Join("\t", i.Handle, i.Name, i.File, i.Rel, i.Sheet, i.Range,
                                  i.Changed ? "1" : "0", i.SrcChanged ? "1" : "0", i.Delete ? "1" : "0", i.Remove)).Append('\n');
        try
        {
            if (sb.Length == 0) Clear();
            else File.WriteAllText(FileName, sb.ToString(), new UTF8Encoding(false));
        }
        catch { }
    }

    public static void Restore(List<LinkItem> items)
    {
        string[] lines;
        try { if (!File.Exists(FileName)) return; lines = File.ReadAllLines(FileName, Encoding.UTF8); }
        catch { return; }
        foreach (var line in lines)
        {
            var p = line.Split('\t');
            if (p.Length < 10) continue;
            var it = items.FirstOrDefault(i => string.Equals(i.Handle, p[0], StringComparison.OrdinalIgnoreCase));
            if (it == null) continue;
            it.Name = p[1]; it.File = p[2]; it.Rel = p[3]; it.Sheet = p[4]; it.Range = p[5];
            it.Path = "";   // Check() znajdzie plik na nowo
            it.Changed = p[6] == "1"; it.SrcChanged = p[7] == "1"; it.Delete = p[8] == "1"; it.Remove = p[9];
        }
    }

    public static void Clear()
    {
        try { File.Delete(FileName); } catch { }
    }
}
