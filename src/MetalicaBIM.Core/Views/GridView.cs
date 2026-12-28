using MetalicaBIM.Core.Grid;

namespace MetalicaBIM.Core.Views;

/// <summary>Tipo de vista gerada a partir da grade.</summary>
public enum GridViewKind
{
    /// <summary>Vista em planta geral (topo, sem filtro de nível), no plano XY.</summary>
    Plan,

    /// <summary>Planta de um nível: mesma projeção em planta, filtrada pela profundidade em Z ao redor do nível.</summary>
    LevelPlan,

    /// <summary>Elevação no plano de um eixo X (olhando ao longo de X; horizontal = Y, vertical = Z).</summary>
    ElevationOnXAxis,

    /// <summary>Elevação no plano de um eixo Y (olhando ao longo de Y; horizontal = X, vertical = Z).</summary>
    ElevationOnYAxis,
}

/// <summary>
/// Definição de uma vista derivada da grade. Nas elevações, <see cref="DepthMm"/>
/// é a profundidade visível para cada lado do plano do eixo.
/// </summary>
public sealed class GridBasedView
{
    public GridBasedView(string name, GridViewKind kind, string axisLabel, double axisPositionMm, double depthMm = 0.0)
    {
        Name = name;
        Kind = kind;
        AxisLabel = axisLabel;
        AxisPositionMm = axisPositionMm;
        DepthMm = depthMm;
    }

    public string Name { get; }

    public GridViewKind Kind { get; }

    public string AxisLabel { get; }

    public double AxisPositionMm { get; }

    /// <summary>Profundidade (± mm) ao redor do plano do eixo nas elevações.</summary>
    public double DepthMm { get; set; }
}

/// <summary>Gera o conjunto de vistas (planta + elevações) a partir de uma grade.</summary>
public static class GridViewFactory
{
    public const string PlanViewName = "Planta";

    public const double DefaultElevationDepthMm = 3000.0;
    public const double DefaultPlanDepthMm = 500.0;

    public static GridBasedView CreatePlanView() =>
        new(PlanViewName, GridViewKind.Plan, string.Empty, 0.0);

    /// <summary>
    /// Cria a vista em planta geral, uma planta para cada nível (com profundidade
    /// em Z ao redor da elevação do nível) e uma elevação para cada eixo X e cada
    /// eixo Y (com profundidade ao redor do plano do eixo).
    /// Se os rótulos de X e Y colidirem, os nomes das elevações incluem a direção.
    /// </summary>
    public static IReadOnlyList<GridBasedView> CreateFromGrid(
        GridSystem grid,
        double elevationDepthMm = DefaultElevationDepthMm,
        double planDepthMm = DefaultPlanDepthMm)
    {
        ArgumentNullException.ThrowIfNull(grid);

        if (!double.IsFinite(elevationDepthMm) || elevationDepthMm <= 0)
        {
            throw new ArgumentException("A profundidade das elevações deve ser maior que zero.");
        }

        if (!double.IsFinite(planDepthMm) || planDepthMm <= 0)
        {
            throw new ArgumentException("A profundidade das plantas deve ser maior que zero.");
        }

        var views = new List<GridBasedView> { CreatePlanView() };

        foreach (var level in grid.Levels)
        {
            views.Add(new GridBasedView(
                $"Planta {level.Label}",
                GridViewKind.LevelPlan,
                level.Label,
                level.ElevationMm,
                planDepthMm));
        }

        var xLabels = new HashSet<string>(grid.XAxes.Select(a => a.Label), StringComparer.Ordinal);
        var labelsCollide = grid.YAxes.Any(a => xLabels.Contains(a.Label));

        foreach (var axis in grid.XAxes)
        {
            var name = labelsCollide ? $"Elevação X {axis.Label}" : $"Elevação {axis.Label}";
            views.Add(new GridBasedView(name, GridViewKind.ElevationOnXAxis, axis.Label, axis.PositionMm, elevationDepthMm));
        }

        foreach (var axis in grid.YAxes)
        {
            var name = labelsCollide ? $"Elevação Y {axis.Label}" : $"Elevação {axis.Label}";
            views.Add(new GridBasedView(name, GridViewKind.ElevationOnYAxis, axis.Label, axis.PositionMm, elevationDepthMm));
        }

        return views;
    }
}
