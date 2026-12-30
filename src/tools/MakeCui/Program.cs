using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using Autodesk.AutoCAD.Customization;

namespace TableUp.Tools;

/// <summary>
/// Częściowy CUIx dla pełnego AutoCAD: pasek narzędzi "TABLEUP" dla widoku klasycznego (te same komendy co karta wstążki —
/// kartę w pełnym AutoCAD buduje w locie Ribbon.cs, więc tu jej nie ma). Ładuje go autoloader (PackageContents.xml).
/// Działa bez uruchomionego CAD: uruchomić exe, a kompilować z AcCui z NuGet. Biblioteka AcCui.dll jest brana z zainstalowanego
/// AutoCAD. Wynik zapisać w src\TableUp.Cad.Loader\Cui.
/// Użycie: MakeCui plik.cuix
/// </summary>
static class Program
{
    const string Group = "TABLEUP";

    // przyciski działające na zaznaczeniu: ^C^C tylko gdy trwa komenda — zaznaczenie zostaje
    const string KeepSel = "$M=$(if,$(getvar,cmdactive),^C^C)";

    record Btn(string Id, string Text, string Macro, string Icon, string Help);

    static readonly Btn[] Buttons =
    {
        new("PANEL", "Menedżer tabel", "^C^C_TABLEUPPANEL ", "panel", "Lista tabel rysunku połączonych z Excelem: co zmieniło się w Excelu, aktualizacja, pokazanie tabeli w rysunku."),
        new("LIST", "Edytor tabel", "^C^C_TABLEUPLIST ", "list", "Duże okno z listą wszystkich tabel rysunku: podgląd arkusza Excel, zmiana pliku, arkusza i zakresu, nowe połączenia."),
        new("NEW", "Nowa tabela", "^C^C_TABLEUPNEW ", "new", "Wybierz plik Excel, arkusz i zakres — powstaje łącze danych (DATALINK) i tabela w rysunku."),
        new("EDIT", "Edytuj wybraną", KeepSel + "_TABLEUPEDIT ", "edit", "Duże okno na zaznaczonej tabeli: podgląd arkusza, zmiana pliku, arkusza i zakresu. Bez zaznaczenia — lista wszystkich tabel."),
        new("ALL", "Aktualizuj wszystko", "^C^C_TABLEUPALL ", "all", "Wszystkie tabele rysunku dostają dane z Excela. Format tabel zostaje."),
        new("SEL", "Aktualizuj wybrane", KeepSel + "_TABLEUPSEL ", "sel", "Zaznaczone tabele dostają dane z Excela, od razu i bez okna. Bez zaznaczenia — wskaż tabele."),
        new("OPEN", "Otwórz w Excelu", KeepSel + "_TABLEUPOPEN ", "excel", "Plik Excel zaznaczonej tabeli — na jej arkuszu, z zaznaczonym zakresem. Po poprawkach zapisz plik (Ctrl+S)."),
        new("RELINK", "Zmień plik", "^C^C_TABLEUPRELINK ", "relink", "Plik Excel przeniesiono albo zmieniono jego nazwę: wskaż nowe miejsce — dla wszystkich tabel z tego pliku naraz."),
    };

    [STAThread]
    static int Main(string[] a)
    {
        if (a.Length != 1) { Console.WriteLine("Użycie: MakeCui plik.cuix"); return 2; }
        var cad = Directory.GetDirectories(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + @"\Autodesk", "AutoCAD*")
                           .Where(d => File.Exists(Path.Combine(d, "AcCui.dll"))).OrderByDescending(d => d).FirstOrDefault();
        if (cad == null) { Console.WriteLine("Nie znaleziono AcCui.dll w Program Files\\Autodesk\\AutoCAD*"); return 1; }
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            var f = Path.Combine(cad, new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(f) ? Assembly.LoadFrom(f) : null;
        };
        Environment.SetEnvironmentVariable("PATH", cad + ";" + Environment.GetEnvironmentVariable("PATH"));
        var file = Path.GetFullPath(a[0]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Build(file);
        AddIcons(file);
        Console.WriteLine($"Zapisano: {file} ({new FileInfo(file).Length} B), AcCui z: {cad}");
        return 0;
    }

    static void Build(string file)
    {
        var cs = new CustomizationSection { MenuGroupName = Group };
        var mg = new MacroGroup(Group, cs.MenuGroup);
        var macros = new Dictionary<string, MenuMacro>();
        foreach (var b in Buttons)
        {
            var m = new MenuMacro(mg, b.Text, b.Macro, "ID_TUP_" + b.Id);
            m.macro.HelpString = b.Help;
            macros[b.Id] = m;
        }

        // widok klasyczny, pasek narzędzi; karta wstążki dla pełnego AutoCAD powstaje w locie (Ribbon.cs), nie tutaj
        var tb = new Toolbar(Group, cs.MenuGroup) { ToolbarVisible = ToolbarVisible.show, ToolbarOrient = ToolbarOrient.floating, XCoordinate = 600, YCoordinate = 250, Rows = 1 };
        foreach (var b in Buttons) new ToolbarButton(macros[b.Id].ElementID, b.Text, tb, -1);

        if (File.Exists(file)) File.Delete(file);
        cs.SaveAs(file);
    }

    /// <summary>Ikony w pakiecie CUIx, tak jak zapisuje je AutoCAD: część PNG, relacja "Image", wpis w Menu_Package_Info, nazwa przy makrze.</summary>
    static void AddIcons(string file)
    {
        var dir = Path.Combine(Path.GetTempPath(), "tableup_cui_icons");
        Directory.CreateDirectory(dir);
        Loader.Icons.SaveToolbarPngs(dir);

        using var z = ZipFile.Open(file, ZipArchiveMode.Update);
        string Read(string n) { using var r = new StreamReader(z.GetEntry(n)!.Open(), Encoding.UTF8); return r.ReadToEnd(); }
        void Write(string n, string s)
        {
            z.GetEntry(n)!.Delete();
            using var w = new StreamWriter(z.CreateEntry(n).Open(), new UTF8Encoding(false));
            w.Write(s);
        }

        var mg = Read("MenuGroup.cui");
        var rels = new StringBuilder();
        var parts = new StringBuilder();
        var now = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffffffzzz");
        int n = 0;
        foreach (var b in Buttons)
        {
            string small = $"tup_{b.Icon}_16.png", large = $"tup_{b.Icon}_32.png";
            int i = mg.IndexOf($"<MenuMacro UID=\"ID_TUP_{b.Id}\">", StringComparison.Ordinal);
            if (i < 0) throw new InvalidOperationException("Brak makra " + b.Id);
            int e = mg.IndexOf("</MenuMacro>", i, StringComparison.Ordinal);
            var one = mg[i..e].Replace("<SmallImage Name=\"\" />", $"<SmallImage Name=\"{small}\" />").Replace("<LargeImage Name=\"\" />", $"<LargeImage Name=\"{large}\" />");
            if (one == mg[i..e]) throw new InvalidOperationException("Brak miejsca na ikonę w makrze " + b.Id);
            mg = mg[..i] + one + mg[e..];
            foreach (var png in new[] { small, large })
            {
                z.CreateEntryFromFile(Path.Combine(dir, png), png);
                rels.Append($"<Relationship Type=\"Image\" Target=\"/{png}\" Id=\"Rtup{++n:x8}\" />");
                parts.Append($"  <PartData PartData_Name=\"/{png}\" PartData_Modified=\"{now}\" />\r\n");
            }
        }
        Write("MenuGroup.cui", mg);
        Write("_rels/.rels", Read("_rels/.rels").Replace("</Relationships>", rels + "</Relationships>"));
        Write("Menu_Package_Info.xml", Read("Menu_Package_Info.xml").Replace("  <PartData PartData_Name=\"/Menu_Package_Info.xml\"", parts + "  <PartData PartData_Name=\"/Menu_Package_Info.xml\""));
        var ct = Read("[Content_Types].xml");
        if (!ct.Contains("Extension=\"png\""))
            Write("[Content_Types].xml", ct.Replace("</Types>", "<Default Extension=\"png\" ContentType=\"image/png\" /></Types>"));
    }
}
