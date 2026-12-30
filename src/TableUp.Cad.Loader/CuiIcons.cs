using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TableUp.Loader;

/// <summary>
/// Ikony do CUIx (pasek narzędzi i karta wstążki w LT). Obraz jest jeden dla obu motywów, a pasek pokazuje je w 16 px, obok ikon CAD,
/// które zajmują całą kratkę. Dlatego osobny zestaw: rysunek w układzie 16×16 na całą kratkę, wypełnione kształty, linie równo na pikselach
/// (cienkie linie rozmywają się i wyglądają jak ikona wyłączona), jeden znak na ikonę. Wersja 32 px to ten sam rysunek w skali 2.
/// </summary>
static class CuiIcons
{
    static readonly Color Paper = Color.FromRgb(0xF4, 0xF6, 0xF9), Line = Color.FromRgb(0x4A, 0x53, 0x63), Edge = Color.FromRgb(0x9A, 0xA3, 0xB2),
                          Head = Color.FromRgb(0x2F, 0xC4, 0x93), Sheet = Color.FromRgb(0x1F, 0xA8, 0x73), Blue = Color.FromRgb(0x3F, 0xA9, 0xF5),
                          Orange = Color.FromRgb(0xF0, 0x96, 0x2A), Yellow = Color.FromRgb(0xF5, 0xBE, 0x2E), Dark = Color.FromRgb(0x2A, 0x31, 0x3D);

    public static void Save(string dir)
    {
        foreach (var (name, draw) in new (string, Action<DrawingContext, double>)[]
                 { ("panel", Panel), ("list", List), ("new", New), ("edit", Edit), ("all", All), ("sel", Sel), ("excel", Excel), ("relink", Relink) })
            foreach (var px in new[] { 16, 32 })
            {
                var v = new DrawingVisual();
                using (var dc = v.RenderOpen()) draw(dc, px / 16.0);
                var bmp = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(v);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var f = System.IO.File.Create(System.IO.Path.Combine(dir, $"tup_{name}_{px}.png"));
                enc.Save(f);
            }
    }

    static SolidColorBrush B(Color c) => new(c);

    static void Box(DrawingContext dc, double k, double x, double y, double w, double h, Color c) =>
        dc.DrawRectangle(B(c), null, new Rect(x * k, y * k, w * k, h * k));

    static void Path(DrawingContext dc, double k, string data, Color? stroke, Color? fill = null, double width = 2)
    {
        var g = Geometry.Parse(data).Clone();
        g.Transform = new ScaleTransform(k, k);
        var pen = stroke is Color s ? new Pen(B(s), width * k) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat, LineJoin = PenLineJoin.Miter } : null;
        dc.DrawGeometry(fill is Color f ? B(f) : null, pen, g);
    }

    /// <summary>Tabela: zielony nagłówek i kratka; cols, rows — liczba pól pod nagłówkiem.</summary>
    static void Table(DrawingContext dc, double k, int x, int y, int w, int h, int cols = 3, int rows = 2)
    {
        Box(dc, k, x, y, w, h, Edge);
        Box(dc, k, x + 1, y + 1, w - 2, h - 2, Paper);
        Box(dc, k, x + 1, y + 1, w - 2, 3, Head);
        for (int i = 1; i < cols; i++) Box(dc, k, x + Math.Round((w - 1.0) * i / cols), y + 1, 1, h - 2, Line);
        for (int i = 0; i < rows; i++) Box(dc, k, x + 1, y + 4 + Math.Round((h - 5.0) * i / rows), w - 2, 1, Line);
    }

    static void Panel(DrawingContext dc, double k) => Table(dc, k, 0, 1, 16, 14);

    /// <summary>Okno: pasek tytułu, po lewej lista (wiersze), po prawej tabela — "duże okno z listą wszystkich tabel".</summary>
    static void List(DrawingContext dc, double k)
    {
        Box(dc, k, 0, 1, 16, 14, Edge);
        Box(dc, k, 1, 2, 14, 12, Paper);
        Box(dc, k, 1, 2, 14, 2, Dark);
        Box(dc, k, 2, 6, 4, 2, Blue);
        Box(dc, k, 2, 9, 4, 1, Line);
        Box(dc, k, 2, 11, 4, 1, Line);
        Box(dc, k, 7, 5, 1, 9, Edge);
        Box(dc, k, 9, 6, 5, 2, Head);
        Box(dc, k, 9, 9, 5, 1, Line);
        Box(dc, k, 9, 11, 5, 1, Line);
        Box(dc, k, 11, 8, 1, 5, Line);
    }

    static void New(DrawingContext dc, double k)
    {
        Table(dc, k, 0, 0, 13, 12, 2);
        dc.DrawEllipse(B(Sheet), new Pen(B(Dark), 1 * k), new Point(11 * k, 11 * k), 4.5 * k, 4.5 * k);
        Box(dc, k, 8, 10, 6, 2, Colors.White);
        Box(dc, k, 10, 8, 2, 6, Colors.White);
    }

    static void Edit(DrawingContext dc, double k)
    {
        Table(dc, k, 0, 0, 13, 12, 2);
        Path(dc, k, "M 12.5,4.5 L 15.5,7.5 L 7.5,15.5 L 3.5,15.5 L 4.5,12.5 Z", Dark, Orange, 1);
    }

    /// <summary>Duże kółko ze strzałkami wokół małej tabeli: "wszystko od nowa".</summary>
    static void All(DrawingContext dc, double k)
    {
        Path(dc, k, "M 14,8 A 6,6 0 0 1 3.5,12", Blue);
        Path(dc, k, "M 2,8 A 6,6 0 0 1 12.5,4", Blue);
        Path(dc, k, "M 11,0.5 L 15,4.5 L 10,6 Z", null, Blue);
        Path(dc, k, "M 5,15.5 L 1,11.5 L 6,10 Z", null, Blue);
        Box(dc, k, 5, 5, 6, 6, Paper);
        Box(dc, k, 5, 5, 6, 2, Head);
        Box(dc, k, 8, 7, 1, 4, Line);
    }

    /// <summary>Tabela z zaznaczonym na niebiesko wierszem i strzałką: "tylko ta".</summary>
    static void Sel(DrawingContext dc, double k)
    {
        Table(dc, k, 0, 0, 13, 12, 2);
        Box(dc, k, 1, 5, 11, 3, Blue);
        dc.DrawEllipse(B(Dark), null, new Point(11 * k, 11 * k), 5 * k, 5 * k);
        Path(dc, k, "M 14,11 A 3,3 0 1 1 11,8", Blue, null, 1.6);
        Path(dc, k, "M 10,5.5 L 13,8 L 10,10.5 Z", null, Blue);
    }

    /// <summary>Zielony arkusz z kratką (bez logo producenta).</summary>
    static void Excel(DrawingContext dc, double k)
    {
        Path(dc, k, "M 2,0 H 11 L 14,3 V 16 H 2 Z", null, Sheet);
        Path(dc, k, "M 11,0 V 3 H 14 Z", null, Color.FromRgb(0xA5, 0xE3, 0xCB));
        Box(dc, k, 4, 5, 8, 9, Colors.White);
        Box(dc, k, 4, 8, 8, 1, Sheet);
        Box(dc, k, 4, 11, 8, 1, Sheet);
        Box(dc, k, 7, 5, 1, 9, Sheet);
    }

    /// <summary>Żółty folder ze strzałką: "plik jest gdzie indziej".</summary>
    static void Relink(DrawingContext dc, double k)
    {
        Path(dc, k, "M 0,2 H 6 L 8,4 H 16 V 15 H 0 Z", null, Yellow);
        Box(dc, k, 3, 8, 7, 2, Dark);
        Path(dc, k, "M 9,5.5 L 13,9 L 9,12.5 Z", null, Dark);
    }
}
