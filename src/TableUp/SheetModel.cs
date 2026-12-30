using System.Globalization;
using System.Windows.Media;
using ClosedXML.Excel;

namespace TableUp;

public struct BorderSide
{
    public double Width;   // 0 = brak
    public Color Color;
}

public sealed class CellInfo
{
    public string Text = "";
    public bool IsNumber;
    public Color? Fill;
    public Color FontColor = Colors.Black;
    public string FontName = "Calibri";
    public double FontSizePt = 11;
    public bool Bold, Italic, Underline, Wrap;
    public XLAlignmentHorizontalValues HAlign = XLAlignmentHorizontalValues.General;
    public XLAlignmentVerticalValues VAlign = XLAlignmentVerticalValues.Bottom;
    public BorderSide L, R, T, B;
}

/// <summary>Arkusz Excela przepisany do prostego modelu: wymiary, style, scalenia. Indeksy od 0.</summary>
public sealed class SheetModel
{
    const int MaxRows = 2000, MaxCols = 100;

    public string Name = "";
    /// <summary>Rows/Cols — siatka podglądu: zajęta część arkusza + zapas pustych wierszy/kolumn (PadRows/PadCols),
    /// żeby ramkę zakresu dało się przeciągnąć niżej / dalej niż ostatnia wypełniona komórka (wcześniej siatka kończyła się
    /// na niej i ramki nie można było wyciągnąć — uwaga użytkownika, 2026-11-26). UsedRows/UsedCols — tylko zajęta część
    /// (dla "Cały arkusz" i wykrywania tabeli; puste wiersze zapasu nie mogą tam wejść).</summary>
    public int Rows, Cols, UsedRows, UsedCols;
    const int PadRows = 30, PadCols = 6;
    public double[] ColW = [], RowH = [];   // px
    public bool[] HiddenRow = [], HiddenCol = [];   // ukryte w Excelu (w tabeli DATALINK i tak widoczne)

    /// <summary>Ile ukrytych wierszy / kolumn jest w zakresie.</summary>
    public (int rows, int cols) HiddenIn(CellRange g)
    {
        int hr = 0, hc = 0;
        for (int r = g.R1; r <= g.R2 && r < Rows; r++) if (HiddenRow[r]) hr++;
        for (int c = g.C1; c <= g.C2 && c < Cols; c++) if (HiddenCol[c]) hc++;
        return (hr, hc);
    }
    public double[] ColX = [], RowY = [];   // narastająco, długość n+1
    public CellInfo[,] Cells = new CellInfo[0, 0];
    public List<(int r1, int c1, int r2, int c2)> Merges = [];
    public int[,] MergeId = new int[0, 0];  // -1 = brak

    public bool IsHiddenByMerge(int r, int c)
    {
        int id = MergeId[r, c];
        return id >= 0 && (Merges[id].r1 != r || Merges[id].c1 != c);
    }

    public string TextAt(int r, int c) => r < Rows && c < Cols ? Cells[r, c].Text : "";

    public static SheetModel Load(IXLWorksheet ws)
    {
        var m = new SheetModel { Name = ws.Name };
        _sep = Settings.Separators();
        var theme = ws.Workbook.Theme;

        int lastR = 1, lastC = 1;
        foreach (var cell in ws.CellsUsed(XLCellsUsedOptions.Contents))
        {
            lastR = Math.Max(lastR, cell.Address.RowNumber);
            lastC = Math.Max(lastC, cell.Address.ColumnNumber);
        }
        foreach (var mr in ws.MergedRanges)
        {
            lastR = Math.Max(lastR, mr.RangeAddress.LastAddress.RowNumber);
            lastC = Math.Max(lastC, mr.RangeAddress.LastAddress.ColumnNumber);
        }
        foreach (var cell in ws.CellsUsed(XLCellsUsedOptions.NormalFormats))
        {
            var b = cell.Style.Border;
            if (b.LeftBorder != XLBorderStyleValues.None || b.RightBorder != XLBorderStyleValues.None ||
                b.TopBorder != XLBorderStyleValues.None || b.BottomBorder != XLBorderStyleValues.None)
            {
                if (cell.Address.RowNumber <= MaxRows) lastR = Math.Max(lastR, cell.Address.RowNumber);
                if (cell.Address.ColumnNumber <= MaxCols) lastC = Math.Max(lastC, cell.Address.ColumnNumber);
            }
        }
        m.UsedRows = Math.Min(lastR, MaxRows);
        m.UsedCols = Math.Min(lastC, MaxCols);
        m.Rows = Math.Min(lastR + PadRows, MaxRows);
        m.Cols = Math.Min(lastC + PadCols, MaxCols);

        // Ukryte wiersze / kolumny POKAZUJEMY (zakreskowane): DATALINK w AutoCAD też ich nie pomija —
        // w tabeli rysunku będą widoczne, więc podgląd nie może udawać, że ich nie ma.
        m.ColW = new double[m.Cols];
        m.HiddenCol = new bool[m.Cols];
        for (int c = 0; c < m.Cols; c++)
        {
            var col = ws.Column(c + 1);
            m.HiddenCol[c] = col.IsHidden;
            m.ColW[c] = Math.Max(col.IsHidden ? 20 : 0, Math.Truncate(col.Width * 7 + 5));
        }
        m.RowH = new double[m.Rows];
        m.HiddenRow = new bool[m.Rows];
        for (int r = 0; r < m.Rows; r++)
        {
            var row = ws.Row(r + 1);
            m.HiddenRow[r] = row.IsHidden;
            m.RowH[r] = Math.Max(row.IsHidden ? 15 : 0, Math.Round(row.Height * 96.0 / 72.0));
        }
        m.ColX = Cumulative(m.ColW);
        m.RowY = Cumulative(m.RowH);

        m.MergeId = new int[m.Rows, m.Cols];
        for (int r = 0; r < m.Rows; r++)
            for (int c = 0; c < m.Cols; c++)
                m.MergeId[r, c] = -1;
        foreach (var mr in ws.MergedRanges)
        {
            var a = mr.RangeAddress;
            int r1 = a.FirstAddress.RowNumber - 1, c1 = a.FirstAddress.ColumnNumber - 1;
            int r2 = Math.Min(a.LastAddress.RowNumber - 1, m.Rows - 1), c2 = Math.Min(a.LastAddress.ColumnNumber - 1, m.Cols - 1);
            if (r1 >= m.Rows || c1 >= m.Cols) continue;
            int id = m.Merges.Count;
            m.Merges.Add((r1, c1, r2, c2));
            for (int r = r1; r <= r2; r++)
                for (int c = c1; c <= c2; c++)
                    m.MergeId[r, c] = id;
        }

        m.Cells = new CellInfo[m.Rows, m.Cols];
        for (int r = 0; r < m.Rows; r++)
            for (int c = 0; c < m.Cols; c++)
                m.Cells[r, c] = ReadCell(ws.Cell(r + 1, c + 1), theme);
        return m;
    }

    bool Occupied(int r, int c)
    {
        var ci = Cells[r, c];
        return ci.Text.Length > 0 || ci.L.Width > 0 || ci.R.Width > 0 || ci.T.Width > 0 || ci.B.Width > 0
               || (MergeId[r, c] >= 0 && MergeFilled(MergeId[r, c]));
    }

    bool[]? _mergeFilled;

    /// <summary>Scalenie z tekstem albo ramką. Puste scalenie bez ramek pod tabelą (np. A18:B18 zostawione w arkuszu)
    /// nie jest częścią tabeli — inaczej wykryty zakres łapał dodatkowy pusty wiersz.</summary>
    bool MergeFilled(int id)
    {
        if (_mergeFilled == null)
        {
            _mergeFilled = new bool[Merges.Count];
            for (int k = 0; k < Merges.Count; k++)
            {
                var (r1, c1, r2, c2) = Merges[k];
                for (int r = r1; r <= r2 && !_mergeFilled[k]; r++)
                    for (int c = c1; c <= c2 && !_mergeFilled[k]; c++)
                    {
                        var ci = Cells[r, c];
                        _mergeFilled[k] = ci.Text.Length > 0 || ci.L.Width > 0 || ci.R.Width > 0 || ci.T.Width > 0 || ci.B.Width > 0;
                    }
            }
        }
        return _mergeFilled[id];
    }

    /// <summary>Główna tabela arkusza: spójny blok zajętych komórek od pierwszej niepustej (jak Ctrl+A w Excelu).</summary>
    public (int r1, int c1, int r2, int c2) DetectTable()
    {
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < Cols; c++)
            {
                if (Cells[r, c].Text.Length == 0) continue;
                int r1 = r, c1 = c, r2 = r, c2 = c;
                bool grown = true;
                while (grown)
                {
                    grown = false;
                    if (r2 + 1 < Rows && Enumerable.Range(c1, c2 - c1 + 1).Any(k => Occupied(r2 + 1, k))) { r2++; grown = true; }
                    if (c2 + 1 < Cols && Enumerable.Range(r1, r2 - r1 + 1).Any(k => Occupied(k, c2 + 1))) { c2++; grown = true; }
                    if (c1 > 0 && Enumerable.Range(r1, r2 - r1 + 1).Any(k => Occupied(k, c1 - 1))) { c1--; grown = true; }
                }
                return (r1, c1, r2, c2);
            }
        return (0, 0, UsedRows - 1, UsedCols - 1);
    }

    // komórka "tabelowa": ma tekst i ramkę (albo jest w scaleniu) — luźne notatki pod tabelą nie mają ramek
    bool TableCell(int r, int c)
    {
        var ci = Cells[r, c];
        return ci.Text.Trim().Length > 0
               && (ci.L.Width > 0 || ci.R.Width > 0 || ci.T.Width > 0 || ci.B.Width > 0 || MergeId[r, c] >= 0);
    }

    bool RowHasText(int r, int c1, int c2)
    {
        if (r < 0 || r >= Rows) return false;
        for (int c = Math.Max(0, c1); c <= Math.Min(c2, Cols - 1); c++)
            if (TableCell(r, c)) return true;
        return false;
    }

    bool RowHasVerticalBorders(int r, int c1, int c2)
    {
        if (r < 0 || r >= Rows) return false;
        for (int c = Math.Max(0, c1); c <= Math.Min(c2, Cols - 1); c++)
            if (Cells[r, c].L.Width > 0 || Cells[r, c].R.Width > 0) return true;
        return false;
    }

    bool ColHasText(int c, int r1, int r2)
    {
        if (c < 0 || c >= Cols) return false;
        for (int r = Math.Max(0, r1); r <= Math.Min(r2, Rows - 1); r++)
            if (TableCell(r, c)) return true;
        return false;
    }

    /// <summary>
    /// Zakres powiększony o dopisane w Excelu wiersze (pod spodem) i kolumny (z prawej) — tylko te,
    /// które przylegają do zakresu i wyglądają jak część tabeli (tekst + ramka); notatki bez ramek się nie liczą.
    /// </summary>
    public CellRange GrowByText(CellRange g)
    {
        bool grown = true;
        while (grown)
        {
            grown = false;
            if (RowHasText(g.R2 + 1, g.C1, g.C2)) { g = g with { R2 = g.R2 + 1 }; grown = true; }
            // pusta linia-separator wewnątrz tabeli (np. przed "Klasa betonu") ma pionowe ramki;
            // pusta linia między dwiema osobnymi tabelami — nie ma, więc tam się zatrzymujemy
            else if (RowHasVerticalBorders(g.R2 + 1, g.C1, g.C2) && RowHasText(g.R2 + 2, g.C1, g.C2)) { g = g with { R2 = g.R2 + 2 }; grown = true; }
            if (ColHasText(g.C2 + 1, g.R1, g.R2)) { g = g with { C2 = g.C2 + 1 }; grown = true; }
        }
        return g;
    }

    /// <summary>
    /// Zakres dopasowany do tabeli w Excelu: powiększony o dopisane wiersze / kolumny (GrowByText)
    /// i pomniejszony o puste wiersze na dole / kolumny z prawej (usunięte w Excelu).
    /// Pusty = bez tekstu, bez ramek i bez scaleń; górna ramka wiersza pod tabelą to dolna krawędź tabeli — nie liczy się.
    /// </summary>
    public CellRange FitTable(CellRange g)
    {
        g = GrowByText(g);
        while (g.R2 > g.R1 && RowEmpty(g.R2, g.C1, g.C2)) g = g with { R2 = g.R2 - 1 };
        while (g.C2 > g.C1 && ColEmpty(g.C2, g.R1, g.R2)) g = g with { C2 = g.C2 - 1 };
        // tabela przesunięta w dół/w prawo (np. wstawione wiersze/kolumny przed nią w arkuszu) —
        // stary górny/lewy brzeg zakresu wskazuje teraz w puste komórki, zamiast na początek tabeli
        while (g.R1 < g.R2 && RowEmpty(g.R1, g.C1, g.C2)) g = g with { R1 = g.R1 + 1 };
        while (g.C1 < g.C2 && ColEmpty(g.C1, g.R1, g.R2)) g = g with { C1 = g.C1 + 1 };
        return g;
    }

    bool RowEmpty(int r, int c1, int c2)
    {
        if (r < 0 || r >= Rows) return true;
        for (int c = Math.Max(0, c1); c <= Math.Min(c2, Cols - 1); c++)
        {
            var ci = Cells[r, c];
            if (ci.Text.Trim().Length > 0 || ci.L.Width > 0 || ci.R.Width > 0 || ci.B.Width > 0 || MergeId[r, c] >= 0) return false;
        }
        return true;
    }

    bool ColEmpty(int c, int r1, int r2)
    {
        if (c < 0 || c >= Cols) return true;
        for (int r = Math.Max(0, r1); r <= Math.Min(r2, Rows - 1); r++)
        {
            var ci = Cells[r, c];
            if (ci.Text.Trim().Length > 0 || ci.T.Width > 0 || ci.B.Width > 0 || ci.R.Width > 0 || MergeId[r, c] >= 0) return false;
        }
        return true;
    }

    static double[] Cumulative(double[] sizes)
    {
        var acc = new double[sizes.Length + 1];
        for (int i = 0; i < sizes.Length; i++) acc[i + 1] = acc[i] + sizes[i];
        return acc;
    }

    static CellInfo ReadCell(IXLCell cell, IXLTheme theme)
    {
        var ci = new CellInfo();
        var st = cell.Style;
        ci.Text = DisplayText(cell);
        ci.IsNumber = cell.DataType is XLDataType.Number or XLDataType.DateTime or XLDataType.TimeSpan;

        if (st.Fill.PatternType != XLFillPatternValues.None)
            ci.Fill = ToColor(st.Fill.PatternType == XLFillPatternValues.Solid ? st.Fill.BackgroundColor : st.Fill.PatternColor, theme, null);

        ci.FontName = st.Font.FontName;
        ci.FontSizePt = st.Font.FontSize > 0 ? st.Font.FontSize : 11;
        ci.Bold = st.Font.Bold;
        ci.Italic = st.Font.Italic;
        ci.Underline = st.Font.Underline != XLFontUnderlineValues.None;
        ci.FontColor = ToColor(st.Font.FontColor, theme, Colors.Black) ?? Colors.Black;

        ci.HAlign = st.Alignment.Horizontal;
        ci.VAlign = st.Alignment.Vertical;
        ci.Wrap = st.Alignment.WrapText;

        ci.L = Side(st.Border.LeftBorder, st.Border.LeftBorderColor, theme);
        ci.R = Side(st.Border.RightBorder, st.Border.RightBorderColor, theme);
        ci.T = Side(st.Border.TopBorder, st.Border.TopBorderColor, theme);
        ci.B = Side(st.Border.BottomBorder, st.Border.BottomBorderColor, theme);
        return ci;
    }

    /// <summary>Liczby jak w DATALINK: kropka dziesiętna, tysiące po spacji ("1 057.0").</summary>
    static readonly CultureInfo NumCulture = MakeNumCulture();

    static CultureInfo MakeNumCulture()
    {
        var c = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        c.NumberFormat.NumberDecimalSeparator = ".";
        c.NumberFormat.NumberGroupSeparator = " ";
        c.NumberFormat.PercentDecimalSeparator = ".";
        c.NumberFormat.PercentGroupSeparator = " ";
        c.NumberFormat.CurrencyDecimalSeparator = ".";
        c.NumberFormat.CurrencyGroupSeparator = " ";
        return c;
    }

    /// <summary>Znak dziesiętny i separator tysięcy z ustawień (⚙) — podstawiane na końcu, po zaokrągleniu.</summary>
    static (string dec, string grp) _sep = (".", " ");

    public static string DisplayText(IXLCell cell)
    {
        try
        {
            // formuła bez zapisanej wartości (plik nie zapisany przez Excel) też jest "pusta" — wtedy liczy ClosedXML
            if (!cell.HasFormula && cell.IsEmpty()) return "";
            var s = cell.GetFormattedString(NumCulture);
            if (cell.DataType == XLDataType.Number)
            {
                double v;
                try { v = cell.GetDouble(); } catch { return s; }
                s = ExcelNumber.Localize(ExcelNumber.HalfUp(s, v), v, _sep.dec, _sep.grp);
            }
            return s;
        }
        catch
        {
            try { return Convert.ToString(cell.CachedValue.ToString(), CultureInfo.InvariantCulture) ?? ""; }
            catch { return ""; }
        }
    }


    static BorderSide Side(XLBorderStyleValues style, XLColor color, IXLTheme theme)
    {
        double w = style switch
        {
            XLBorderStyleValues.None => 0,
            XLBorderStyleValues.Medium or XLBorderStyleValues.MediumDashed or XLBorderStyleValues.MediumDashDot
                or XLBorderStyleValues.MediumDashDotDot or XLBorderStyleValues.SlantDashDot => 2,
            XLBorderStyleValues.Thick or XLBorderStyleValues.Double => 3,
            _ => 1
        };
        return new BorderSide { Width = w, Color = w > 0 ? ToColor(color, theme, Colors.Black) ?? Colors.Black : Colors.Black };
    }

    static Color? ToColor(XLColor? x, IXLTheme theme, Color? fallback)
    {
        if (x == null) return fallback;
        try
        {
            switch (x.ColorType)
            {
                case XLColorType.Theme:
                    var baseC = ThemeColor(theme, x.ThemeColor);
                    if (baseC == null) return fallback;
                    return ApplyTint(baseC.Value, x.ThemeTint);
                case XLColorType.Indexed:
                    if (x.Indexed == 64) return fallback;   // kolor systemowy = domyślny
                    return FromDrawing(x.Color);
                default:
                    var dc = x.Color;
                    if (dc.A == 0 && dc.R == 0 && dc.G == 0 && dc.B == 0) return fallback;
                    return FromDrawing(dc);
            }
        }
        catch { return fallback; }
    }

    static Color FromDrawing(System.Drawing.Color c) => Color.FromRgb(c.R, c.G, c.B);

    static Color? ThemeColor(IXLTheme t, XLThemeColor tc)
    {
        XLColor? x = tc switch
        {
            XLThemeColor.Background1 => t.Background1,
            XLThemeColor.Text1 => t.Text1,
            XLThemeColor.Background2 => t.Background2,
            XLThemeColor.Text2 => t.Text2,
            XLThemeColor.Accent1 => t.Accent1,
            XLThemeColor.Accent2 => t.Accent2,
            XLThemeColor.Accent3 => t.Accent3,
            XLThemeColor.Accent4 => t.Accent4,
            XLThemeColor.Accent5 => t.Accent5,
            XLThemeColor.Accent6 => t.Accent6,
            XLThemeColor.Hyperlink => t.Hyperlink,
            XLThemeColor.FollowedHyperlink => t.FollowedHyperlink,
            _ => null
        };
        return x == null ? null : FromDrawing(x.Color);
    }

    static Color ApplyTint(Color c, double tint)
    {
        if (Math.Abs(tint) < 1e-6) return c;
        RgbToHsl(c, out double h, out double s, out double l);
        l = tint < 0 ? l * (1 + tint) : l * (1 - tint) + tint;
        return HslToRgb(h, s, Math.Max(0, Math.Min(1, l)));
    }

    static void RgbToHsl(Color c, out double h, out double s, out double l)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        l = (max + min) / 2;
        if (max == min) { h = s = 0; return; }
        double d = max - min;
        s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        h /= 6;
    }

    static Color HslToRgb(double h, double s, double l)
    {
        double r, g, b;
        if (s == 0) r = g = b = l;
        else
        {
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            r = Hue(p, q, h + 1.0 / 3); g = Hue(p, q, h); b = Hue(p, q, h - 1.0 / 3);
        }
        return Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
    }

    static double Hue(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6) return p + (q - p) * 6 * t;
        if (t < 0.5) return q;
        if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
        return p;
    }
}
