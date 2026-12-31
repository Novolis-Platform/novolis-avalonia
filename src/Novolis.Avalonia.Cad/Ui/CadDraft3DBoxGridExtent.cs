namespace Novolis.Avalonia.Cad.Ui;

internal static class CadDraft3DBoxGridExtent
{
    internal const float MaxExtent = 240f;

    internal static float Compute(float orbitDistance, float gridStep, float? modelHalfExtent = null)
    {
        var step = MathF.Max(0.05f, gridStep);
        var fromCamera = MathF.Max(8f, MathF.Ceiling(orbitDistance * 0.85f / step) * step);
        var extent = fromCamera;
        if (modelHalfExtent is float half && half > 0f)
        {
            var fromModel = MathF.Max(8f, MathF.Ceiling((half + step * 4f) / step) * step);
            extent = MathF.Max(extent, fromModel);
        }

        return System.Math.Min(extent, MaxExtent);
    }
}
