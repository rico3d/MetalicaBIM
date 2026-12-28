using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using MetalicaBIM.App.Rendering;
using MetalicaBIM.Core.Grid;
using MetalicaBIM.Core.Modeling;

namespace MetalicaBIM.App.Controls;

/// <summary>
/// Viewport 3D da grade (e, futuramente, das peças da modelagem).
/// Usa câmera ortográfica com órbita, pan e zoom; os rótulos dos eixos são
/// desenhados em overlay alinhado à projeção da câmera.
/// </summary>
public sealed class Grid3DView : Grid
{
    private const double DefaultAzimuthDeg = -58.0;
    private const double DefaultElevationDeg = 32.0;
    private const double BubbleRadius = 15.0;
    private const double LineExtensionMm = 500.0;
    private const double XBubbleOffsetMm = 500.0;
    private const double YBubbleOffsetMm = 1500.0;
    private const double LineThicknessMm = 60.0;
    private const double FitBoundsPaddingMm = 2200.0;
    private const double MinViewWidth = 600.0;
    private const double MaxViewWidth = 5_000_000.0;

    private static readonly Brush CanvasBackgroundBrush = CreateBrush(0x0D, 0x12, 0x18);
    private static readonly Brush DotBrush = CreateBrush(0x22, 0x2D, 0x3B);
    private static readonly Brush XAxisBrush = CreateBrush(0x5F, 0xB0, 0xFF);
    private static readonly Brush YAxisBrush = CreateBrush(0xFF, 0xB4, 0x54);
    private static readonly Brush ZAxisBrush = CreateBrush(0x7F, 0xD8, 0x8F);
    private static readonly Brush BubbleFillBrush = CreateBrush(0x10, 0x17, 0x20);
    private static readonly Brush LabelTextBrush = CreateBrush(0xEA, 0xF1, 0xF8);
    private static readonly Brush EmptyTitleBrush = CreateBrush(0xD3, 0xDD, 0xE8);
    private static readonly Brush EmptySubtitleBrush = CreateBrush(0x7C, 0x8D, 0xA1);
    private static readonly Brush EmptyIconFillBrush = CreateBrush(0x12, 0x1A, 0x24);
    private static readonly Brush EmptyIconStrokeBrush = CreateBrush(0x27, 0x36, 0x48);
    private static readonly Brush EmptyIconGridBrush = CreateBrush(0x3B, 0x52, 0x6D);
    private static readonly Brush TriadBackgroundBrush = CreateBrush(0x10, 0x17, 0x20, 0xD8);
    private static readonly Brush TriadBorderBrush = CreateBrush(0x2A, 0x37, 0x48);

    private static readonly Pen XBubblePen = CreatePen(XAxisBrush, 1.5);
    private static readonly Pen YBubblePen = CreatePen(YAxisBrush, 1.5);
    private static readonly Pen XTriadPen = CreatePen(XAxisBrush, 2.0);
    private static readonly Pen YTriadPen = CreatePen(YAxisBrush, 2.0);
    private static readonly Pen ZTriadPen = CreatePen(ZAxisBrush, 2.0);
    private static readonly Pen TriadBorderPen = CreatePen(TriadBorderBrush, 1.0);
    private static readonly Pen EmptyIconPen = CreatePen(EmptyIconStrokeBrush, 1.2);
    private static readonly Pen EmptyIconGridPen = CreatePen(EmptyIconGridBrush, 1.4);

    private static readonly Material ColumnMaterial = CreateSteelMaterial(Color.FromRgb(0x7F, 0xA8, 0xD4));
    private static readonly Material BeamMaterial = CreateSteelMaterial(Color.FromRgb(0xE0, 0xB5, 0x6A));

    private static readonly Brush DotPattern = CreateDotPattern();

    private static readonly Typeface LabelTypeface = new(
        new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static readonly Typeface BodyTypeface = new(
        new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private static readonly Typeface TitleTypeface = new(
        new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private readonly Viewport3D _viewport = new();
    private readonly OrthographicCamera _camera = new();
    private readonly ModelVisual3D _sceneVisual = new();
    private readonly Overlay _overlay;
    private readonly List<AxisLabel3D> _labels = new();

    private double _azimuthDeg = DefaultAzimuthDeg;
    private double _elevationDeg = DefaultElevationDeg;
    private Point3D _target;
    private double _viewWidth = 25_000.0;
    private bool _needsFit = true;
    private bool _viewAdjustedByUser;
    private bool _isOrbiting;
    private bool _isPanning;
    private Point _lastMouse;

    public static readonly DependencyProperty GridSystemProperty = DependencyProperty.Register(
        nameof(GridSystem),
        typeof(GridSystem),
        typeof(Grid3DView),
        new PropertyMetadata(null, OnGridSystemChanged));

    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(
        nameof(Model),
        typeof(StructuralModel),
        typeof(Grid3DView),
        new PropertyMetadata(null, OnModelChanged));

    public Grid3DView()
    {
        ClipToBounds = true;
        Background = CanvasBackgroundBrush;

        var backdrop = new Rectangle
        {
            Fill = DotPattern,
            IsHitTestVisible = false,
        };

        _viewport.Camera = _camera;
        _viewport.IsHitTestVisible = true;
        _viewport.Children.Add(_sceneVisual);

        _overlay = new Overlay(this)
        {
            IsHitTestVisible = false,
        };

        Children.Add(backdrop);
        Children.Add(_viewport);
        Children.Add(_overlay);

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && GridSystem is not null)
            {
                EnsureView();
                _overlay.InvalidateVisual();
            }
        };

        UpdateCamera();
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

    /// <summary>Reenquadra o conteúdo mantendo a orientação atual da câmera.</summary>
    public void FitToView()
    {
        _needsFit = true;
        _viewAdjustedByUser = false;
        EnsureView();
    }

    /// <summary>Volta à vista isométrica padrão e reenquadra.</summary>
    public void ResetView()
    {
        ResetAngles();
        FitToView();
    }

    /// <summary>Chamado ao exibir a vista 3D para garantir câmera e enquadramento válidos.</summary>
    public void OnActivated()
    {
        if (GridSystem is not null)
        {
            if (!_viewAdjustedByUser)
            {
                _needsFit = true;
            }

            EnsureView();
        }

        _overlay.InvalidateVisual();
    }

    private static void OnGridSystemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (Grid3DView)d;
        view.RebuildScene();
        view.ResetAngles();
        view._needsFit = true;
        view._viewAdjustedByUser = false;
        view._overlay.InvalidateVisual();
        view.EnsureView();
    }

    private static void OnModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (Grid3DView)d;
        if (e.OldValue is StructuralModel oldModel)
        {
            oldModel.Changed -= view.HandleModelChanged;
        }

        if (e.NewValue is StructuralModel newModel)
        {
            newModel.Changed += view.HandleModelChanged;
        }

        view.RefreshModelScene();
    }

    private void HandleModelChanged(object? sender, EventArgs e)
    {
        RefreshModelScene();
    }

    private void RefreshModelScene()
    {
        RebuildScene();

        if (GridSystem is not null)
        {
            if (!_viewAdjustedByUser)
            {
                _needsFit = true;
                EnsureView();
            }
            else
            {
                UpdateCamera();
            }
        }

        _overlay.InvalidateVisual();
    }

    private void ResetAngles()
    {
        _azimuthDeg = DefaultAzimuthDeg;
        _elevationDeg = DefaultElevationDeg;
    }

    private void RebuildScene()
    {
        _labels.Clear();
        var grid = GridSystem;
        if (grid is null || grid.XAxes.Count == 0 || grid.YAxes.Count == 0)
        {
            _sceneVisual.Content = null;
            return;
        }

        var (minX, maxX, minY, maxY) = GetExtents(grid);
        const double half = LineThicknessMm / 2.0;

        var xColor = Color.FromRgb(0x5F, 0xB0, 0xFF);
        var yColor = Color.FromRgb(0xFF, 0xB4, 0x54);

        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Color.FromRgb(0x9A, 0x9A, 0x9A)));
        group.Children.Add(new DirectionalLight(
            Color.FromRgb(0x90, 0x90, 0x90),
            new Vector3D(-0.35, -0.55, -0.76)));
        group.Children.Add(new DirectionalLight(
            Color.FromRgb(0x45, 0x45, 0x45),
            new Vector3D(0.50, 0.45, 0.74)));

        // Eixos X: linhas paralelas a Y, com bolha na extremidade de Y mínimo.
        foreach (var axis in grid.XAxes)
        {
            var x = axis.PositionMm;
            group.Children.Add(MeshFactory.CreateEmissive(
                new Point3D(x - half, minY - LineExtensionMm, -half),
                new Point3D(x + half, maxY + LineExtensionMm, half),
                xColor));

            _labels.Add(new AxisLabel3D(
                axis.Label,
                new Point3D(x, minY - LineExtensionMm - XBubbleOffsetMm, 0.0),
                XAxisBrush,
                XBubblePen));
        }

        // Eixos Y: linhas paralelas a X, com bolha na extremidade de X máximo.
        foreach (var axis in grid.YAxes)
        {
            var y = axis.PositionMm;
            group.Children.Add(MeshFactory.CreateEmissive(
                new Point3D(minX - LineExtensionMm, y - half, -half),
                new Point3D(maxX + LineExtensionMm, y + half, half),
                yColor));

            _labels.Add(new AxisLabel3D(
                axis.Label,
                new Point3D(maxX + LineExtensionMm + YBubbleOffsetMm, y, 0.0),
                YAxisBrush,
                YBubblePen));
        }

        var model = Model;
        if (model is not null)
        {
            foreach (var column in model.Columns)
            {
                group.Children.Add(CreateColumnModel(column));
            }

            foreach (var beam in model.Beams)
            {
                group.Children.Add(CreateBeamModel(beam));
            }
        }

        _sceneVisual.Content = group;
    }

    private static GeometryModel3D CreateColumnModel(Column column)
    {
        // O perfil local (eixo X) é rotacionado 90° em torno de Y para ficar vertical em Z.
        var mesh = MeshFactory.CreateIBeam(column.HeightMm, column.Profile);
        var transform = new Transform3DGroup();
        transform.Children.Add(new RotateTransform3D(
            new AxisAngleRotation3D(new Vector3D(0, 1, 0), 90.0)));
        transform.Children.Add(new TranslateTransform3D(
            column.X + column.Profile.DepthMm / 2.0,
            column.Y,
            column.TopElevationMm));
        transform.Freeze();

        var model = new GeometryModel3D(mesh, ColumnMaterial)
        {
            BackMaterial = ColumnMaterial,
            Transform = transform,
        };
        model.Freeze();
        return model;
    }

    private static GeometryModel3D CreateBeamModel(Beam beam)
    {
        var mesh = MeshFactory.CreateIBeam(beam.LengthMm, beam.Profile);
        var transform = new Transform3DGroup();
        if (Math.Abs(beam.AngleDegrees) > 1e-9)
        {
            transform.Children.Add(new RotateTransform3D(
                new AxisAngleRotation3D(new Vector3D(0, 0, 1), beam.AngleDegrees)));
        }

        transform.Children.Add(new TranslateTransform3D(
            beam.StartX,
            beam.StartY,
            beam.TopElevationMm));
        transform.Freeze();

        var model = new GeometryModel3D(mesh, BeamMaterial)
        {
            BackMaterial = BeamMaterial,
            Transform = transform,
        };
        model.Freeze();
        return model;
    }

    private static Material CreateSteelMaterial(Color color)
    {
        var group = new MaterialGroup();
        var diffuse = new DiffuseMaterial(new SolidColorBrush(color));
        diffuse.Freeze();
        group.Children.Add(diffuse);

        var specular = new SpecularMaterial(new SolidColorBrush(Color.FromRgb(0xE8, 0xEE, 0xF5)), 22.0);
        specular.Freeze();
        group.Children.Add(specular);

        group.Freeze();
        return group;
    }

    private void EnsureView()
    {
        var grid = GridSystem;
        if (grid is null || grid.XAxes.Count == 0 || grid.YAxes.Count == 0)
        {
            UpdateCamera();
            return;
        }

        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        if (_needsFit)
        {
            Fit(grid, ActualWidth, ActualHeight);
        }
        else
        {
            UpdateCamera();
        }
    }

    private void Fit(GridSystem grid, double width, double height)
    {
        var bounds = GetSceneBounds(grid);
        _target = new Point3D(
            (bounds.MinX + bounds.MaxX) / 2.0,
            (bounds.MinY + bounds.MaxY) / 2.0,
            (bounds.MinZ + bounds.MaxZ) / 2.0);
        GetBasis(out var right, out var up, out _);

        double maxRight = 0;
        double maxUp = 0;
        ReadOnlySpan<(double X, double Y, double Z)> corners =
        [
            (bounds.MinX, bounds.MinY, bounds.MinZ),
            (bounds.MaxX, bounds.MinY, bounds.MinZ),
            (bounds.MaxX, bounds.MaxY, bounds.MinZ),
            (bounds.MinX, bounds.MaxY, bounds.MinZ),
            (bounds.MinX, bounds.MinY, bounds.MaxZ),
            (bounds.MaxX, bounds.MinY, bounds.MaxZ),
            (bounds.MaxX, bounds.MaxY, bounds.MaxZ),
            (bounds.MinX, bounds.MaxY, bounds.MaxZ),
        ];

        foreach (var (cx, cy, cz) in corners)
        {
            var v = new Vector3D(cx - _target.X, cy - _target.Y, cz - _target.Z);
            maxRight = Math.Max(maxRight, Math.Abs(Vector3D.DotProduct(v, right)));
            maxUp = Math.Max(maxUp, Math.Abs(Vector3D.DotProduct(v, up)));
        }

        var aspect = width / height;
        var neededWidth = Math.Max(2.0 * maxRight, 2.0 * maxUp / aspect) * 1.18;
        _viewWidth = Math.Clamp(neededWidth, MinViewWidth, MaxViewWidth);
        _needsFit = false;
        UpdateCamera();
    }

    private SceneBounds GetSceneBounds(GridSystem grid)
    {
        var (minX, maxX, minY, maxY) = GetExtents(grid);
        const double pad = FitBoundsPaddingMm;

        var minBx = minX - pad;
        var maxBx = maxX + pad;
        var minBy = minY - pad;
        var maxBy = maxY + pad;
        double minBz = 0.0;
        double maxBz = 0.0;

        var model = Model;
        if (model is not null)
        {
            foreach (var column in model.Columns)
            {
                var radius = Math.Max(column.Profile.DepthMm, column.Profile.FlangeWidthMm) / 2.0;
                minBx = Math.Min(minBx, column.X - radius);
                maxBx = Math.Max(maxBx, column.X + radius);
                minBy = Math.Min(minBy, column.Y - radius);
                maxBy = Math.Max(maxBy, column.Y + radius);
                minBz = Math.Min(minBz, column.BaseElevationMm);
                maxBz = Math.Max(maxBz, column.TopElevationMm);
            }

            foreach (var beam in model.Beams)
            {
                var radius = Math.Max(beam.Profile.FlangeWidthMm, beam.Profile.DepthMm) / 2.0;
                minBx = Math.Min(minBx, Math.Min(beam.StartX, beam.EndX) - radius);
                maxBx = Math.Max(maxBx, Math.Max(beam.StartX, beam.EndX) + radius);
                minBy = Math.Min(minBy, Math.Min(beam.StartY, beam.EndY) - radius);
                maxBy = Math.Max(maxBy, Math.Max(beam.StartY, beam.EndY) + radius);
                minBz = Math.Min(minBz, beam.BottomElevationMm);
                maxBz = Math.Max(maxBz, beam.TopElevationMm);
            }
        }

        return new SceneBounds(minBx, maxBx, minBy, maxBy, minBz, maxBz);
    }

    private readonly record struct SceneBounds(
        double MinX, double MaxX, double MinY, double MaxY, double MinZ, double MaxZ);

    private void UpdateCamera()
    {
        var toCamera = GetDirectionToCamera();
        var distance = Math.Max(_viewWidth * 2.5, 5000.0);

        _camera.Position = _target + toCamera * distance;
        _camera.LookDirection = -toCamera;
        _camera.UpDirection = new Vector3D(0, 0, 1);
        _camera.Width = _viewWidth;
        _camera.NearPlaneDistance = 1.0;
        _camera.FarPlaneDistance = distance + _viewWidth * 3.0 + 10_000.0;

        _overlay?.InvalidateVisual();
    }

    private Vector3D GetDirectionToCamera()
    {
        var az = _azimuthDeg * Math.PI / 180.0;
        var el = _elevationDeg * Math.PI / 180.0;
        return new Vector3D(
            Math.Cos(el) * Math.Cos(az),
            Math.Cos(el) * Math.Sin(az),
            Math.Sin(el));
    }

    private void GetBasis(out Vector3D right, out Vector3D up, out Vector3D lookDirection)
    {
        var toCamera = GetDirectionToCamera();
        lookDirection = -toCamera;
        right = Vector3D.CrossProduct(lookDirection, new Vector3D(0, 0, 1));
        right.Normalize();
        up = Vector3D.CrossProduct(right, lookDirection);
        up.Normalize();
    }

    private Point Project(Point3D world)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return new Point(double.NaN, double.NaN);
        }

        GetBasis(out var right, out var up, out _);
        var scale = width / _viewWidth;
        var relative = world - _target;
        return new Point(
            width / 2.0 + Vector3D.DotProduct(relative, right) * scale,
            height / 2.0 - Vector3D.DotProduct(relative, up) * scale);
    }

    private static (double MinX, double MaxX, double MinY, double MaxY) GetExtents(GridSystem grid)
    {
        return (grid.XAxes[0].PositionMm, grid.XAxes[^1].PositionMm,
                grid.YAxes[0].PositionMm, grid.YAxes[^1].PositionMm);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (GridSystem is null)
        {
            return;
        }

        if (!_viewAdjustedByUser)
        {
            _needsFit = true;
            EnsureView();
        }
        else
        {
            UpdateCamera();
        }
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
            ResetView();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            BeginPan(e.GetPosition(this));
        }
        else
        {
            BeginOrbit(e.GetPosition(this));
        }

        e.Handled = true;
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        if (GridSystem is null)
        {
            base.OnMouseRightButtonDown(e);
            return;
        }

        BeginPan(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_isOrbiting && !_isPanning)
        {
            base.OnMouseMove(e);
            return;
        }

        var position = e.GetPosition(this);
        var delta = position - _lastMouse;
        _lastMouse = position;

        if (_isOrbiting)
        {
            _azimuthDeg -= delta.X * 0.35;
            _elevationDeg = Math.Clamp(_elevationDeg - delta.Y * 0.30, -85.0, 85.0);
        }
        else if (_isPanning)
        {
            var unitsPerPixel = _viewWidth / Math.Max(1.0, ActualWidth);
            GetBasis(out var right, out var up, out _);
            _target -= right * (delta.X * unitsPerPixel);
            _target += up * (delta.Y * unitsPerPixel);
        }

        _viewAdjustedByUser = true;
        UpdateCamera();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_isOrbiting || _isPanning)
        {
            EndInteraction();
            e.Handled = true;
        }

        base.OnMouseLeftButtonUp(e);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        if (_isOrbiting || _isPanning)
        {
            EndInteraction();
            e.Handled = true;
        }

        base.OnMouseRightButtonUp(e);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _isOrbiting = false;
        _isPanning = false;
        Cursor = Cursors.Arrow;
        base.OnLostMouseCapture(e);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (GridSystem is null)
        {
            base.OnMouseWheel(e);
            return;
        }

        var width = ActualWidth;
        if (width <= 0)
        {
            return;
        }

        var position = e.GetPosition(this);
        var factor = e.Delta > 0 ? 1.0 / 1.15 : 1.15;
        var oldWidth = _viewWidth;
        var newWidth = Math.Clamp(oldWidth * factor, MinViewWidth, MaxViewWidth);
        if (Math.Abs(newWidth - oldWidth) < 1e-9)
        {
            return;
        }

        // Mantém sob o cursor o mesmo ponto do plano de visão antes e depois do zoom.
        GetBasis(out var right, out var up, out _);
        var u = position.X - width / 2.0;
        var v = position.Y - ActualHeight / 2.0;
        var deltaWidth = oldWidth - newWidth;
        _target += right * (u * deltaWidth / width);
        _target += up * (-v * deltaWidth / width);
        _viewWidth = newWidth;

        _viewAdjustedByUser = true;
        UpdateCamera();
        e.Handled = true;
    }

    private void BeginOrbit(Point position)
    {
        _isOrbiting = true;
        _isPanning = false;
        _lastMouse = position;
        CaptureMouse();
        Cursor = Cursors.SizeAll;
    }

    private void BeginPan(Point position)
    {
        _isPanning = true;
        _isOrbiting = false;
        _lastMouse = position;
        CaptureMouse();
        Cursor = Cursors.SizeAll;
    }

    private void EndInteraction()
    {
        _isOrbiting = false;
        _isPanning = false;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        Cursor = Cursors.Arrow;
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

    private sealed record AxisLabel3D(string Label, Point3D World, Brush Brush, Pen Pen);

    private sealed class Overlay : FrameworkElement
    {
        private readonly Grid3DView _owner;

        public Overlay(Grid3DView owner)
        {
            _owner = owner;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var width = ActualWidth;
            var height = ActualHeight;
            if (width <= 0 || height <= 0)
            {
                return;
            }

            var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if (_owner.GridSystem is null || _owner._labels.Count == 0)
            {
                DrawEmptyState(dc, width, height, pixelsPerDip);
                return;
            }

            foreach (var label in _owner._labels)
            {
                var center = _owner.Project(label.World);
                if (double.IsNaN(center.X) || double.IsNaN(center.Y))
                {
                    continue;
                }

                DrawBubble(dc, center, label.Label, label.Pen, pixelsPerDip);
            }

            DrawTriad(dc, height, pixelsPerDip);
        }

        private void DrawTriad(DrawingContext dc, double height, double pixelsPerDip)
        {
            const double centerX = 50.0;
            var centerY = height - 50.0;
            var center = new Point(centerX, centerY);

            dc.DrawEllipse(TriadBackgroundBrush, TriadBorderPen, center, 34.0, 34.0);

            _owner.GetBasis(out var right, out var up, out _);
            DrawTriadAxis(dc, center, new Vector3D(1, 0, 0), right, up, XTriadPen, XAxisBrush, "X", pixelsPerDip);
            DrawTriadAxis(dc, center, new Vector3D(0, 1, 0), right, up, YTriadPen, YAxisBrush, "Y", pixelsPerDip);
            DrawTriadAxis(dc, center, new Vector3D(0, 0, 1), right, up, ZTriadPen, ZAxisBrush, "Z", pixelsPerDip);
        }

        private static void DrawTriadAxis(
            DrawingContext dc,
            Point center,
            Vector3D axis,
            Vector3D right,
            Vector3D up,
            Pen pen,
            Brush brush,
            string name,
            double pixelsPerDip)
        {
            var sx = Vector3D.DotProduct(axis, right);
            var sy = -Vector3D.DotProduct(axis, up);
            var length = Math.Sqrt(sx * sx + sy * sy);
            if (length < 1e-6)
            {
                return;
            }

            sx /= length;
            sy /= length;

            const double segment = 22.0;
            var tip = new Point(center.X + sx * segment, center.Y + sy * segment);
            dc.DrawLine(pen, center, tip);
            dc.DrawEllipse(brush, null, tip, 2.4, 2.4);

            var text = new FormattedText(
                name,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                LabelTypeface,
                10.5,
                brush,
                pixelsPerDip);

            dc.DrawText(text, new Point(
                center.X + sx * (segment + 11.0) - text.Width / 2.0,
                center.Y + sy * (segment + 11.0) - text.Height / 2.0));
        }

        private static void DrawBubble(
            DrawingContext dc,
            Point center,
            string label,
            Pen strokePen,
            double pixelsPerDip)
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

        private static void DrawEmptyState(DrawingContext dc, double width, double height, double pixelsPerDip)
        {
            var centerX = width / 2.0;
            var centerY = height / 2.0;

            const double iconSize = 76.0;
            var iconRect = new Rect(centerX - iconSize / 2.0, centerY - 92.0, iconSize, iconSize);
            dc.DrawRoundedRectangle(EmptyIconFillBrush, EmptyIconPen, iconRect, 14.0, 14.0);

            // Ícone estilizado de cubo isométrico.
            var top = new Point(centerX, iconRect.Top + 16.0);
            var left = new Point(iconRect.Left + 16.0, iconRect.Top + 28.0);
            var right = new Point(iconRect.Right - 16.0, iconRect.Top + 28.0);
            var bottom = new Point(centerX, iconRect.Bottom - 16.0);
            var mid = new Point(centerX, iconRect.Top + 40.0);
            var leftBottom = new Point(left.X, iconRect.Bottom - 28.0);

            dc.DrawLine(EmptyIconGridPen, top, left);
            dc.DrawLine(EmptyIconGridPen, top, right);
            dc.DrawLine(EmptyIconGridPen, left, mid);
            dc.DrawLine(EmptyIconGridPen, right, mid);
            dc.DrawLine(EmptyIconGridPen, mid, bottom);
            dc.DrawLine(EmptyIconGridPen, left, leftBottom);
            dc.DrawLine(EmptyIconGridPen, leftBottom, bottom);
            dc.DrawLine(EmptyIconGridPen, right, new Point(right.X, iconRect.Bottom - 28.0));
            dc.DrawLine(EmptyIconGridPen, new Point(right.X, iconRect.Bottom - 28.0), bottom);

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
                "Gere a grade no painel ao lado para visualizá-la em 3D.",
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
    }
}
