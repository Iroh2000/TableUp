using System.IO;
using System.Windows.Media.Imaging;

namespace TableUp;

/// <summary>
/// Wbudowane obrazy tła ("tapety") — zaszyte w pliku programu (EmbeddedResource "TABLEUP.tapety.*.jpg",
/// patrz TableUp.csproj i TableUp.Cad.csproj), więc są od razu po instalacji, bez dodatkowych plików obok exe
/// i tak samo we wtyczce AutoCAD. Własny obraz użytkownika działa jak dotąd (kopia w %LOCALAPPDATA%\TABLEUP\header.*).
///
/// W settings.txt (klucz headerimage) obraz wbudowany zapisany jest jako "wbudowany:&lt;klucz&gt;",
/// własny — jako ścieżka pliku, "" = bez obrazu. Resolve() zamienia jedno i drugie na ścieżkę na dysku,
/// bo reszta programu (MainWindow.ApplyHeaderImage, CropWindow) pracuje na plikach.
/// </summary>
public static class Wallpapers
{
    public const string Prefix = "wbudowany:";

    /// <summary>Obraz pokazywany od razu po instalacji (gdy w settings.txt nie ma jeszcze klucza headerimage).</summary>
    public const string DefaultKey = "1915";

    /// <summary>Zapis domyślny dla świeżej instalacji; "" (bez obrazu), gdy w tej wersji nie ma obrazów wbudowanych.
    /// Obrazów nie ma w repozytorium (.gitignore: src/TableUp/tapety) — program zbudowany bez nich pokazuje tylko „bez obrazu” i własny plik.</summary>
    public static string DefaultSetting => All.Length > 0 && Exists(DefaultKey) ? Setting(DefaultKey) : "";

    /// <summary>Klucz (nazwa pliku bez rozszerzenia) i nazwa w ustawieniach (klucz słownika, napis: Lang.S) — kolejność jak kafelki w ⚙.</summary>
    public static readonly (string Key, string Name)[] All = new[]
    {
        ("1915",       Lang.Key("settings.wallpaper.canakkale")),
        ("goldengate", Lang.Key("settings.wallpaper.goldenGate")),
        ("bosfor",     Lang.Key("settings.wallpaper.bosphorus")),
        ("hongkong",   Lang.Key("settings.wallpaper.hongKong")),
        ("gateshead",  Lang.Key("settings.wallpaper.gateshead")),
        ("newa",       Lang.Key("settings.wallpaper.neva")),
        ("ferrari",    Lang.Key("settings.wallpaper.ferrari")),
    }.Where(x => typeof(Wallpapers).Assembly.GetManifestResourceInfo("TABLEUP.tapety." + x.Item1 + ".jpg") != null).ToArray();

    public static bool IsBuiltin(string setting) => setting.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Klucz obrazu wbudowanego z zapisu w settings.txt ("" = to nie jest obraz wbudowany).</summary>
    public static string KeyOf(string setting) => IsBuiltin(setting) ? setting.Substring(Prefix.Length) : "";

    public static string Setting(string key) => Prefix + key;

    public static string Name(string key)
    {
        foreach (var (k, n) in All) if (k == key) return Lang.S(n);
        return key;
    }

    public static bool Exists(string key)
    {
        foreach (var (k, _) in All) if (k == key) return true;
        return false;
    }

    static Stream? Open(string key) =>
        typeof(Wallpapers).Assembly.GetManifestResourceStream("TABLEUP.tapety." + key + ".jpg");

    /// <summary>Obraz do kafelka w ustawieniach (bez zapisywania na dysk); null = nie ma takiego.</summary>
    public static BitmapImage? Image(string key, int decodeWidth = 0)
    {
        try
        {
            using var s = Open(key);
            if (s == null) return null;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0) b.DecodePixelWidth = decodeWidth;   // miniatura: mniej pamięci
            b.StreamSource = s;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch { return null; }
    }

    /// <summary>Zapis z settings.txt -> ścieżka pliku na dysku ("" = bez obrazu).
    /// Obraz wbudowany jest przy pierwszym użyciu rozpakowywany do %LOCALAPPDATA%\TABLEUP\tapety\.</summary>
    public static string Resolve(string setting)
    {
        if (setting == "") return "";
        if (!IsBuiltin(setting)) return File.Exists(setting) ? setting : "";
        var key = KeyOf(setting);
        if (!Exists(key)) return "";
        try
        {
            var dir = Path.Combine(Settings.Dir, "tapety");
            Directory.CreateDirectory(dir);
            var dst = Path.Combine(dir, key + ".jpg");
            using var s = Open(key);
            if (s == null) return "";
            // rozpakowanie raz: plik o tej samej długości zostawiamy (nowa wersja programu z innym obrazem — nadpisze)
            if (!File.Exists(dst) || new FileInfo(dst).Length != s.Length)
            {
                using var f = File.Create(dst);
                s.CopyTo(f);
            }
            return dst;
        }
        catch (Exception ex) { App.T("tapeta: " + ex.Message); return ""; }
    }
}
