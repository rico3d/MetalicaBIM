using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MetalicaBIM.Core.Grid;
using MetalicaBIM.Core.Modeling;
using MetalicaBIM.Core.Profiles;
using MetalicaBIM.Core.Views;
using MetalicaBIM.Web.Viewer;

namespace MetalicaBIM.Web.Components.Pages;

public partial class Home : IDisposable
{
    private enum SidebarTab
    {
        Grade,
        Column,
        Beam,
        Views,
        Model,
    }

    private static readonly object ThreeDViewTag = new();
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly SidebarTab[] SidebarTabs =
    {
        SidebarTab.Grade, SidebarTab.Column, SidebarTab.Beam, SidebarTab.Views, SidebarTab.Model,
    };

    private readonly StructuralModel _model = new();
    private readonly List<GridBasedView> _gridViews = new();
    private DotNetObjectReference<Home>? _selfRef;

    private GridSystem? _grid;
    private object _activeView = null!;
    private SidebarTab _sidebarTab = SidebarTab.Grade;
    private int _gridRevision;
    private int _modelRevision;
    private bool _viewerInitialized;

    // Entradas — Grade
    private string _xStart = "1";
    private string _xCount = "4";
    private string _xSpacing = "6000";
    private string _yStart = "A";
    private string _yCount = "3";
    private string _ySpacing = "5000";
    private string _levelBase = "0";
    private string _levelSpacing = "3000";
    private string _levelCount = "2";

    // Entradas — Coluna / Viga
    private string _columnProfileDesignation = GerdauProfileCatalog.DefaultColumn.Designation;
    private string _beamProfileDesignation = GerdauProfileCatalog.DefaultBeam.Designation;
    private string _columnXLabel = string.Empty;
    private string _columnYLabel = string.Empty;
    private string _columnBaseZ = "0";
    private string _columnTopZ = "3000";
    private string _beamPlaneZ = "3000";
    private bool _beamPickMode;
    private bool _beamPickHasStart;
    private bool _snapIntersect = true;
    private bool _snapMidpoint = true;
    private bool _snapNearest;
    private bool _snapFree;
    private bool _snapCardOpen;

    // Entradas — Vistas
    private string _viewsDepth = "3000";
    private string _viewsPlanDepth = "500";
    private string _activeViewDepth = string.Empty;

    // Editor de grade
    private bool _gridEditorOpen;
    private string _gridEditorError = string.Empty;
    private List<EditRow> _editXAxes = new();
    private List<EditRow> _editYAxes = new();
    private List<EditRow> _editLevels = new();

    private sealed class EditRow
    {
        public string Label { get; set; } = string.Empty;

        public string Value { get; set; } = string.Empty;
    }

    // Mensagens
    private string _gradeError = string.Empty;
    private string _columnError = string.Empty;
    private string _beamError = string.Empty;
    private string _viewsError = string.Empty;
    private string _statusText = "Pronto — defina os eixos e gere a grade";
    private string _statusKind = "idle";

    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    protected override void OnInitialized()
    {
        _gridViews.Add(GridViewFactory.CreatePlanView());
        _activeView = _gridViews[0];
        _model.Changed += OnModelChanged;
        _selfRef = DotNetObjectReference.Create(this);
    }

    public void Dispose()
    {
        _model.Changed -= OnModelChanged;
        _selfRef?.Dispose();
    }

    private void OnModelChanged(object? sender, EventArgs e)
    {
        _modelRevision++;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            _viewerInitialized = true;

            try
            {
                var saved = await JS.InvokeAsync<SnapSettingsDto?>("metalicaViewer.loadSnapSettings");
                if (saved is not null)
                {
                    _snapIntersect = saved.intersect;
                    _snapMidpoint = saved.midpoint;
                    _snapNearest = saved.nearest;
                    _snapFree = saved.free;
                }
            }
            catch (Exception ex) when (ex is JSException or JSDisconnectedException or OperationCanceledException)
            {
                // Sem preferências salvas: mantém os padrões.
            }

            if (_selfRef is not null)
            {
                await JS.InvokeVoidAsync("metalicaViewer.setDotNetRef", _selfRef);
            }

            await SyncViewerAsync();
            StateHasChanged();
        }
    }

    // ---------------------------------------------------------------------
    // Propriedades calculadas
    // ---------------------------------------------------------------------

    private bool HasGrid => _grid is not null;

    private bool IsElevationActive => _activeView is GridBasedView view &&
        (view.Kind == GridViewKind.ElevationOnXAxis || view.Kind == GridViewKind.ElevationOnYAxis);

    private bool IsLevelPlanActive => _activeView is GridBasedView { Kind: GridViewKind.LevelPlan };

    private bool SupportsActiveDepth => _activeView is GridBasedView view && view.Kind != GridViewKind.Plan;

    private bool HasGeneratedViews => _gridViews.Any(v => v.Kind != GridViewKind.Plan);

    private string[] XLabels => _grid?.XAxes.Select(a => a.Label).ToArray() ?? Array.Empty<string>();

    private string[] YLabels => _grid?.YAxes.Select(a => a.Label).ToArray() ?? Array.Empty<string>();

    private string ColumnProfileDetails =>
        GerdauProfileCatalog.Find(_columnProfileDesignation)?.DimensionsLabel ?? "Selecione um perfil Gerdau.";

    private string BeamProfileDetails =>
        GerdauProfileCatalog.Find(_beamProfileDesignation)?.DimensionsLabel ?? "Selecione um perfil Gerdau.";

    private string ColumnHintText => HasGrid
        ? $"Eixos disponíveis: X {XLabels[0]}–{XLabels[^1]} ({XLabels.Length}) · Y {YLabels[0]}–{YLabels[^1]} ({YLabels.Length})"
        : "Gere a grade na aba Grade para habilitar a criação de peças.";

    private string BeamHintText => HasGrid
        ? $"Eixos disponíveis: X {XLabels[0]}–{XLabels[^1]} ({XLabels.Length}) · Y {YLabels[0]}–{YLabels[^1]} ({YLabels.Length})"
        : "Gere a grade na aba Grade para habilitar a criação de vigas.";

    private string BeamPickHint => !_beamPickMode
        ? string.Empty
        : _beamPickHasStart
            ? "Ponto inicial definido — clique no ponto final (Esc limpa o ponto inicial)."
            : "Modo viga ativo — clique no ponto inicial na vista ativa (Esc limpa o ponto inicial).";

    private string ViewsHintText
    {
        get
        {
            if (_grid is null)
            {
                return "Gere a grade na aba Grade para habilitar a criação de vistas.";
            }

            var levelInfo = _grid.Levels.Count > 0
                ? $" · {_grid.Levels.Count} níveis ({_grid.Levels[0].Label}–{_grid.Levels[^1].Label})"
                : string.Empty;
            var total = 1 + _grid.Levels.Count + _grid.XAxes.Count + _grid.YAxes.Count;
            return $"Grade: {_grid.XAxes.Count} eixos X e {_grid.YAxes.Count} eixos Y{levelInfo}. O comando cria {total} vistas (planta geral + {_grid.Levels.Count} plantas de níveis + {_grid.XAxes.Count + _grid.YAxes.Count} elevações).";
        }
    }

    private string ViewsSummaryText
    {
        get
        {
            if (_grid is null)
            {
                return "Nenhuma vista criada.";
            }

            var levelPlans = _gridViews.Count(v => v.Kind == GridViewKind.LevelPlan);
            var xElevations = _gridViews.Count(v => v.Kind == GridViewKind.ElevationOnXAxis);
            var yElevations = _gridViews.Count(v => v.Kind == GridViewKind.ElevationOnYAxis);
            return levelPlans + xElevations + yElevations == 0
                ? "Nenhuma planta de nível ou elevação criada ainda."
                : $"Vistas atuais: Planta + {levelPlans} plantas de níveis + {xElevations} elevações de eixos X + {yElevations} elevações de eixos Y.";
        }
    }

    private string ModelSummaryText
    {
        get
        {
            if (_model.Count == 0)
            {
                return "Nenhuma peça criada ainda.";
            }

            var columns = _model.Columns.Count;
            var beams = _model.Beams.Count;
            return $"{columns} {(columns == 1 ? "coluna" : "colunas")} · {beams} {(beams == 1 ? "viga" : "vigas")}";
        }
    }

    private IReadOnlyList<string> ModelItems
    {
        get
        {
            var items = new List<string>();
            foreach (var column in _model.Columns)
            {
                items.Add(
                    $"{column.Mark} · Coluna · {column.Profile.Designation} — " +
                    $"({FormatNumber(column.X)}, {FormatNumber(column.Y)}) mm · Z {FormatNumber(column.BaseElevationMm)} → {FormatNumber(column.TopElevationMm)} mm");
            }

            foreach (var beam in _model.Beams)
            {
                items.Add(
                    $"{beam.Mark} · Viga · {beam.Profile.Designation} — " +
                    $"({FormatNumber(beam.StartX)}, {FormatNumber(beam.StartY)}, {FormatNumber(beam.StartZ)}) → ({FormatNumber(beam.EndX)}, {FormatNumber(beam.EndY)}, {FormatNumber(beam.EndZ)}) mm · comprimento {FormatMeters(beam.LengthMm)} m");
            }

            return items;
        }
    }

    private string ActiveChipText => _activeView switch
    {
        GridBasedView { Kind: GridViewKind.Plan } => "PLANTA · GRADE",
        GridBasedView { Kind: GridViewKind.LevelPlan } levelPlan =>
            $"PLANTA {levelPlan.AxisLabel} · NÍVEL {FormatElevation(levelPlan.AxisPositionMm)} · PROF. ±{FormatNumber(levelPlan.DepthMm)} mm",
        GridBasedView view =>
            $"ELEVAÇÃO {view.AxisLabel} · {(view.Kind == GridViewKind.ElevationOnXAxis ? "EIXO X" : "EIXO Y")} · PROF. ±{FormatNumber(view.DepthMm)} mm",
        _ => "3D · ISOMÉTRICA",
    };

    private string ActiveHintText => ReferenceEquals(_activeView, ThreeDViewTag)
        ? "Arraste: orbitar · Botão direito: mover · Roda: zoom · Duplo clique: resetar vista"
        : "Roda do mouse: zoom · Arraste: mover · Duplo clique: enquadrar";

    // ---------------------------------------------------------------------
    // Abas laterais
    // ---------------------------------------------------------------------

    private void ToggleSnapCard()
    {
        _snapCardOpen = !_snapCardOpen;
    }

    private void CloseSnapCard()
    {
        _snapCardOpen = false;
    }

    private int ActiveSnapCount()
    {
        var count = 0;
        if (_snapIntersect) count++;
        if (_snapMidpoint) count++;
        if (_snapNearest) count++;
        if (_snapFree) count++;
        return count;
    }

    private async Task PersistSnapSettingsAsync()
    {
        if (!_viewerInitialized)
        {
            return;
        }

        try
        {
            await JS.InvokeVoidAsync("metalicaViewer.saveSnapSettings", new
            {
                intersect = _snapIntersect,
                midpoint = _snapMidpoint,
                nearest = _snapNearest,
                free = _snapFree,
            });
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or OperationCanceledException)
        {
            // Preferências continuam em memória no circuito.
        }

        // Se o modo viga estiver ativo (ou a aba Viga estiver aberta), aplica os novos snaps.
        if (_sidebarTab == SidebarTab.Beam)
        {
            if (_beamPickMode)
            {
                await UpdateActivePickSettingsAsync();
            }
            else
            {
                await EnsureBeamPickActiveAsync(true);
            }
        }
    }

    private async Task SelectSidebarTab(SidebarTab tab)
    {
        var leavingBeam = _sidebarTab == SidebarTab.Beam && tab != SidebarTab.Beam;
        if (leavingBeam && _beamPickMode)
        {
            await CancelBeamPickAsync(false);
        }

        var enteringBeam = _sidebarTab != SidebarTab.Beam && tab == SidebarTab.Beam;
        _sidebarTab = tab;

        if (enteringBeam)
        {
            await EnsureBeamPickActiveAsync(true);
        }
    }

    private static string TabLabel(SidebarTab tab) => tab switch
    {
        SidebarTab.Grade => "Grade",
        SidebarTab.Column => "Coluna",
        SidebarTab.Beam => "Viga",
        SidebarTab.Views => "Vistas",
        SidebarTab.Model => "Modelo",
        _ => string.Empty,
    };

    // ---------------------------------------------------------------------
    // Grade
    // ---------------------------------------------------------------------

    private async Task GenerateGridAsync()
    {
        if (_beamPickMode)
        {
            await CancelBeamPickAsync(false);
        }

        _gradeError = string.Empty;

        if (!int.TryParse(_xCount.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var xCount))
        {
            SetGradeError("Informe uma quantidade válida de eixos X.");
            return;
        }

        if (!TryParseNumber(_xSpacing, out var xSpacing))
        {
            SetGradeError("Informe um espaçamento válido para os eixos X, em milímetros.");
            return;
        }

        if (!int.TryParse(_yCount.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var yCount))
        {
            SetGradeError("Informe uma quantidade válida de eixos Y.");
            return;
        }

        if (!TryParseNumber(_ySpacing, out var ySpacing))
        {
            SetGradeError("Informe um espaçamento válido para os eixos Y, em milímetros.");
            return;
        }

        if (!TryParseNumber(_levelBase, out var levelBase))
        {
            SetGradeError("Informe uma elevação base válida para os níveis, em milímetros.");
            return;
        }

        if (!TryParseNumber(_levelSpacing, out var levelSpacing))
        {
            SetGradeError("Informe um espaçamento válido entre níveis, em milímetros.");
            return;
        }

        if (!int.TryParse(_levelCount.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var levelCount))
        {
            SetGradeError("Informe uma quantidade válida de níveis.");
            return;
        }

        var definition = new GridDefinition
        {
            XCount = xCount,
            XSpacingMm = xSpacing,
            XStartLabel = _xStart,
            YCount = yCount,
            YSpacingMm = ySpacing,
            YStartLabel = _yStart,
            LevelCount = levelCount,
            LevelBaseMm = levelBase,
            LevelSpacingMm = levelSpacing,
        };

        try
        {
            var grid = GridGenerator.Generate(definition);
            _grid = grid;
            _gridRevision++;
            ResetViewsForGridChange();
            UpdatePlacementDefaults();

            var levelWord = grid.Levels.Count == 1 ? "nível" : "níveis";
            SetStatus(
                $"Grade gerada: {grid.XAxes.Count} eixos X, {grid.YAxes.Count} eixos Y e {grid.Levels.Count} {levelWord} — {FormatMeters(grid.WidthMm)} × {FormatMeters(grid.HeightMm)} m",
                "ok");
            await SyncViewerAsync();
        }
        catch (ArgumentException ex)
        {
            SetGradeError(ex.Message);
        }
    }

    // ---------------------------------------------------------------------
    // Editor de grade (modificar eixos, posições e níveis)
    // ---------------------------------------------------------------------

    private void OpenGridEditor()
    {
        if (_grid is null)
        {
            return;
        }

        if (_beamPickMode)
        {
            _ = CancelBeamPickAsync(false);
        }

        _editXAxes = _grid.XAxes
            .Select(a => new EditRow { Label = a.Label, Value = FormatInvariant(a.PositionMm) })
            .ToList();
        _editYAxes = _grid.YAxes
            .Select(a => new EditRow { Label = a.Label, Value = FormatInvariant(a.PositionMm) })
            .ToList();
        _editLevels = _grid.Levels
            .Select(l => new EditRow { Label = l.Label, Value = FormatInvariant(l.ElevationMm) })
            .ToList();

        if (_editLevels.Count == 0)
        {
            _editLevels.Add(new EditRow { Label = "N0", Value = "0" });
        }

        _gridEditorError = string.Empty;
        _gridEditorOpen = true;
    }

    private void CloseGridEditor()
    {
        _gridEditorOpen = false;
        _gridEditorError = string.Empty;
    }

    private void AddAxisRow(List<EditRow> rows)
    {
        if (rows.Count >= GridGenerator.MaxAxisCount)
        {
            _gridEditorError = $"A quantidade de eixos deve estar entre 1 e {GridGenerator.MaxAxisCount}.";
            return;
        }

        _gridEditorError = string.Empty;
        rows.Add(new EditRow
        {
            Label = NextAxisLabel(rows),
            Value = NextPosition(rows, 5000),
        });
    }

    private void AddLevelRow()
    {
        if (_editLevels.Count >= GridGenerator.MaxLevelCount)
        {
            _gridEditorError = $"A quantidade de níveis deve estar entre 1 e {GridGenerator.MaxLevelCount}.";
            return;
        }

        _gridEditorError = string.Empty;
        _editLevels.Add(new EditRow
        {
            Label = NextLevelLabel(_editLevels),
            Value = NextPosition(_editLevels, 3000),
        });
    }

    private void RemoveEditRow(List<EditRow> rows, EditRow row)
    {
        rows.Remove(row);
        _gridEditorError = string.Empty;
    }

    private static string NextAxisLabel(List<EditRow> rows)
    {
        if (rows.Count == 0)
        {
            return "1";
        }

        var last = rows[^1].Label.Trim();
        try
        {
            var expanded = GridGenerator.ExpandLabels(last, 2);
            return expanded[1];
        }
        catch (ArgumentException)
        {
            return $"E{rows.Count + 1}";
        }
    }

    private static string NextLevelLabel(List<EditRow> rows)
    {
        var maxIndex = -1;
        foreach (var row in rows)
        {
            var label = row.Label.Trim();
            if (label.Length > 1 && (label[0] == 'N' || label[0] == 'n') &&
                int.TryParse(label.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var index))
            {
                maxIndex = Math.Max(maxIndex, index);
            }
        }

        return $"N{maxIndex + 1}";
    }

    private static string NextPosition(List<EditRow> rows, double defaultStep)
    {
        if (rows.Count == 0)
        {
            return "0";
        }

        if (TryParseNumber(rows[^1].Value, out var last))
        {
            var step = defaultStep;
            if (rows.Count >= 2 && TryParseNumber(rows[^2].Value, out var previous) && last - previous > 0)
            {
                step = last - previous;
            }

            return FormatInvariant(last + step);
        }

        return FormatInvariant(rows.Count * defaultStep);
    }

    private async Task ApplyGridEditorAsync()
    {
        if (_beamPickMode)
        {
            await CancelBeamPickAsync(false);
        }

        if (_grid is null)
        {
            CloseGridEditor();
            return;
        }

        if (!TryBuildEditedGrid(out var newGrid, out var error) || newGrid is null)
        {
            _gridEditorError = error;
            return;
        }

        var hadElevations = _gridViews.Any(v => v.Kind != GridViewKind.Plan);
        var oldActive = _activeView as GridBasedView;
        var oldDepths = _gridViews
            .Where(v => v.Kind != GridViewKind.Plan)
            .ToDictionary(v => (v.Kind, v.AxisLabel), v => v.DepthMm);

        _grid = newGrid;
        _gridRevision++;

        if (hadElevations)
        {
            var defaultDepth = TryParseNumber(_viewsDepth, out var parsedDepth) && parsedDepth > 0
                ? parsedDepth
                : GridViewFactory.DefaultElevationDepthMm;
            var defaultPlanDepth = TryParseNumber(_viewsPlanDepth, out var parsedPlanDepth) && parsedPlanDepth > 0
                ? parsedPlanDepth
                : GridViewFactory.DefaultPlanDepthMm;
            _gridViews.Clear();
            _gridViews.AddRange(GridViewFactory.CreateFromGrid(newGrid, defaultDepth, defaultPlanDepth));

            foreach (var view in _gridViews.Where(v => v.Kind != GridViewKind.Plan))
            {
                if (oldDepths.TryGetValue((view.Kind, view.AxisLabel), out var savedDepth))
                {
                    view.DepthMm = savedDepth;
                }
            }

            if (ReferenceEquals(_activeView, ThreeDViewTag))
            {
                _activeViewDepth = string.Empty;
            }
            else if (oldActive is null || oldActive.Kind == GridViewKind.Plan)
            {
                _activeView = _gridViews[0];
                _activeViewDepth = string.Empty;
            }
            else
            {
                var matching = _gridViews.FirstOrDefault(v => v.Kind == oldActive.Kind && v.AxisLabel == oldActive.AxisLabel);
                _activeView = (object?)matching ?? _gridViews[0];
                _activeViewDepth = matching is not null ? FormatNumber(matching.DepthMm) : string.Empty;
            }
        }
        else if (!ReferenceEquals(_activeView, ThreeDViewTag) && _activeView is not GridBasedView)
        {
            _activeView = _gridViews[0];
            _activeViewDepth = string.Empty;
        }

        _gridEditorOpen = false;
        _gridEditorError = string.Empty;
        _gradeError = string.Empty;
        UpdatePlacementDefaults();
        SetStatus(
            $"Grade modificada: {newGrid.XAxes.Count} eixos X, {newGrid.YAxes.Count} eixos Y e {newGrid.Levels.Count} níveis",
            "ok");
        await SyncViewerAsync();
    }

    private bool TryBuildEditedGrid(out GridSystem? grid, out string error)
    {
        grid = null;
        error = string.Empty;

        if (!TryBuildAxisList(_editXAxes, "X", out var xAxes, out error))
        {
            return false;
        }

        if (!TryBuildAxisList(_editYAxes, "Y", out var yAxes, out error))
        {
            return false;
        }

        if (_editLevels.Count == 0)
        {
            error = "A grade precisa de pelo menos um nível.";
            return false;
        }

        if (_editLevels.Count > GridGenerator.MaxLevelCount)
        {
            error = $"A quantidade de níveis deve estar entre 1 e {GridGenerator.MaxLevelCount}.";
            return false;
        }

        var levels = new List<GridLevel>();
        var levelLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in _editLevels)
        {
            var label = row.Label.Trim();
            if (label.Length == 0)
            {
                error = "Informe o rótulo de todos os níveis.";
                return false;
            }

            if (!levelLabels.Add(label))
            {
                error = $"Rótulo de nível duplicado: \"{label}\".";
                return false;
            }

            if (!TryParseNumber(row.Value, out var elevation))
            {
                error = $"Elevação inválida para o nível \"{label}\".";
                return false;
            }

            levels.Add(new GridLevel(label, elevation));
        }

        var sortedLevels = levels.OrderBy(l => l.ElevationMm).ToList();
        for (var i = 1; i < sortedLevels.Count; i++)
        {
            if (Math.Abs(sortedLevels[i].ElevationMm - sortedLevels[i - 1].ElevationMm) < 1e-6)
            {
                error = $"Há níveis com a mesma elevação ({FormatNumber(sortedLevels[i].ElevationMm)} mm): " +
                        $"\"{sortedLevels[i - 1].Label}\" e \"{sortedLevels[i].Label}\".";
                return false;
            }
        }

        grid = new GridSystem(xAxes, yAxes, sortedLevels);
        return true;
    }

    private static bool TryBuildAxisList(
        List<EditRow> rows,
        string direction,
        out List<GridAxis> axes,
        out string error)
    {
        axes = new List<GridAxis>();
        error = string.Empty;

        if (rows.Count == 0)
        {
            error = $"A grade precisa de pelo menos um eixo {direction}.";
            return false;
        }

        if (rows.Count > GridGenerator.MaxAxisCount)
        {
            error = $"A quantidade de eixos {direction} deve estar entre 1 e {GridGenerator.MaxAxisCount}.";
            return false;
        }

        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parsed = new List<(string Label, double Position)>();
        foreach (var row in rows)
        {
            var label = row.Label.Trim();
            if (label.Length == 0)
            {
                error = $"Informe o rótulo de todos os eixos {direction}.";
                return false;
            }

            if (!labels.Add(label))
            {
                error = $"Rótulo de eixo {direction} duplicado: \"{label}\".";
                return false;
            }

            if (!TryParseNumber(row.Value, out var position))
            {
                error = $"Posição inválida para o eixo {direction} \"{label}\".";
                return false;
            }

            parsed.Add((label, position));
        }

        parsed.Sort((a, b) => a.Position.CompareTo(b.Position));
        for (var i = 1; i < parsed.Count; i++)
        {
            if (Math.Abs(parsed[i].Position - parsed[i - 1].Position) < 1e-6)
            {
                error = $"Há eixos {direction} na mesma posição ({FormatNumber(parsed[i].Position)} mm): " +
                        $"\"{parsed[i - 1].Label}\" e \"{parsed[i].Label}\".";
                return false;
            }
        }

        axes = parsed.Select(p => new GridAxis(p.Label, p.Position)).ToList();
        return true;
    }

    private static string FormatInvariant(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private async Task ClearAllAsync()
    {
        if (_beamPickMode)
        {
            await CancelBeamPickAsync(false);
        }

        _model.Clear();
        _grid = null;
        _gridRevision++;
        ResetViewsForGridChange();
        _activeView = _gridViews[0];
        _activeViewDepth = string.Empty;
        UpdatePlacementDefaults();

        _gradeError = string.Empty;
        _columnError = string.Empty;
        _beamError = string.Empty;
        _viewsError = string.Empty;

        SetStatus("Grade, vistas geradas e modelo removidos — defina os eixos e gere novamente", "idle");
        await SyncViewerAsync();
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
            _activeViewDepth = string.Empty;
        }
    }

    private void UpdatePlacementDefaults()
    {
        if (_grid is null)
        {
            _columnXLabel = string.Empty;
            _columnYLabel = string.Empty;
            return;
        }

        var xs = _grid.XAxes.Select(a => a.Label).ToArray();
        var ys = _grid.YAxes.Select(a => a.Label).ToArray();

        _columnXLabel = xs[0];
        _columnYLabel = ys[0];
    }

    // ---------------------------------------------------------------------
    // Coluna e viga
    // ---------------------------------------------------------------------

    private async Task GenerateColumnAsync()
    {
        _columnError = string.Empty;

        var grid = _grid;
        if (grid is null)
        {
            SetColumnError("Gere a grade antes de criar colunas.");
            return;
        }

        var profile = GerdauProfileCatalog.Find(_columnProfileDesignation);
        if (profile is null)
        {
            SetColumnError("Selecione um perfil Gerdau para a coluna.");
            return;
        }

        var x = FindAxisPosition(grid.XAxes, _columnXLabel);
        var y = FindAxisPosition(grid.YAxes, _columnYLabel);
        if (x is null || y is null)
        {
            SetColumnError("Selecione os eixos X e Y da coluna.");
            return;
        }

        if (!TryParseNumber(_columnBaseZ, out var baseZ))
        {
            SetColumnError("Informe uma elevação de base válida, em milímetros.");
            return;
        }

        if (!TryParseNumber(_columnTopZ, out var topZ))
        {
            SetColumnError("Informe uma elevação de topo válida, em milímetros.");
            return;
        }

        try
        {
            var column = _model.AddColumn(profile, x.Value, y.Value, baseZ, topZ);
            SetStatus(
                $"Coluna {column.Mark} criada · {profile.Designation} · ({_columnXLabel}, {_columnYLabel}) · {FormatNumber(baseZ)} → {FormatNumber(topZ)} mm",
                "ok");
            await SyncViewerAsync();
        }
        catch (ArgumentException ex)
        {
            SetColumnError(ex.Message);
        }
    }

    // ---------------------------------------------------------------------
    // Viga por cliques (modo corrente na aba Viga; snaps do card global)
    // ---------------------------------------------------------------------

    private object BuildSnapSettingsObject(double planeZ) => new
    {
        intersect = _snapIntersect,
        midpoint = _snapMidpoint,
        nearest = _snapNearest,
        free = _snapFree,
        planeZ,
    };

    /// <summary>
    /// Elevação do plano horizontal de captura: Planta geral usa "Plano Z na Planta";
    /// Planta de nível usa a elevação do próprio nível; elevações/3D retornam 0 (não usam).
    /// </summary>
    private bool TryGetBeamPlaneZ(out double planeZ)
    {
        planeZ = 0.0;
        if (_activeView is GridBasedView { Kind: GridViewKind.LevelPlan } levelPlan)
        {
            planeZ = levelPlan.AxisPositionMm;
            return true;
        }

        if (_activeView is GridBasedView { Kind: GridViewKind.Plan })
        {
            return TryParseNumber(_beamPlaneZ, out planeZ);
        }

        return true;
    }

    private async Task EnsureBeamPickActiveAsync(bool announceMode = true)
    {
        if (_sidebarTab != SidebarTab.Beam)
        {
            return;
        }

        if (_grid is null)
        {
            _beamPickMode = false;
            _beamPickHasStart = false;
            if (announceMode)
            {
                SetStatus("Gere a grade antes de criar vigas.", "idle");
            }
            return;
        }

        if (GerdauProfileCatalog.Find(_beamProfileDesignation) is null)
        {
            _beamPickMode = false;
            _beamPickHasStart = false;
            SetBeamError("Selecione um perfil Gerdau para a viga.");
            return;
        }

        if (!_snapIntersect && !_snapMidpoint && !_snapNearest && !_snapFree)
        {
            _beamPickMode = false;
            _beamPickHasStart = false;
            SetBeamError("Ative pelo menos um snap no card Snaps para iniciar a criação de vigas.");
            return;
        }

        if (!_viewerInitialized)
        {
            _beamPickMode = false;
            _beamPickHasStart = false;
            return;
        }

        // Planta geral: Z = Plano Z; Planta de nível: Z = elevação do nível;
        // Elevações: plano do eixo; 3D: pontos livres.
        if (!TryGetBeamPlaneZ(out var planeZ))
        {
            _beamPickMode = false;
            _beamPickHasStart = false;
            SetBeamError("Informe uma elevação válida para o plano Z na Planta, em milímetros.");
            return;
        }

        _beamError = string.Empty;

        bool started;
        try
        {
            started = await JS.InvokeAsync<bool>("metalicaViewer.startBeamPick", BuildSnapSettingsObject(planeZ));
        }
        catch (JSException ex)
        {
            _beamPickMode = false;
            _beamPickHasStart = false;
            SetBeamError($"Falha no visualizador: {ex.Message}");
            return;
        }

        if (!started)
        {
            _beamPickMode = false;
            _beamPickHasStart = false;
            SetBeamError("Não foi possível iniciar o modo de criação de vigas na vista ativa.");
            return;
        }

        _beamPickMode = true;
        _beamPickHasStart = false;

        if (announceMode)
        {
            SetStatus(
                $"Modo viga ativo em {ActivePlaneDescription(planeZ)}: clique no ponto inicial. Snaps ativos: {ActiveSnapNames()}. Esc limpa o ponto inicial.",
                "ok");
        }
    }

    private async Task UpdateActivePickSettingsAsync()
    {
        if (!_viewerInitialized || !_beamPickMode)
        {
            return;
        }

        if (!TryGetBeamPlaneZ(out var planeZ))
        {
            return;
        }

        try
        {
            await JS.InvokeVoidAsync("metalicaViewer.updateBeamPickSettings", BuildSnapSettingsObject(planeZ));
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or OperationCanceledException)
        {
            // Mantém as configurações anteriores até o visualizador voltar.
        }
    }

    private async Task OnBeamPlaneZChangedAsync()
    {
        if (_sidebarTab != SidebarTab.Beam)
        {
            return;
        }

        if (_beamPickMode)
        {
            if (!TryParseNumber(_beamPlaneZ, out _))
            {
                return;
            }

            _beamError = string.Empty;
            await UpdateActivePickSettingsAsync();
        }
        else
        {
            await EnsureBeamPickActiveAsync(false);
        }
    }

    private async Task ResetCurrentBeamPickAsync()
    {
        if (!_beamPickMode)
        {
            return;
        }

        try
        {
            await JS.InvokeVoidAsync("metalicaViewer.resetCurrentBeamPick");
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or OperationCanceledException)
        {
            // ignore
        }

        _beamPickHasStart = false;
        SetStatus("Ponto inicial limpo — clique novamente no ponto inicial.", "ok");
    }

    private string ActiveSnapNames()
    {
        var names = new List<string>();
        if (_snapIntersect) names.Add("Nó");
        if (_snapMidpoint) names.Add("Midpoint");
        if (_snapNearest) names.Add("Nearest");
        if (_snapFree) names.Add("Free");
        return names.Count == 0 ? "nenhum" : string.Join(" · ", names);
    }

    private string ActivePlaneDescription(double planPlaneZ)
    {
        return _activeView switch
        {
            GridBasedView { Kind: GridViewKind.Plan } => $"Planta (plano Z = {FormatNumber(planPlaneZ)} mm)",
            GridBasedView { Kind: GridViewKind.LevelPlan } levelPlan =>
                $"Planta {levelPlan.AxisLabel} (plano Z = {FormatNumber(levelPlan.AxisPositionMm)} mm)",
            GridBasedView { Kind: GridViewKind.ElevationOnXAxis } elev => $"Elevação {elev.AxisLabel} (plano X = {FormatNumber(elev.AxisPositionMm)} mm)",
            GridBasedView { Kind: GridViewKind.ElevationOnYAxis } elev => $"Elevação {elev.AxisLabel} (plano Y = {FormatNumber(elev.AxisPositionMm)} mm)",
            _ => "3D (pontos livres no espaço)",
        };
    }

    private async Task CancelBeamPickAsync(bool updateStatus = true)
    {
        var wasPicking = _beamPickMode;
        _beamPickMode = false;
        _beamPickHasStart = false;

        if (_viewerInitialized)
        {
            try
            {
                await JS.InvokeVoidAsync("metalicaViewer.cancelBeamPick");
            }
            catch (Exception ex) when (ex is JSException or JSDisconnectedException or OperationCanceledException)
            {
                // Visualizador indisponível: o estado do componente já foi limpo.
            }
        }

        if (wasPicking && updateStatus)
        {
            SetStatus("Seleção de viga cancelada", "idle");
        }
    }

    [JSInvokable]
    public Task OnBeamPickStartChosen(double x, double y, double z)
    {
        _beamPickHasStart = true;
        SetStatus("Viga: ponto inicial definido — clique no ponto final (Esc limpa o ponto inicial)", "ok");
        StateHasChanged();
        return Task.CompletedTask;
    }

    [JSInvokable]
    public Task OnBeamPickCancelledFromViewer()
    {
        // Esc limpa apenas o ponto inicial; o modo viga continua armado.
        _beamPickHasStart = false;
        SetStatus("Ponto inicial limpo — clique novamente no ponto inicial.", "ok");
        StateHasChanged();
        return Task.CompletedTask;
    }

    [JSInvokable]
    public async Task OnBeamPickedFromViewer(double sx, double sy, double sz, double ex, double ey, double ez)
    {
        _beamPickMode = false;
        _beamPickHasStart = false;

        var profile = GerdauProfileCatalog.Find(_beamProfileDesignation);
        if (profile is null)
        {
            SetBeamError("Selecione um perfil Gerdau para a viga.");
            await SyncViewerAsync();
            await EnsureBeamPickActiveAsync(false);
            StateHasChanged();
            return;
        }

        try
        {
            var beam = _model.AddBeam(profile, sx, sy, sz, ex, ey, ez);
            _beamError = string.Empty;
            SetStatus(
                $"Viga {beam.Mark} criada · {profile.Designation} · ({FormatNumber(sx)}, {FormatNumber(sy)}, {FormatNumber(sz)}) → ({FormatNumber(ex)}, {FormatNumber(ey)}, {FormatNumber(ez)}) mm · comprimento {FormatMeters(beam.LengthMm)} m",
                "ok");
        }
        catch (ArgumentException exc)
        {
            SetBeamError(exc.Message);
        }

        await SyncViewerAsync();

        // Modo corrente: rearma a captura para a próxima viga, na mesma vista.
        await EnsureBeamPickActiveAsync(false);

        StateHasChanged();
    }

    private async Task ClearModelAsync()
    {
        _model.Clear();
        _columnError = string.Empty;
        _beamError = string.Empty;
        SetStatus("Modelo limpo — a grade e as vistas foram mantidas", "idle");
        await SyncViewerAsync();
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

    private async Task CreateViewsAsync()
    {
        _viewsError = string.Empty;

        var grid = _grid;
        if (grid is null)
        {
            SetViewsError("Gere a grade antes de criar vistas.");
            return;
        }

        if (!TryParseNumber(_viewsDepth, out var depth) || depth <= 0)
        {
            SetViewsError("Informe uma profundidade válida para as elevações, maior que zero, em milímetros.");
            return;
        }

        if (!TryParseNumber(_viewsPlanDepth, out var planDepth) || planDepth <= 0)
        {
            SetViewsError("Informe uma profundidade válida para as plantas de níveis, maior que zero, em milímetros.");
            return;
        }

        try
        {
            var views = GridViewFactory.CreateFromGrid(grid, depth, planDepth);
            _gridViews.Clear();
            _gridViews.AddRange(views);

            var firstGenerated = _gridViews.FirstOrDefault(v => v.Kind != GridViewKind.Plan);
            _activeView = firstGenerated ?? _gridViews[0];
            _activeViewDepth = firstGenerated is not null ? FormatNumber(firstGenerated.DepthMm) : string.Empty;

            var levelPlans = _gridViews.Count(v => v.Kind == GridViewKind.LevelPlan);
            var xElevations = _gridViews.Count(v => v.Kind == GridViewKind.ElevationOnXAxis);
            var yElevations = _gridViews.Count(v => v.Kind == GridViewKind.ElevationOnYAxis);
            SetStatus(
                $"Vistas criadas: Planta + {levelPlans} plantas de níveis + {xElevations} elevações de eixos X + {yElevations} elevações de eixos Y · profundidades: plantas ±{FormatNumber(planDepth)} mm, elevações ±{FormatNumber(depth)} mm",
                "ok");
            await SyncViewerAsync();
        }
        catch (ArgumentException ex)
        {
            SetViewsError(ex.Message);
        }
    }

    private async Task RemoveViewsAsync()
    {
        _gridViews.RemoveAll(v => v.Kind != GridViewKind.Plan);
        if (_activeView is GridBasedView active && active.Kind != GridViewKind.Plan)
        {
            _activeView = _gridViews[0];
            _activeViewDepth = string.Empty;
        }

        _viewsError = string.Empty;
        SetStatus("Plantas de níveis e elevações removidas", "idle");
        await SyncViewerAsync();
    }

    private async Task ApplyViewDepthAsync()
    {
        if (_activeView is not GridBasedView view || view.Kind == GridViewKind.Plan)
        {
            SetViewsError("Ative uma planta de nível ou elevação para alterar a profundidade.");
            return;
        }

        if (!TryParseNumber(_activeViewDepth, out var depth) || depth <= 0)
        {
            SetViewsError("Informe uma profundidade válida, maior que zero, em milímetros.");
            return;
        }

        _viewsError = string.Empty;
        view.DepthMm = depth;
        _activeViewDepth = FormatNumber(depth);
        SetStatus($"Profundidade da {view.Name} alterada para ±{FormatNumber(depth)} mm", "ok");
        await SyncViewerAsync();
    }

    private Task OnActiveDepthKeyDown(KeyboardEventArgs e)
    {
        return e.Key == "Enter" ? ApplyViewDepthAsync() : Task.CompletedTask;
    }

    // ---------------------------------------------------------------------
    // Abas de vistas e visualizador
    // ---------------------------------------------------------------------

    private string BuildViewTooltip(GridBasedView view)
    {
        if (view.Kind == GridViewKind.Plan)
        {
            return "Vista em planta geral";
        }

        if (view.Kind == GridViewKind.LevelPlan)
        {
            return $"{view.Name} · nível {view.AxisLabel} ({FormatElevation(view.AxisPositionMm)}) · profundidade ±{FormatNumber(view.DepthMm)} mm";
        }

        var direction = view.Kind == GridViewKind.ElevationOnXAxis ? "eixo X" : "eixo Y";
        return $"{view.Name} · plano do {direction} {view.AxisLabel} · profundidade ±{FormatNumber(view.DepthMm)} mm";
    }

    private async Task ActivateGridViewAsync(GridBasedView view)
    {
        if (_beamPickMode)
        {
            await CancelBeamPickAsync(false);
        }

        _activeView = view;
        _activeViewDepth = view.Kind != GridViewKind.Plan ? FormatNumber(view.DepthMm) : string.Empty;
        await SyncViewerAsync();

        if (_sidebarTab == SidebarTab.Beam)
        {
            await EnsureBeamPickActiveAsync(true);
        }
    }

    private async Task ActivateThreeDViewAsync()
    {
        if (_beamPickMode)
        {
            await CancelBeamPickAsync(false);
        }

        _activeView = ThreeDViewTag;
        _activeViewDepth = string.Empty;
        await SyncViewerAsync();

        if (_sidebarTab == SidebarTab.Beam)
        {
            await EnsureBeamPickActiveAsync(true);
        }
    }

    private async Task FitActiveAsync()
    {
        if (!_viewerInitialized)
        {
            return;
        }

        try
        {
            await JS.InvokeVoidAsync("metalicaViewer.fitActive");
        }
        catch (JSException ex)
        {
            SetStatus($"Falha no visualizador: {ex.Message}", "err");
        }
    }

    private async Task SyncViewerAsync()
    {
        if (!_viewerInitialized)
        {
            return;
        }

        try
        {
            await JS.InvokeVoidAsync("metalicaViewer.update", BuildViewerState());
        }
        catch (JSException ex)
        {
            SetStatus($"Falha no visualizador: {ex.Message}", "err");
        }
    }

    private ViewerStateDto BuildViewerState()
    {
        GridDto? gridDto = _grid is null
            ? null
            : new GridDto(
                _grid.XAxes.Select(a => new AxisDto(a.Label, a.PositionMm)).ToArray(),
                _grid.YAxes.Select(a => new AxisDto(a.Label, a.PositionMm)).ToArray(),
                _grid.Levels.Select(l => new LevelDto(l.Label, l.ElevationMm)).ToArray());

        var columns = _model.Columns
            .Select(c => new ColumnDto(c.Mark, c.X, c.Y, c.BaseElevationMm, c.TopElevationMm, ToProfileDto(c.Profile)))
            .ToArray();
        var beams = _model.Beams
            .Select(b => new BeamDto(b.Mark, b.StartX, b.StartY, b.StartZ, b.EndX, b.EndY, b.EndZ, ToProfileDto(b.Profile)))
            .ToArray();

        ActiveViewDto activeView = _activeView switch
        {
            GridBasedView { Kind: GridViewKind.Plan } => new ActiveViewDto("plan", null, null, null),
            GridBasedView { Kind: GridViewKind.LevelPlan } levelPlan =>
                new ActiveViewDto("levelPlan", levelPlan.AxisLabel, levelPlan.AxisPositionMm, levelPlan.DepthMm),
            GridBasedView view => new ActiveViewDto(
                view.Kind == GridViewKind.ElevationOnXAxis ? "elevationX" : "elevationY",
                view.AxisLabel,
                view.AxisPositionMm,
                view.DepthMm),
            _ => new ActiveViewDto("3d", null, null, null),
        };

        return new ViewerStateDto(
            gridDto,
            new ModelDto(columns, beams),
            activeView,
            _gridRevision,
            _modelRevision);
    }

    private static ProfileDto ToProfileDto(SteelProfile profile) =>
        new(profile.Designation, profile.DepthMm, profile.FlangeWidthMm, profile.WebThicknessMm, profile.FlangeThicknessMm);

    // ---------------------------------------------------------------------
    // Mensagens e formatação
    // ---------------------------------------------------------------------

    private void SetGradeError(string message)
    {
        _gradeError = message;
        SetStatus(message, "err");
    }

    private void SetColumnError(string message)
    {
        _columnError = message;
        SetStatus(message, "err");
    }

    private void SetBeamError(string message)
    {
        _beamError = message;
        SetStatus(message, "err");
    }

    private void SetViewsError(string message)
    {
        _viewsError = message;
        SetStatus(message, "err");
    }

    private void SetStatus(string message, string kind)
    {
        _statusText = message;
        _statusKind = kind;
    }

    private string LevelsSummary()
    {
        if (_grid is null || _grid.Levels.Count == 0)
        {
            return "Sem níveis";
        }

        var levels = _grid.Levels;
        if (levels.Count <= 4)
        {
            return "Níveis: " + string.Join(" · ", levels.Select(l => $"{l.Label} {FormatElevation(l.ElevationMm)}"));
        }

        var first = levels.Take(3).Select(l => $"{l.Label} {FormatElevation(l.ElevationMm)}");
        return "Níveis: " + string.Join(" · ", first) + $" … {levels[^1].Label} {FormatElevation(levels[^1].ElevationMm)}";
    }

    private static string FormatElevation(double elevationMm)
    {
        var meters = elevationMm / 1000.0;
        if (Math.Abs(meters) < 0.0005)
        {
            return "0,00 m";
        }

        return meters > 0 ? $"+{meters.ToString("0.00", PtBr)} m" : $"{meters.ToString("0.00", PtBr)} m";
    }

    private static string FormatMeters(double millimeters) =>
        (millimeters / 1000.0).ToString("0.###", PtBr);

    private static string FormatNumber(double value) => value.ToString("0.###", PtBr);

    private static bool TryParseNumber(string? text, out double value)
    {
        var trimmed = (text ?? string.Empty).Trim();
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
}
