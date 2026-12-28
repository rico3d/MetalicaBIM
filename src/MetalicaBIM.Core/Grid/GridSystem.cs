namespace MetalicaBIM.Core.Grid;

/// <summary>
/// Grade ortogonal gerada a partir de eixos nas direções X e Y, com níveis em Z.
/// </summary>
public sealed class GridSystem
{
    public GridSystem(
        IReadOnlyList<GridAxis> xAxes,
        IReadOnlyList<GridAxis> yAxes,
        IReadOnlyList<GridLevel>? levels = null)
    {
        ArgumentNullException.ThrowIfNull(xAxes);
        ArgumentNullException.ThrowIfNull(yAxes);

        if (xAxes.Count == 0 || yAxes.Count == 0)
        {
            throw new ArgumentException("A grade precisa de pelo menos um eixo em cada direção.");
        }

        XAxes = xAxes.ToArray();
        YAxes = yAxes.ToArray();
        Levels = levels?.ToArray() ?? Array.Empty<GridLevel>();
    }

    /// <summary>Eixos verticais, distribuídos ao longo de X.</summary>
    public IReadOnlyList<GridAxis> XAxes { get; }

    /// <summary>Eixos horizontais, distribuídos ao longo de Y.</summary>
    public IReadOnlyList<GridAxis> YAxes { get; }

    /// <summary>Níveis horizontais (elevações em Z), exibidos como linhas horizontais nas elevações.</summary>
    public IReadOnlyList<GridLevel> Levels { get; }

    /// <summary>Extensão total entre o primeiro e o último eixo X, em milímetros.</summary>
    public double WidthMm => XAxes[^1].PositionMm - XAxes[0].PositionMm;

    /// <summary>Extensão total entre o primeiro e o último eixo Y, em milímetros.</summary>
    public double HeightMm => YAxes[^1].PositionMm - YAxes[0].PositionMm;
}
