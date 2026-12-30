using System.IO;
using System.Reflection;
#if !NETFRAMEWORK
using System.Runtime.Loader;
#endif
using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: ExtensionApplication(typeof(TableUp.Loader.Plugin))]
[assembly: CommandClass(typeof(TableUp.Loader.Plugin))]

namespace TableUp.Loader;

/// <summary>
/// Wtyczka TABLEUP dla pełnego AutoCAD. Komendy: TABLEUP, TABLEUPALL i krótka komenda z instalacji
/// (%LOCALAPPDATA%\TABLEUP\command.txt, domyślnie TU).
/// </summary>
public sealed class Plugin : IExtensionApplication
{
    static string Dir => Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!;
    static string Short = "";

    public void Initialize()
    {
        // wyjątek z Initialize = komunikat o błędzie wczytywania w AutoCAD; bez krótkiej komendy zostaje TABLEUP
        try
        {
            Short = ReadCommand();
            if (Short != "TABLEUP")
                Autodesk.AutoCAD.Internal.Utils.AddCommand("TABLEUP", Short, Short, CommandFlags.Modal | CommandFlags.UsePickSet, () => Core.Call("Main"));
            Ribbon.Init();
            FirstRunToolbar.Init();
            // stan tabel w tle dla wskaźnika na wstążce — po starcie, gdy AutoCAD już stoi (nie spowalnia wczytywania)
            AcApp.Idle += StartMonitor;
            AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage($"\nTABLEUP wczytany. Komendy: {Short} (= TableUp), TABLEUPALL\n");
        }
        catch (System.Exception ex)
        {
            try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "tableup_error.txt"), DateTime.Now + " Initialize\n" + ex + "\n\n"); } catch { }
        }
    }

    public void Terminate() { }

    static void StartMonitor(object? s, EventArgs e)
    {
        AcApp.Idle -= StartMonitor;
        Core.Call("Monitor");
    }

    /// <summary>Jak w LISP: litery łacińskie, cyfry i _, na początku litera; inaczej TU.</summary>
    static string ReadCommand()
    {
        try
        {
            var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TABLEUP", "command.txt");
            var s = File.Exists(f) ? File.ReadAllText(f).Trim().ToUpperInvariant() : "";
            if (System.Text.RegularExpressions.Regex.IsMatch(s, "^[A-Z][A-Z0-9_]*$")) return s;
        }
        catch { }
        return "TU";
    }

    /// <summary>Zaznaczona tabela -> duże okno na niej, inaczej panel boczny.</summary>
    [CommandMethod("TABLEUP", "TABLEUP", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public static void TableUpCmd() => Core.Call("Main");

    [CommandMethod("TABLEUP", "TABLEUPPANEL", CommandFlags.Modal)]
    public static void PanelCmd() => Core.Call("ShowPanel");

    /// <summary>Zaznaczona tabela -> duże okno od razu na niej, jak w LT (przycisk "Edytuj wybraną").</summary>
    [CommandMethod("TABLEUP", "TABLEUPEDIT", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public static void EditCmd() => Core.Call("Edit");

    /// <summary>Duże okno z listą wszystkich tabel — zawsze, nawet gdy coś jest zaznaczone (przycisk "Edytor tabel");
    /// w LT to samo robi c:TABLEUPLIST.</summary>
    [CommandMethod("TABLEUP", "TABLEUPLIST", CommandFlags.Modal)]
    public static void ListCmd() => Core.Call("EditList");

    [CommandMethod("TABLEUP", "TABLEUPNEW", CommandFlags.Modal)]
    public static void NewCmd() => Core.Call("NewLink");

    [CommandMethod("TABLEUP", "TABLEUPSEL", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public static void SelCmd() => Core.Call("UpdateSelected");

    [CommandMethod("TABLEUP", "TABLEUPSTATUS", CommandFlags.Modal)]
    public static void StatusCmd() => Core.Call("Status");

    [CommandMethod("TABLEUP", "TABLEUPCHECK", CommandFlags.Modal)]
    public static void CheckCmd() => Core.Call("Check");

    [CommandMethod("TABLEUP", "TABLEUPOPEN", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public static void OpenCmd() => Core.Call("OpenExcel");

    [CommandMethod("TABLEUP", "TABLEUPRELINK", CommandFlags.Modal)]
    public static void RelinkCmd() => Core.Call("Relocate");

    /// <summary>Instrukcja z folderu instalacji (instalator ją tam kopiuje).</summary>
    [CommandMethod("TABLEUP", "TABLEUPHELP", CommandFlags.Modal)]
    public static void HelpCmd()
    {
        var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TABLEUP", "INSTRUKCJA.txt");
        try
        {
            if (File.Exists(f)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(f) { UseShellExecute = true });
            else AcApp.ShowAlertDialog("Nie znaleziono instrukcji:\n" + f);
        }
        catch (System.Exception ex) { AcApp.ShowAlertDialog("Nie można otworzyć instrukcji:\n" + ex.Message); }
    }

    [CommandMethod("TABLEUP", "TABLEUPABOUT", CommandFlags.Modal)]
    public static void AboutCmd()
    {
        string inst = "?";
        try { inst = File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TABLEUP", "version.txt")).Trim(); } catch { }
        AcApp.ShowAlertDialog($"TableUp {inst} — tabele Excel w AutoCAD\n\n" +
                              "Szybka aktualizacja tabel z Excela na zwykłych łączach danych (DATALINK) —\n" +
                              "rysunki działają też na komputerach bez TABLEUP.\n\n" +
                              $"Wtyczka: {typeof(Plugin).Assembly.GetName().Version}\nFolder: {Dir}\nKomenda: {Short}");
    }

    /// <summary>Gdy coś nie działa u kolegi: jeden plik z dziennikami (%TEMP%\tableup_log/error/timing.txt)
    /// do przesłania — bez szukania plików ręcznie ani otwierania instalatora.</summary>
    [CommandMethod("TABLEUP", "TABLEUPLOG", CommandFlags.Modal)]
    public static void LogCmd()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = Diagnostics.DefaultFileName(),
            Filter = "Pliki tekstowe (*.txt)|*.txt",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            File.WriteAllText(dlg.FileName, Diagnostics.Build());
            AcApp.ShowAlertDialog("Zapisano:\n" + dlg.FileName + "\n\nTen plik można wysłać osobie, która pomaga z problemem.");
        }
        catch (System.Exception ex) { AcApp.ShowAlertDialog("Nie można zapisać pliku:\n" + ex.Message); }
    }

    [CommandMethod("TABLEUP", "TABLEUPALL", CommandFlags.Modal)]
    public static void TableUpAllCmd() => Core.Call("UpdateAll");

    /// <summary>Tymczasowe: porównanie szybkości natywnego DATALINKUPDATE z TABLEUPALL.</summary>
    [CommandMethod("TABLEUP", "TABLEUPBENCH", CommandFlags.Modal)]
    public static void BenchCmd() => Core.Call("Bench");

#if NETFRAMEWORK
    /// <summary>AutoCAD 2021–2024 (.NET Framework 4.8): nie ma AssemblyLoadContext. TableUp.Cad.dll wczytujemy z naszego folderu,
    /// a jego biblioteki (ClosedXML, OpenXml, System.Memory...) podajemy sami, gdy .NET ich nie znajdzie albo chce innej wersji.</summary>
    static class Core
    {
        static Type? _commands;

        public static void Call(string method)
        {
            try
            {
                if (_commands == null)
                {
                    AppDomain.CurrentDomain.AssemblyResolve += Resolve;
                    _commands = Assembly.LoadFrom(Path.Combine(Dir, "TableUp.Cad.dll")).GetType("TableUp.Cad.Commands", true)!;
                }
                _commands.GetMethod(method)!.Invoke(null, null);
            }
            catch (System.Exception ex)
            {
                var e = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "tableup_error.txt"), DateTime.Now + "\n" + e + "\n\n"); } catch { }
                AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage($"\nTABLEUP — błąd: {e.Message}\nSzczegóły: %TEMP%\\tableup_error.txt");
            }
        }

        /// <summary>Tylko pliki z folderu wtyczki; zasoby językowe (*.resources) i cudze biblioteki — nie nasze.</summary>
        static Assembly? Resolve(object? sender, ResolveEventArgs a)
        {
            try
            {
                var name = new AssemblyName(a.Name).Name ?? "";
                if (name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;
                var p = Path.Combine(Dir, name + ".dll");
                return File.Exists(p) ? Assembly.LoadFrom(p) : null;
            }
            catch { return null; }
        }
    }
#else
    /// <summary>TableUp.Cad.dll i jego biblioteki we własnym kontekście ładowania.</summary>
    static class Core
    {
        static Type? _commands;
        static CoreContext? _ctx;

        public static void Call(string method)
        {
            try
            {
                _ctx ??= new CoreContext(Path.Combine(Dir, "TableUp.Cad.dll"));
                // Assembly.Load(nazwa) w WPF (XAML okna) szuka w naszym kontekście, nie w domyślnym
                using (_ctx.EnterContextualReflection())
                {
                    _commands ??= _ctx.LoadFromAssemblyName(new AssemblyName("TableUp.Cad")).GetType("TableUp.Cad.Commands", true)!;
                    _commands.GetMethod(method)!.Invoke(null, null);
                }
            }
            catch (System.Exception ex)
            {
                var e = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "tableup_error.txt"), DateTime.Now + "\n" + e + "\n\n"); } catch { }
                AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage($"\nTABLEUP — błąd: {e.Message}\nSzczegóły: %TEMP%\\tableup_error.txt");
            }
        }
    }

    /// <summary>Biblioteki z naszego folderu (wg TableUp.Cad.deps.json) mają pierwszeństwo; reszta (AutoCAD, WPF, .NET) — wspólna.</summary>
    sealed class CoreContext(string corePath) : AssemblyLoadContext("TABLEUP")
    {
        readonly AssemblyDependencyResolver _res = new(corePath);

        protected override Assembly? Load(AssemblyName name)
        {
            var p = _res.ResolveAssemblyToPath(name);
            return p != null ? LoadFromAssemblyPath(p) : null;
        }

        protected override IntPtr LoadUnmanagedDll(string name)
        {
            var p = _res.ResolveUnmanagedDllToPath(name);
            return p != null ? LoadUnmanagedDllFromPath(p) : IntPtr.Zero;
        }
    }
#endif
}
