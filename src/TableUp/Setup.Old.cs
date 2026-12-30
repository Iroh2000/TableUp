using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace TableUp;

/// <summary>
/// Poprzedni program (UPDTABLE, wersje do 1.5.6) — TableUp go zastępuje: instalator przenosi ustawienia i usuwa stary program,
/// żeby w AutoCAD nie działały oba naraz (dwa panele, podwójne powiadomienia, dwie karty).
/// Kolejność: najpierw instalacja TableUp, dopiero potem usuwanie — błąd kopiowania nie zostawi komputera bez programu.
/// </summary>
public static partial class Setup
{
    const string OldName = "UPDTABLE";
    const string OldUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + OldName;
    const string OldExe = "UpdTable.exe";
    const string OldCuiLt = "UPDTABLE_LT.cuix";
    static string OldDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), OldName);
    static string OldBundle => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                            "Autodesk", "ApplicationPlugins", OldName + ".bundle");

    /// <summary>Jest poprzedni program. Sam folder nie wystarcza: dla LT zostaje w nim na chwilę plik menu (patrz RemoveOld).</summary>
    public static bool OldInstalled()
    {
        if (File.Exists(Path.Combine(OldDir, OldExe)) || File.Exists(Path.Combine(OldDir, "updtable.lsp")) || Directory.Exists(OldBundle)) return true;
        try { using var k = Registry.CurrentUser.OpenSubKey(OldUninstallKey); return k != null; } catch { return false; }
    }

    /// <summary>Komenda poprzedniego programu (do komunikatu "zamiast UT wpisuj TU").</summary>
    public static string OldCommand()
    {
        try { var s = File.ReadAllText(Path.Combine(OldDir, "command.txt")).Trim(); if (s != "") return s; } catch { }
        return "UT";
    }

    /// <summary>Otwarte okno albo panel poprzedniego programu — jego pliku nie da się usunąć.</summary>
    public static bool OldRunning()
    {
        var target = Path.GetFullPath(Path.Combine(OldDir, OldExe));
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(OldExe)))
            try { if (string.Equals(p.MainModule?.FileName, target, StringComparison.OrdinalIgnoreCase)) return true; } catch { }
        return false;
    }

    /// <summary>Ustawienia poprzedniego programu -> TableUp, tylko gdy TableUp nie ma jeszcze własnych.</summary>
    static void ImportOldSettings()
    {
        var src = Path.Combine(OldDir, "settings.txt");
        var dst = Path.Combine(InstallDir, "settings.txt");
        if (File.Exists(dst)) return;
        // obraz tła przed settings.txt — ustawienia nie mogą wskazywać na brakujący plik
        if (Directory.Exists(OldDir))
            foreach (var f in Directory.GetFiles(OldDir, "header.*").Concat(new[] { "recent.txt", "ui.txt", "ltpanel.txt", "theme.txt" }
                                                                      .Select(n => Path.Combine(OldDir, n)).Where(File.Exists)))
            {
                var to = Path.Combine(InstallDir, Path.GetFileName(f));
                if (!File.Exists(to)) File.Copy(f, to);
            }
        if (File.Exists(src)) File.WriteAllLines(dst, Migration.Settings(File.ReadAllLines(src), OldDir, InstallDir));
    }

    /// <summary>Przenosi ustawienia i usuwa poprzedni program. Wywoływane po udanej instalacji TableUp.</summary>
    /// <returns>"" = usunięto; inaczej co się nie udało (TableUp jest już zainstalowany i działa)</returns>
    static string RemoveOld(Action<string> progress)
    {
        if (!OldInstalled()) return "";
        var errors = new List<string>();
        void Try(Action a) { try { a(); } catch (Exception ex) { errors.Add(ex.Message); } }

        progress("Przenoszenie ustawień z UPDTABLE…");
        int before = errors.Count;
        Try(ImportOldSettings);
        if (errors.Count > before) return errors[0];   // bez przeniesionych ustawień nie usuwamy ich jedynej kopii

        progress("Usuwanie poprzedniego programu (UPDTABLE)…");
        // foldery support LT: zaufane dodał stary program, potrzebuje ich też TableUp — przejmujemy wpis
        Try(() =>
        {
            var oldFile = Path.Combine(OldDir, "trusted_added.txt");
            var newFile = Path.Combine(InstallDir, "trusted_added.txt");
            if (File.Exists(oldFile))
                File.WriteAllLines(newFile, Migration.Trusted(File.ReadAllLines(oldFile), File.Exists(newFile) ? File.ReadAllLines(newFile) : [], OldDir, OldBundle));
        });
        var lsp = Path.Combine(OldDir, "updtable.lsp");
        var contents = Path.Combine(OldBundle, "Contents");
        foreach (var pk in ProfileKeys().Concat(FullProfileKeys()).ToList())
            Try(() =>
            {
                RemoveTrusted(pk, OldDir);
                RemoveTrusted(pk, contents);
                RemoveTrusted(pk, Path.Combine(contents, Sub48));
                RemoveStartup(pk, lsp);
            });
        foreach (var doc in DocLspFiles())
            Try(() =>
            {
                if (!File.Exists(doc)) return;
                var text = File.ReadAllText(doc);
                var clean = Migration.RemoveBlock(text, ";; >>> " + OldName, ";; <<< " + OldName);
                if (clean == text) return;
                if (clean.Trim() == "") File.Delete(doc);
                else File.WriteAllText(doc, clean, new System.Text.UTF8Encoding(false));
            });
        Try(() => { if (Directory.Exists(OldBundle)) Directory.Delete(OldBundle, true); });
        Try(() =>
        {
            if (!Directory.Exists(OldDir)) return;
            // LT pamięta wczytane menu po ścieżce pliku: plik zostaje, aż tableup.lsp odłączy menu w LT i go skasuje (tup:oldcui).
            // Pełny AutoCAD odłącza menu usuniętego pakietu sam.
            var cui = Path.Combine(OldDir, OldCuiLt);
            if (!File.Exists(cui) || !InstalledLt().Any(x => x.release >= MinRelease)) { Directory.Delete(OldDir, true); return; }
            foreach (var d in Directory.GetDirectories(OldDir)) Directory.Delete(d, true);
            foreach (var f in Directory.GetFiles(OldDir))
                if (!SamePath(f, cui)) File.Delete(f);
        });
        // wpis w "Aplikacje" na końcu: gdy coś się nie udało, zostaje droga do ręcznego usunięcia
        if (errors.Count == 0) Try(() => Registry.CurrentUser.DeleteSubKeyTree(OldUninstallKey, false));
        return errors.Count == 0 ? "" : errors[0];
    }
}
