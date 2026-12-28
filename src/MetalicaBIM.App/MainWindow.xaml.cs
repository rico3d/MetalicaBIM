using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MetalicaBIM.Core.Grid;
using MetalicaBIM.Core.Modeling;
using MetalicaBIM.Core.Profiles;
using MetalicaBIM.Core.Views;

namespace MetalicaBIM.App;

public partial class MainWindow : Window
{
    private static readonly Brush SuccessBrush = CreateBrush(0x3F, 0xB9, 0x50);
    private static readonly Brush ErrorBrush = CreateBrush(0xFF, 0x7B, 0x72);
    private static readonly Brush IdleBrush = CreateBrush(0x8F, 0xA0, 0xB3);

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly object ThreeDViewTag = new();

    private readonly StructuralModel _model = new();
    private readonly List<GridBasedView> _gridViews = new();
    private GridSystem? _grid;
    private object _activeView = null!;
    private bool _updatingViewTabs;

    public MainWindow()
    {
        InitializeComponent();

        _gridViews.Add(GridViewFactory.CreatePlanView());
        _activeView = _gridViews[0];

        Viewport.Model = _model;
        View3D.Model = _model;
        ElevationView.Model = _model;
        _model.Changed += (_, _) => UpdateModelPanel();

        var defaults = GridDefinition.Default;
        XStartTextBox.Text = defaults.XStartLabel;
        XCountTextBox.Text = defaults.XCount.ToString(CultureInfo.InvariantCulture);
        XSpacingTextBox.Text = defaults.XSpacingMm.ToString("0.###", CultureInfo.InvariantCulture);
        YStartTextBox.Text = defaults.YStartLabel;
        YCountTextBox.Text = defaults.YCount.ToString(CultureInfo.InvariantCulture);
        YSpacingTextBox.Text = defaults.YSpacingMm.ToString("0.###", CultureInfo.InvariantCulture);
        LevelBaseTextBox.Text = defaults.LevelBaseMm.ToString("0.###", CultureInfo.InvariantCulture);
        LevelSpacingTextBox.Text = defaults.LevelSpacingMm.ToString("0.###", CultureInfo.InvariantCulture);
        LevelCountTextBox.Text = defaults.LevelCount.ToString(CultureInfo.InvariantCulture);
        ViewsDepthTextBox.Text = GridViewFactory.DefaultElevationDepthMm.ToString("0.###", CultureInfo.InvariantCulture);

        ColumnProfileCombo.ItemsSource = GerdauProfileCatalog.All;
        BeamProfileCombo.ItemsSource = GerdauProfileCatalog.All;
        ColumnProfileCombo.SelectedItem = GerdauProfileCatalog.DefaultColumn;
        BeamProfileCombo.SelectedItem = GerdauProfileCatalog.DefaultBeam;
        UpdateProfileDetails();

        RefreshPlacementOptions();
        UpdateModelPanel();
        UpdateViewsPanel();
        RebuildViewTabs();
    }

    // ---------------------------------------------------------------------
    // Grade
    // ---------------------------------------------------------------------

    private void GenerateButton_Click(object sender, RoutedEventArgs e)
    {
        HideError();

        if (!int.TryParse(XCountTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var xCount))
        {
            ShowError("Informe uma quantidade válida de eixos X.", XCountTextBox);
            return;
        }

        if (!TryParseNumber(XSpacingTextBox.Text, out var xSpacing))
        {
            ShowError("Informe um espaçamento válido para os eixos X, em milímetros.", XSpacingTextBox);
            return;
        }

        if (!int.TryParse(YCountTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var yCount))
        {
            ShowError("Informe uma quantidade válida de eixos Y.", YCountTextBox);
            return;
        }

        if (!TryParseNumber(YSpacingTextBox.Text, out var ySpacing))
        {
            ShowError("Informe um espaçamento válido para os eixos Y, em milímetros.", YSpacingTextBox);
            return;
        }

        if (!TryParseNumber(LevelBaseTextBox.Text, out var levelBase))
        {
            ShowError("Informe uma elevação base válida para os níveis, em milímetros.", LevelBaseTextBox);
            return;
        }

        if (!TryParseNumber(LevelSpacingTextBox.Text, out var levelSpacing))
        {
            ShowError("Informe um espaçamento válido entre níveis, em milímetros.", LevelSpacingTextBox);
            return;
        }

        if (!int.TryParse(LevelCountTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var levelCount))
        {
            ShowError("Informe uma quantidade válida de níveis.", LevelCountTextBox);
            return;
        }

        var definition = new GridDefinition
        {
            XCount = xCount,
            XSpacingMm = xSpacing,
            XStartLabel = XStartTextBox.Text,
            YCount = yCount,
            YSpacingMm = ySpacing,
            YStartLabel = YStartTextBox.Text,
            LevelCount = levelCount,
            LevelBaseMm = levelBase,
            LevelSpacingMm = levelSpacing,
        };

        try
        {
            var grid = GridGenerator.Generate(definition);
            _grid = grid;
            Viewport.GridSystem = grid;
            View3D.GridSystem = grid;
            ElevationView.GridSystem = grid;

            // Elevações de uma grade anterior deixam de valer.
            ResetViewsForGridChange();

            var levelWord = grid.Levels.Count == 1 ? "nível" : "níveis";
            SummaryTitle.Text = $"Grade {grid.XAxes.Count} × {grid.YAxes.Count} · {grid.Levels.Count} {levelWord}";
            SummaryDetails.Text =
                $"X: {grid.XAxes[0].Label}–{grid.XAxes[^1].Label} · Y: {grid.YAxes[0].Label}–{grid.YAxes[^1].Label} · " +
                $"{FormatMeters(grid.WidthMm)} × {FormatMeters(grid.HeightMm)} m";
            SummaryCard.Visibility = Visibility.Visible;

            RefreshPlacementOptions();
            UpdateViewsPanel();
            SetStatus(
                $"Grade gerada: {grid.XAxes.Count} eixos X, {grid.YAxes.Count} eixos Y e {grid.Levels.Count} {levelWord} — {FormatMeters(grid.WidthMm)} × {FormatMeters(grid.HeightMm)} m",
                StatusKind.Success);
        }
        catch (ArgumentException ex)
        {
            ShowError(ex.Message);
        }
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        _model.Clear();
        _grid = null;
        Viewport.GridSystem = null;
        View3D.GridSystem = null;
        ElevationView.GridSystem = null;

        ResetViewsForGridChange();

        SummaryCard.Visibility = Visibility.Collapsed;
        HideError();
        HideColumnError();
        HideBeamError();
        HideViewsValidation();
        RefreshPlacementOptions();
        UpdateViewsPanel();
        SetStatus("Grade, vistas geradas e modelo removidos — defina os eixos e gere novamente", StatusKind.Idle);
    }

    private void ResetViewsForGridChange()
    {
        _gridViews.RemoveAll(v => v.Kind != GridViewKind.Plan);
        if (_gridViews.Count == 0)
        {
            _gridViews.Add(GridViewFactory.CreatePlanView());
        }

        if (_activeView is GridBasedView active && active.Kind != GridViewKind.Plan)
        {
            _activeView = _gridViews[0];
        }

        RebuildViewTabs();
    }

    private void RefreshPlacementOptions()
    {
        var grid = _grid;
        var hasGrid = grid is not null;
        GenerateColumnButton.IsEnabled = hasGrid;
        GenerateBeamButton.IsEnabled = hasGrid;

        var accent = (Brush)FindResource("AccentBrush");
        var muted = (Brush)FindResource("TextMutedBrush");

        if (!hasGrid)
        {
            var empty = Array.Empty<string>();
            ColumnXCombo.ItemsSource = empty;
            ColumnYCombo.ItemsSource = empty;
            BeamStartXCombo.ItemsSource = empty;
            BeamStartYCombo.ItemsSource = empty;
            BeamEndXCombo.ItemsSource = empty;
            BeamEndYCombo.ItemsSource = empty;

            const string hint = "Gere a grade na aba Grade para habilitar a criação de peças.";
            ColumnHintText.Text = hint;
            BeamHintText.Text = hint;
            ColumnHintText.Foreground = accent;
            BeamHintText.Foreground = accent;
            return;
        }

        var xLabels = grid!.XAxes.Select(a => a.Label).ToArray();
        var yLabels = grid.YAxes.Select(a => a.Label).ToArray();

        ColumnXCombo.ItemsSource = xLabels;
        ColumnYCombo.ItemsSource = yLabels;
        ColumnXCombo.SelectedIndex = 0;
        ColumnYCombo.SelectedIndex = 0;

        BeamStartXCombo.ItemsSource = xLabels;
        BeamStartYCombo.ItemsSource = yLabels;
        BeamEndXCombo.ItemsSource = xLabels;
        BeamEndYCombo.ItemsSource = yLabels;
        BeamStartXCombo.SelectedIndex = 0;
        BeamStartYCombo.SelectedIndex = 0;

        if (xLabels.Length > 1)
        {
            BeamEndXCombo.SelectedIndex = xLabels.Length - 1;
            BeamEndYCombo.SelectedIndex = 0;
        }
        else if (yLabels.Length > 1)
        {
            BeamEndXCombo.SelectedIndex = 0;
            BeamEndYCombo.SelectedIndex = yLabels.Length - 1;
        }
        else
        {
            BeamEndXCombo.SelectedIndex = 0;
            BeamEndYCombo.SelectedIndex = 0;
        }

        var hintText =
            $"Eixos disponíveis: X {xLabels[0]}–{xLabels[^1]} ({xLabels.Length}) · Y {yLabels[0]}–{yLabels[^1]} ({yLabels.Length})";
        ColumnHintText.Text = hintText;
        BeamHintText.Text = hintText;
        ColumnHintText.Foreground = muted;
        BeamHintText.Foreground = muted;
    }

    // ---------------------------------------------------------------------
    // Coluna e viga
    // ---------------------------------------------------------------------

    private void ColumnProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateProfileDetails();
    }

    private void BeamProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateProfileDetails();
    }

    private void UpdateProfileDetails()
    {
        if (ColumnProfileDetails is null || BeamProfileDetails is null)
        {
            return;
        }

        ColumnProfileDetails.Text =
            (ColumnProfileCombo.SelectedItem as SteelProfile)?.DimensionsLabel ?? "Selecione um perfil Gerdau.";
        BeamProfileDetails.Text =
            (BeamProfileCombo.SelectedItem as SteelProfile)?.DimensionsLabel ?? "Selecione um perfil Gerdau.";
    }

    private void GenerateColumnButton_Click(object sender, RoutedEventArgs e)
    {
        HideColumnError();

        var grid = _grid;
        if (grid is null)
        {
            ShowColumnError("Gere a grade antes de criar colunas.");
            return;
        }

        if (ColumnProfileCombo.SelectedItem is not SteelProfile profile)
        {
            ShowColumnError("Selecione um perfil Gerdau para a coluna.");
            return;
        }

        var xLabel = ColumnXCombo.SelectedItem as string;
        var yLabel = ColumnYCombo.SelectedItem as string;
        var x = FindAxisPosition(grid.XAxes, xLabel);
        var y = FindAxisPosition(grid.YAxes, yLabel);
        if (x is null || y is null)
        {
            ShowColumnError("Selecione os eixos X e Y da coluna.");
            return;
        }

        if (!TryParseNumber(ColumnBaseZTextBox.Text, out var baseZ))
        {
            ShowColumnError("Informe uma elevação de base válida, em milímetros.");
            ColumnBaseZTextBox.Focus();
            return;
        }

        if (!TryParseNumber(ColumnTopZTextBox.Text, out var topZ))
        {
            ShowColumnError("Informe uma elevação de topo válida, em milímetros.");
            ColumnTopZTextBox.Focus();
            return;
        }

        try
        {
            var column = _model.AddColumn(profile, x.Value, y.Value, baseZ, topZ);
            SetStatus(
                $"Coluna {column.Mark} criada · {profile.Designation} · ({xLabel}, {yLabel}) · {FormatNumber(baseZ)} → {FormatNumber(topZ)} mm",
                StatusKind.Success);
            SelectViewTab(ThreeDViewTag);
        }
        catch (ArgumentException ex)
        {
            ShowColumnError(ex.Message);
        }
    }

    private void GenerateBeamButton_Click(object sender, RoutedEventArgs e)
    {
        HideBeamError();

        var grid = _grid;
        if (grid is null)
        {
            ShowBeamError("Gere a grade antes de criar vigas.");
            return;
        }

        if (BeamProfileCombo.SelectedItem is not SteelProfile profile)
        {
            ShowBeamError("Selecione um perfil Gerdau para a viga.");
            return;
        }

        var startXLabel = BeamStartXCombo.SelectedItem as string;
        var startYLabel = BeamStartYCombo.SelectedItem as string;
        var endXLabel = BeamEndXCombo.SelectedItem as string;
        var endYLabel = BeamEndYCombo.SelectedItem as string;

        var startX = FindAxisPosition(grid.XAxes, startXLabel);
        var startY = FindAxisPosition(grid.YAxes, startYLabel);
        var endX = FindAxisPosition(grid.XAxes, endXLabel);
        var endY = FindAxisPosition(grid.YAxes, endYLabel);
        if (startX is null || startY is null || endX is null || endY is null)
        {
            ShowBeamError("Selecione os cruzamentos de início e fim da viga.");
            return;
        }

        if (!TryParseNumber(BeamTopZTextBox.Text, out var topZ))
        {
            ShowBeamError("Informe uma elevação de topo válida, em milímetros.");
            BeamTopZTextBox.Focus();
            return;
        }

        try
        {
            var beam = _model.AddBeam(profile, startX.Value, startY.Value, endX.Value, endY.Value, topZ);
            SetStatus(
                $"Viga {beam.Mark} criada · {profile.Designation} · ({startXLabel}, {startYLabel}) → ({endXLabel}, {endYLabel}) · topo {FormatNumber(topZ)} mm",
                StatusKind.Success);
            SelectViewTab(ThreeDViewTag);
        }
        catch (ArgumentException ex)
        {
            ShowBeamError(ex.Message);
        }
    }

    private void ClearModelButton_Click(object sender, RoutedEventArgs e)
    {
        _model.Clear();
        HideColumnError();
        HideBeamError();
        SetStatus("Modelo limpo — a grade e as vistas foram mantidas", StatusKind.Idle);
    }

    private void UpdateModelPanel()
    {
        if (ModelItemsControl is null)
        {
            return;
        }

        var columns = _model.Columns;
        var beams = _model.Beams;

        if (_model.Count == 0)
        {
            ModelSummaryText.Text = "Nenhuma peça criada ainda.";
        }
        else
        {
            var columnWord = columns.Count == 1 ? "coluna" : "colunas";
            var beamWord = beams.Count == 1 ? "viga" : "vigas";
            ModelSummaryText.Text = $"{columns.Count} {columnWord} · {beams.Count} {beamWord}";
        }

        var items = new List<string>();

        foreach (var column in columns)
        {
            items.Add(
                $"{column.Mark} · Coluna · {column.Profile.Designation} — " +
                $"({FormatNumber(column.X)}, {FormatNumber(column.Y)}) mm · Z {FormatNumber(column.BaseElevationMm)} → {FormatNumber(column.TopElevationMm)} mm");
        }

        foreach (var beam in beams)
        {
            items.Add(
                $"{beam.Mark} · Viga · {beam.Profile.Designation} — " +
                $"({FormatNumber(beam.StartX)}, {FormatNumber(beam.StartY)}) → ({FormatNumber(beam.EndX)}, {FormatNumber(beam.EndY)}) mm · topo {FormatNumber(beam.TopElevationMm)} mm");
        }

        ModelItemsControl.ItemsSource = items;
        ModelEmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ModelListScroll.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ClearModelButton.IsEnabled = items.Count > 0;
        ClearButton.Content = items.Count > 0 ? "Limpar grade e modelo" : "Limpar grade";
    }

    private static double? FindAxisPosition(IReadOnlyList<GridAxis> axes, string? label)
    {
        if (label is null)
        {
            return null;
        }

        foreach (var axis in axes)
        {
            if (string.Equals(axis.Label, label, StringComparison.Ordinal))
            {
                return axis.PositionMm;
            }
        }

        return null;
    }

    // ---------------------------------------------------------------------
    // Vistas pela grade
    // ---------------------------------------------------------------------

    private void CreateViewsButton_Click(object sender, RoutedEventArgs e)
    {
        HideViewsValidation();

        var grid = _grid;
        if (grid is null)
        {
            ShowViewsError("Gere a grade antes de criar vistas.");
            return;
        }

        if (!TryParseNumber(ViewsDepthTextBox.Text, out var depth) || depth <= 0)
        {
            ShowViewsError("Informe uma profundidade válida, maior que zero, em milímetros.");
            ViewsDepthTextBox.Focus();
            return;
        }

        try
        {
            var views = GridViewFactory.CreateFromGrid(grid, depth);
            _gridViews.Clear();
            _gridViews.AddRange(views);

            var firstElevation = _gridViews.FirstOrDefault(v => v.Kind != GridViewKind.Plan);
            _activeView = firstElevation ?? _gridViews[0];

            RebuildViewTabs();
            UpdateViewsPanel();

            var xElevations = _gridViews.Count(v => v.Kind == GridViewKind.ElevationOnXAxis);
            var yElevations = _gridViews.Count(v => v.Kind == GridViewKind.ElevationOnYAxis);
            SetStatus(
                $"Vistas criadas: Planta + {xElevations} elevações de eixos X + {yElevations} elevações de eixos Y · profundidade ±{FormatNumber(depth)} mm",
                StatusKind.Success);
        }
        catch (ArgumentException ex)
        {
            ShowViewsError(ex.Message);
        }
    }

    private void RemoveViewsButton_Click(object sender, RoutedEventArgs e)
    {
        _gridViews.RemoveAll(v => v.Kind != GridViewKind.Plan);
        if (_activeView is GridBasedView active && active.Kind != GridViewKind.Plan)
        {
            _activeView = _gridViews[0];
        }

        HideViewsValidation();
        RebuildViewTabs();
        UpdateViewsPanel();
        SetStatus("Vistas de elevação removidas", StatusKind.Idle);
    }

    private void ApplyViewDepthButton_Click(object sender, RoutedEventArgs e)
    {
        if (_activeView is not GridBasedView view || view.Kind == GridViewKind.Plan)
        {
            ShowViewsError("Ative uma elevação para alterar a profundidade.");
            return;
        }

        if (!TryParseNumber(ActiveViewDepthTextBox.Text, out var depth) || depth <= 0)
        {
            ShowViewsError("Informe uma profundidade válida, maior que zero, em milímetros.");
            ActiveViewDepthTextBox.Focus();
            return;
        }

        HideViewsValidation();
        view.DepthMm = depth;

        foreach (var child in ViewTabsPanel.Children)
        {
            if (child is RadioButton tab && ReferenceEquals(tab.Tag, view))
            {
                tab.ToolTip = BuildViewTooltip(view);
                break;
            }
        }

        ActivateGridBasedView(view);
        SetStatus($"Profundidade da {view.Name} alterada para ±{FormatNumber(depth)} mm", StatusKind.Success);
    }

    private void ActiveViewDepthTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyViewDepthButton_Click(sender, e);
            e.Handled = true;
        }
    }

    private void UpdateViewsPanel()
    {
        if (ViewsHintText is null || ViewsSummaryText is null)
        {
            return;
        }

        var accent = (Brush)FindResource("AccentBrush");
        var muted = (Brush)FindResource("TextMutedBrush");
        var grid = _grid;
        var hasGrid = grid is not null;
        CreateViewsButton.IsEnabled = hasGrid;

        if (!hasGrid)
        {
            ViewsHintText.Text = "Gere a grade na aba Grade para habilitar a criação de vistas.";
            ViewsHintText.Foreground = accent;
            ViewsSummaryText.Text = "Nenhuma vista criada.";
            RemoveViewsButton.IsEnabled = false;
            UpdateActiveViewDepthControls();
            return;
        }

        var levelInfo = grid!.Levels.Count > 0
            ? $" · {grid.Levels.Count} níveis ({grid.Levels[0].Label}–{grid.Levels[^1].Label})"
            : string.Empty;
        ViewsHintText.Text =
            $"Grade: {grid.XAxes.Count} eixos X e {grid.YAxes.Count} eixos Y{levelInfo}. O comando cria {grid.XAxes.Count + grid.YAxes.Count + 1} vistas (planta + elevações).";
        ViewsHintText.Foreground = muted;

        var xElevations = _gridViews.Count(v => v.Kind == GridViewKind.ElevationOnXAxis);
        var yElevations = _gridViews.Count(v => v.Kind == GridViewKind.ElevationOnYAxis);
        if (xElevations + yElevations == 0)
        {
            ViewsSummaryText.Text = "Nenhuma vista de elevação criada ainda.";
            RemoveViewsButton.IsEnabled = false;
        }
        else
        {
            ViewsSummaryText.Text =
                $"Vistas atuais: Planta + {xElevations} elevações de eixos X + {yElevations} elevações de eixos Y.";
            RemoveViewsButton.IsEnabled = true;
        }

        UpdateActiveViewDepthControls();
    }

    private void UpdateActiveViewDepthControls()
    {
        if (ActiveViewDepthTextBox is null || ApplyViewDepthButton is null)
        {
            return;
        }

        if (_activeView is GridBasedView view && view.Kind != GridViewKind.Plan)
        {
            ActiveViewDepthTextBox.IsEnabled = true;
            ActiveViewDepthTextBox.Text = FormatNumber(view.DepthMm);
            ApplyViewDepthButton.IsEnabled = true;
        }
        else
        {
            ActiveViewDepthTextBox.IsEnabled = false;
            ActiveViewDepthTextBox.Text = string.Empty;
            ApplyViewDepthButton.IsEnabled = false;
        }
    }

    // ---------------------------------------------------------------------
    // Abas de vistas (barra acima do viewport)
    // ---------------------------------------------------------------------

    private void RebuildViewTabs()
    {
        if (ViewTabsPanel is null)
        {
            return;
        }

        _updatingViewTabs = true;
        ViewTabsPanel.Children.Clear();
        RadioButton? activeTab = null;

        foreach (var view in _gridViews)
        {
            var tooltip = view.Kind == GridViewKind.Plan ? "Vista em planta" : BuildViewTooltip(view);
            var tab = CreateViewTab(view.Name, view, tooltip);
            ViewTabsPanel.Children.Add(tab);
            if (ReferenceEquals(view, _activeView))
            {
                activeTab = tab;
            }
        }

        var tab3D = CreateViewTab("Visualizar 3D", ThreeDViewTag, "Vista 3D (Ctrl+2 ou F3)");
        ViewTabsPanel.Children.Add(tab3D);
        if (ReferenceEquals(_activeView, ThreeDViewTag))
        {
            activeTab = tab3D;
        }

        if (activeTab is null)
        {
            _activeView = _gridViews[0];
            activeTab = (RadioButton)ViewTabsPanel.Children[0];
        }

        _updatingViewTabs = false;
        activeTab.IsChecked = true;
        activeTab.BringIntoView();
    }

    private RadioButton CreateViewTab(string name, object tag, string tooltip)
    {
        var tab = new RadioButton
        {
            Content = name,
            GroupName = "ActiveViewTab",
            Style = (Style)FindResource("ViewTabStyle"),
            Tag = tag,
            ToolTip = tooltip,
            Margin = new Thickness(0, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        tab.Checked += ViewTab_Checked;
        return tab;
    }

    private static string BuildViewTooltip(GridBasedView view)
    {
        var direction = view.Kind == GridViewKind.ElevationOnXAxis ? "eixo X" : "eixo Y";
        return $"{view.Name} · plano do {direction} {view.AxisLabel} · profundidade ±{FormatNumber(view.DepthMm)} mm";
    }

    private void ViewTab_Checked(object sender, RoutedEventArgs e)
    {
        if (_updatingViewTabs || sender is not RadioButton tab)
        {
            return;
        }

        if (ReferenceEquals(tab.Tag, ThreeDViewTag))
        {
            ActivateThreeDView();
        }
        else if (tab.Tag is GridBasedView view)
        {
            ActivateGridBasedView(view);
        }

        tab.BringIntoView();
    }

    private void ActivateThreeDView()
    {
        _activeView = ThreeDViewTag;
        ShowViewControl(View3D);
        LegendBorder.Visibility = Visibility.Visible;
        ViewChipText.Text = "3D · ISOMÉTRICA";
        ViewHintText.Text = "Arraste: orbitar  ·  Botão direito: mover  ·  Roda: zoom  ·  Duplo clique: resetar vista";
        View3D.OnActivated();
        UpdateActiveViewDepthControls();
    }

    private void ActivateGridBasedView(GridBasedView view)
    {
        _activeView = view;

        if (view.Kind == GridViewKind.Plan)
        {
            ShowViewControl(Viewport);
            LegendBorder.Visibility = Visibility.Visible;
            ViewChipText.Text = "PLANTA · GRADE";
            ViewHintText.Text = "Roda do mouse: zoom  ·  Arraste: mover  ·  Duplo clique: enquadrar";
        }
        else
        {
            LegendBorder.Visibility = Visibility.Collapsed;
            ElevationView.GridSystem = _grid;
            ElevationView.Model = _model;
            ElevationView.ViewKind = view.Kind;
            ElevationView.AxisPositionMm = view.AxisPositionMm;
            ElevationView.DepthMm = view.DepthMm;
            ShowViewControl(ElevationView);

            var direction = view.Kind == GridViewKind.ElevationOnXAxis ? "EIXO X" : "EIXO Y";
            ViewChipText.Text = $"ELEVAÇÃO {view.AxisLabel} · {direction} · PROF. ±{FormatNumber(view.DepthMm)} mm";
            ViewHintText.Text = "Roda do mouse: zoom  ·  Arraste: mover  ·  Duplo clique: enquadrar";
            ElevationView.OnActivated();
        }

        UpdateActiveViewDepthControls();
    }

    private void ShowViewControl(UIElement visibleControl)
    {
        Viewport.Visibility = ReferenceEquals(visibleControl, Viewport) ? Visibility.Visible : Visibility.Collapsed;
        View3D.Visibility = ReferenceEquals(visibleControl, View3D) ? Visibility.Visible : Visibility.Collapsed;
        ElevationView.Visibility = ReferenceEquals(visibleControl, ElevationView) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SelectViewTab(object tag)
    {
        foreach (var child in ViewTabsPanel.Children)
        {
            if (child is RadioButton tab && ReferenceEquals(tab.Tag, tag))
            {
                tab.IsChecked = true;
                tab.BringIntoView();
                break;
            }
        }
    }

    private void ActivatePlanFromShortcut()
    {
        if (_gridViews.Count > 0)
        {
            SelectViewTab(_gridViews[0]);
        }
    }

    private void ActivateThreeDFromShortcut()
    {
        SelectViewTab(ThreeDViewTag);
    }

    private void ViewTabsScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (ViewTabsScroll.ScrollableWidth > 0)
        {
            ViewTabsScroll.ScrollToHorizontalOffset(ViewTabsScroll.HorizontalOffset - e.Delta);
            e.Handled = true;
        }
    }

    // ---------------------------------------------------------------------
    // Abas laterais e atalhos
    // ---------------------------------------------------------------------

    private void SidebarTab_Checked(object sender, RoutedEventArgs e)
    {
        if (GridPanel is null || ColumnPanel is null || BeamPanel is null || ViewsPanel is null ||
            ModelPanel is null || GradeTab is null)
        {
            return;
        }

        GridPanel.Visibility = GradeTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ColumnPanel.Visibility = ColumnTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        BeamPanel.Visibility = BeamTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewsPanel.Visibility = ViewsTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ModelPanel.Visibility = ModelTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        // Enter dispara o comando da aba ativa.
        GenerateButton.IsDefault = GradeTab.IsChecked == true;
        GenerateColumnButton.IsDefault = ColumnTab.IsChecked == true;
        GenerateBeamButton.IsDefault = BeamTab.IsChecked == true;

        if (ModelTab.IsChecked == true)
        {
            UpdateModelPanel();
        }

        if (ViewsTab.IsChecked == true)
        {
            UpdateViewsPanel();
        }
    }

    private void FitButton_Click(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(_activeView, ThreeDViewTag))
        {
            View3D.FitToView();
        }
        else if (_activeView is GridBasedView view && view.Kind != GridViewKind.Plan)
        {
            ElevationView.FitToView();
        }
        else
        {
            Viewport.FitToView();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F3)
        {
            if (ReferenceEquals(_activeView, ThreeDViewTag))
            {
                ActivatePlanFromShortcut();
            }
            else
            {
                ActivateThreeDFromShortcut();
            }

            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (e.Key == Key.D1 || e.Key == Key.NumPad1)
            {
                ActivatePlanFromShortcut();
                e.Handled = true;
            }
            else if (e.Key == Key.D2 || e.Key == Key.NumPad2)
            {
                ActivateThreeDFromShortcut();
                e.Handled = true;
            }
        }
    }

    // ---------------------------------------------------------------------
    // Utilidades
    // ---------------------------------------------------------------------

    private static bool TryParseNumber(string text, out double value)
    {
        var trimmed = text.Trim();
        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.CurrentCulture, out value) && double.IsFinite(value))
        {
            return true;
        }

        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static string FormatMeters(double millimeters)
    {
        return (millimeters / 1000.0).ToString("0.###", PtBr);
    }

    private static string FormatNumber(double value)
    {
        return value.ToString("0.###", PtBr);
    }

    private void ShowError(string message, Control? focusTarget = null)
    {
        ValidationText.Text = message;
        ValidationText.Visibility = Visibility.Visible;
        SetStatus(message, StatusKind.Error);
        focusTarget?.Focus();
    }

    private void HideError()
    {
        ValidationText.Text = string.Empty;
        ValidationText.Visibility = Visibility.Collapsed;
    }

    private void ShowColumnError(string message)
    {
        ColumnValidationText.Text = message;
        ColumnValidationText.Visibility = Visibility.Visible;
        SetStatus(message, StatusKind.Error);
    }

    private void HideColumnError()
    {
        ColumnValidationText.Text = string.Empty;
        ColumnValidationText.Visibility = Visibility.Collapsed;
    }

    private void ShowBeamError(string message)
    {
        BeamValidationText.Text = message;
        BeamValidationText.Visibility = Visibility.Visible;
        SetStatus(message, StatusKind.Error);
    }

    private void HideBeamError()
    {
        BeamValidationText.Text = string.Empty;
        BeamValidationText.Visibility = Visibility.Collapsed;
    }

    private void ShowViewsError(string message)
    {
        ViewsValidationText.Text = message;
        ViewsValidationText.Visibility = Visibility.Visible;
        SetStatus(message, StatusKind.Error);
    }

    private void HideViewsValidation()
    {
        ViewsValidationText.Text = string.Empty;
        ViewsValidationText.Visibility = Visibility.Collapsed;
    }

    private void SetStatus(string message, StatusKind kind)
    {
        StatusText.Text = message;
        StatusDot.Fill = kind switch
        {
            StatusKind.Success => SuccessBrush,
            StatusKind.Error => ErrorBrush,
            _ => IdleBrush,
        };
        StatusText.Foreground = kind == StatusKind.Error ? ErrorBrush : (Brush)FindResource("TextSecondaryBrush");
    }

    private static SolidColorBrush CreateBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private enum StatusKind
    {
        Idle,
        Success,
        Error,
    }
}
