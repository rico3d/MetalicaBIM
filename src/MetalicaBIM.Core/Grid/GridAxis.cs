namespace MetalicaBIM.Core.Grid;

/// <summary>
/// Um eixo de grade em uma das direções da planta.
/// </summary>
/// <param name="Label">Rótulo exibido na bolha do eixo (ex.: "1", "A").</param>
/// <param name="PositionMm">Posição do eixo em milímetros, a partir da origem.</param>
public sealed record GridAxis(string Label, double PositionMm);
