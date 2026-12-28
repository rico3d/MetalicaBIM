using System.Globalization;
using System.Text;

namespace MetalicaBIM.Core.Grid;

/// <summary>
/// Gera uma grade ortogonal uniforme (eixos X/Y e níveis Z) a partir de uma definição.
/// </summary>
public static class GridGenerator
{
    public const int MaxAxisCount = 200;
    public const int MaxLevelCount = 200;
    public const double MaxSpacingMm = 1_000_000;

    public static GridSystem Generate(GridDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        ValidateCount(definition.XCount, "X");
        ValidateCount(definition.YCount, "Y");
        ValidateSpacing(definition.XSpacingMm, "X");
        ValidateSpacing(definition.YSpacingMm, "Y");

        if (definition.LevelCount < 1 || definition.LevelCount > MaxLevelCount)
        {
            throw new ArgumentException(
                $"A quantidade de níveis deve estar entre 1 e {MaxLevelCount}.");
        }

        if (!double.IsFinite(definition.LevelBaseMm))
        {
            throw new ArgumentException("A elevação base dos níveis deve ser um número válido, em milímetros.");
        }

        if (!double.IsFinite(definition.LevelSpacingMm) || definition.LevelSpacingMm <= 0 || definition.LevelSpacingMm > MaxSpacingMm)
        {
            throw new ArgumentException(
                $"O espaçamento entre níveis deve ser maior que zero e no máximo {MaxSpacingMm.ToString("N0", CultureInfo.GetCultureInfo("pt-BR"))} mm.");
        }

        var xLabels = ExpandLabels(definition.XStartLabel, definition.XCount, "X");
        var yLabels = ExpandLabels(definition.YStartLabel, definition.YCount, "Y");

        var xAxes = BuildAxes(xLabels, definition.XSpacingMm);
        var yAxes = BuildAxes(yLabels, definition.YSpacingMm);
        var levels = BuildLevels(definition);

        return new GridSystem(xAxes, yAxes, levels);
    }

    private static void ValidateCount(int count, string direction)
    {
        if (count < 1 || count > MaxAxisCount)
        {
            throw new ArgumentException(
                $"A quantidade de eixos {direction} deve estar entre 1 e {MaxAxisCount}.");
        }
    }

    private static void ValidateSpacing(double spacingMm, string direction)
    {
        if (double.IsNaN(spacingMm) || double.IsInfinity(spacingMm) || spacingMm <= 0 || spacingMm > MaxSpacingMm)
        {
            throw new ArgumentException(
                $"O espaçamento dos eixos {direction} deve ser maior que zero e no máximo {MaxSpacingMm.ToString("N0", CultureInfo.GetCultureInfo("pt-BR"))} mm.");
        }
    }

    private static GridAxis[] BuildAxes(IReadOnlyList<string> labels, double spacingMm)
    {
        var axes = new GridAxis[labels.Count];
        for (var i = 0; i < labels.Count; i++)
        {
            axes[i] = new GridAxis(labels[i], i * spacingMm);
        }

        return axes;
    }

    private static GridLevel[] BuildLevels(GridDefinition definition)
    {
        var levels = new GridLevel[definition.LevelCount];
        for (var i = 0; i < levels.Length; i++)
        {
            levels[i] = new GridLevel($"N{i}", definition.LevelBaseMm + i * definition.LevelSpacingMm);
        }

        return levels;
    }

    /// <summary>
    /// Expande o rótulo inicial em uma sequência numérica ("1", "2", ...) ou alfabética ("A", "B", ..., "Z", "AA").
    /// </summary>
    public static IReadOnlyList<string> ExpandLabels(string startLabel, int count, string direction = "X")
    {
        var trimmed = (startLabel ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException($"Informe o rótulo inicial dos eixos {direction} (ex.: 1 ou A).");
        }

        if (trimmed.All(char.IsAsciiDigit))
        {
            if (!int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var start))
            {
                throw new ArgumentException($"O rótulo inicial dos eixos {direction} é inválido: \"{trimmed}\".");
            }

            var padWidth = trimmed.Length > 1 && trimmed[0] == '0' ? trimmed.Length : 0;
            var labels = new string[count];
            for (var i = 0; i < count; i++)
            {
                labels[i] = padWidth > 0
                    ? (start + i).ToString("D" + padWidth.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
                    : (start + i).ToString(CultureInfo.InvariantCulture);
            }

            return labels;
        }

        if (trimmed.All(char.IsAsciiLetter))
        {
            var index = 0;
            foreach (var c in trimmed.ToUpperInvariant())
            {
                index = checked(index * 26 + (c - 'A' + 1));
            }

            var labels = new string[count];
            for (var i = 0; i < count; i++)
            {
                labels[i] = ToAlphabeticLabel(index + i);
            }

            return labels;
        }

        throw new ArgumentException(
            $"O rótulo inicial dos eixos {direction} deve ser um número (ex.: 1) ou letras (ex.: A).");
    }

    private static string ToAlphabeticLabel(int value)
    {
        var builder = new StringBuilder();
        while (value > 0)
        {
            value--;
            builder.Insert(0, (char)('A' + value % 26));
            value /= 26;
        }

        return builder.ToString();
    }
}
