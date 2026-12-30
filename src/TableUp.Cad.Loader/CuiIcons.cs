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
    static readonly Color Head = Color.FromRgb(0x2F, 0xC4, 0x93), Sheet = Color.FromRgb(0x1F, 0xA8, 0x73), Violet = Color.FromRgb(0x7F, 0x6F, 0xE6),
                          Lavender = Color.FromRgb(0xA9, 0xA2, 0xEC), Dark = Color.FromRgb(0x2A, 0x24, 0x66);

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

    static void Panel(DrawingContext dc, double k)
    {
        Box(dc, k, 0, 1, 4, 4, Head);
        Box(dc, k, 5, 1, 11, 4, Head);
        Box(dc, k, 0, 6, 4, 4, Lavender);
        Box(dc, k, 5, 6, 11, 4, Lavender);
        Box(dc, k, 0, 11, 4, 4, Lavender);
        Box(dc, k, 5, 11, 11, 4, Violet);
    }

    /// <summary>Okno: pasek tytułu, po lewej lista (wiersze), po prawej tabela — "duże okno z listą wszystkich tabel".</summary>
    static void List(DrawingContext dc, double k)
    {
        Box(dc, k, 0, 1, 16, 3, Violet);
        Box(dc, k, 0, 5, 5, 3, Head);
        Box(dc, k, 0, 9, 5, 2, Lavender);
        Box(dc, k, 0, 12, 5, 3, Lavender);
        Box(dc, k, 6, 5, 10, 10, Lavender);
    }

    static void New(DrawingContext dc, double k)
    {
        Box(dc, k, 0, 0, 6, 6, Lavender);
        Box(dc, k, 7, 0, 6, 6, Lavender);
        Box(dc, k, 0, 7, 6, 6, Lavender);
        dc.DrawEllipse(B(Sheet), new Pen(B(Dark), 1 * k), new Point(11 * k, 11 * k), 4.5 * k, 4.5 * k);
        Box(dc, k, 8, 10, 6, 2, Colors.White);
        Box(dc, k, 10, 8, 2, 6, Colors.White);
    }

    static void Edit(DrawingContext dc, double k)
    {
        Box(dc, k, 0, 0, 6, 4, Lavender);
        Box(dc, k, 7, 0, 6, 4, Lavender);
        Box(dc, k, 0, 5, 6, 4, Lavender);
        Box(dc, k, 0, 10, 3, 4, Lavender);
        Path(dc, k, "M 12.5,4.5 L 15.5,7.5 L 7.5,15.5 L 3.5,15.5 L 4.5,12.5 Z", Dark, Head, 1);
    }

    /// <summary>Znak programu (lecąca tabela ze strzałką): "wszystkie tabele" — główny przycisk, jak na wstążce.</summary>
    static void All(DrawingContext dc, double k)
    {
        // znak programu narysowany pod 16 px: rzędy przesunięte o całe piksele, strzałka z przezroczystym odstępem od komórek
        var arrow = Geometry.Parse("M 12,0.3 L 16,5.2 H 14 C 14,11.2 10.4,15.6 3.2,16 C 7.8,14.2 10.2,10.6 10.2,5.2 H 8 Z");
        var hole = Geometry.Combine(arrow, arrow.GetWidenedPathGeometry(new Pen(Brushes.Black, 1.9)), GeometryCombineMode.Union, null);
        foreach (var (x, y, w, c) in new[] { (4, 1, 4, Head), (9, 1, 4, Head), (2, 6, 4, Lavender), (7, 6, 5, Lavender), (0, 11, 4, Violet), (5, 11, 5, Violet) })
        {
            var cell = Geometry.Combine(new RectangleGeometry(new Rect(x, y, w, 4)), hole, GeometryCombineMode.Exclude, new ScaleTransform(k, k));
            dc.DrawGeometry(B(c), null, cell);
        }
        var a = arrow.Clone();
        a.Transform = new ScaleTransform(k, k);
        dc.DrawGeometry(new LinearGradientBrush(Violet, Head, new Point(0, 1), new Point(0.75, 0.45)), null, a);
    }

    /// <summary>Jeden wiersz zaznaczony i strzałka w kolorze zaznaczenia: "tylko zaznaczone".</summary>
    static void Sel(DrawingContext dc, double k)
    {
        Box(dc, k, 0, 1, 13, 4, Lavender);
        Box(dc, k, 0, 6, 13, 4, Head);
        Box(dc, k, 0, 11, 13, 4, Lavender);
        Path(dc, k, "M 11.5,1.5 L 15.5,6.5 H 13.5 V 15.5 H 9.5 V 6.5 H 7.5 Z", Dark, Head, 1);
    }

    /// <summary>Zielony arkusz z kratką (bez logo producenta).</summary>
    static void Excel(DrawingContext dc, double k)
    {
        Path(dc, k, "M 1,0 H 9 L 12,3 V 16 H 1 Z", null, Sheet);
        foreach (var y in new[] { 5, 8, 11 }) { Box(dc, k, 3, y, 3, 2, Colors.White); Box(dc, k, 7, y, 3, 2, Colors.White); }
        Path(dc, k, "M 7.5,8.5 H 11.5 V 5.5 L 15.5,9.5 L 11.5,13.5 V 10.5 H 7.5 Z", Dark, Lavender, 1);
    }

    /// <summary>Lawendowy folder ze strzałką: "plik jest gdzie indziej".</summary>
    static void Relink(DrawingContext dc, double k)
    {
        Path(dc, k, "M 0,2 H 6 L 8,4 H 16 V 15 H 0 Z", null, Lavender);
        Box(dc, k, 3, 8, 7, 2, Dark);
        Path(dc, k, "M 9,5.5 L 13,9 L 9,12.5 Z", null, Dark);
    }
}
