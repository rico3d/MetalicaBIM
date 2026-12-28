namespace MetalicaBIM.Web.Viewer;

// DTOs com propriedades em camelCase para coincidir exatamente com os contratos
// TypeScript do viewer (web/viewer/src/types.ts), independentemente da política
// de serialização usada pelo Blazor JS interop.

public sealed record ProfileDto(
    string designation,
    double depth,
    double flangeWidth,
    double webThickness,
    double flangeThickness);

public sealed record AxisDto(string label, double pos);

public sealed record LevelDto(string label, double elevation);

public sealed record GridDto(
    IReadOnlyList<AxisDto> xAxes,
    IReadOnlyList<AxisDto> yAxes,
    IReadOnlyList<LevelDto> levels);

public sealed record ColumnDto(
    string mark,
    double x,
    double y,
    double @base,
    double top,
    ProfileDto profile);

public sealed record BeamDto(
    string mark,
    double sx,
    double sy,
    double sz,
    double ex,
    double ey,
    double ez,
    ProfileDto profile);

public sealed record ModelDto(
    IReadOnlyList<ColumnDto> columns,
    IReadOnlyList<BeamDto> beams);

public sealed record ActiveViewDto(
    string kind,
    string? axisLabel,
    double? axisPosition,
    double? depth);

public sealed record ViewerStateDto(
    GridDto? grid,
    ModelDto model,
    ActiveViewDto activeView,
    int gridRevision,
    int modelRevision);

public sealed class SnapSettingsDto
{
    public bool intersect { get; set; }

    public bool midpoint { get; set; }

    public bool nearest { get; set; }

    public bool free { get; set; }
}
