using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace TableUp;

/// <summary>
/// Ikony wektorowe w jednej siatce 14×14 i jednej grubości linii — przyciski i plakietki okna oraz panelu AutoCAD.
/// Znaki czcionki (⟳ ⌖ ✓) miały różne rozmiary i grubości, obok rysowanej lupy wyglądało to jak bałagan.
/// Kolor: bez pędzla ikona bierze Foreground najbliższego przycisku / tekstu (także wyszarzony stan).
/// </summary>
public static class Glyphs
{
    const double Grid = 14, Stroke = 1.6;

    // ↻ — łuk prawie pełny, grot na górze po prawej (zgodnie z ruchem wskazówek)
    static readonly Geometry RefreshG = Geometry.Parse("M 11.5,8.6 A 4.8,4.8 0 1 1 10.4,3.6 M 10.1,0.6 L 10.4,3.6 L 7.4,3.4");
    static readonly Geometry MagnifierG = Geometry.Parse("M 10.2,6 A 4.2,4.2 0 1 1 10.2,5.99 Z M 9.1,9.1 L 12.8,12.8");
    static readonly Geometry CheckG = Geometry.Parse("M 2.5,7.4 L 5.7,10.6 L 11.6,3.6");
    static readonly Geometry CrossG = Geometry.Parse("M 3.2,3.2 L 10.8,10.8 M 10.8,3.2 L 3.2,10.8");
    // kartka z zagiętym rogiem — "dziennik" (log); znak zapytania dorysowany osobno (Log()), bo Path nie rysuje tekstu
    static readonly Geometry LogG = Geometry.Parse("M 3.2,1 H 8.4 L 11,3.6 V 13 H 3.2 Z M 8.4,1 V 3.6 H 11");
    // słońce: kółko (dwa półokręgi) + 8 promieni — nie czcionka (☀ bez promieni / nieprzewidywalne na różnych maszynach)
    static readonly Geometry SunG = Geometry.Parse(
        "M3.8,7 A3.2,3.2 0 1 1 10.2,7 A3.2,3.2 0 1 1 3.8,7 Z " +
        "M11.3,7 L13.3,7 M10.04,10.04 L11.45,11.45 M7,11.3 L7,13.3 M3.96,10.04 L2.55,11.45 " +
        "M2.7,7 L0.7,7 M3.96,3.96 L2.55,2.55 M7,2.7 L7,0.7 M10.04,3.96 L11.45,2.55");
    // księżyc: dwa łuki między tymi samymi punktami (różne promienie) — sierp jako wypełniony obszar między nimi
    static readonly Geometry MoonG = Geometry.Parse("M7,1.5 A6,6 0 0 1 7,12.5 A4.4,4.4 0 0 0 7,1.5 Z");
    static readonly Geometry PlusG = Geometry.Parse("M7,2 V12 M2,7 H12");
    // ustawienia: dwa suwaki (nie koło zębate — obok słońca motywu wyglądało prawie tak samo)
    static readonly Geometry GearG = Geometry.Parse(
        "M1,4 H3.4 M6.6,4 H13 M1,10 H7.4 M10.6,10 H13 " +
        "M6.6,4 A1.6,1.6 0 1 1 3.4,4 A1.6,1.6 0 1 1 6.6,4 Z M10.6,10 A1.6,1.6 0 1 1 7.4,10 A1.6,1.6 0 1 1 10.6,10 Z");

    public static FrameworkElement Gear(Brush? b = null, double size = Grid) => Make(GearG, b, size);

    public static FrameworkElement Refresh(Brush? b = null, double size = Grid) => Make(RefreshG, b, size);
    public static FrameworkElement Magnifier(Brush? b = null, double size = Grid) => Make(MagnifierG, b, size);
    public static FrameworkElement Check(Brush? b = null, double size = Grid) => Make(CheckG, b, size);
    public static FrameworkElement Cross(Brush? b = null, double size = Grid) => Make(CrossG, b, size);
    public static FrameworkElement Sun(Brush? b = null, double size = Grid) => Make(SunG, b, size);
    public static FrameworkElement Plus(Brush? b = null, double size = Grid) => Make(PlusG, b, size, 2.4);

    // Folder jak w Eksploratorze Windows: tylna część z zakładką (ciemniejsza), przednia z gradientem i jasnym brzegiem u góry.
    // Kolory stałe (nie z motywu) — dobrze widać na jasnym i ciemnym tle. Nie emoji 📁: WPF rysuje emoji jednym kolorem,
    // na Windows 10 to cienki kontur (sprawdzone); wcześniejszy płaski wektor był za mały.
    static readonly Geometry FolderBackG = Geometry.Parse("M1,3.2 Q1,2 2.2,2 H6.2 L7.8,3.6 H13.8 Q15,3.6 15,4.8 V12 Q15,13.2 13.8,13.2 H2.2 Q1,13.2 1,12 Z");
    static readonly Geometry FolderFrontG = Geometry.Parse("M1,6.4 Q1,5.2 2.2,5.2 H13.8 Q15,5.2 15,6.4 V12 Q15,13.2 13.8,13.2 H2.2 Q1,13.2 1,12 Z");
    static readonly Geometry FolderShineG = Geometry.Parse("M2.2,5.9 H13.8");
    static readonly Brush FolderBack = Freeze(Color.FromRgb(0xD9, 0x9A, 0x00));
    static readonly Brush FolderEdge = Freeze(Color.FromRgb(0xB8, 0x82, 0x00));
    static readonly Brush FolderFront = FreezeGradient(Color.FromRgb(0xFF, 0xDE, 0x6E), Color.FromRgb(0xF4, 0xB4, 0x00));
    static readonly Brush FolderShine = Freeze(Color.FromArgb(0xB0, 0xFF, 0xF6, 0xD0));
    static Brush FreezeGradient(Color top, Color bottom) { var b = new LinearGradientBrush(top, bottom, 90); b.Freeze(); return b; }

    /// <summary>Kolorowy folder (16 px, trochę większy od innych ikon) — przycisk "Zmień lokalizację pliku…".</summary>
    public static FrameworkElement Folder(double size = 17)
    {
        var g = new System.Windows.Controls.Grid { Width = 16, Height = 16 };
        g.Children.Add(new Path { Data = FolderBackG, Fill = FolderBack, Stroke = FolderEdge, StrokeThickness = 0.6, Stretch = Stretch.None });
        g.Children.Add(new Path { Data = FolderFrontG, Fill = FolderFront, Stroke = FolderEdge, StrokeThickness = 0.6, Stretch = Stretch.None });
        g.Children.Add(new Path { Data = FolderShineG, Stroke = FolderShine, StrokeThickness = 0.9, Stretch = Stretch.None });
        var res = new Viewbox { Width = size, Height = size, Child = g, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        return res;
    }

    /// <summary>Księżyc — wypełniony sierp (nie obrys, jak reszta): obrys dwóch łuków wyglądałby jak przypadkowe kreski.</summary>
    public static FrameworkElement Moon(Brush? b = null, double size = Grid)
    {
        var p = new Path { Data = MoonG, Width = Grid, Height = Grid, Stretch = Stretch.None, SnapsToDevicePixels = false };
        if (b != null) p.Fill = b;
        else p.SetBinding(Shape.FillProperty, new Binding("(TextElement.Foreground)") { RelativeSource = RelativeSource.Self });
        FrameworkElement res = p;
        if (Math.Abs(size - Grid) > 0.01) res = new Viewbox { Width = size, Height = size, Child = p };
        res.VerticalAlignment = VerticalAlignment.Center;
        res.HorizontalAlignment = HorizontalAlignment.Center;
        return res;
    }

    // żółty kontur + czerwony znak zapytania na jasnym tle — kolory stałe (nie z motywu), żeby ikona rzucała się w oczy
    // na obu tłach (same cienkie linie bez wypełnienia ginęły na ciemnym motywie — stąd jasna "kartka" pod spodem)
    public static readonly Color LogAmber = Color.FromRgb(0xE5, 0xB3, 0x00);
    public static readonly Color LogRed = Color.FromRgb(0xE0, 0x48, 0x48);
    static readonly Brush LogOutline = Freeze(LogAmber);
    static readonly Brush LogMark = Freeze(LogRed);
    static readonly Brush LogFill = Freeze(Color.FromRgb(0xFB, 0xF3, 0xDC));
    static Brush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>Kartka ze znakiem zapytania — "dziennik" (log): widać od razu, że to coś do sprawdzenia/pomocy,
    /// nie zwykły dokument. Łączone z napisem "Log" obok (Label) — samo "?" na malutkiej ikonie było niejasne.
    /// Kolory stałe (żółty/czerwony na jasnym tle), nie z motywu — żeby wyróżniała się obok reszty szarych ikon.</summary>
    public static FrameworkElement Log(double size = 18)
    {
        var outline = new Path
        {
            Data = LogG, StrokeThickness = 1.8, Width = Grid, Height = Grid, Stretch = Stretch.None,
            StrokeLineJoin = PenLineJoin.Round, SnapsToDevicePixels = false, Stroke = LogOutline, Fill = LogFill,
        };
        var q = new TextBlock
        {
            Text = "?", FontSize = 9.5, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(1.3, 1.8, 0, 0),
            Foreground = LogMark,
        };
        var grid = new System.Windows.Controls.Grid { Width = Grid, Height = Grid };
        grid.Children.Add(outline);
        grid.Children.Add(q);
        FrameworkElement res = grid;
        if (Math.Abs(size - Grid) > 0.01) res = new Viewbox { Width = size, Height = size, Child = grid };
        res.VerticalAlignment = VerticalAlignment.Center;
        res.HorizontalAlignment = HorizontalAlignment.Center;
        return res;
    }

    static FrameworkElement Make(Geometry g, Brush? b, double size, double strokeThickness = Stroke)
    {
        var p = new Path
        {
            Data = g, StrokeThickness = strokeThickness, Width = Grid, Height = Grid, Stretch = Stretch.None,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            SnapsToDevicePixels = false,
        };
        if (b != null) p.Stroke = b;
        else p.SetBinding(Shape.StrokeProperty, new Binding("(TextElement.Foreground)") { RelativeSource = RelativeSource.Self });
        FrameworkElement res = p;
        if (Math.Abs(size - Grid) > 0.01) res = new Viewbox { Width = size, Height = size, Child = p };
        res.VerticalAlignment = VerticalAlignment.Center;
        res.HorizontalAlignment = HorizontalAlignment.Center;
        return res;
    }

    /// <summary>Tekst zaczynający się od ⟳ / ✓ (np. "⟳ Excel zmieniony · 4") -> ikona wektorowa + reszta tekstu,
    /// ikona w rozmiarze czcionki. Inny tekst — bez zmian.</summary>
    public static UIElement Inline(TextBlock t)
    {
        var s = t.Text ?? "";
        Func<Brush?, double, FrameworkElement>? icon = s.StartsWith('⟳') ? (b, z) => Refresh(b, z) : s.StartsWith('✓') ? (b, z) => Check(b, z) : null;
        if (icon == null) return t;
        double size = Math.Round(t.FontSize * 1.05);
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(icon(t.Foreground, size));
        var rest = s[1..].TrimStart();
        if (rest != "")
        {
            t.Text = rest;
            t.Margin = new Thickness(Math.Round(size * 0.35), 0, 0, 0);
            t.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(t);
        }
        return sp;
    }

    /// <summary>Treść przycisku "ikona + napis" (napis bez znaku na początku): ikona 14 px, odstęp jak w Inline.</summary>
    public static UIElement Label(FrameworkElement icon, string text)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(icon);
        sp.Children.Add(new TextBlock { Text = text, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return sp;
    }
}
