namespace TableUp;

/// <summary>
/// W wtyczce nie ma własnej aplikacji WPF (okno działa w procesie AutoCAD) — zamiast App z TableUp.exe
/// te same dwie metody, z których korzysta wspólne okno.
/// </summary>
public static class App
{
    public static void T(string what) { }   // pomiar czasu startu exe — w CAD niepotrzebny
    public static void StopPulse() { }      // puls jest tylko dla LISP-a, który czeka na exe
}
