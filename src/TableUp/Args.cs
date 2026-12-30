using System.IO;

namespace TableUp;

public sealed class Args
{
    public string Out = Path.Combine(Path.GetTempPath(), "tableup_out.txt");
    public string File = "", Rel = "", Sheet = "", Range = "", DwgDir = "", Title = "";
    public string Batch = "";   // plik z listą tabel do odświeżenia bez okna
    public string List = "";    // plik z listą tabel -> okno z listą połączeń
    public string Select = "";  // id tabeli otwartej na starcie
    public bool Collapsed;      // lista po lewej schowana na starcie
    public string SelectHandle = "";  // uchwyt tabeli / łącza otwartego na starcie (po "Zapisz" okno wraca na to samo)
    public bool Restore;        // ponowne otwarcie po "Zapisz": ten sam stan listy (☰) co przed zamknięciem
    public long Owner;          // HWND okna AutoCAD — nasze okno jest jego "dzieckiem" i nie chowa się pod CAD
    public string Alive = "";   // plik "pulsu": LISP czeka, dopóki program żyje
    public string Cells = "";   // treść tabel bez odcisku (porównanie z Excelem: "Excel zmieniony")
    public string Progress = ""; // plik postępu zapisu w CAD (LISP: "i \t z \t nazwa" / "done") -> pasek postępu
    public string Shot = "";    // tryb testowy: zrzut okna do PNG i wyjście
    public string StartAction = ""; // "new" / "relocate" — od razu po otwarciu (przyciski wstążki we wtyczce)
    public string Notify = "";      // lista tabel -> tylko sprawdzenie Excela i powiadomienie obok CAD (po otwarciu rysunku)
    public int CadTheme = -1;       // COLORTHEME AutoCAD: 0 = ciemny, 1 = jasny, -1 = nie wiadomo (motyw "jak w AutoCAD")
    public string DwgName = "";     // nazwa rysunku do pokazania w powiadomieniu

    public static Args Parse(string[] a)
    {
        // najpierw strona kodowa (patrz Hex.cs) — musi być ustawiona, zanim odkodujemy inne pola poniżej
        for (int i = 0; i + 1 < a.Length; i += 2)
            if (a[i].Equals("--codepage", StringComparison.OrdinalIgnoreCase)) int.TryParse(a[i + 1], out Hex.Codepage);
        for (int i = 0; i + 1 < a.Length; i += 2)
            if (a[i].Equals("--legacy", StringComparison.OrdinalIgnoreCase)) Hex.Legacy = a[i + 1] == "1";
        var r = new Args();
        for (int i = 0; i + 1 < a.Length; i += 2)
        {
            string v = a[i + 1];
            switch (a[i].ToLowerInvariant())
            {
                case "--out": r.Out = v; break;
                case "--file": r.File = v; break;
                case "--rel": r.Rel = Hex.Decode(v); break;
                case "--sheet": r.Sheet = Hex.Decode(v); break;
                case "--range": r.Range = v; break;
                case "--dwgdir": r.DwgDir = Hex.Decode(v); break;
                case "--title": r.Title = v; break;
                case "--batch": r.Batch = v; break;
                case "--list": r.List = v; break;
                case "--select": r.Select = v; break;
                case "--collapsed": r.Collapsed = v == "1"; break;
                case "--select-handle": r.SelectHandle = v; break;
                case "--restore": r.Restore = v == "1"; break;
                case "--owner": long.TryParse(v, out r.Owner); break;
                case "--alive": r.Alive = v; break;
                case "--cells": r.Cells = v; break;
                case "--progress": r.Progress = v; break;
                case "--shot": r.Shot = v; break;
                case "--start": r.StartAction = v; break;
                case "--notify": r.Notify = v; break;
                case "--cadtheme": int.TryParse(v, out r.CadTheme); break;
                case "--dwgname": r.DwgName = Hex.Decode(v); break;
            }
        }
        return r;
    }

    /// <summary>Szuka pliku: najpierw ścieżka pełna, potem względna od folderu rysunku.</summary>
    public static string Resolve(string file, string rel, string dwgDir)
    {
        if (!string.IsNullOrEmpty(file) && System.IO.File.Exists(file)) return file;
        if (!string.IsNullOrEmpty(rel) && !string.IsNullOrEmpty(dwgDir))
        {
            var p = Path.GetFullPath(Path.Combine(dwgDir, rel));
            if (System.IO.File.Exists(p)) return p;
        }
        return "";
    }

    public static string RelativeTo(string file, string dwgDir)
    {
        if (string.IsNullOrEmpty(dwgDir) || string.IsNullOrEmpty(file)) return "";
        if (!string.Equals(Path.GetPathRoot(file), Path.GetPathRoot(dwgDir), StringComparison.OrdinalIgnoreCase)) return "";
#if NETFRAMEWORK
        return Compat48.RelativePath(dwgDir, file);
#else
        return Path.GetRelativePath(dwgDir, file);
#endif
    }
}
