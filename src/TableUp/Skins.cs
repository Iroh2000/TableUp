using System.Windows.Media;

namespace TableUp;

/// <summary>
/// Motyw kolorystyczny dużego okna ("skórka") = kolor (rodzina) × jasny / ciemny.
/// Dark = baza ciemna — plakietki listy i paski (Tc w MainWindow) biorą wtedy ciemne warianty.
/// Panel LT / wtyczki ma własne kolory wg motywu AutoCAD (PanelTheme) — skórki go nie zmieniają.
/// </summary>
public sealed class Skin
{
    public string Key = "", Name = "";
    public bool Dark;
    public string Header = "", HeaderBtn = "", HeaderBtnOn = "", HeaderSub = "";
    public string Card = "", Border = "", Field = "", BtnBg = "", BtnBorder = "", BtnFg = "", TextSub = "", Label = "", PreviewBg = "";
    public string Accent = "";
}

public static class Skins
{
    static Skin S(string key, string name, bool dark, string header, string hbtn, string hbtnOn, string hsub,
                  string card, string border, string field, string btnBg, string btnBorder, string btnFg, string textSub, string label, string preview, string accent) =>
        new() { Key = key, Name = name, Dark = dark, Header = header, HeaderBtn = hbtn, HeaderBtnOn = hbtnOn, HeaderSub = hsub,
                Card = card, Border = border, Field = field, BtnBg = btnBg, BtnBorder = btnBorder, BtnFg = btnFg, TextSub = textSub, Label = label, PreviewBg = preview, Accent = accent };

    /// <summary>Kolory (rodziny) w kolejności listy w ustawieniach.</summary>
    public static readonly (string key, string name)[] Colors =
    [
        ("fiolet", "Fioletowy"), ("grafit", "Grafit"), ("granat", "Nocny granat"), ("lesny", "Leśny"),
        ("morski", "Morski"), ("piaskowy", "Piaskowy"), ("malinowy", "Malinowy"),
    ];

    // każdy kolor w wersji jasnej i ciemnej; "fiolet" = dotychczasowe kolory 1.4 / 1.5 (jasny / ciemny), bez zmian
    static readonly Skin[] Light =
    [
        S("fiolet",  "Fioletowy",    false, "#3B3486", "#4C45A0", "#6A62C4", "#C9C5F0", "#FFFFFF", "#ECECF0", "#F1F1F4", "#FFFFFF", "#D9D9E0", "#222222", "#333333", "#9A9AA6", "#FAFAFB", "#D6336C"),
        S("grafit",  "Grafit",       false, "#3A3F47", "#4B515B", "#5E6672", "#C9CED6", "#FFFFFF", "#E4E6E9", "#F1F2F4", "#FFFFFF", "#D5D8DC", "#20242A", "#30353C", "#8E959E", "#FAFBFB", "#E8803A"),
        S("granat",  "Nocny granat", false, "#1C3461", "#284A85", "#3760A8", "#C3D3F0", "#FFFFFF", "#E1E7F2", "#EEF2F9", "#FFFFFF", "#CCD6E8", "#1C2433", "#2C3648", "#8592AB", "#F8FAFD", "#2F6FE0"),
        S("lesny",   "Leśny",        false, "#24553F", "#2F6A50", "#3D8264", "#C7E3D4", "#FFFFFF", "#E1ECE6", "#EEF5F1", "#FFFFFF", "#CBDDD3", "#1C2A23", "#2B3B33", "#839A8E", "#F8FBF9", "#C98A1E"),
        S("morski",  "Morski",       false, "#0F5E78", "#17738F", "#2389A8", "#BFE3EE", "#FFFFFF", "#DDEBF0", "#EEF5F8", "#FFFFFF", "#C9DDE5", "#1E2A30", "#2D3B42", "#7F98A3", "#F7FBFC", "#0E8FBF"),
        S("piaskowy","Piaskowy",     false, "#7A4E26", "#8E5F33", "#A87444", "#EED9C2", "#FFFCF7", "#EFE6DA", "#F6EFE5", "#FFFCF7", "#E2D5C4", "#2E2418", "#3D3122", "#9A8B78", "#FFFDF9", "#C0602A"),
        S("malinowy","Malinowy",     false, "#8C1D4F", "#A52A61", "#C23A76", "#F5C6DA", "#FFFFFF", "#F1E4EA", "#F8F0F4", "#FFFFFF", "#E6D0DA", "#2A1A21", "#3A2730", "#9C8691", "#FFFAFC", "#D6336C"),
    ];

    static readonly Skin[] DarkSet =
    [
        S("fiolet",  "Fioletowy",    true, "#3B3486", "#4C45A0", "#6A62C4", "#C9C5F0", "#1E2129", "#343B4A", "#262B36", "#2B303C", "#3E4556", "#ECEEF2", "#C7CBD4", "#8A93A6", "#15171D", "#D6336C"),
        S("grafit",  "Grafit",       true, "#22262D", "#353B45", "#4A525F", "#AEB6C2", "#1A1D22", "#2E333B", "#23272E", "#262B33", "#3A414C", "#E6E8EB", "#C4C9D0", "#8B939E", "#121418", "#E8803A"),
        S("granat",  "Nocny granat", true, "#13233F", "#1F3560", "#2C4A85", "#A9BEE6", "#151C2B", "#26324A", "#1B2438", "#1F2A40", "#33425F", "#E8EDF7", "#C2CCE0", "#8494B5", "#0F1522", "#4F8CFF"),
        S("lesny",   "Leśny",        true, "#1E3B2E", "#2C5442", "#3B6E57", "#B5D6C5", "#18211D", "#2A3A32", "#1F2B25", "#23312A", "#35483E", "#E6EFEA", "#C3D3CA", "#86A094", "#111814", "#D9A043"),
        S("morski",  "Morski",       true, "#0B4558", "#135A70", "#1C7088", "#9FD3E3", "#162229", "#263A44", "#1C2B33", "#1F3039", "#30474F", "#E4EFF3", "#BFD3DA", "#7F9CA8", "#0F181D", "#2BB0DC"),
        S("piaskowy","Piaskowy",     true, "#5A391B", "#6E4824", "#85592E", "#E0C7AA", "#221C16", "#3A3025", "#2A231B", "#2E261D", "#45392B", "#F0E8DD", "#D6CAB9", "#A08F7A", "#17130F", "#E0874A"),
        S("malinowy","Malinowy",     true, "#6E1640", "#86204F", "#A02C61", "#F0B8D0", "#22171C", "#3D2630", "#2B1D23", "#301F27", "#4A2F3B", "#F3E6EC", "#D9C3CD", "#A3879A", "#170F13", "#E5508A"),
    ];

    public static Skin Get(string color, bool dark) =>
        (dark ? DarkSet : Light).FirstOrDefault(s => s.Key == color) ?? (dark ? DarkSet[0] : Light[0]);

    /// <summary>Motyw z ustawień: kolor + tryb; tryb "auto" = jasny / ciemny jak AutoCAD (cadTheme: 0 = ciemny), bez AutoCAD — jak Windows.</summary>
    public static Skin Current(int cadTheme)
    {
        var mode = Settings.ThemeMode;
        bool dark = mode == "dark" || (mode == "auto" && (cadTheme >= 0 ? cadTheme == 0 : Notify.WindowsDark()));
        return Get(Settings.ThemeColor, dark);
    }

    public static Brush B(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
}
