using System.Numerics;
using Avalonia;

namespace Novolis.Avalonia.Cad.Ui;

internal readonly struct CadDraftPlanGridBounds
{
    public float Step { get; init; }
    public double StartX { get; init; }
    public double StartZ { get; init; }
    public double MinX { get; init; }
    public double MaxX { get; init; }
    public double MinZ { get; init; }
    public double MaxZ { get; init; }

    internal static CadDraftPlanGridBounds Compute(
        double width,
        double height,
        float gridStep,
        Func<Point, Vector3> screenToWorld)
    {
        var step = System.Math.Max(0.05f, gridStep);
        var topLeft = screenToWorld(new Point(0, 0));
        var bottomRight = screenToWorld(new Point(width, height));
        var minX = System.Math.Min(topLeft.X, bottomRight.X);
        var maxX = System.Math.Max(topLeft.X, bottomRight.X);
        var minZ = System.Math.Min(topLeft.Z, bottomRight.Z);
        var maxZ = System.Math.Max(topLeft.Z, bottomRight.Z);
        return new CadDraftPlanGridBounds
        {
            Step = step,
            StartX = System.Math.Floor(minX / step) * step,
            StartZ = System.Math.Floor(minZ / step) * step,
            MinX = minX,
            MaxX = maxX,
            MinZ = minZ,
            MaxZ = maxZ,
        };
    }
}