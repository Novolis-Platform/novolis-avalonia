using System.Collections.Immutable;
using Novolis.Visual.Baking;
using Novolis.Visual.Definitions;

namespace Novolis.Avalonia.AssetStudio;

/// <summary>
/// Resolves custom map files or bakes procedural albedo and bump maps from
/// exposed pattern parameters.
/// </summary>
internal static class AssetStudioLookMapBaker
{
    public readonly record struct LookMaps(string? Albedo, string? Bump, string? Normal);

    public static string? TryWrite(MaterialValue material) =>
        TryWriteMaps(material).Albedo;

    public static LookMaps TryWriteMaps(MaterialValue material)
    {
        ArgumentNullException.ThrowIfNull(material);
        var albedo = Existing(material.AlbedoMap);
        var bump = Existing(material.BumpMap);
        var normal = Existing(material.NormalMap);
        if (albedo is not null || bump is not null || normal is not null)
        {
            if (albedo is null && material.Pattern >= 0.5 && material.PatternContrast > 0.001)
            {
                albedo = Bake(material, bump: false);
            }

            if (bump is null && material.ReliefMm > 0.001 && material.Pattern >= 0.5)
            {
                bump = Bake(material, bump: true);
            }

            return new LookMaps(albedo, bump, normal);
        }

        if (material.Pattern < 0.5 || material.PatternContrast <= 0.001)
        {
            return default;
        }

        return new LookMaps(
            Bake(material, bump: false),
            material.ReliefMm > 0.001 ? Bake(material, bump: true) : null,
            null);
    }

    private static string? Existing(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? path : null;

    private static string Bake(MaterialValue material, bool bump)
    {
        const int size = 256;
        var pixels = ImmutableArray.CreateBuilder<VisualRgba32>(size * size);
        var scale = global::System.Math.Max(material.PatternScaleMm, 0.25);
        var contrast = material.PatternContrast;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var u = x / (double)size;
                var v = y / (double)size;
                var mask = Sample(material.Pattern, u, v, scale);
                if (bump)
                {
                    var height = ToByte(1 - global::System.Math.Clamp(mask * contrast, 0, 1));
                    pixels.Add(new VisualRgba32(height, height, height, 255));
                    continue;
                }

                var mix = global::System.Math.Clamp(mask * contrast, 0, 1);
                pixels.Add(new VisualRgba32(
                    ToByte(Lerp(material.BaseColor.Red, material.PatternColor.Red, mix)),
                    ToByte(Lerp(material.BaseColor.Green, material.PatternColor.Green, mix)),
                    ToByte(Lerp(material.BaseColor.Blue, material.PatternColor.Blue, mix)),
                    255));
            }
        }

        var folder = Path.Combine(Path.GetTempPath(), "novolis-assetstudio-raylib");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(
            folder,
            $"{(bump ? "bump" : "map")}-{material.Pattern:0}-{scale:0.###}-{contrast:0.###}-{material.ReliefMm:0.###}-{Hash(material)}.png");
        if (!File.Exists(path))
        {
            File.WriteAllBytes(
                path,
                new VisualBakeImage
                {
                    Width = size,
                    Height = size,
                    Pixels = pixels.ToImmutable(),
                }.ToPng());
        }

        return path;
    }

    private static double Sample(double pattern, double u, double v, double scale)
    {
        var x = u * (48 / scale);
        var y = v * (48 / scale);
        return pattern switch
        {
            < 1.5 => Hash(x, y),
            < 2.5 => Weave(x, y),
            < 3.5 => Pore(x, y),
            < 4.5 => Brush(x, y),
            _ => Brick(x, y),
        };
    }

    private static double Brick(double x, double y)
    {
        var row = global::System.Math.Floor(y);
        var localX = x + ((row % 2) * 0.5);
        var fx = localX - global::System.Math.Floor(localX);
        var fy = y - row;
        const double mortar = 0.08;
        if (fx < mortar || fy < mortar)
        {
            return 1;
        }

        var chip = Hash(global::System.Math.Floor(localX), row) * 0.18;
        return chip;
    }

    private static double Weave(double x, double y)
    {
        var warp = 0.5 + (0.5 * global::System.Math.Sin(x * global::System.Math.PI * 2));
        var weft = 0.5 + (0.5 * global::System.Math.Sin(y * global::System.Math.PI * 2));
        return global::System.Math.Abs(warp - weft);
    }

    private static double Pore(double x, double y)
    {
        var n = Hash(global::System.Math.Floor(x * 3), global::System.Math.Floor(y * 3));
        var dx = (x * 3) - global::System.Math.Floor(x * 3) - 0.5;
        var dy = (y * 3) - global::System.Math.Floor(y * 3) - 0.5;
        var pit = global::System.Math.Max(0, 0.22 - global::System.Math.Sqrt((dx * dx) + (dy * dy)));
        return global::System.Math.Clamp((n * 0.35) + (pit * 3), 0, 1);
    }

    private static double Brush(double x, double y) =>
        0.5 + (0.5 * global::System.Math.Sin((x * 18) + (Hash(0, y) * 2)));

    private static double Hash(double x, double y)
    {
        var n = global::System.Math.Sin((x * 127.1) + (y * 311.7)) * 43758.5453;
        return n - global::System.Math.Floor(n);
    }

    private static int Hash(MaterialValue material) =>
        global::System.HashCode.Combine(
            material.BaseColor.Red,
            material.BaseColor.Green,
            material.BaseColor.Blue,
            material.PatternColor.Red,
            material.PatternColor.Green,
            material.PatternColor.Blue);

    private static double Lerp(double from, double to, double weight) =>
        from + ((to - from) * weight);

    private static byte ToByte(double value) =>
        (byte)global::System.Math.Clamp((int)global::System.Math.Round(value * 255), 0, 255);
}
