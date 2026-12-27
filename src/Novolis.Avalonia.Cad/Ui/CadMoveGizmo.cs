using Avalonia;
using Avalonia.Media;
using System.Numerics;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Cinema 4D-style RGB move handles for a marked selection.</summary>
internal static class CadMoveGizmo
{
    public const float LengthPixels = 78f;
    private const float HitPixels = 10f;

    private static readonly IPen XPen = new Pen(new SolidColorBrush(Color.FromRgb(232, 72, 72)), 2.4);
    private static readonly IPen YPen = new Pen(new SolidColorBrush(Color.FromRgb(88, 196, 96)), 2.4);
    private static readonly IPen ZPen = new Pen(new SolidColorBrush(Color.FromRgb(72, 132, 232)), 2.4);
    private static readonly IPen HoverPen = new Pen(new SolidColorBrush(Color.FromRgb(255, 220, 96)), 3.2);
    private static readonly IBrush OriginFill = new SolidColorBrush(Color.FromRgb(255, 220, 96));

    public static void Draw3D(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        Vector3 origin,
        CadMoveAxis hover,
        Func<Matrix4x4, Size, Vector3, Point?> project)
    {
        if (project(vp, size, origin) is not { } start)
            return;
        DrawAxis3D(context, vp, size, origin, Vector3.UnitX, CadMoveAxis.X, hover, project, start);
        DrawAxis3D(context, vp, size, origin, Vector3.UnitY, CadMoveAxis.Y, hover, project, start);
        DrawAxis3D(context, vp, size, origin, Vector3.UnitZ, CadMoveAxis.Z, hover, project, start);
        context.DrawEllipse(OriginFill, null, start, 4, 4);
    }

    public static CadMoveAxis Hit3D(
        Point screen,
        Matrix4x4 vp,
        Size size,
        Vector3 origin,
        Func<Matrix4x4, Size, Vector3, Point?> project)
    {
        var best = CadMoveAxis.None;
        var bestDist = HitPixels;
        TryHit3D(screen, vp, size, origin, Vector3.UnitX, CadMoveAxis.X, project, ref best, ref bestDist);
        TryHit3D(screen, vp, size, origin, Vector3.UnitY, CadMoveAxis.Y, project, ref best, ref bestDist);
        TryHit3D(screen, vp, size, origin, Vector3.UnitZ, CadMoveAxis.Z, project, ref best, ref bestDist);
        return best;
    }

    public static void DrawPlan(DrawingContext context, Point origin, CadMoveAxis hover)
    {
        DrawPlanAxis(context, origin, new Point(LengthPixels, 0), CadMoveAxis.X, hover);
        DrawPlanAxis(context, origin, new Point(0, -LengthPixels), CadMoveAxis.Z, hover);
        context.DrawEllipse(OriginFill, null, origin, 4, 4);
    }

    public static CadMoveAxis HitPlan(Point screen, Point origin)
    {
        var xDist = DistanceToSegment(screen, origin, origin + new Point(LengthPixels, 0));
        var zDist = DistanceToSegment(screen, origin, origin + new Point(0, -LengthPixels));
        if (xDist <= HitPixels && xDist <= zDist)
            return CadMoveAxis.X;
        if (zDist <= HitPixels)
            return CadMoveAxis.Z;
        return CadMoveAxis.None;
    }

    public static Vector3 AxisVector(CadMoveAxis axis) => axis switch
    {
        CadMoveAxis.X => Vector3.UnitX,
        CadMoveAxis.Y => Vector3.UnitY,
        CadMoveAxis.Z => Vector3.UnitZ,
        _ => Vector3.Zero,
    };

    private static void DrawAxis3D(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        Vector3 origin,
        Vector3 axis,
        CadMoveAxis kind,
        CadMoveAxis hover,
        Func<Matrix4x4, Size, Vector3, Point?> project,
        Point start)
    {
        if (!TryAxisEnd(vp, size, origin, axis, project, start, out var end))
            return;
        var pen = hover == kind ? HoverPen : PenFor(kind);
        context.DrawLine(pen, start, end);
        DrawArrow(context, pen, start, end);
    }

    private static void TryHit3D(
        Point screen,
        Matrix4x4 vp,
        Size size,
        Vector3 origin,
        Vector3 axis,
        CadMoveAxis kind,
        Func<Matrix4x4, Size, Vector3, Point?> project,
        ref CadMoveAxis best,
        ref float bestDist)
    {
        if (project(vp, size, origin) is not { } start
            || !TryAxisEnd(vp, size, origin, axis, project, start, out var end))
            return;
        var dist = DistanceToSegment(screen, start, end);
        if (dist > bestDist)
            return;
        bestDist = dist;
        best = kind;
    }

    private static bool TryAxisEnd(
        Matrix4x4 vp,
        Size size,
        Vector3 origin,
        Vector3 axis,
        Func<Matrix4x4, Size, Vector3, Point?> project,
        Point start,
        out Point end)
    {
        end = default;
        if (project(vp, size, origin + axis) is not { } unit)
            return false;
        var dx = unit.X - start.X;
        var dy = unit.Y - start.Y;
        var len = System.Math.Sqrt(dx * dx + dy * dy);
        if (len < 4)
            return false;
        end = new Point(start.X + dx / len * LengthPixels, start.Y + dy / len * LengthPixels);
        return true;
    }

    private static void DrawPlanAxis(DrawingContext context, Point origin, Point delta, CadMoveAxis kind, CadMoveAxis hover)
    {
        var end = origin + delta;
        var pen = hover == kind ? HoverPen : PenFor(kind);
        context.DrawLine(pen, origin, end);
        DrawArrow(context, pen, origin, end);
    }

    private static void DrawArrow(DrawingContext context, IPen pen, Point start, Point end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var len = System.Math.Sqrt(dx * dx + dy * dy);
        if (len < 1)
            return;
        var ux = dx / len;
        var uy = dy / len;
        var left = new Point(end.X - ux * 10 - uy * 5, end.Y - uy * 10 + ux * 5);
        var right = new Point(end.X - ux * 10 + uy * 5, end.Y - uy * 10 - ux * 5);
        context.DrawLine(pen, end, left);
        context.DrawLine(pen, end, right);
    }

    private static IPen PenFor(CadMoveAxis axis) => axis switch
    {
        CadMoveAxis.X => XPen,
        CadMoveAxis.Y => YPen,
        _ => ZPen,
    };

    private static float DistanceToSegment(Point p, Point a, Point b)
    {
        var abx = b.X - a.X;
        var aby = b.Y - a.Y;
        var apx = p.X - a.X;
        var apy = p.Y - a.Y;
        var denom = abx * abx + aby * aby;
        var t = denom <= 1e-6 ? 0 : System.Math.Clamp((apx * abx + apy * aby) / denom, 0, 1);
        var dx = p.X - (a.X + abx * t);
        var dy = p.Y - (a.Y + aby * t);
        return (float)System.Math.Sqrt(dx * dx + dy * dy);
    }
}
