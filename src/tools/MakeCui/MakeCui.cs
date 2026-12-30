using System.Collections.Specialized;
using System.IO;
using Autodesk.AutoCAD.Customization;
using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(TableUp.Tools.MakeCui))]

namespace TableUp.Tools;

/// <summary>
/// Częściowy CUIx dla widoku klasycznego: pasek narzędzi "TABLEUP" i menu "TABLEUP" (te same komendy co karta wstążki).
/// Ładuje go autoloader (PackageContents.xml) — nie trafia do głównego CUI użytkownika i znika z odinstalowaniem.
/// Ikony są w pakiecie CUIx (SaveAs pakuje obrazy podane pełną ścieżką, w CUI zostaje sama nazwa pliku).
/// </summary>
public static class MakeCui
{
    [CommandMethod("TABLEUP_MAKECUI")]
    public static void Make()
    {
        var ed = AcApp.DocumentManager.MdiActiveDocument.Editor;
        // obok dll narzędzia, w podfolderze Cui — potem skopiować do src\TableUp.Cad.Loader\Cui
        // (NETLOAD tylko z folderu zaufanego, np. tymczasowo z TABLEUP.bundle\Contents; SECURELOAD nie ruszamy)
        var dir = Path.Combine(Path.GetDirectoryName(typeof(MakeCui).Assembly.Location)!, "Cui");
        Directory.CreateDirectory(dir);
        Loader.Icons.SaveToolbarPngs(dir);

        var cs = new CustomizationSection { MenuGroupName = "TABLEUP" };
        var mg = new MacroGroup("TABLEUP", cs.MenuGroup);
        MenuMacro M(string id, string name, string cmd, string img, string help)
        {
            var m = new MenuMacro(mg, name, "^C^C_" + cmd, "ID_TUP_" + id);
            m.macro.HelpString = help;
            // pełna ścieżka: przy zapisie CUIx obrazy trafiają do pakietu (jak w edytorze CUI) —
            // sama nazwa pliku na ścieżce wsparcia nie wystarcza (CUIx ładuje się przed SupportPath pakietu)
            m.macro.SmallImage = Path.Combine(dir, $"tup_{img}_16.png");
            m.macro.LargeImage = Path.Combine(dir, $"tup_{img}_32.png");
            return m;
        }
        var panel = M("PANEL", "Panel tabel", "TABLEUPPANEL", "panel", "Lista tabel rysunku połączonych z Excelem: zmiany w Excelu, aktualizacja, pokazanie w rysunku");
        var all = M("ALL", "Aktualizuj wszystko", "TABLEUPALL", "all", "Wszystkie tabele rysunku dostają dane z Excela (format zostaje)");
        var edit = M("EDIT", "Edytor połączeń", "TABLEUPEDIT", "edit", "Podgląd arkusza, zmiana pliku / arkusza / zakresu, nowe połączenie");

        var tb = new Toolbar("TABLEUP", cs.MenuGroup) { ToolbarVisible = ToolbarVisible.show };
        foreach (var m in new[] { panel, all, edit }) new ToolbarButton(m.ElementID, m.macro.Name, tb, -1);

        var pop = new PopMenu("TABLEUP", new StringCollection { "POP_TABLEUP" }, "ID_TUP_POP", cs.MenuGroup);
        foreach (var m in new[] { panel, all, edit }) new PopMenuItem(m, m.macro.Name, pop, -1);

        var file = Path.Combine(dir, "TABLEUP.cuix");
        if (File.Exists(file)) File.Delete(file);
        cs.SaveAs(file);
        ed.WriteMessage($"\nZapisano: {file}");
    }
}
