using System.Windows.Media;
using System.Windows.Media.Media3D;
using MetalicaBIM.Core.Profiles;

namespace MetalicaBIM.App.Rendering;

/// <summary>
/// Fábrica de malhas 3D para primitivas e perfis estruturais.
/// </summary>
public static class MeshFactory
{
    /// <summary>Cria a malha de uma caixa alinhada aos eixos, com normais por face.</summary>
    public static MeshGeometry3D CreateBox(Point3D min, Point3D max)
    {
        var positions = new Point3DCollection();
        var normals = new Vector3DCollection();
        var indices = new Int32Collection();

        AppendBox(positions, normals, indices, min, max);

        var mesh = new MeshGeometry3D
        {
            Positions = positions,
            Normals = normals,
            TriangleIndices = indices,
        };
        mesh.Freeze();
        return mesh;
    }

    /// <summary>
    /// Cria a malha de um perfil I (série W/HP, cantos vivos) ao longo do eixo X local,
    /// de x = 0 até x = <paramref name="lengthMm"/>; o topo da seção fica em z = 0 e a
    /// profundidade se estende para baixo (z negativo), centrada em y = 0.
    /// </summary>
    public static MeshGeometry3D CreateIBeam(double lengthMm, SteelProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (lengthMm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(lengthMm), "O comprimento do perfil deve ser maior que zero.");
        }

        var halfBf = profile.FlangeWidthMm / 2.0;
        var halfTw = profile.WebThicknessMm / 2.0;
        var depth = profile.DepthMm;
        var tf = profile.FlangeThicknessMm;

        var positions = new Point3DCollection();
        var normals = new Vector3DCollection();
        var indices = new Int32Collection();

        // Mesa superior: z de -tf até 0.
        AppendBox(positions, normals, indices,
            new Point3D(0, -halfBf, -tf),
            new Point3D(lengthMm, halfBf, 0));

        // Alma: z de -(d - tf) até -tf.
        AppendBox(positions, normals, indices,
            new Point3D(0, -halfTw, -(depth - tf)),
            new Point3D(lengthMm, halfTw, -tf));

        // Mesa inferior: z de -d até -(d - tf).
        AppendBox(positions, normals, indices,
            new Point3D(0, -halfBf, -depth),
            new Point3D(lengthMm, halfBf, -(depth - tf)));

        var mesh = new MeshGeometry3D
        {
            Positions = positions,
            Normals = normals,
            TriangleIndices = indices,
        };
        mesh.Freeze();
        return mesh;
    }

    /// <summary>Cria um modelo 3D iluminado por material difuso (para peças da modelagem).</summary>
    public static GeometryModel3D CreateSolid(Point3D min, Point3D max, Color color)
    {
        var material = new DiffuseMaterial(new SolidColorBrush(color));
        material.Freeze();

        return new GeometryModel3D(CreateBox(min, max), material)
        {
            BackMaterial = material,
        };
    }

    /// <summary>Cria um modelo 3D com cor constante, sem depender de iluminação (para eixos de grade).</summary>
    public static GeometryModel3D CreateEmissive(Point3D min, Point3D max, Color color)
    {
        var material = new EmissiveMaterial(new SolidColorBrush(color));
        material.Freeze();

        return new GeometryModel3D(CreateBox(min, max), material)
        {
            BackMaterial = material,
        };
    }

    private static void AppendBox(
        Point3DCollection positions,
        Vector3DCollection normals,
        Int32Collection indices,
        Point3D min,
        Point3D max)
    {
        AddFace(positions, normals, indices, new Vector3D(-1, 0, 0),
            new Point3D(min.X, min.Y, min.Z),
            new Point3D(min.X, min.Y, max.Z),
            new Point3D(min.X, max.Y, max.Z),
            new Point3D(min.X, max.Y, min.Z));

        AddFace(positions, normals, indices, new Vector3D(1, 0, 0),
            new Point3D(max.X, min.Y, min.Z),
            new Point3D(max.X, max.Y, min.Z),
            new Point3D(max.X, max.Y, max.Z),
            new Point3D(max.X, min.Y, max.Z));

        AddFace(positions, normals, indices, new Vector3D(0, -1, 0),
            new Point3D(min.X, min.Y, min.Z),
            new Point3D(max.X, min.Y, min.Z),
            new Point3D(max.X, min.Y, max.Z),
            new Point3D(min.X, min.Y, max.Z));

        AddFace(positions, normals, indices, new Vector3D(0, 1, 0),
            new Point3D(min.X, max.Y, min.Z),
            new Point3D(min.X, max.Y, max.Z),
            new Point3D(max.X, max.Y, max.Z),
            new Point3D(max.X, max.Y, min.Z));

        AddFace(positions, normals, indices, new Vector3D(0, 0, -1),
            new Point3D(min.X, min.Y, min.Z),
            new Point3D(min.X, max.Y, min.Z),
            new Point3D(max.X, max.Y, min.Z),
            new Point3D(max.X, min.Y, min.Z));

        AddFace(positions, normals, indices, new Vector3D(0, 0, 1),
            new Point3D(min.X, min.Y, max.Z),
            new Point3D(max.X, min.Y, max.Z),
            new Point3D(max.X, max.Y, max.Z),
            new Point3D(min.X, max.Y, max.Z));
    }

    private static void AddFace(
        Point3DCollection positions,
        Vector3DCollection normals,
        Int32Collection indices,
        Vector3D normal,
        Point3D p0,
        Point3D p1,
        Point3D p2,
        Point3D p3)
    {
        var baseIndex = positions.Count;
        positions.Add(p0);
        positions.Add(p1);
        positions.Add(p2);
        positions.Add(p3);

        for (var i = 0; i < 4; i++)
        {
            normals.Add(normal);
        }

        indices.Add(baseIndex);
        indices.Add(baseIndex + 1);
        indices.Add(baseIndex + 2);
        indices.Add(baseIndex);
        indices.Add(baseIndex + 2);
        indices.Add(baseIndex + 3);
    }
}
