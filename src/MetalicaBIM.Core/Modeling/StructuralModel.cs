using MetalicaBIM.Core.Profiles;

namespace MetalicaBIM.Core.Modeling;

/// <summary>
/// Modelo estrutural em memória: coleção de colunas e vigas com marcas sequenciais
/// automáticas (C1, C2... e V1, V2...).
/// </summary>
public sealed class StructuralModel
{
    private readonly List<Column> _columns = new();
    private readonly List<Beam> _beams = new();
    private int _nextColumnNumber = 1;
    private int _nextBeamNumber = 1;

    /// <summary>Disparado sempre que o conteúdo do modelo muda.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<Column> Columns => _columns;

    public IReadOnlyList<Beam> Beams => _beams;

    public int Count => _columns.Count + _beams.Count;

    public Column AddColumn(
        SteelProfile profile,
        double x,
        double y,
        double baseElevationMm,
        double topElevationMm)
    {
        ArgumentNullException.ThrowIfNull(profile);
        RequireFinite(x, "A posição X da coluna");
        RequireFinite(y, "A posição Y da coluna");
        RequireFinite(baseElevationMm, "A elevação da base da coluna");
        RequireFinite(topElevationMm, "A elevação do topo da coluna");

        if (topElevationMm <= baseElevationMm)
        {
            throw new ArgumentException("A elevação do topo da coluna deve ser maior que a da base.");
        }

        var column = new Column(
            Guid.NewGuid(),
            $"C{_nextColumnNumber++}",
            profile,
            x,
            y,
            baseElevationMm,
            topElevationMm);

        _columns.Add(column);
        Changed?.Invoke(this, EventArgs.Empty);
        return column;
    }

    /// <summary>Cria uma viga horizontal com topo na elevação informada.</summary>
    public Beam AddBeam(
        SteelProfile profile,
        double startX,
        double startY,
        double endX,
        double endY,
        double topElevationMm)
    {
        ArgumentNullException.ThrowIfNull(profile);
        RequireFinite(topElevationMm, "A elevação do topo da viga");

        return AddBeam(profile, startX, startY, topElevationMm, endX, endY, topElevationMm);
    }

    /// <summary>
    /// Cria uma viga entre dois pontos 3D (a linha superior da seção passa por eles).
    /// </summary>
    public Beam AddBeam(
        SteelProfile profile,
        double startX,
        double startY,
        double startZ,
        double endX,
        double endY,
        double endZ)
    {
        ArgumentNullException.ThrowIfNull(profile);
        RequireFinite(startX, "A posição X inicial da viga");
        RequireFinite(startY, "A posição Y inicial da viga");
        RequireFinite(startZ, "A elevação Z inicial da viga");
        RequireFinite(endX, "A posição X final da viga");
        RequireFinite(endY, "A posição Y final da viga");
        RequireFinite(endZ, "A elevação Z final da viga");

        var dx = endX - startX;
        var dy = endY - startY;
        var dz = endZ - startZ;
        if (Math.Sqrt(dx * dx + dy * dy + dz * dz) < 1e-6)
        {
            throw new ArgumentException("A viga precisa de dois pontos distintos.");
        }

        var beam = new Beam(
            Guid.NewGuid(),
            $"V{_nextBeamNumber++}",
            profile,
            startX,
            startY,
            startZ,
            endX,
            endY,
            endZ);

        _beams.Add(beam);
        Changed?.Invoke(this, EventArgs.Empty);
        return beam;
    }

    public void Clear()
    {
        if (_columns.Count == 0 && _beams.Count == 0)
        {
            return;
        }

        _columns.Clear();
        _beams.Clear();
        _nextColumnNumber = 1;
        _nextBeamNumber = 1;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static void RequireFinite(double value, string description)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentException($"{description} deve ser um número válido.");
        }
    }
}
