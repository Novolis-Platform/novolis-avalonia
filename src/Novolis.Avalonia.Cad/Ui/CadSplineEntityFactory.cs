using System.Numerics;
using Novolis.Cad.Primitives;
using Novolis.Math.Geometry;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadSplineEntityFactory
{
    internal static CadEntity FromFitPoints(IReadOnlyList<Vector3> fit, bool closed)
    {
        var points = fit.ToList();
        if (closed && points.Count >= 3)
            points[^1] = points[0];

        var (degree, controls, knots, weights) = NurbsCurve.FromFitPoints(points);
        return new CadEntity
        {
            Name = "Spline",
            Kind = "spline",
            Degree = degree,
            ControlPoints = controls.Select(CadVec.From).ToList(),
            Knots = knots,
            Weights = weights,
            FitPoints = points.Select(CadVec.From).ToList(),
            Closed = closed,
            Periodic = closed,
            Normal = [0f, 1f, 0f],
        };
    }
}