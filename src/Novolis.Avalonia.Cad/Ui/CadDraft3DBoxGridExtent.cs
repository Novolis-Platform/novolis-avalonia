namespace Novolis.Avalonia.Cad.Ui;

internal static class CadDraft3DBoxGridExtent
{
    internal static float Compute(float orbitDistance, float gridStep)
    {
        var step = MathF.Max(0.05f, gridStep);
        var extent = MathF.Max(8f, MathF.Ceiling(orbitDistance * 0.85f / step) * step);
        return System.Math.Min(extent, 40f);
    }
}