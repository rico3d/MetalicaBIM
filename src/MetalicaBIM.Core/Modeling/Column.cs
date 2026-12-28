using MetalicaBIM.Core.Profiles;

namespace MetalicaBIM.Core.Modeling;

/// <summary>
/// Coluna vertical posicionada em um ponto da planta, com base e topo em elevações distintas.
/// O topo da seção coincide com <see cref="TopElevationMm"/>.
/// </summary>
public sealed record Column(
    Guid Id,
    string Mark,
    SteelProfile Profile,
    double X,
    double Y,
    double BaseElevationMm,
    double TopElevationMm)
{
    public double HeightMm => TopElevationMm - BaseElevationMm;
}
