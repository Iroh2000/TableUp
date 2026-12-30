using System.IO;
using System.Text;

namespace TableUp;

/// <summary>Jeden plik tekstowy ze wszystkimi dziennikami TABLEUP — żeby kolega, u którego program nie działa,
/// mógł go jednym kliknięciem zapisać i przesłać, zamiast szukać plików w %TEMP% ręcznie.</summary>
public static class Diagnostics
{
    // Raport zawsze po angielsku, bez słownika: czyta go osoba pomagająca, a dzienniki w środku i tak zostają, jakie są.
    static readonly string[] Names = ["tableup_log.txt", "tableup_error.txt", "tableup_timing.txt"];

    public static string DefaultFileName() => $"TABLEUP_raport_{DateTime.Now:yyyy-MM-dd_HHmm}.txt";

    // nie Setup.InstalledVersion(): ten plik jest współdzielony też z wtyczką pełnego AutoCAD (TableUp.Cad.Loader),
    // gdzie Setup.cs nie istnieje (patrz CLAUDE.md, 1.4.9) — wersję instalacji czytamy wprost z version.txt.
    static string InstalledVersionText()
    {
        try
        {
            var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TABLEUP", "version.txt");
            return File.Exists(f) ? File.ReadAllText(f).Trim() : "not installed";
        }
        catch { return "?"; }
    }

    public static string Build()
    {
        var sb = new StringBuilder();
        sb.AppendLine("TableUp — diagnostic report");
        sb.AppendLine($"Saved: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Version on this computer: {InstalledVersionText()}");
        sb.AppendLine($"System: {Environment.OSVersion.VersionString}, .NET {Environment.Version}");
        sb.AppendLine(new string('=', 60));
        foreach (var name in Names)
        {
            var f = Path.Combine(Path.GetTempPath(), name);
            sb.AppendLine();
            sb.AppendLine($"--- {name} ---");
            try
            {
                sb.AppendLine(File.Exists(f) ? File.ReadAllText(f) : "(no file)");
            }
            catch (Exception ex) { sb.AppendLine("(cannot read: " + ex.Message + ")"); }
        }
        return sb.ToString();
    }
}
