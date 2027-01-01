using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Novolis.Avalonia.Cad.Services;
using Novolis.Math.Geometry;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadToolPreviewPainter
{
    internal static void Draw(
        DrawingContext context,
        Func<Vector3, Point> worldToScreen,
        double pixelsPerMeter,
        CadToolKind activeTool,
        IReadOnlyList<Vector3> points,
        Vector3? hover,
        bool closeSplineHint,
        float drawElevation)
    {
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(200, 120, 200, 255)), 1.5, dashStyle: DashStyle.Dash);
        var closePen = new Pen(new SolidColorBrush(Color.FromArgb(220, 80, 220, 140)), 2);

        if (activeTool == CadToolKind.Spline && points.Count > 0)
        {
            DrawSplinePreview(context, worldToScreen, points, hover, closeSplineHint, drawElevation, pen, closePen);
            return;
        }

        if (activeTool == CadToolKind.Polyline && points.Count > 0)
        {
            DrawPolylinePreview(context, worldToScreen, points, hover, closeSplineHint, drawElevation, pen, closePen);
            return;
        }

        if (points.Count == 0 || hover is null)
            return;

        if (activeTool == CadToolKind.Arc)
        {
            DrawArcPreview(context, worldToScreen, pixelsPerMeter, points, ApplyElevation(hover.Value, drawElevation), pen);
            return;
        }

        DrawPrimitivePreview(context, worldToScreen, pixelsPerMeter, activeTool, points[0], ApplyElevation(hover.Value, drawElevation), pen);
    }

    private static void DrawSplinePreview(
        DrawingContext context,
        Func<Vector3, Point> worldToScreen,
        IReadOnlyList<Vector3> points,
        Vector3? hover,
        bool closeSplineHint,
        float drawElevation,
        Pen pen,
        Pen closePen)
    {
        var previewWorld = hover is { } h
            ? (closeSplineHint ? points.Append(points[0]).ToList() : points.Append(ApplyElevation(h, drawElevation)).ToList())
            : points;
        if (previewWorld.Count >= 2)
        {
            var (degree, controls, knots, weights) = NurbsCurve.FromFitPoints(previewWorld);
            var samples = NurbsCurve.Tessellate(degree, controls, knots, weights, 48);
            var usePen = closeSplineHint ? closePen : pen;
            for (var i = 1; i < samples.Length; i++)
                context.DrawLine(usePen, worldToScreen(samples[i - 1]), worldToScreen(samples[i]));
        }

        foreach (var p in points)
        {
            var s = worldToScreen(p);
            context.DrawEllipse(Brushes.DeepSkyBlue, null, s, 3.5, 3.5);
        }

        if (points.Count > 0)
        {
            var first = worldToScreen(points[0]);
            var r = System.Math.Max(6, 10);
            context.DrawEllipse(null, closeSplineHint ? closePen : pen, first, r, r);
        }
    }

    private static void DrawPolylinePreview(
        DrawingContext context,
        Func<Vector3, Point> worldToScreen,
        IReadOnlyList<Vector3> points,
        Vector3? hover,
        bool closeHint,
        float drawElevation,
        Pen pen,
        Pen closePen)
    {
        var preview = hover is { } h
            ? (closeHint ? points.Append(points[0]).ToList() : points.Append(ApplyElevation(h, drawElevation)).ToList())
            : points;
        var usePen = closeHint ? closePen : pen;
        for (var i = 1; i < preview.Count; i++)
            context.DrawLine(usePen, worldToScreen(preview[i - 1]), worldToScreen(preview[i]));
        foreach (var p in points)
            context.DrawEllipse(Brushes.DeepSkyBlue, null, worldToScreen(p), 3.5, 3.5);
    }

    private static void DrawArcPreview(
        DrawingContext context,
        Func<Vector3, Point> worldToScreen,
        double pixelsPerMeter,
        IReadOnlyList<Vector3> points,
        Vector3 hover,
        Pen pen)
    {
        var c = worldToScreen(points[0]);
        var radiusWorld = points.Count >= 2 ? points[1] : hover;
        var r = Vector3.Distance(new Vector3(points[0].X, 0, points[0].Z), new Vector3(radiusWorld.X, 0, radiusWorld.Z)) * pixelsPerMeter;
        context.DrawEllipse(null, pen, c, r, r);
        context.DrawLine(pen, c, worldToScreen(radiusWorld));
        if (points.Count >= 2)
            context.DrawLine(pen, c, worldToScreen(hover));
    }

    private static void DrawPrimitivePreview(
        DrawingContext context,
        Func<Vector3, Point> worldToScreen,
        double pixelsPerMeter,
        CadToolKind activeTool,
        Vector3 a,
        Vector3 b,
        Pen pen)
    {
        switch (activeTool)
        {
            case CadToolKind.Line:
                context.DrawLine(pen, worldToScreen(a), worldToScreen(b));
                break;
            case CadToolKind.Circle:
            {
                var c = worldToScreen(a);
                var r = Vector3.Distance(new Vector3(a.X, 0, a.Z), new Vector3(b.X, 0, b.Z)) * pixelsPerMeter;
                context.DrawEllipse(null, pen, c, r, r);
                break;
            }
            case CadToolKind.Rect:
                DrawRectPreview(context, worldToScreen, a, b, pen);
                break;
        }
    }

    private static void DrawRectPreview(DrawingContext context, Func<Vector3, Point> worldToScreen, Vector3 a, Vector3 b, Pen pen)
    {
        var p0 = worldToScreen(a);
        var p1 = worldToScreen(new Vector3(b.X, a.Y, a.Z));
        var p2 = worldToScreen(b);
        var p3 = worldToScreen(new Vector3(a.X, a.Y, b.Z));
        context.DrawLine(pen, p0, p1);
        context.DrawLine(pen, p1, p2);
        context.DrawLine(pen, p2, p3);
        context.DrawLine(pen, p3, p0);
    }

    private static Vector3 ApplyElevation(Vector3 world, float drawElevation) =>
        new(world.X, drawElevation, world.Z);
}