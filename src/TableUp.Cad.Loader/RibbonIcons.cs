using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TableUp.Loader;

/// <summary>Stan tabel pokazywany na wstążce (ikona wskaźnika).</summary>
public enum TableState { Unknown, Checking, NoTables, Ok, Changed, Problem }

/// <summary>
/// Ikony karty TableUp, rysowane w kodzie: płaskie pola tabeli z logo, bez konturów.
/// Zielony = czynność, lawendowy i fioletowy = tabela, różowy = zmienione dane.
/// Każda ikona ma osobny rysunek 32 i 16 px (albo jeden, skalowany). Prostokąty są dociągane do pikseli ekranu,
/// a bitmapa ma tyle pikseli, ile trzeba przy skali Windows (125 %, 150 %...).
/// Bez zależności od AutoCAD — motyw i skalę ustawia Ribbon.cs (narzędzia MakeCui używają tylko SaveToolbarPngs).
/// </summary>
public static class Icons
{
    /// <summary>Ciemny motyw AutoCAD (COLORTHEME = 0).</summary>
    public static bool Dark { get; set; } = true;

    /// <summary>Skala ekranu: 1 = 100 %, 1.5 = 150 %.</summary>
    public static double Scale { get; set; } = 1;

    /// <summary>Ikony do CUIx (narzędzia tools/MakeCui i tools/MakeCuiLt): tup_{panel,all,edit,new,sel,excel,relink}_{16,32}.png.</summary>
    public static void SaveToolbarPngs(string dir) => CuiIcons.Save(dir);

    // ---------- kolory ----------

    static Color Rgb(int c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);

    static Color Green => Rgb(Dark ? 0x2FCB97 : 0x1D9E75);
    static Color Violet => Rgb(Dark ? 0x8278E6 : 0x3C3489);
    static Color Lavender => Rgb(0xA9A2EC);
    static Color Pink => Rgb(Dark ? 0xE8648F : 0xD4537E);
    static Color Red => Rgb(Dark ? 0xE5534B : 0xC93C35);
    static Color Gray => Rgb(Dark ? 0x8E98A8 : 0x7C8493);
    /// <summary>Tło wstążki — "wycięte" pola w ikonie arkusza.</summary>
    static Color Paper => Rgb(Dark ? 0x3B4453 : 0xF5F6F7);
    /// <summary>Znak na lawendowym tle, jednakowy w obu motywach.</summary>
    static Color OnLavender => Rgb(0x3C3489);

    // ---------- rysowanie ----------

    /// <summary>Płótno w jednostkach rysunku (32 albo 16 na bok).</summary>
    sealed class Canvas(DrawingContext dc, double pixelsPerUnit)
    {
        double Snap(double v) => Math.Round(v * pixelsPerUnit, MidpointRounding.AwayFromZero) / pixelsPerUnit;

        /// <summary>Prostokąt z krawędziami na pełnych pikselach.</summary>
        public void Rect(double x, double y, double w, double h, Color c, double r = 1)
        {
            double x0 = Snap(x), y0 = Snap(y), x1 = Snap(x + w), y1 = Snap(y + h);
            dc.DrawRoundedRectangle(new SolidColorBrush(c), null, new Rect(x0, y0, x1 - x0, y1 - y0), r, r);
        }

        public void Fill(string path, Color c) => Fill(Geometry.Parse(path), new SolidColorBrush(c));
        public void Fill(Geometry g, Brush b) => dc.DrawGeometry(b, null, g);

        public void Line(string path, Color c, double width) =>
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(c), width)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Geometry.Parse(path));

        public void Circle(double x, double y, double r, Color c) => dc.DrawEllipse(new SolidColorBrush(c), null, new Point(x, y), r, r);
    }

    static ImageSource Render(int size, int units, Action<Canvas> draw)
    {
        int px = Math.Max(size, (int)Math.Round(size * Scale));
        double perDip = (double)px / size, unit = (double)size / units;
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(unit, unit));
            draw(new Canvas(dc, perDip * unit));
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(px, px, 96 * perDip, 96 * perDip, PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Ikona dużego przycisku: własny rysunek 32 i uproszczony 16 px (gdy AutoCAD zwinie grupę).</summary>
    static (ImageSource big, ImageSource small) Pair(Action<Canvas> draw32, Action<Canvas> draw16) => (Render(32, 32, draw32), Render(16, 16, draw16));

    /// <summary>Ikona małego przycisku: rysunek 16×16; 32 px to ten sam w skali 2.</summary>
    static (ImageSource big, ImageSource small) Small(Action<Canvas> draw16) => (Render(32, 16, draw16), Render(16, 16, draw16));

    // ---------- duże przyciski ----------

    /// <summary>Znak z logo: pochylona tabela, której prawy brzeg przechodzi w strzałkę w górę.</summary>
    public static (ImageSource big, ImageSource small) UpdateAll()
    {
        return (Render(32, 32, c => Draw(c, 32)), Render(16, 16, c => Draw(c, 16)));

        static void Draw(Canvas c, int units)
        {
            // układ logo: pole 456×480 od punktu (66, 14), wyśrodkowane w kwadracie
            double k = units / 480.0;
            var place = new Matrix(k, 0, 0, k, (units - 456 * k) / 2 - 66 * k, -14 * k);

            var arrow = Geometry.Parse("M 396,30 L 506,186 H 440 C 440,356 330,474 84,478 C 244,438 336,340 336,186 H 286 Z");
            // odstęp między tabelą a strzałką; w 16 px szerszy, żeby został cały piksel
            var gap = arrow.GetWidenedPathGeometry(new Pen(Brushes.Black, units == 16 ? 52 : 44));
            var corner = Geometry.Parse("M 446,186 V 470 H 136 Z");
            var cut = Geometry.Combine(Geometry.Combine(gap, arrow, GeometryCombineMode.Union, null), corner, GeometryCombineMode.Union, null);

            var slant = new TransformGroup { Children = { new SkewTransform(-16, 0), new TranslateTransform(27.5, 0) } };
            var rows = new[] { (96.0, Green), (226.0, Lavender), (356.0, Violet) };
            foreach (var (y, color) in rows)
                foreach (var x in new[] { 118.0, 275.0 })
                {
                    var cell = new RectangleGeometry(new Rect(x, y, 133, 106), 8, 8, slant);
                    var g = Geometry.Combine(cell, cut, GeometryCombineMode.Exclude, null, 0.05, ToleranceType.Absolute);
                    g.Transform = new MatrixTransform(place);
                    c.Fill(g, new SolidColorBrush(color));
                }

            var a = arrow.Clone();
            a.Transform = new MatrixTransform(place);
            c.Fill(a, new LinearGradientBrush(Violet, Green, place.Transform(new Point(150, 462)), place.Transform(new Point(400, 230)))
            { MappingMode = BrushMappingMode.Absolute });
        }
    }

    /// <summary>Lista tabel: nagłówek i dwa wiersze.</summary>
    public static (ImageSource big, ImageSource small) Panel() => Pair(
        c =>
        {
            c.Rect(2, 3, 8, 8, Green, 1.5); c.Rect(12, 3, 18, 8, Green, 1.5);
            c.Rect(2, 12, 8, 8, Lavender, 1.5); c.Rect(12, 12, 18, 8, Lavender, 1.5);
            c.Rect(2, 21, 8, 8, Lavender, 1.5); c.Rect(12, 21, 18, 8, Violet, 1.5);
        },
        c =>
        {
            c.Rect(0, 1, 4, 4, Green); c.Rect(5, 1, 11, 4, Green);
            c.Rect(0, 6, 4, 4, Lavender); c.Rect(5, 6, 11, 4, Lavender);
            c.Rect(0, 11, 4, 4, Lavender); c.Rect(5, 11, 11, 4, Violet);
        });

    /// <summary>Arkusz z kratką i strzałką na zewnątrz (bez logo producenta).</summary>
    public static (ImageSource big, ImageSource small) OpenExcel() => Pair(
        c =>
        {
            c.Fill("M 6,2 H 18 L 25,9 V 14 H 19 V 21 H 25 V 30 H 6 A 2,2 0 0 1 4,28 V 4 A 2,2 0 0 1 6,2 Z", Green);
            foreach (var y in new[] { 11, 17, 23 }) { c.Rect(7, y, 4, 4, Paper, 0.6); c.Rect(13, y, 4, 4, Paper, 0.6); }
            c.Fill("M 21,16 H 25 V 11.5 L 31,17.5 L 25,23.5 V 19 H 21 Z", Violet);
        },
        c =>
        {
            c.Fill("M 2,0 H 8 L 12,4 V 6 H 9 V 11 H 12 V 16 H 2 A 1,1 0 0 1 1,15 V 1 A 1,1 0 0 1 2,0 Z", Green);
            foreach (var y in new[] { 6, 9, 12 }) { c.Rect(3, y, 2, 2, Paper, 0); c.Rect(6, y, 2, 2, Paper, 0); }
            c.Fill("M 10,7.5 H 12 V 5 L 16,8.5 L 12,12 V 9.5 H 10 Z", Violet);
        });

    /// <summary>Otwarta książka.</summary>
    public static (ImageSource big, ImageSource small) Help() => Pair(
        c =>
        {
            c.Fill("M 2,6 C 7,4 12,4.5 15,7 V 28 C 12,25.5 7,25 2,27 Z", Violet);
            c.Fill("M 30,6 C 25,4 20,4.5 17,7 V 28 C 20,25.5 25,25 30,27 Z", Lavender);
        },
        c =>
        {
            c.Fill("M 0,3 C 3,2 5.5,2 7,3.5 V 14.5 C 5.5,13 3,13 0,14 Z", Violet);
            c.Fill("M 16,3 C 13,2 10.5,2 9,3.5 V 14.5 C 10.5,13 13,13 16,14 Z", Lavender);
        });

    // ---------- małe przyciski ----------

    /// <summary>Jeden wiersz tabeli i strzałka w górę.</summary>
    public static (ImageSource big, ImageSource small) UpdateSelected() => Small(c =>
    {
        c.Rect(0, 1, 8, 4, Lavender); c.Rect(0, 6, 8, 4, Green); c.Rect(0, 11, 8, 4, Lavender);
        c.Fill("M 12.5,1 L 16,6 H 14 V 15 H 11 V 6 H 9 Z", Green);
    });

    /// <summary>Pola tabeli i plus.</summary>
    public static (ImageSource big, ImageSource small) New() => Small(c =>
    {
        c.Rect(1, 1, 6, 6, Lavender); c.Rect(8, 1, 6, 6, Lavender); c.Rect(1, 8, 6, 6, Lavender);
        c.Rect(11, 8, 2, 8, Green, 0.5); c.Rect(8, 11, 8, 2, Green, 0.5);
    });

    /// <summary>Pola tabeli i ołówek.</summary>
    public static (ImageSource big, ImageSource small) Edit() => Small(c =>
    {
        c.Rect(0, 1, 7, 4, Lavender); c.Rect(8, 1, 7, 4, Lavender); c.Rect(0, 6, 7, 4, Lavender); c.Rect(0, 11, 4, 4, Lavender);
        c.Fill("M 12.7,5 L 15.6,7.9 L 8.8,14.7 L 5.3,15.5 L 6,11.7 Z", Green);
    });

    /// <summary>Okno: pasek tytułu, lista po lewej, podgląd arkusza po prawej.</summary>
    public static (ImageSource big, ImageSource small) Editor() => Small(c =>
    {
        c.Rect(0, 0, 16, 3, Violet);
        c.Rect(0, 4, 5, 3, Green, 0.7); c.Rect(0, 8, 5, 3, Lavender, 0.7); c.Rect(0, 12, 5, 3, Lavender, 0.7);
        c.Rect(6, 4, 10, 11, Lavender);
    });

    /// <summary>Folder ze strzałką: plik jest gdzie indziej.</summary>
    public static (ImageSource big, ImageSource small) Relink() => Small(c =>
    {
        c.Fill("M 1,2 H 6 L 7.5,4 H 15 A 1,1 0 0 1 16,5 V 13 A 1,1 0 0 1 15,14 H 1 A 1,1 0 0 1 0,13 V 3 A 1,1 0 0 1 1,2 Z", Lavender);
        c.Fill("M 4,8 H 8 V 5.5 L 12.5,9 L 8,12.5 V 10 H 4 Z", OnLavender);
    });

    public static (ImageSource big, ImageSource small) About() => Small(c =>
    {
        c.Circle(8, 8, 7, Lavender);
        c.Rect(7, 7, 2, 5, OnLavender, 0.3); c.Rect(7, 4, 2, 2, OnLavender, 0.7);
    });

    /// <summary>Kartka i strzałka w dół: zapis do pliku.</summary>
    public static (ImageSource big, ImageSource small) Log() => Small(c =>
    {
        c.Fill("M 3,0 H 9 L 13,4 V 7 H 10 V 11 H 7 L 10.5,15 H 3 A 1,1 0 0 1 2,14 V 1 A 1,1 0 0 1 3,0 Z", Lavender);
        c.Fill("M 11,8 H 14 V 12 H 16 L 12.5,16 L 9,12 H 11 Z", Green);
    });

    // ---------- wskaźnik stanu ----------

    /// <summary>Zmienione — tabela z różowym wierszem; pozostałe — kółko w kolorze stanu ze znakiem.</summary>
    public static (ImageSource big, ImageSource small) Status(TableState state) => Small(c =>
    {
        if (state == TableState.Changed)
        {
            foreach (var y in new[] { 1, 11 })
                foreach (var x in new[] { 1, 6, 11 }) c.Rect(x, y, 4, 4, Lavender);
            c.Rect(0, 6, 16, 4, Pink);
            return;
        }
        c.Circle(8, 8, 7, state switch { TableState.Ok => Green, TableState.Problem => Red, _ => Gray });
        var w = Colors.White;
        switch (state)
        {
            case TableState.Ok: c.Line("M 4.7,8.3 L 7,10.6 L 11.3,5.7", w, 1.8); break;
            case TableState.Problem: c.Rect(7, 4, 2, 5, w, 0.5); c.Rect(7, 10, 2, 2, w, 0.7); break;
            case TableState.Checking: foreach (var x in new[] { 5, 8, 11 }) c.Circle(x, 8, 1.1, w); break;
            case TableState.NoTables: c.Rect(4, 7, 8, 2, w, 0.5); break;
            default:
                c.Line("M 5.8,6.2 A 2.2,2.2 0 1 1 9.2,8 C 8.3,8.6 8,8.9 8,9.6", w, 1.6);
                c.Rect(7, 11, 2, 2, w, 0.7);
                break;
        }
    });
}
