using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MetalicaBIM.Core.Grid;
using MetalicaBIM.Core.Modeling;

namespace MetalicaBIM.App.Controls;

/// <summary>
/// Viewport de planta que desenha a grade ortogonal com zoom, pan e enquadramento.
/// </summary>
public sealed class GridCanvas : FrameworkElement
{
    private const double BubbleRadius = 16.0;
    private const double LineExtension = 26.0;
    private const double BubbleGap = 14.0;
    private const double FitPadding = 88.0;
    private const double MinScale = 0.00005; // px por mm
    private const double MaxScale = 4.0;      // px por mm

    private static readonly Brush CanvasBackgroundBrush = CreateBrush(0x0D, 0x12, 0x18);
    private static readonly Brush DotBrush = CreateBrush(0x22, 0x2D, 0x3B);
    private static readonly Brush XAxisBrush = CreateBrush(0x5F, 0xB0, 0xFF);
    private static readonly Brush YAxisBrush = CreateBrush(0xFF, 0xB4, 0x54);
    private static readonly Brush XAxisGlowBrush = CreateBrush(0x5F, 0xB0, 0xFF, 0x1C);
    private static readonly Brush YAxisGlowBrush = CreateBrush(0xFF, 0xB4, 0x54, 0x1C);
    private static readonly Brush BubbleFillBrush = CreateBrush(0x10, 0x17, 0x20);
    private static readonly Brush LabelTextBrush = CreateBrush(0xEA, 0xF1, 0xF8);
    private static readonly Brush EmptyTitleBrush = CreateBrush(0xD3, 0xDD, 0xE8);
    private static readonly Brush EmptySubtitleBrush = CreateBrush(0x7C, 0x8D, 0xA1);
    private static readonly Brush EmptyIconFillBrush = CreateBrush(0x12, 0x1A, 0x24);
    private static readonly Brush EmptyIconStrokeBrush = CreateBrush(0x27, 0x36, 0x48);
    private static readonly Brush EmptyIconGridBrush = CreateBrush(0x3B, 0x52, 0x6D);

    private static readonly Pen XAxisGlowPen = CreatePen(XAxisGlowBrush, 6.0);
    private static readonly Pen YAxisGlowPen = CreatePen(YAxisGlowBrush, 6.0);
    private static readonly Pen XAxisPen = CreatePen(XAxisBrush, 1.6);
    private static readonly Pen YAxisPen = CreatePen(YAxisBrush, 1.6);
    private static readonly Pen XBubblePen = CreatePen(XAxisBrush, 1.5);
    private static readonly Pen YBubblePen = CreatePen(YAxisBrush, 1.5);
    private static readonly Pen EmptyIconPen = CreatePen(EmptyIconStrokeBrush, 1.2);
    private static readonly Pen EmptyIconGridPen = CreatePen(EmptyIconGridBrush, 1.4);

    private static readonly Brush BeamFillBrush = CreateBrush(0xE0, 0xB5, 0x6A, 0x48);
    private static readonly Brush BeamStrokeBrush = CreateBrush(0xE8, 0xC1, 0x7F);
    private static readonly Brush ColumnFillBrush = CreateBrush(0x7F, 0xA8, 0xD4, 0x88);
    private static readonly Brush ColumnStrokeBrush = CreateBrush(0xA9, 0xC7, 0xEB);
    private static readonly Brush TagBackgroundBrush = CreateBrush(0x0D, 0x12, 0x18, 0xCC);
    private static readonly Pen BeamOutlinePen = CreatePen(BeamStrokeBrush, 1.2);
    private static readonly Pen ColumnOutlinePen = CreatePen(ColumnStrokeBrush, 1.3);

    private static readonly Typeface TagTypeface = new(
        new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static readonly Brush DotPattern = CreateDotPattern();

    private static readonly Typeface LabelTypeface = new(
        new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static readonly Typeface BodyTypeface = new(
        new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private static readonly Typeface TitleTypeface = new(
        new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private double _scale = 0.05;
    private double _panX;
    private double _panY;
    private bool _needsFit = true;
    private bool _viewAdjustedByUser;
    private bool _isPanning;
    private Point _lastMouse;

    public static readonly DependencyProperty GridSystemProperty = DependencyProperty.Register(
        nameof(GridSystem),
        typeof(GridSystem),
        typeof(GridCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnGridSystemChanged));

    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(
        nameof(Model),
        typeof(StructuralModel),
        typeof(GridCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnModelChanged));

    public GridCanvas()
    {
        ClipToBounds = true;
        SnapsToDevicePixels = true;
    }

    public GridSystem? GridSystem
    {
        get => (GridSystem?)GetValue(GridSystemProperty);
        set => SetValue(GridSystemProperty, value);
    }

    public StructuralModel? Model
    {
        get => (StructuralModel?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    /// <summary>Reenquadra a grade na área visível.</summary>
    public void FitToView()
    {
        _viewAdjustedByUser = false;
        _needsFit = true;
        InvalidateVisual();
    }

    private static void OnGridSystemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (GridCanvas)d;
        canvas._needsFit = true;
        canvas._viewAdjustedByUser = false;
        canvas.InvalidateVisual();
    }

    private static void OnModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (GridCanvas)d;
        if (e.OldValue is StructuralModel oldModel)
        {
            oldModel.Changed -= canvas.HandleModelChanged;
        }

        if (e.NewValue is StructuralModel newModel)
        {
            newModel.Changed += canvas.HandleModelChanged;
        }

        canvas.InvalidateVisual();
    }

    private void HandleModelChanged(object? sender, EventArgs e)
    {
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (GridSystem is not null && !_viewAdjustedByUser)
        {
            _needsFit = true;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        dc.DrawRectangle(CanvasBackgroundBrush, null, new Rect(0, 0, width, height));
        dc.DrawRectangle(DotPattern, null, new Rect(0, 0, width, height));

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var grid = GridSystem;
        if (grid is null || grid.XAxes.Count == 0 || grid.YAxes.Count == 0)
        {
            DrawEmptyState(dc, width, height, pixelsPerDip);
            return;
        }

        if (_needsFit)
        {
            Fit(grid, width, height);
            _needsFit = false;
        }

        DrawGrid(dc, grid, width, height, pixelsPerDip);
    }

    private void Fit(GridSystem grid, double width, double height)
    {
        var (minX, maxX, minY, maxY) = GetExtents(grid);
        var spanX = maxX - minX;
        var spanY = maxY - minY;
        var usableWidth = Math.Max(1.0, width - 2 * FitPadding);
        var usableHeight = Math.Max(1.0, height - 2 * FitPadding);

        var scaleX = spanX > 0.0001 ? usableWidth / spanX : double.PositiveInfinity;
        var scaleY = spanY > 0.0001 ? usableHeight / spanY : double.PositiveInfinity;
        var scale = Math.Min(scaleX, scaleY);

        // Grade com um único eixo em cada direção: ponto único, usa uma escala confortável.
        if (double.IsInfinity(scale))
        {
            scale = 0.06;
        }

        _scale = Math.Clamp(scale, MinScale, MaxScale);
        _panX = 0;
        _panY = 0;
    }

    private void DrawGrid(DrawingContext dc, GridSystem grid, double width, double height, double pixelsPerDip)
    {
        var (minX, maxX, minY, maxY) = GetExtents(grid);
        var centerX = (minX + maxX) / 2.0;
        var centerY = (minY + maxY) / 2.0;
        var spanX = maxX - minX;
        var spanY = maxY - minY;

        var gridLeft = ToScreenX(minX, width, centerX);
        var gridRight = ToScreenX(maxX, width, centerX);
        var gridTop = ToScreenY(maxY, height, centerY);
        var gridBottom = ToScreenY(minY, height, centerY);

        var syntheticHalfWidth = Math.Max((gridRight - gridLeft) / 2.0, 46.0);
        var syntheticHalfHeight = Math.Max((gridBottom - gridTop) / 2.0, 46.0);
        var centerScreenX = ToScreenX(centerX, width, centerX);
        var centerScreenY = ToScreenY(centerY, height, centerY);

        // Eixos X: linhas verticais, bolhas na extremidade inferior.
        foreach (var axis in grid.XAxes)
        {
            var x = ToScreenX(axis.PositionMm, width, centerX);
            double top;
            double bottom;
            if (spanY > 0.0001)
            {
                top = gridTop - LineExtension;
                bottom = gridBottom + LineExtension;
            }
            else
            {
                top = centerScreenY - syntheticHalfHeight - LineExtension;
                bottom = centerScreenY + syntheticHalfHeight + LineExtension;
            }

            dc.DrawLine(XAxisGlowPen, new Point(x, top), new Point(x, bottom));
            dc.DrawLine(XAxisPen, new Point(x, top), new Point(x, bottom));

            var bubbleCenter = new Point(x, bottom + BubbleGap + BubbleRadius);
            DrawBubble(dc, bubbleCenter, axis.Label, XBubblePen, pixelsPerDip);
        }

        // Eixos Y: linhas horizontais, bolhas na extremidade esquerda.
        foreach (var axis in grid.YAxes)
        {
            var y = ToScreenY(axis.PositionMm, height, centerY);
            double left;
            double right;
            if (spanX > 0.0001)
            {
                left = gridLeft - LineExtension;
                right = gridRight + LineExtension;
            }
            else
            {
                left = centerScreenX - syntheticHalfWidth - LineExtension;
                right = centerScreenX + syntheticHalfWidth + LineExtension;
            }

            dc.DrawLine(YAxisGlowPen, new Point(left, y), new Point(right, y));
            dc.DrawLine(YAxisPen, new Point(left, y), new Point(right, y));

            var bubbleCenter = new Point(left - BubbleGap - BubbleRadius, y);
            DrawBubble(dc, bubbleCenter, axis.Label, YBubblePen, pixelsPerDip);
        }

        DrawModel(dc, width, height, centerX, centerY, pixelsPerDip);
    }

    private void DrawModel(
        DrawingContext dc,
        double width,
        double height,
        double centerX,
        double centerY,
        double pixelsPerDip)
    {
        var model = Model;
        if (model is null || model.Count == 0)
        {
            return;
        }

        // Vigas: faixa com a largura da mesa, centrada no eixo da peça.
        foreach (var beam in model.Beams)
        {
            var p1 = new Point(
                ToScreenX(beam.StartX, width, centerX),
                ToScreenY(beam.StartY, height, centerY));
            var p2 = new Point(
                ToScreenX(beam.EndX, width, centerX),
                ToScreenY(beam.EndY, height, centerY));

            var dx = p2.X - p1.X;
            var dy = p2.Y - p1.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 0.5)
            {
                continue;
            }

            var nx = -dy / length;
            var ny = dx / length;
            var halfWidth = Math.Clamp(beam.Profile.FlangeWidthMm / 2.0 * _scale, 1.5, 40.0);

            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(new Point(p1.X + nx * halfWidth, p1.Y + ny * halfWidth), true, true);
                ctx.LineTo(new Point(p2.X + nx * halfWidth, p2.Y + ny * halfWidth), true, false);
                ctx.LineTo(new Point(p2.X - nx * halfWidth, p2.Y - ny * halfWidth), true, false);
                ctx.LineTo(new Point(p1.X - nx * halfWidth, p1.Y - ny * halfWidth), true, false);
            }

            geometry.Freeze();
            dc.DrawGeometry(BeamFillBrush, BeamOutlinePen, geometry);

            if (ny > 0)
            {
                nx = -nx;
                ny = -ny;
            }

            // Em vãos longos, desloca a marca para 30% do vão para não ficar sob colunas centrais.
            var tagFraction = length > 140.0 ? 0.30 : 0.50;
            var tagBaseX = p1.X + (p2.X - p1.X) * tagFraction;
            var tagBaseY = p1.Y + (p2.Y - p1.Y) * tagFraction;
            DrawTag(
                dc,
                new Point(tagBaseX + nx * (halfWidth + 11.0), tagBaseY + ny * (halfWidth + 11.0)),
                beam.Mark,
                BeamStrokeBrush,
                pixelsPerDip);
        }

        // Colunas: retângulo com a pegada da seção (alma paralela a X, mesa paralela a Y).
        foreach (var column in model.Columns)
        {
            var cx = ToScreenX(column.X, width, centerX);
            var cy = ToScreenY(column.Y, height, centerY);
            var halfWidth = Math.Max(column.Profile.DepthMm / 2.0 * _scale, 3.0);
            var halfHeight = Math.Max(column.Profile.FlangeWidthMm / 2.0 * _scale, 3.0);

            dc.DrawRectangle(
                ColumnFillBrush,
                ColumnOutlinePen,
                new Rect(cx - halfWidth, cy - halfHeight, halfWidth * 2.0, halfHeight * 2.0));

            DrawTag(
                dc,
                new Point(cx, cy - halfHeight - 11.0),
                column.Mark,
                ColumnStrokeBrush,
                pixelsPerDip);
        }
    }

    private static void DrawTag(DrawingContext dc, Point anchor, string text, Brush brush, double pixelsPerDip)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            TagTypeface,
            10.5,
            brush,
            pixelsPerDip);

        var rect = new Rect(
            anchor.X - formatted.Width / 2.0 - 4.0,
            anchor.Y - formatted.Height / 2.0 - 1.5,
            formatted.Width + 8.0,
            formatted.Height + 3.0);

        dc.DrawRoundedRectangle(TagBackgroundBrush, null, rect, 3.0, 3.0);
        dc.DrawText(formatted, new Point(rect.X + 4.0, rect.Y + 1.5));
    }

    private double ToScreenX(double worldX, double width, double centerWorldX) =>
        width / 2.0 + (worldX - centerWorldX) * _scale + _panX;

    private double ToScreenY(double worldY, double height, double centerWorldY) =>
        height / 2.0 - (worldY - centerWorldY) * _scale + _panY;

    private static (double MinX, double MaxX, double MinY, double MaxY) GetExtents(GridSystem grid)
    {
        return (grid.XAxes[0].PositionMm, grid.XAxes[^1].PositionMm,
                grid.YAxes[0].PositionMm, grid.YAxes[^1].PositionMm);
    }

    private static void DrawBubble(DrawingContext dc, Point center, string label, Pen strokePen, double pixelsPerDip)
    {
        dc.DrawEllipse(BubbleFillBrush, strokePen, center, BubbleRadius, BubbleRadius);

        var fontSize = 12.5;
        FormattedText text;
        while (true)
        {
            text = new FormattedText(
                label,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                LabelTypeface,
                fontSize,
                LabelTextBrush,
                pixelsPerDip);

            if (text.Width <= BubbleRadius * 1.7 || fontSize <= 8.0)
            {
                break;
            }

            fontSize -= 0.5;
        }

        dc.DrawText(text, new Point(center.X - text.Width / 2.0, center.Y - text.Height / 2.0));
    }

    private static void DrawEmptyState(DrawingContext dc, double width, double height, double pixelsPerDip)
    {
        var centerX = width / 2.0;
        var centerY = height / 2.0;

        const double iconSize = 76.0;
        var iconRect = new Rect(centerX - iconSize / 2.0, centerY - 92.0, iconSize, iconSize);
        dc.DrawRoundedRectangle(EmptyIconFillBrush, EmptyIconPen, iconRect, 14.0, 14.0);

        const double inset = 17.0;
        var gridEdge = iconRect.Width - 2 * inset;
        for (var i = 1; i <= 2; i++)
        {
            var offset = gridEdge * i / 3.0;
            var x = iconRect.Left + inset + offset;
            dc.DrawLine(EmptyIconGridPen,
                new Point(x, iconRect.Top + inset),
                new Point(x, iconRect.Bottom - inset));

            var y = iconRect.Top + inset + offset;
            dc.DrawLine(EmptyIconGridPen,
                new Point(iconRect.Left + inset, y),
                new Point(iconRect.Right - inset, y));
        }

        var title = new FormattedText(
            "Nenhuma grade gerada",
            CultureInfo.GetCultureInfo("pt-BR"),
            FlowDirection.LeftToRight,
            TitleTypeface,
            19.0,
            EmptyTitleBrush,
            pixelsPerDip);

        var titleY = iconRect.Bottom + 22.0;
        dc.DrawText(title, new Point(centerX - title.Width / 2.0, titleY));

        var subtitle = new FormattedText(
            "Ajuste os eixos no painel ao lado e clique em “Gerar grade”.",
            CultureInfo.GetCultureInfo("pt-BR"),
            FlowDirection.LeftToRight,
            BodyTypeface,
            13.0,
            EmptySubtitleBrush,
            pixelsPerDip)
        {
            MaxTextWidth = Math.Min(420.0, Math.Max(220.0, width - 80.0)),
            TextAlignment = TextAlignment.Center,
        };

        dc.DrawText(subtitle, new Point(centerX - subtitle.MaxTextWidth / 2.0, titleY + title.Height + 4.0));
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var grid = GridSystem;
        if (grid is null)
        {
            base.OnMouseWheel(e);
            return;
        }

        var position = e.GetPosition(this);
        var width = ActualWidth;
        var height = ActualHeight;
        var (minX, maxX, minY, maxY) = GetExtents(grid);
        var centerX = (minX + maxX) / 2.0;
        var centerY = (minY + maxY) / 2.0;

        var oldScale = _scale;
        var factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
        var newScale = Math.Clamp(oldScale * factor, MinScale, MaxScale);
        if (Math.Abs(newScale - oldScale) < 1e-12)
        {
            return;
        }

        // Mantém sob o cursor o mesmo ponto do mundo antes e depois do zoom.
        var worldX = centerX + (position.X - width / 2.0 - _panX) / oldScale;
        var worldY = centerY - (position.Y - height / 2.0 - _panY) / oldScale;

        _panX = position.X - width / 2.0 - (worldX - centerX) * newScale;
        _panY = position.Y - height / 2.0 + (worldY - centerY) * newScale;
        _scale = newScale;
        _viewAdjustedByUser = true;

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (GridSystem is null)
        {
            base.OnMouseLeftButtonDown(e);
            return;
        }

        if (e.ClickCount == 2)
        {
            FitToView();
            e.Handled = true;
            return;
        }

        _isPanning = true;
        _viewAdjustedByUser = true;
        _lastMouse = e.GetPosition(this);
        CaptureMouse();
        Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_isPanning)
        {
            base.OnMouseMove(e);
            return;
        }

        var position = e.GetPosition(this);
        var delta = position - _lastMouse;
        _panX += delta.X;
        _panY += delta.Y;
        _lastMouse = position;

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_isPanning)
        {
            _isPanning = false;
            ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
            e.Handled = true;
        }

        base.OnMouseLeftButtonUp(e);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _isPanning = false;
        Cursor = Cursors.Arrow;
        base.OnLostMouseCapture(e);
    }

    private static SolidColorBrush CreateBrush(byte r, byte g, byte b, byte a = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Pen CreatePen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }

    private static Brush CreateDotPattern()
    {
        var dot = new GeometryDrawing(
            DotBrush,
            null,
            new EllipseGeometry(new Point(3.0, 3.0), 1.0, 1.0));

        var brush = new DrawingBrush(dot)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 28, 28),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 28, 28),
            ViewboxUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None,
            AlignmentX = AlignmentX.Left,
            AlignmentY = AlignmentY.Top,
        };

        brush.Freeze();
        return brush;
    }
}
