param([long]$Hwnd, [string]$Text)
# wysyła tekst polecenia do okna LT przez WM_COPYDATA (dwData=1), jak panel TABLEUP
Add-Type -TypeDefinition @"
using System; using System.Runtime.InteropServices;
public static class CD {
  [StructLayout(LayoutKind.Sequential)] public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr SendMessageW(IntPtr h, int m, IntPtr w, ref COPYDATASTRUCT c);
  public static void Send(IntPtr h, string s) {
    var cds = new COPYDATASTRUCT(); cds.dwData = (IntPtr)1; cds.cbData = (s.Length + 1) * 2;
    cds.lpData = Marshal.StringToHGlobalUni(s);
    try { SendMessageW(h, 0x004A, IntPtr.Zero, ref cds); } finally { Marshal.FreeHGlobal(cds.lpData); }
  }
}
"@
$t = $Text.Replace('\n', "`n").Replace('\e', [string][char]27)
[CD]::Send([IntPtr]$Hwnd, $t)
"sent"
