using System.Numerics;
using Avalonia;
using Avalonia.Media;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadDraftPlanGridPainter
{
    internal static void Draw(
        DrawingContext context,
        double width,
        double height,
        float gridStep,
        Func<Point, Vector3> screenToWorld,
        Func<Vector3, Point> worldToScreen)
    {
        var bounds = CadDraftPlanGridBounds.Compute(width, height, gridStep, screenToWorld);
        DrawGridLines(context, bounds, worldToScreen);
    }

    private static void DrawGridLines(DrawingContext context, CadDraftPlanGridBounds bounds, Func<Vector3, Point> worldToScreen)
    {
        const int majorEvery = 5;
        var minor = new Pen(new SolidColorBrush(Color.FromRgb(40, 44, 50)), 1);
        var major = new Pen(new SolidColorBrush(Color.FromRgb(55, 60, 70)), 1);
        var axis = new Pen(new SolidColorBrush(Color.FromRgb(90, 120, 160)), 1.5);

        DrawParallelLines(
            context,
            bounds.StartX,
            bounds.MaxX,
            bounds.Step,
            majorEvery,
            axis,
            major,
            minor,
            bounds.MinZ,
            bounds.MaxZ,
            worldToScreen,
            vertical: true);
        DrawParallelLines(
            context,
            bounds.StartZ,
            bounds.MaxZ,
            bounds.Step,
            majorEvery,
            axis,
            major,
            minor,
            bounds.MinX,
            bounds.MaxX,
            worldToScreen,
            vertical: false);
    }

    private static void DrawParallelLines(
        DrawingContext context,
        double start,
        double max,
        float step,
        int majorEvery,
        Pen axis,
        Pen major,
        Pen minor,
        double fixedMin,
        double fixedMax,
        Func<Vector3, Point> worldToScreen,
        bool vertical)
    {
        for (var v = start; v <= max + step; v += step)
        {
            var i = (int)System.Math.Round(v / step);
            var pen = System.Math.Abs(v) < step * 0.01 ? axis : (i % majorEvery == 0 ? major : minor);
            Point a;
            Point b;
            if (vertical)
            {
                a = worldToScreen(new Vector3((float)v, 0, (float)fixedMin));
                b = worldToScreen(new Vector3((float)v, 0, (float)fixedMax));
            }
            else
            {
                a = worldToScreen(new Vector3((float)fixedMin, 0, (float)v));
                b = worldToScreen(new Vector3((float)fixedMax, 0, (float)v));
            }

            context.DrawLine(pen, a, b);
        }
    }
}