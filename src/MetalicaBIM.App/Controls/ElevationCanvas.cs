using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MetalicaBIM.Core.Grid;
using MetalicaBIM.Core.Modeling;
using MetalicaBIM.Core.Views;

namespace MetalicaBIM.App.Controls;

/// <summary>
/// Vista de elevação ortográfica gerada a partir de um eixo da grade
/// (horizontal = X ou Y; vertical = Z), com profundidade visível ao redor
/// do plano do eixo.
/// </summary>
public sealed class ElevationCanvas : FrameworkElement
{
    private const double BubbleRadius = 15.0;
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

    private static readonly Brush BaselineBrush = CreateBrush(0x33, 0x43, 0x57);
    private static readonly Brush LevelBrush = CreateBrush(0x5E, 0xD3, 0xA3);
    private static readonly Brush LevelGlowBrush = CreateBrush(0x5E, 0xD3, 0xA3, 0x22);
    private static readonly Brush LevelTextBrush = CreateBrush(0x8C, 0xE6, 0xBC);
    private static readonly Brush LevelTagBackgroundBrush = CreateBrush(0x0D, 0x12, 0x18, 0xE6);
    private static readonly Brush LevelTagBorderBrush = CreateBrush(0x2E, 0x5E, 0x4D);
    private static readonly Brush BeamFillBrush = CreateBrush(0xE0, 0xB5, 0x6A, 0x48);
    private static readonly Brush BeamStrokeBrush = CreateBrush(0xE8, 0xC1, 0x7F);
    private static readonly Brush ColumnFillBrush = CreateBrush(0x7F, 0xA8, 0xD4, 0x88);
    private static readonly Brush ColumnStrokeBrush = CreateBrush(0xA9, 0xC7, 0xEB);
    private static readonly Brush TagBackgroundBrush = CreateBrush(0x0D, 0x12, 0x18, 0xCC);

    private static readonly Pen XAxisGlowPen = CreatePen(XAxisGlowBrush, 6.0);
    private static readonly Pen YAxisGlowPen = CreatePen(YAxisGlowBrush, 6.0);
    private static readonly Pen XAxisPen = CreatePen(XAxisBrush, 1.6);
    private static readonly Pen YAxisPen = CreatePen(YAxisBrush, 1.6);
    private static readonly Pen XBubblePen = CreatePen(XAxisBrush, 1.5);
    private static readonly Pen YBubblePen = CreatePen(YAxisBrush, 1.5);
    private static readonly Pen BaselinePen = CreatePen(BaselineBrush, 1.2);
    private static readonly Pen LevelGlowPen = CreatePen(LevelGlowBrush, 5.0);
    private static readonly Pen LevelPen = CreatePen(LevelBrush, 1.4);
    private static readonly Pen LevelTagBorderPen = CreatePen(LevelTagBorderBrush, 1.0);
    private static readonly Pen BeamOutlinePen = CreatePen(BeamStrokeBrush, 1.2);
    private static readonly Pen ColumnOutlinePen = CreatePen(ColumnStrokeBrush, 1.3);
    private static readonly Pen EmptyIconPen = CreatePen(EmptyIconStrokeBrush, 1.2);
    private static readonly Pen EmptyIconGridPen = CreatePen(EmptyIconGridBrush, 1.4);

    private static readonly Typeface LabelTypeface = new(
        new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static readonly Typeface BodyTypeface = new(
        new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private static readonly Typeface TitleTypeface = new(
        new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private static readonly Brush DotPattern = CreateDotPattern();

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
        typeof(ElevationCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSceneChanged));

    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(
        nameof(Model),
        typeof(StructuralModel),
        typeof(ElevationCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnModelChanged));

    public static readonly DependencyProperty ViewKindProperty = DependencyProperty.Register(
        nameof(ViewKind),
        typeof(GridViewKind),
        typeof(ElevationCanvas),
        new FrameworkPropertyMetadata(GridViewKind.Plan, FrameworkPropertyMetadataOptions.AffectsRender, OnSceneChanged));

    public static readonly DependencyProperty AxisPositionMmProperty = DependencyProperty.Register(
        nameof(AxisPositionMm),
        typeof(double),
        typeof(ElevationCanvas),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnSceneChanged));

    public static readonly DependencyProperty DepthMmProperty = DependencyProperty.Register(
        nameof(DepthMm),
        typeof(double),
        typeof(ElevationCanvas),
        new FrameworkPropertyMetadata(GridViewFactory.DefaultElevationDepthMm, FrameworkPropertyMetadataOptions.AffectsRender, OnSceneChanged));

    public ElevationCanvas()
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

    public GridViewKind ViewKind
    {
        get => (GridViewKind)GetValue(ViewKindProperty);
        set => SetValue(ViewKindProperty, value);
    }

    public double AxisPositionMm
    {
        get => (double)GetValue(AxisPositionMmProperty);
        set => SetValue(AxisPositionMmProperty, value);
    }

    /// <summary>Profundidade (± mm) visível ao redor do plano do eixo.</summary>
    public double DepthMm
    {
        get => (double)GetValue(DepthMmProperty);
        set => SetValue(DepthMmProperty, value);
    }

    public void FitToView()
    {
        _viewAdjustedByUser = false;
        _needsFit = true;
        InvalidateVisual();
    }

    public void OnActivated()
    {
        if (!_viewAdjustedByUser)
        {
            _needsFit = true;
        }

        InvalidateVisual();
    }

    private static void OnSceneChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (ElevationCanvas)d;
        canvas._needsFit = true;
        canvas._viewAdjustedByUser = false;
        canvas.InvalidateVisual();
    }

    private static void OnModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (ElevationCanvas)d;
        if (e.OldValue is StructuralModel oldModel)
        {
            oldModel.Changed -= canvas.HandleModelChanged;
        }

        if (e.NewValue is StructuralModel newModel)
        {
            newModel.Changed += canvas.HandleModelChanged;
        }

        canvas.HandleModelChanged(canvas, EventArgs.Empty);
    }

    private void HandleModelChanged(object? sender, EventArgs e)
    {
        if (!_viewAdjustedByUser)
        {
            _needsFit = true;
        }

        InvalidateVisual();
    }

    private bool IsOnXAxis => ViewKind == GridViewKind.ElevationOnXAxis;

    private IReadOnlyList<GridAxis> GetHorizontalAxes(GridSystem grid) =>
        IsOnXAxis ? grid.YAxes : grid.XAxes;

    private (double MinH, double MaxH, double MinZ, double TopZ) GetExtents(GridSystem grid)
    {
        var axes = GetHorizontalAxes(grid);
        var minH = axes[0].PositionMm;
        var maxH = axes[^1].PositionMm;
        double minZ = 0.0;
        double maxZ = 0.0;

        // Os níveis da grade sempre participam dos limites verticais da elevação.
        foreach (var level in grid.Levels)
        {
            minZ = Math.Min(minZ, level.ElevationMm);
            maxZ = Math.Max(maxZ, level.ElevationMm);
        }

        var model = Model;
        if (model is not null)
        {
            foreach (var column in model.Columns)
            {
                if (IsColumnVisible(column))
                {
                    minZ = Math.Min(minZ, column.BaseElevationMm);
                    maxZ = Math.Max(maxZ, column.TopElevationMm);
                }
            }

            foreach (var beam in model.Beams)
            {
                if (IsBeamVisible(beam))
                {
                    minZ = Math.Min(minZ, beam.BottomElevationMm);
                    maxZ = Math.Max(maxZ, beam.TopElevationMm);
                }
            }
        }

        var topZ = Math.Max(3500.0, maxZ + 1000.0);
        return (minH, maxH, minZ, topZ);
    }

    private bool IsColumnVisible(Column column)
    {
        var depth = Math.Max(0.0, DepthMm);
        var lo = AxisPositionMm - depth;
        var hi = AxisPositionMm + depth;

        var center = IsOnXAxis ? column.X : column.Y;
        var half = (IsOnXAxis ? column.Profile.DepthMm : column.Profile.FlangeWidthMm) / 2.0;
        return center + half >= lo && center - half <= hi;
    }

    private bool IsBeamVisible(Beam beam)
    {
        var depth = Math.Max(0.0, DepthMm);
        var lo = AxisPositionMm - depth;
        var hi = AxisPositionMm + depth;

        var length = beam.LengthMm;
        if (length < 1e-9)
        {
            return false;
        }

        // Quatro cantos da pegada da viga em planta (largura da mesa).
        var dx = beam.EndX - beam.StartX;
        var dy = beam.EndY - beam.StartY;
        var nx = -dy / length;
        var ny = dx / length;
        var halfWidth = beam.Profile.FlangeWidthMm / 2.0;

        Span<(double X, double Y)> corners =
        [
            (beam.StartX + nx * halfWidth, beam.StartY + ny * halfWidth),
            (beam.StartX - nx * halfWidth, beam.StartY - ny * halfWidth),
            (beam.EndX + nx * halfWidth, beam.EndY + ny * halfWidth),
            (beam.EndX - nx * halfWidth, beam.EndY - ny * halfWidth),
        ];

        double minD = double.PositiveInfinity;
        double maxD = double.NegativeInfinity;
        foreach (var (x, y) in corners)
        {
            var d = IsOnXAxis ? x : y;
            minD = Math.Min(minD, d);
            maxD = Math.Max(maxD, d);
        }

        return maxD >= lo && minD <= hi;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (GridSystem is not null && ViewKind != GridViewKind.Plan && !_viewAdjustedByUser)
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
        if (grid is null || grid.XAxes.Count == 0 || grid.YAxes.Count == 0 || ViewKind == GridViewKind.Plan)
        {
            DrawEmptyState(dc, width, height, pixelsPerDip);
            return;
        }

        var extents = GetExtents(grid);
        if (_needsFit)
        {
            Fit(extents, width, height);
            _needsFit = false;
        }

        DrawElevation(dc, grid, extents, width, height, pixelsPerDip);
    }

    private void Fit((double MinH, double MaxH, double MinZ, double TopZ) extents, double width, double height)
    {
        var spanH = extents.MaxH - extents.MinH;
        var spanZ = extents.TopZ - extents.MinZ;
        var usableWidth = Math.Max(1.0, width - 2 * FitPadding);
        var usableHeight = Math.Max(1.0, height - 2 * FitPadding);

        var scaleX = spanH > 0.0001 ? usableWidth / spanH : double.PositiveInfinity;
        var scaleY = spanZ > 0.0001 ? usableHeight / spanZ : double.PositiveInfinity;
        var scale = Math.Min(scaleX, scaleY);
        if (double.IsInfinity(scale))
        {
            scale = 0.06;
        }

        _scale = Math.Clamp(scale, MinScale, MaxScale);
        _panX = 0;
        _panY = 0;
    }

    private void DrawElevation(
        DrawingContext dc,
        GridSystem grid,
        (double MinH, double MaxH, double MinZ, double TopZ) extents,
        double width,
        double height,
        double pixelsPerDip)
    {
        var axes = GetHorizontalAxes(grid);
        var centerH = (extents.MinH + extents.MaxH) / 2.0;
        var centerZ = (extents.MinZ + extents.TopZ) / 2.0;

        double MapX(double h) => width / 2.0 + (h - centerH) * _scale + _panX;
        double MapZ(double z) => height / 2.0 - (z - centerZ) * _scale + _panY;

        var axisPen = IsOnXAxis ? YAxisPen : XAxisPen;
        var glowPen = IsOnXAxis ? YAxisGlowPen : XAxisGlowPen;
        var bubblePen = IsOnXAxis ? YBubblePen : XBubblePen;

        // Linha de referência do nível 0 (base).
        var baselineY = MapZ(0.0);
        var gridLeft = MapX(extents.MinH);
        var gridRight = MapX(extents.MaxH);
        if (extents.MaxH - extents.MinH > 0.0001)
        {
            dc.DrawLine(BaselinePen, new Point(gridLeft - 36.0, baselineY), new Point(gridRight + 36.0, baselineY));
        }
        else
        {
            dc.DrawLine(BaselinePen, new Point(gridLeft - 60.0, baselineY), new Point(gridRight + 60.0, baselineY));
        }

        // Níveis (Z): linhas horizontais de nível atravessando toda a largura da vista.
        foreach (var level in grid.Levels)
        {
            var levelY = MapZ(level.ElevationMm);
            if (levelY < -40.0 || levelY > height + 40.0)
            {
                continue;
            }

            dc.DrawLine(LevelGlowPen, new Point(0.0, levelY), new Point(width, levelY));
            dc.DrawLine(LevelPen, new Point(0.0, levelY), new Point(width, levelY));
        }

        // Eixos perpendiculares à direção de visão (linhas verticais na elevação).
        var lineTop = MapZ(extents.TopZ);
        var lineBottom = MapZ(extents.MinZ);
        foreach (var axis in axes)
        {
            var x = MapX(axis.PositionMm);
            dc.DrawLine(glowPen, new Point(x, lineTop), new Point(x, lineBottom));
            dc.DrawLine(axisPen, new Point(x, lineTop), new Point(x, lineBottom));
        }

        DrawModel(dc, extents, MapX, MapZ, pixelsPerDip);

        // Bolhas dos eixos abaixo da linha de base.
        foreach (var axis in axes)
        {
            var x = MapX(axis.PositionMm);
            var bubbleCenter = new Point(x, lineBottom + 42.0);
            DrawBubble(dc, bubbleCenter, axis.Label, bubblePen, pixelsPerDip);
        }

        // Identificação dos níveis no canto direito de cada linha horizontal.
        foreach (var level in grid.Levels)
        {
            var levelY = MapZ(level.ElevationMm);
            if (levelY < 14.0 || levelY > height - 14.0)
            {
                continue;
            }

            DrawLevelTag(dc, width, levelY, level, pixelsPerDip);
        }
    }

    private static void DrawLevelTag(
        DrawingContext dc,
        double viewportWidth,
        double centerY,
        GridLevel level,
        double pixelsPerDip)
    {
        var text = $"{level.Label} · {FormatElevation(level.ElevationMm)}";
        var formatted = new FormattedText(
            text,
            PtBr,
            FlowDirection.LeftToRight,
            LabelTypeface,
            11.0,
            LevelTextBrush,
            pixelsPerDip);

        const double paddingX = 7.0;
        const double paddingY = 3.0;
        var tagWidth = formatted.Width + 2 * paddingX;
        var tagHeight = formatted.Height + 2 * paddingY;

        // Abaixo da linha de nível para não cobrir as marcas de peças no topo das colunas/vigas.
        var rect = new Rect(viewportWidth - 16.0 - tagWidth, centerY + 3.0, tagWidth, tagHeight);

        dc.DrawRoundedRectangle(LevelTagBackgroundBrush, LevelTagBorderPen, rect, 4.0, 4.0);
        dc.DrawText(formatted, new Point(rect.X + paddingX, rect.Y + paddingY));
    }

    private static string FormatElevation(double elevationMm)
    {
        var meters = elevationMm / 1000.0;
        string formatted;
        if (Math.Abs(meters) < 0.0005)
        {
            formatted = "0,00";
        }
        else if (meters > 0)
        {
            formatted = "+" + meters.ToString("0.00", PtBr);
        }
        else
        {
            formatted = meters.ToString("0.00", PtBr);
        }

        return formatted + " m";
    }

    private void DrawModel(
        DrawingContext dc,
        (double MinH, double MaxH, double MinZ, double TopZ) extents,
        Func<double, double> mapX,
        Func<double, double> mapZ,
        double pixelsPerDip)
    {
        var model = Model;
        if (model is null || model.Count == 0)
        {
            return;
        }

        var onXAxis = IsOnXAxis;

        // Vigas: silhueta retangular (extensão horizontal projetada × altura da seção).
        foreach (var beam in model.Beams)
        {
            if (!IsBeamVisible(beam))
            {
                continue;
            }

            var length = beam.LengthMm;
            if (length < 1e-9)
            {
                continue;
            }

            var h1 = onXAxis ? beam.StartY : beam.StartX;
            var h2 = onXAxis ? beam.EndY : beam.EndX;

            // Componente da largura da mesa (perpendicular ao eixo da viga) na direção horizontal da vista.
            var dx = beam.EndX - beam.StartX;
            var dy = beam.EndY - beam.StartY;
            var perpH = onXAxis ? dx / length : -dy / length;
            var halfSpan = Math.Abs(perpH) * beam.Profile.FlangeWidthMm / 2.0;

            var left = mapX(Math.Min(h1, h2) - halfSpan);
            var right = mapX(Math.Max(h1, h2) + halfSpan);
            var top = mapZ(beam.TopElevationMm);
            var bottom = mapZ(beam.BottomElevationMm);

            if (right - left < 2.0)
            {
                var mid = (left + right) / 2.0;
                left = mid - 1.0;
                right = mid + 1.0;
            }

            dc.DrawRectangle(BeamFillBrush, BeamOutlinePen, new Rect(left, top, right - left, bottom - top));

            // Em vãos longos, desloca a marca para 30% do vão para não ficar sob colunas centrais.
            var tagX = right - left > 140.0 ? left + (right - left) * 0.30 : (left + right) / 2.0;
            DrawTag(dc, new Point(tagX, top - 11.0), beam.Mark, BeamStrokeBrush, pixelsPerDip);
        }

        // Colunas: retângulo (largura projetada da seção × altura).
        foreach (var column in model.Columns)
        {
            if (!IsColumnVisible(column))
            {
                continue;
            }

            var h = onXAxis ? column.Y : column.X;
            var halfWidth = (onXAxis ? column.Profile.FlangeWidthMm : column.Profile.DepthMm) / 2.0;
            var left = mapX(h - halfWidth);
            var right = mapX(h + halfWidth);
            var top = mapZ(column.TopElevationMm);
            var bottom = mapZ(column.BaseElevationMm);

            if (right - left < 3.0)
            {
                var mid = (left + right) / 2.0;
                left = mid - 1.5;
                right = mid + 1.5;
            }

            dc.DrawRectangle(ColumnFillBrush, ColumnOutlinePen, new Rect(left, top, right - left, bottom - top));
            DrawTag(dc, new Point((left + right) / 2.0, top - 11.0), column.Mark, ColumnStrokeBrush, pixelsPerDip);
        }
    }

    private static void DrawBubble(DrawingContext dc, Point center, string label, Pen strokePen, double pixelsPerDip)
    {
        dc.DrawEllipse(BubbleFillBrush, strokePen, center, BubbleRadius, BubbleRadius);

        var fontSize = 12.0;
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

    private static void DrawTag(DrawingContext dc, Point anchor, string text, Brush brush, double pixelsPerDip)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            LabelTypeface,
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

    private static void DrawEmptyState(DrawingContext dc, double width, double height, double pixelsPerDip)
    {
        var centerX = width / 2.0;
        var centerY = height / 2.0;

        const double iconSize = 76.0;
        var iconRect = new Rect(centerX - iconSize / 2.0, centerY - 92.0, iconSize, iconSize);
        dc.DrawRoundedRectangle(EmptyIconFillBrush, EmptyIconPen, iconRect, 14.0, 14.0);

        // Ícone estilizado de pórtico/elevação.
        var left = iconRect.Left + 18.0;
        var right = iconRect.Right - 18.0;
        var top = iconRect.Top + 18.0;
        var bottom = iconRect.Bottom - 16.0;
        dc.DrawLine(EmptyIconGridPen, new Point(left, top), new Point(left, bottom));
        dc.DrawLine(EmptyIconGridPen, new Point(right, top), new Point(right, bottom));
        dc.DrawLine(EmptyIconGridPen, new Point(left, top), new Point(right, top));
        dc.DrawLine(EmptyIconGridPen, new Point(left, bottom), new Point(right, bottom));
        dc.DrawLine(EmptyIconGridPen, new Point(centerX, top), new Point(centerX, bottom));

        var title = new FormattedText(
            "Nenhuma vista de elevação",
            CultureInfo.GetCultureInfo("pt-BR"),
            FlowDirection.LeftToRight,
            TitleTypeface,
            19.0,
            EmptyTitleBrush,
            pixelsPerDip);

        var titleY = iconRect.Bottom + 22.0;
        dc.DrawText(title, new Point(centerX - title.Width / 2.0, titleY));

        var subtitle = new FormattedText(
            "Gere a grade e use “Criar vistas pela grade” para gerar as elevações.",
            CultureInfo.GetCultureInfo("pt-BR"),
            FlowDirection.LeftToRight,
            BodyTypeface,
            13.0,
            EmptySubtitleBrush,
            pixelsPerDip)
        {
            MaxTextWidth = Math.Min(440.0, Math.Max(220.0, width - 80.0)),
            TextAlignment = TextAlignment.Center,
        };

        dc.DrawText(subtitle, new Point(centerX - subtitle.MaxTextWidth / 2.0, titleY + title.Height + 4.0));
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var grid = GridSystem;
        if (grid is null || ViewKind == GridViewKind.Plan)
        {
            base.OnMouseWheel(e);
            return;
        }

        var position = e.GetPosition(this);
        var width = ActualWidth;
        var height = ActualHeight;
        var extents = GetExtents(grid);
        var centerH = (extents.MinH + extents.MaxH) / 2.0;
        var centerZ = (extents.MinZ + extents.TopZ) / 2.0;

        var oldScale = _scale;
        var factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
        var newScale = Math.Clamp(oldScale * factor, MinScale, MaxScale);
        if (Math.Abs(newScale - oldScale) < 1e-12)
        {
            return;
        }

        var worldH = centerH + (position.X - width / 2.0 - _panX) / oldScale;
        var worldZ = centerZ - (position.Y - height / 2.0 - _panY) / oldScale;

        _panX = position.X - width / 2.0 - (worldH - centerH) * newScale;
        _panY = position.Y - height / 2.0 + (worldZ - centerZ) * newScale;
        _scale = newScale;
        _viewAdjustedByUser = true;

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (GridSystem is null || ViewKind == GridViewKind.Plan)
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
