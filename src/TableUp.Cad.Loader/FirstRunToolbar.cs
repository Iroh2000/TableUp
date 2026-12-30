using System.IO;
using System.Reflection;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace TableUp.Loader;

/// <summary>
/// Pasek narzędzi TABLEUP powtarza kartę na wstążce, więc po PIERWSZEJ instalacji (instalator zostawia hide_toolbar.txt) chowamy go raz
/// na każdą wersję AutoCAD. Potem decyduje użytkownik: włączony pasek zostaje. Przy aktualizacji pliku nie ma — nic się nie zmienia.
/// Bez wstążki (widok klasyczny) pasek zostaje: to wtedy jedyne przyciski.
/// </summary>
static class FirstRunToolbar
{
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TABLEUP");
    static string Done => Path.Combine(Dir, $"toolbar_hidden_R{AcApp.Version.Major}.{AcApp.Version.Minor}.txt");
    static DateTime _until;

    public static void Init()
    {
        if (!File.Exists(Path.Combine(Dir, "hide_toolbar.txt")) || File.Exists(Done)) return;
        _until = DateTime.Now.AddMinutes(2);   // menu z pakietu AutoCAD wczytuje czasem dopiero po wtyczce
        AcApp.Idle += OnIdle;
    }

    static void OnIdle(object? s, EventArgs e)
    {
        try
        {
            if (DateTime.Now > _until || Convert.ToInt32(AcApp.GetSystemVariable("RIBBONSTATE")) != 1) { AcApp.Idle -= OnIdle; return; }
            var bar = Find(Get(AcApp.AcadApplication, "MenuGroups"), "TABLEUP") is { } group ? Find(Get(group, "Toolbars"), "TABLEUP") : null;
            if (bar == null) return;
            AcApp.Idle -= OnIdle;
            bar.GetType().InvokeMember("Visible", BindingFlags.SetProperty, null, bar, new object[] { false });
            File.WriteAllText(Done, DateTime.Now.ToString("s"));
        }
        catch (Exception ex)
        {
            AcApp.Idle -= OnIdle;
            try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "tableup_error.txt"), DateTime.Now + " pasek\n" + ex + "\n\n"); } catch { }
        }
    }

    // COM (MenuGroups, Toolbars) bez biblioteki typów — jedna wtyczka dla wielu wersji AutoCAD
    static object Get(object o, string name) => o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null)!;

    static object? Find(object collection, string name)
    {
        foreach (var x in (System.Collections.IEnumerable)collection)
            if (Get(x, "Name") is string n && n.Equals(name, StringComparison.OrdinalIgnoreCase)) return x;
        return null;
    }
}
