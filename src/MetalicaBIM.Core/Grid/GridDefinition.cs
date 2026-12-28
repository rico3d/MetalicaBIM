namespace MetalicaBIM.Core.Grid;

/// <summary>
/// Parâmetros de entrada para gerar uma grade ortogonal uniforme e seus níveis (Z).
/// </summary>
public sealed record GridDefinition
{
    /// <summary>Valores iniciais usados pela interface.</summary>
    public static GridDefinition Default { get; } = new()
    {
        XCount = 4,
        XSpacingMm = 6000,
        XStartLabel = "1",
        YCount = 3,
        YSpacingMm = 5000,
        YStartLabel = "A",
        LevelCount = 2,
        LevelBaseMm = 0,
        LevelSpacingMm = 3000,
    };

    public int XCount { get; init; }

    public double XSpacingMm { get; init; }

    public string XStartLabel { get; init; } = "1";

    public int YCount { get; init; }

    public double YSpacingMm { get; init; }

    public string YStartLabel { get; init; } = "A";

    /// <summary>Quantidade de níveis (ex.: 2 = N0 e N1).</summary>
    public int LevelCount { get; init; } = 2;

    /// <summary>Elevação do primeiro nível, em milímetros.</summary>
    public double LevelBaseMm { get; init; }

    /// <summary>Espaçamento vertical entre níveis, em milímetros.</summary>
    public double LevelSpacingMm { get; init; } = 3000;
}
