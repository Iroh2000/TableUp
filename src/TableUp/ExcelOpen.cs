using System.Runtime.InteropServices;

namespace TableUp;

/// <summary>Otwiera plik w Excelu na wskazanym arkuszu i zaznacza zakres (automatyzacja COM, bez referencji do Office).
/// Jeśli Excel już działa — używa go; jeśli plik jest już otwarty — tylko przełącza na niego.</summary>
public static class ExcelOpen
{
    [DllImport("ole32.dll")] static extern int CLSIDFromProgID([MarshalAs(UnmanagedType.LPWStr)] string progId, out Guid clsid);
    [DllImport("oleaut32.dll", PreserveSig = false)]
    static extern void GetActiveObject(ref Guid clsid, IntPtr reserved, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

    /// <returns>"" = OK, inaczej opis problemu</returns>
    public static string Open(string path, string sheet, string range)
    {
        if (CLSIDFromProgID("Excel.Application", out var clsid) != 0)
        {
            // brak Excela (np. inny program do .xlsx) — przynajmniej otwórz plik
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            return "";
        }

        dynamic? app = null;
        try { GetActiveObject(ref clsid, IntPtr.Zero, out object o); app = o; } catch { }
        app ??= Activator.CreateInstance(Type.GetTypeFromCLSID(clsid)!);
        if (app == null) return "Nie można uruchomić Excela.";

        app.Visible = true;
        dynamic? wb = null;
        foreach (dynamic w in app.Workbooks)
            if (string.Equals((string)w.FullName, path, StringComparison.OrdinalIgnoreCase)) { wb = w; break; }
        wb ??= app.Workbooks.Open(path);
        wb.Activate();

        if (sheet != "")
        {
            dynamic ws;
            try { ws = wb.Worksheets[sheet]; }
            catch { return $"W pliku nie ma arkusza „{sheet}”."; }
            ws.Activate();
            if (range != "")
                try
                {
                    dynamic rg = ws.Range[range];
                    app.Goto(rg, true);   // przewiń tak, żeby tabela była u góry
                    rg.Select();
                }
                catch { }
        }

        try
        {
            if ((int)app.WindowState == -4140) app.WindowState = -4143;   // zminimalizowany -> normalny
            AllowSetForegroundWindow(-1);
            SetForegroundWindow(new IntPtr((int)app.Hwnd));
        }
        catch { }
        return "";
    }
}
