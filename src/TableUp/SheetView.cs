using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ClosedXML.Excel;

namespace TableUp;

/// <summary>
/// Podgląd arkusza wyglądający jak w Excelu (szerokości, scalenia, ramki, wypełnienia, czcionki),
/// domyślnie dopasowany do okna. Zaznaczanie zakresu myszą, uchwyty do rozciągania,
/// Ctrl+kółko = zoom, kółko = przewijanie, środkowy przycisk = przesuwanie.
/// </summary>
public sealed class SheetView : FrameworkElement
{
    const double HdrW = 34, HdrH = 20, Pad = 10;

    static readonly Color Accent = Color.FromRgb(0xD6, 0x33, 0x6C);
    static readonly Brush HdrBg = Frozen(Color.FromRgb(0xF3, 0xF3, 0xF6));
    static readonly Brush HdrSelBg = Frozen(Color.FromRgb(0xF9, 0xD9, 0xE4));
    static readonly Brush HdrText = Frozen(Color.FromRgb(0x77, 0x77, 0x88));
    static readonly Brush SelFill = Frozen(Color.FromArgb(0x12, Accent.R, Accent.G, Accent.B));
    static readonly Brush AccentBrush = Frozen(Accent);
    static readonly Color GridColor = Color.FromRgb(0xE2, 0xE2, 0xE6);

    readonly VisualCollection _visuals;
    readonly DrawingVisual _content = new(), _overlay = new();
    SheetModel? _m;
    double _s = 1, _tx, _ty, _fit = 1;
    bool _userZoomed;
    double _builtScale = -1;

    enum Drag { None, NewSel, Top, Bottom, Left, Right, Corner, Move, Pan }
    Drag _drag;
    (int r, int c) _anchor;
    CellRange _moveOrig;
    Point _panStart; double _panTx, _panTy;

    public CellRange? Selection { get; private set; }
    public event Action? SelectionChanged;

    /// <summary>Włączany przyciskiem "Nowy zakres": następne wciśnięcie myszy zaczyna nowy zakres.</summary>
    public bool NewRangeMode { get; private set; }
    public event Action? NewRangeModeChanged;
    CellRange? _beforeNewRange;

    public void StartNewRange()
    {
        _beforeNewRange = Selection;
        NewRangeMode = true;
        Selection = null;
        DrawOverlay();
        SelectionChanged?.Invoke();
        NewRangeModeChanged?.Invoke();
        Cursor = Cursors.Cross;
    }

    public void CancelNewRange()
    {
        if (!NewRangeMode) return;
        NewRangeMode = false;
        if (_drag == Drag.NewSel) { _drag = Drag.None; ReleaseMouseCapture(); }
        Selection = _beforeNewRange;
        DrawOverlay();
        SelectionChanged?.Invoke();
        NewRangeModeChanged?.Invoke();
        Cursor = Cursors.Hand;
    }

    public SheetView()
    {
        _visuals = new VisualCollection(this) { _content, _overlay };
        ClipToBounds = true;
        Focusable = true;
        _tip.PlacementTarget = this;
        _tip.Placement = PlacementMode.Mouse;
    }

    // ---------- komórki zmienione w Excelu względem tabeli w rysunku ----------

    static readonly Brush ChangeFill = Frozen(Color.FromRgb(0xFF, 0xE8, 0x8A));
    static readonly Brush ChangeLine = Frozen(Color.FromRgb(0xE0, 0x8A, 0x00));
    IReadOnlyDictionary<(int r, int c), (string dwg, string xls)>? _changes;
    (int r, int c)? _focusChange;
    readonly ToolTip _tip = new() { Padding = new Thickness(8, 5, 8, 5) };
    (int r, int c)? _tipCell;

    /// <summary>Komórki arkusza (indeksy arkusza), w których Excel ma inną treść niż tabela w rysunku; null = bez podświetlenia.</summary>
    public void SetChanges(IReadOnlyDictionary<(int r, int c), (string dwg, string xls)>? changes)
    {
        if (ReferenceEquals(_changes, changes)) return;
        _changes = changes;
        _focusChange = null;
        _builtScale = -1;
        ApplyTransform();
    }

    /// <summary>Przewija podgląd do zmienionej komórki i obrysowuje ją mocniej.</summary>
    public void FocusChange(int r, int c)
    {
        if (_m == null) return;
        _focusChange = (r, c);
        var a = AreaRect(r, c);
        double cx = a.X + a.Width / 2, cy = a.Y + a.Height / 2;
        var sx = cx * _s + _tx; var sy = cy * _s + _ty;
        // komórka poza widokiem (albo blisko krawędzi) -> na środek
        if (sx < 40 || sx > ActualWidth - 40 || sy < 30 || sy > ActualHeight - 30)
        {
            _tx = ActualWidth / 2 - cx * _s;
            _ty = ActualHeight / 2 - cy * _s;
            _userZoomed = true;
        }
        ApplyTransform();
    }

    (int r, int c)? ChangeAt(Point p)
    {
        if (_m == null || _changes == null || _changes.Count == 0) return null;
        double sx = (p.X - _tx) / _s, sy = (p.Y - _ty) / _s;
        if (sx < 0 || sy < 0 || sx >= _m.ColX[^1] || sy >= _m.RowY[^1]) return null;
        var (r, c) = CellAt(p);
        int id = _m.MergeId[r, c];
        if (id >= 0) { var g = _m.Merges[id]; (r, c) = (g.r1, g.c1); }
        return _changes.ContainsKey((r, c)) ? (r, c) : null;
    }

    void UpdateTip(Point p)
    {
        var cell = ChangeAt(p);
        if (cell == _tipCell) return;
        _tipCell = cell;
        if (cell == null) { _tip.IsOpen = false; return; }
        var (dwg, xls) = _changes![cell.Value];
        var tb = new TextBlock { FontSize = 12.5 };
        tb.Inlines.Add(new System.Windows.Documents.Run(CellRange.ColName(cell.Value.c) + (cell.Value.r + 1)) { FontWeight = FontWeights.SemiBold });
        tb.Inlines.Add(new System.Windows.Documents.LineBreak());
        tb.Inlines.Add(new System.Windows.Documents.Run(Lang.S("main.cell.inDrawing")) { Foreground = Brushes.Gray });
        tb.Inlines.Add(new System.Windows.Documents.Run(Show(dwg)));
        tb.Inlines.Add(new System.Windows.Documents.LineBreak());
        tb.Inlines.Add(new System.Windows.Documents.Run(Lang.S("main.cell.inExcel")) { Foreground = Brushes.Gray });
        tb.Inlines.Add(new System.Windows.Documents.Run(Show(xls)) { FontWeight = FontWeights.SemiBold });
        _tip.Content = tb;
        _tip.IsOpen = false; _tip.IsOpen = true;   // od razu przy nowej komórce, bez czekania
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _tipCell = null; _tip.IsOpen = false;
    }

    /// <summary>Tekst MText komórki -> do pokazania człowiekowi.</summary>
    public static string Show(string s) => s == "" ? Lang.S("main.cell.empty")
        : CadCodes(s.Replace("\\P", "\n").Replace("\\{", "{").Replace("\\}", "}").Replace("\\\\", "\\"));

    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    protected override int VisualChildrenCount => _visuals.Count;
    protected override Visual GetVisualChild(int index) => _visuals[index];

    public void SetModel(SheetModel? m, CellRange? sel)
    {
        _m = m;
        Selection = sel.HasValue && m != null ? ExpandMerges(sel.Value) : null;
        _userZoomed = false;
        _builtScale = -1;
        Refit();
        SelectionChanged?.Invoke();
    }

    public void SetSelection(CellRange? sel)
    {
        Selection = sel.HasValue && _m != null ? ExpandMerges(sel.Value) : sel;
        _builtScale = -1;
        ApplyTransform();
        SelectionChanged?.Invoke();
    }

    /// <summary>true = dopasuj cały arkusz (podgląd ogólny), false = dopasuj do zaznaczonej tabeli.</summary>
    public bool WholeSheet { get; private set; }

    public void FitToWindow(bool wholeSheet)
    {
        WholeSheet = wholeSheet;
        _userZoomed = false;
        Refit();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));   // trafianie myszą w puste miejsca
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (!_userZoomed) Refit(); else ApplyTransform();
    }

    double TotalW => _m == null ? 0 : HdrW + _m.ColX[^1];
    double TotalH => _m == null ? 0 : HdrH + _m.RowY[^1];

    void Refit()
    {
        if (_m == null || ActualWidth < 10 || ActualHeight < 10)
        {
            using (_content.RenderOpen()) { }
            DrawOverlay();
            return;
        }
        double W = ActualWidth - 2 * Pad, H = ActualHeight - 2 * Pad;
        var g = WholeSheet || Selection == null ? new CellRange(0, 0, _m.UsedRows - 1, _m.UsedCols - 1) : Selection.Value;
        double x0 = ColXAt(g.C1), x1 = ColXAt(g.C2 + 1), y0 = RowYAt(g.R1), y1 = RowYAt(g.R2 + 1);
        double w = x1 - x0 + HdrW, h = y1 - y0 + HdrH;
        double sAll = Math.Min(W / w, H / h);
        double avgRow = (y1 - y0) / g.RowCount;
        // tabela mieści się czytelnie (wiersz >= ~13 px) -> cała w oknie;
        // za długa -> dopasowanie do szerokości z czytelnymi wierszami, w dół przewija się kółkiem
        _s = WholeSheet || sAll * avgRow >= 13 ? sAll : Math.Min(W / w, 17 / avgRow);
        _s = Math.Max(0.03, Math.Min(2.0, _s));
        _fit = Math.Min(_s, Math.Min((ActualWidth - 2 * Pad) / TotalW, (ActualHeight - 2 * Pad) / TotalH));
        _tx = Pad + (W - (x1 - x0 + HdrW) * _s) / 2 + HdrW * _s - x0 * _s;
        _ty = Pad + HdrH * _s - y0 * _s;
        ApplyTransform();
    }

    void ApplyTransform()
    {
        if (_m == null) return;
        // treść przerysowujemy tylko przy zmianie skali — grubość linii ma być zawsze ~1 px na ekranie
        if (Math.Abs(_builtScale - _s) > 1e-9) BuildContent();
        _content.Transform = new MatrixTransform(_s, 0, 0, _s, _tx, _ty);
        DrawOverlay();
    }

    // ---------- rysowanie arkusza (współrzędne arkusza, px Excela) ----------

    void BuildContent()
    {
        var m = _m!;
        _builtScale = _s;
        double px = 1 / _s;   // 1 piksel ekranu w jednostkach arkusza
        var gridPen = new Pen(new SolidColorBrush(GridColor), px); gridPen.Freeze();
        var hdrPen = new Pen(new SolidColorBrush(Color.FromRgb(0xD5, 0xD5, 0xDC)), px); hdrPen.Freeze();
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var sel = Selection;

        using var dc = _content.RenderOpen();
        double W = m.ColX[^1], H = m.RowY[^1];
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, W, H));

        // nagłówki kolumn i wierszy
        dc.DrawRectangle(HdrBg, null, new Rect(-HdrW, -HdrH, HdrW + W, HdrH));
        dc.DrawRectangle(HdrBg, null, new Rect(-HdrW, 0, HdrW, H));
        var hdrFace = new Typeface("Segoe UI");
        // ~10 px na ekranie, ale nie więcej niż mieści się w pasku nagłówka
        double hdrSize = Math.Min(10 / _s, HdrH * 0.7);
        for (int c = 0; c < m.Cols; c++)
        {
            double x0 = m.ColX[c], w = m.ColW[c];
            if (w <= 0) continue;
            bool hid = m.HiddenCol[c];
            if (hid) dc.DrawRectangle(HiddenHdrBg, null, new Rect(x0, -HdrH, w, HdrH));
            else if (sel.HasValue && c >= sel.Value.C1 && c <= sel.Value.C2)
                dc.DrawRectangle(HdrSelBg, null, new Rect(x0, -HdrH, w, HdrH));
            dc.DrawLine(hdrPen, new Point(x0 + w, -HdrH), new Point(x0 + w, 0));
            var ft = new FormattedText(CellRange.ColName(c), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, hdrFace, hdrSize, hid ? HiddenHdrText : HdrText, dpi);
            if (ft.Width < w) dc.DrawText(ft, new Point(x0 + (w - ft.Width) / 2, -HdrH + (HdrH - ft.Height) / 2));
        }
        double rowNumSize = Math.Min(10 / _s, HdrW * 0.4);
        for (int r = 0; r < m.Rows; r++)
        {
            double y0 = m.RowY[r], h = m.RowH[r];
            if (h <= 0) continue;
            bool hid = m.HiddenRow[r];
            if (hid) dc.DrawRectangle(HiddenHdrBg, null, new Rect(-HdrW, y0, HdrW, h));
            else if (sel.HasValue && r >= sel.Value.R1 && r <= sel.Value.R2)
                dc.DrawRectangle(HdrSelBg, null, new Rect(-HdrW, y0, HdrW, h));
            dc.DrawLine(hdrPen, new Point(-HdrW, y0 + h), new Point(0, y0 + h));
            var ft = new FormattedText((r + 1).ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, hdrFace, rowNumSize, hid ? HiddenHdrText : HdrText, dpi);
            if (ft.Height < h * 1.3) dc.DrawText(ft, new Point(-HdrW + (HdrW - ft.Width) / 2, y0 + (h - ft.Height) / 2));
        }
        dc.DrawLine(hdrPen, new Point(-HdrW, 0), new Point(W, 0));
        dc.DrawLine(hdrPen, new Point(0, -HdrH), new Point(0, H));

        // siatka + wypełnienia (obszar scalony = jeden prostokąt)
        for (int r = 0; r < m.Rows; r++)
            for (int c = 0; c < m.Cols; c++)
            {
                if (m.IsHiddenByMerge(r, c)) continue;
                var rect = AreaRect(r, c);
                if (rect.Width <= 0 || rect.Height <= 0) continue;
                var fill = m.Cells[r, c].Fill;
                if (fill.HasValue) dc.DrawRectangle(new SolidColorBrush(fill.Value), null, rect);
                else dc.DrawRectangle(null, gridPen, rect);
            }
        if (_changes != null)
            foreach (var (r, c) in _changes.Keys)
                if (r < m.Rows && c < m.Cols) dc.DrawRectangle(ChangeFill, null, AreaRect(r, c));

        // ramki (pomijamy krawędzie wewnątrz scaleń)
        for (int r = 0; r < m.Rows; r++)
            for (int c = 0; c < m.Cols; c++)
            {
                var ci = m.Cells[r, c];
                double x0 = m.ColX[c], x1 = m.ColX[c + 1], y0 = m.RowY[r], y1 = m.RowY[r + 1];
                int id = m.MergeId[r, c];
                if (ci.L.Width > 0 && !(id >= 0 && c > 0 && m.MergeId[r, c - 1] == id)) Line(dc, ci.L, px, x0, y0, x0, y1);
                if (ci.R.Width > 0 && !(id >= 0 && c + 1 < m.Cols && m.MergeId[r, c + 1] == id)) Line(dc, ci.R, px, x1, y0, x1, y1);
                if (ci.T.Width > 0 && !(id >= 0 && r > 0 && m.MergeId[r - 1, c] == id)) Line(dc, ci.T, px, x0, y0, x1, y0);
                if (ci.B.Width > 0 && !(id >= 0 && r + 1 < m.Rows && m.MergeId[r + 1, c] == id)) Line(dc, ci.B, px, x0, y1, x1, y1);
            }
        if (_changes != null)
        {
            var chPen = new Pen(ChangeLine, 2 * px); chPen.Freeze();
            foreach (var (r, c) in _changes.Keys)
                if (r < m.Rows && c < m.Cols) { var a = AreaRect(r, c); a.Inflate(-px, -px); dc.DrawRectangle(null, chPen, a); }
        }

        // teksty
        for (int r = 0; r < m.Rows; r++)
            for (int c = 0; c < m.Cols; c++)
            {
                if (m.IsHiddenByMerge(r, c)) continue;
                var ci = m.Cells[r, c];
                if (ci.Text.Length == 0) continue;
                var rect = AreaRect(r, c);
                if (rect.Width <= 0 || rect.Height <= 0) continue;
                DrawCellText(dc, m, r, c, ci, rect, dpi);
            }

        // ukryte w Excelu wiersze / kolumny: szare i zakreskowane (w tabeli rysunku i tak będą widoczne)
        var hatch = HiddenHatch(px);
        for (int r = 0; r < m.Rows; r++)
            if (m.HiddenRow[r]) dc.DrawRectangle(hatch, null, new Rect(0, m.RowY[r], W, m.RowH[r]));
        for (int c = 0; c < m.Cols; c++)
            if (m.HiddenCol[c]) dc.DrawRectangle(hatch, null, new Rect(m.ColX[c], 0, m.ColW[c], H));
    }

    static readonly Brush HiddenHdrBg = Frozen(new SolidColorBrush(Color.FromRgb(0xC9, 0xC9, 0xD1)));
    static readonly Brush HiddenHdrText = Frozen(new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x4C)));
    static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    /// <summary>Półprzezroczyste ukośne kreski, gęstość stała na ekranie (~6 px).</summary>
    static Brush HiddenHatch(double px)
    {
        double t = 6 * px;
        var g = new GeometryGroup();
        g.Children.Add(new LineGeometry(new Point(0, t), new Point(t, 0)));
        var d = new GeometryDrawing(null, new Pen(new SolidColorBrush(Color.FromArgb(0x99, 0x60, 0x60, 0x68)), px), g);
        var b = new DrawingBrush(d)
        {
            TileMode = TileMode.Tile, Viewport = new Rect(0, 0, t, t), ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, t, t), ViewboxUnits = BrushMappingMode.Absolute
        };
        var bg = new DrawingGroup();
        bg.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x55, 0xA0, 0xA0, 0xA8)), null, new RectangleGeometry(new Rect(0, 0, t, t))));
        bg.Children.Add(d);
        b.Drawing = bg;
        b.Freeze();
        return b;
    }

    static void Line(DrawingContext dc, BorderSide side, double px, double x0, double y0, double x1, double y1)
    {
        var pen = new Pen(new SolidColorBrush(side.Color), Math.Max(side.Width * px, px));
        dc.DrawLine(pen, new Point(x0, y0), new Point(x1, y1));
    }

    Rect AreaRect(int r, int c)
    {
        var m = _m!;
        int id = m.MergeId[r, c];
        if (id < 0) return new Rect(m.ColX[c], m.RowY[r], m.ColW[c], m.RowH[r]);
        var g = m.Merges[id];
        return new Rect(m.ColX[g.c1], m.RowY[g.r1], m.ColX[g.c2 + 1] - m.ColX[g.c1], m.RowY[g.r2 + 1] - m.RowY[g.r1]);
    }

    readonly Dictionary<(string, bool, bool), Typeface> _faces = new();

    void DrawCellText(DrawingContext dc, SheetModel m, int r, int c, CellInfo ci, Rect rect, double dpi)
    {
        if (!_faces.TryGetValue((ci.FontName, ci.Bold, ci.Italic), out var face))
            _faces[(ci.FontName, ci.Bold, ci.Italic)] = face = new Typeface(new FontFamily(ci.FontName + ", Segoe UI"),
                ci.Italic ? FontStyles.Italic : FontStyles.Normal, ci.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        double size = ci.FontSizePt * 96.0 / 72.0;
        var brush = new SolidColorBrush(ci.FontColor);
        var ft = new FormattedText(CadCodes(ci.Text), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, dpi);
        if (ci.Underline) ft.SetTextDecorations(TextDecorations.Underline);
        const double pad = 3;
        if (ci.Wrap) ft.MaxTextWidth = Math.Max(1, rect.Width - 2 * pad);

        var h = ci.HAlign;
        if (h is XLAlignmentHorizontalValues.General) h = ci.IsNumber ? XLAlignmentHorizontalValues.Right : XLAlignmentHorizontalValues.Left;
        if (h is XLAlignmentHorizontalValues.CenterContinuous or XLAlignmentHorizontalValues.Distributed) h = XLAlignmentHorizontalValues.Center;
        if (ci.Wrap) ft.TextAlignment = h switch
        {
            XLAlignmentHorizontalValues.Center => TextAlignment.Center,
            XLAlignmentHorizontalValues.Right => TextAlignment.Right,
            XLAlignmentHorizontalValues.Justify => TextAlignment.Justify,
            _ => TextAlignment.Left
        };

        // tekst wyrównany do lewej może "wylewać się" na puste komórki obok, jak w Excelu
        var clip = rect;
        if (!ci.Wrap && h == XLAlignmentHorizontalValues.Left && m.MergeId[r, c] < 0)
        {
            double need = ft.Width + 2 * pad;
            for (int k = c + 1; k < m.Cols && clip.Width < need; k++)
            {
                if (m.Cells[r, k].Text.Length > 0 || m.MergeId[r, k] >= 0) break;
                clip.Width += m.ColW[k];
            }
        }

        double x = ci.Wrap ? rect.X + pad : h switch
        {
            XLAlignmentHorizontalValues.Center => rect.X + (rect.Width - ft.Width) / 2,
            XLAlignmentHorizontalValues.Right => rect.Right - pad - ft.Width,
            _ => rect.X + pad
        };
        double y = ci.VAlign switch
        {
            XLAlignmentVerticalValues.Top => rect.Y + 1,
            XLAlignmentVerticalValues.Center or XLAlignmentVerticalValues.Justify or XLAlignmentVerticalValues.Distributed
                => rect.Y + (rect.Height - ft.Height) / 2,
            _ => rect.Bottom - ft.Height - 1
        };
        dc.PushClip(new RectangleGeometry(clip));
        dc.DrawText(ft, new Point(x, y));
        dc.Pop();
    }

    /// <summary>Kody AutoCAD wpisane w Excelu (%%C itd.) — w podglądzie pokazujemy znak, do CAD idą bez zmian.</summary>
    static string CadCodes(string s) => s.Contains("%%")
        ? s.Replace("%%C", "Ø").Replace("%%c", "Ø").Replace("%%D", "°").Replace("%%d", "°").Replace("%%P", "±").Replace("%%p", "±")
        : s;

    // ---------- zaznaczenie (współrzędne ekranu) ----------

    Rect? SelScreenRect()
    {
        if (_m == null || Selection == null) return null;
        var g = Selection.Value;
        double x0 = ColXAt(g.C1), x1 = ColXAt(g.C2 + 1), y0 = RowYAt(g.R1), y1 = RowYAt(g.R2 + 1);
        return new Rect(x0 * _s + _tx, y0 * _s + _ty, (x1 - x0) * _s, (y1 - y0) * _s);
    }

    // zakres może wychodzić poza używany obszar arkusza — wtedy domyślne rozmiary Excela
    double ColXAt(int c) => c <= _m!.Cols ? _m.ColX[c] : _m.ColX[^1] + (c - _m.Cols) * 64;
    double RowYAt(int r) => r <= _m!.Rows ? _m.RowY[r] : _m.RowY[^1] + (r - _m.Rows) * 20;

    void DrawOverlay()
    {
        using var dc = _overlay.RenderOpen();
        // bieżąca zmieniona komórka (przyciski ‹ ›): mocniejszy obrys
        if (_focusChange is (int fr, int fc) && _m != null && fr < _m.Rows && fc < _m.Cols)
        {
            var a = AreaRect(fr, fc);
            var sr = new Rect(a.X * _s + _tx, a.Y * _s + _ty, a.Width * _s, a.Height * _s);
            sr.Inflate(3, 3);
            dc.DrawRoundedRectangle(null, new Pen(ChangeLine, 3), sr, 3, 3);
        }
        var rr = SelScreenRect();
        if (rr == null) return;
        var r = rr.Value;
        dc.DrawRectangle(SelFill, new Pen(AccentBrush, 2.5), r);
        var white = new Pen(Brushes.White, 1.5);
        // uchwyty: góra / dół (wiersze), lewo / prawo (kolumny), róg (oba)
        dc.DrawRoundedRectangle(AccentBrush, white, new Rect(r.X + r.Width / 2 - 16, r.Y - 5, 32, 10), 5, 5);
        dc.DrawRoundedRectangle(AccentBrush, white, new Rect(r.X + r.Width / 2 - 16, r.Bottom - 5, 32, 10), 5, 5);
        dc.DrawRoundedRectangle(AccentBrush, white, new Rect(r.X - 5, r.Y + r.Height / 2 - 16, 10, 32), 5, 5);
        dc.DrawRoundedRectangle(AccentBrush, white, new Rect(r.Right - 5, r.Y + r.Height / 2 - 16, 10, 32), 5, 5);
        dc.DrawEllipse(AccentBrush, white, new Point(r.Right, r.Bottom), 6, 6);
        // przesuwanie całej ramki: kółko ze strzałkami w lewym górnym rogu
        var mc = MoveCenter(r);
        dc.DrawEllipse(AccentBrush, white, mc, 11, 11);
        var ft = new FormattedText("✥", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI Symbol"), 14, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(ft, new Point(mc.X - ft.Width / 2, mc.Y - ft.Height / 2));
    }

    // nad ramką, a gdy ramka sięga górnej krawędzi okna — w środku, w rogu
    Point MoveCenter(Rect r) => new(r.X + 14, r.Y >= 30 ? r.Y - 16 : r.Y + 16);

    Drag HitHandle(Point p)
    {
        var rr = SelScreenRect();
        if (rr == null) return Drag.None;
        var r = rr.Value;
        var mc = MoveCenter(r);
        if ((p - mc).Length <= 12) return Drag.Move;
        const double tol = 7;
        bool inX = p.X >= r.X - tol && p.X <= r.Right + tol, inY = p.Y >= r.Y - tol && p.Y <= r.Bottom + tol;
        bool nearBottom = Math.Abs(p.Y - r.Bottom) <= tol && inX;
        bool nearRight = Math.Abs(p.X - r.Right) <= tol && inY;
        bool nearTop = Math.Abs(p.Y - r.Y) <= tol && inX;
        bool nearLeft = Math.Abs(p.X - r.X) <= tol && inY;
        if (nearBottom && nearRight) return Drag.Corner;
        if (nearBottom) return Drag.Bottom;
        if (nearRight) return Drag.Right;
        if (nearTop) return Drag.Top;
        if (nearLeft) return Drag.Left;
        return Drag.None;
    }

    (int r, int c) CellAt(Point p, bool clamp = true)
    {
        var m = _m!;
        double sx = (p.X - _tx) / _s, sy = (p.Y - _ty) / _s;
        int c = Index(m.ColX, m.ColW, sx), r = Index(m.RowY, m.RowH, sy);
        if (clamp) { c = Math.Max(0, Math.Min(m.Cols - 1, c)); r = Math.Max(0, Math.Min(m.Rows - 1, r)); }
        return (r, c);
    }

    static int Index(double[] acc, double[] size, double v)
    {
        if (v < 0) return 0;
        int lo = 0, hi = size.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (acc[mid] <= v) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    CellRange ExpandMerges(CellRange g)
    {
        var m = _m!;
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var (r1, c1, r2, c2) in m.Merges)
            {
                if (r2 < g.R1 || r1 > g.R2 || c2 < g.C1 || c1 > g.C2) continue;
                var n = new CellRange(Math.Min(r1, g.R1), Math.Min(c1, g.C1), Math.Max(r2, g.R2), Math.Max(c2, g.C2));
                if (n != g) { g = n; changed = true; }
            }
        }
        return g;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if (_m == null) return;
        _tipCell = null; _tip.IsOpen = false;
        Focus();
        var p = e.GetPosition(this);
        if (e.ChangedButton == MouseButton.Middle)
        {
            _drag = Drag.Pan; _panStart = p; _panTx = _tx; _panTy = _ty;
            CaptureMouse();
            return;
        }
        if (e.ChangedButton != MouseButton.Left) return;
        if (NewRangeMode)
        {
            // tryb "Nowy zakres": pierwsza komórka + ciągnięcie
            _drag = Drag.NewSel;
            _anchor = CellAt(p);
            UpdateSel(new CellRange(_anchor.r, _anchor.c, _anchor.r, _anchor.c));
        }
        else
        {
            // zwykły klik nie zmienia zakresu: uchwyty rozciągają, reszta przesuwa widok
            _drag = HitHandle(p);
            if (_drag == Drag.None) { _drag = Drag.Pan; _panStart = p; _panTx = _tx; _panTy = _ty; }
            if (_drag == Drag.Move && Selection != null) { _anchor = CellAt(p, clamp: false); _moveOrig = Selection.Value; }
        }
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_m == null) return;
        var p = e.GetPosition(this);
        if (_drag == Drag.None)
        {
            UpdateTip(p);
            Cursor = HitHandle(p) switch
            {
                Drag.Bottom or Drag.Top => Cursors.SizeNS,
                Drag.Right or Drag.Left => Cursors.SizeWE,
                Drag.Move => Cursors.SizeAll,
                Drag.Corner => Cursors.SizeNWSE,
                _ => NewRangeMode ? Cursors.Cross : Cursors.Hand
            };
            return;
        }
        if (_drag == Drag.Pan)
        {
            _tx = _panTx + (p.X - _panStart.X); _ty = _panTy + (p.Y - _panStart.Y);
            _userZoomed = true;
            ApplyTransform();
            return;
        }
        // ciągnięcie przy krawędzi okna przewija podgląd
        double dx = p.X > ActualWidth - 24 ? -14 : p.X < 24 ? 14 : 0;
        double dy = p.Y > ActualHeight - 24 ? -14 : p.Y < 24 ? 14 : 0;
        if (dx != 0 || dy != 0) { _tx += dx; _ty += dy; _userZoomed = true; ApplyTransform(); }
        if (_drag == Drag.Move)
        {
            // przesunięcie o tyle komórek, o ile przesunęła się mysz; rozmiar bez zmian
            var (mr, mcol) = CellAt(p, clamp: false);
            int dr = Math.Max(mr - _anchor.r, -_moveOrig.R1), dc = Math.Max(mcol - _anchor.c, -_moveOrig.C1);
            UpdateSel(new CellRange(_moveOrig.R1 + dr, _moveOrig.C1 + dc, _moveOrig.R2 + dr, _moveOrig.C2 + dc), expand: false);
            return;
        }
        var (r, c) = CellAt(p);
        var g = Selection ?? new CellRange(r, c, r, c);
        g = _drag switch
        {
            Drag.NewSel => new CellRange(Math.Min(_anchor.r, r), Math.Min(_anchor.c, c), Math.Max(_anchor.r, r), Math.Max(_anchor.c, c)),
            Drag.Bottom => g with { R2 = Math.Max(g.R1, r) },
            Drag.Right => g with { C2 = Math.Max(g.C1, c) },
            Drag.Top => g with { R1 = Math.Min(g.R2, r) },
            Drag.Left => g with { C1 = Math.Min(g.C2, c) },
            Drag.Corner => g with { R2 = Math.Max(g.R1, r), C2 = Math.Max(g.C1, c) },
            _ => g
        };
        UpdateSel(g);
    }

    void UpdateSel(CellRange g, bool expand = true)
    {
        if (expand) g = ExpandMerges(g);
        if (Selection == g) return;
        Selection = g;
        DrawOverlay();
        SelectionChanged?.Invoke();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (_drag == Drag.None) return;
        bool redraw = _drag != Drag.Pan;
        if (_drag == Drag.NewSel) { NewRangeMode = false; NewRangeModeChanged?.Invoke(); }
        _drag = Drag.None;
        ReleaseMouseCapture();
        if (redraw) { _builtScale = -1; ApplyTransform(); }   // podświetlenie nagłówków
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_m == null) return;
        var p = e.GetPosition(this);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            double ns = Math.Max(_fit * 0.5, Math.Min(Math.Max(_fit * 12, 3), _s * Math.Pow(1.15, e.Delta / 120.0)));
            _tx = p.X - (p.X - _tx) / _s * ns;
            _ty = p.Y - (p.Y - _ty) / _s * ns;
            _s = ns;
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) _tx += e.Delta * 0.6;
        else _ty += e.Delta * 0.6;
        _userZoomed = true;
        ApplyTransform();
        e.Handled = true;
    }
}
