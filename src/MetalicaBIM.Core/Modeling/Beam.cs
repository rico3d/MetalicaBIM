using MetalicaBIM.Core.Profiles;

namespace MetalicaBIM.Core.Modeling;

/// <summary>
/// Viga entre dois pontos 3D. A linha superior da seção (topo) passa por
/// (StartX, StartY, StartZ) e (EndX, EndY, EndZ); a seção se estende para baixo
/// a partir dessa linha, perpendicularmente ao eixo da viga.
/// Para vigas horizontais, StartZ = EndZ = elevação do topo.
/// </summary>
public sealed record Beam(
    Guid Id,
    string Mark,
    SteelProfile Profile,
    double StartX,
    double StartY,
    double StartZ,
    double EndX,
    double EndY,
    double EndZ)
{
    public double LengthMm => Math.Sqrt(
        (EndX - StartX) * (EndX - StartX) +
        (EndY - StartY) * (EndY - StartY) +
        (EndZ - StartZ) * (EndZ - StartZ));

    public double PlanLengthMm => Math.Sqrt(
        (EndX - StartX) * (EndX - StartX) +
        (EndY - StartY) * (EndY - StartY));

    /// <summary>Ângulo da projeção do eixo da viga no plano XY, em graus.</summary>
    public double AngleDegrees => Math.Atan2(EndY - StartY, EndX - StartX) * 180.0 / Math.PI;

    /// <summary>Maior elevação da linha superior (para vigas horizontais, o topo).</summary>
    public double TopElevationMm => Math.Max(StartZ, EndZ);

    /// <summary>Menor elevação da linha inferior (para vigas horizontais, topo - altura).</summary>
    public double BottomElevationMm => Math.Min(StartZ, EndZ) - Profile.DepthMm;
}
