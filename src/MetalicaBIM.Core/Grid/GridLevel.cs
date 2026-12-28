namespace MetalicaBIM.Core.Grid;

/// <summary>
/// Nível horizontal da grade (elevação em Z). Ex.: N0 em 0 mm, N1 em 3000 mm.
/// </summary>
public sealed record GridLevel(string Label, double ElevationMm);
