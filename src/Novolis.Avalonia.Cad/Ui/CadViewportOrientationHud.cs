using System.Numerics;
using Avalonia;
using Avalonia.Media;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Quiet axis triad and view caption for Plan and Draft 3D viewports.</summary>
internal static class CadViewportOrientationHud
{
    private const float AxisPixels = 26f;
    private const float MatchRadians = 0.06f;
    private const double LabelSize = 9;

    private static readonly IBrush CaptionBrush = new SolidColorBrush(Color.FromArgb(200, 186, 200, 214));
    private static readonly IBrush XBrush = new SolidColorBrush(Color.FromArgb(230, 232, 92, 92));
    private static readonly IBrush YBrush = new SolidColorBrush(Color.FromArgb(230, 108, 206, 116));
    private static readonly IBrush ZBrush = new SolidColorBrush(Color.FromArgb(230, 96, 148, 232));
    private static readonly Pen XPen = new(XBrush, 1.8);
    private static readonly Pen YPen = new(YBrush, 1.8);
    private static readonly Pen ZPen = new(ZBrush, 1.8);
    private static readonly IBrush OriginFill = new SolidColorBrush(Color.FromArgb(200, 210, 220, 230));
    private static readonly Typeface Face = new("Segoe UI, Consolas, monospace");

    public static string PlanCaption => "Plan  ·  XZ  ·  +Y up";

    public static string Draft3DCaption(float yaw, float pitch)
    {
        if (TryMatchStandardView(yaw, pitch, out var view))
            return view.ToString();

        var yawDeg = WrapYaw(yaw) * (180f / MathF.PI);
        var pitchDeg = pitch * (180f / MathF.PI);
        return $"User  {yawDeg:0}°  {pitchDeg:0}°";
    }

    public static bool TryMatchStandardView(float yaw, float pitch, out CadStandardView view)
    {
        yaw = WrapYaw(yaw);
        if (Near(pitch, 1.45f) && Near(yaw, 0f))
        {
            view = CadStandardView.Top;
            return true;
        }

        if (Near(pitch, -1.45f) && Near(yaw, 0f))
        {
            view = CadStandardView.Bottom;
            return true;
        }

        if (Near(pitch, 0f) && Near(yaw, 0f))
        {
            view = CadStandardView.Front;
            return true;
        }

        if (Near(pitch, 0f) && (Near(yaw, MathF.PI) || Near(yaw, -MathF.PI)))
        {
            view = CadStandardView.Back;
            return true;
        }

        if (Near(pitch, 0f) && Near(yaw, MathF.PI * 0.5f))
        {
            view = CadStandardView.Right;
            return true;
        }

        if (Near(pitch, 0f) && Near(yaw, -MathF.PI * 0.5f))
        {
            view = CadStandardView.Left;
            return true;
        }

        if (Near(pitch, 0.48f) && Near(yaw, 0.85f))
        {
            view = CadStandardView.Iso;
            return true;
        }

        view = CadStandardView.Iso;
        return false;
    }

    public static void DrawPlan(DrawingContext context, Size size)
    {
        if (size.Width < 96 || size.Height < 72)
            return;

        DrawCaption(context, PlanCaption, 8, 6);
        var origin = new Point(size.Width - 36, size.Height - 36);
        DrawAxis(context, origin, new Point(AxisPixels, 0), XPen, XBrush, "X");
        DrawAxis(context, origin, new Point(0, AxisPixels), ZPen, ZBrush, "Z");
        DrawToward(context, origin, YPen, YBrush, "Y");
        context.DrawEllipse(OriginFill, null, origin, 2.2, 2.2);
    }

    public static void DrawDraft3D(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        Vector3 origin,
        float yaw,
        float pitch)
    {
        if (size.Width < 80 || size.Height < 64)
            return;

        DrawCaption(context, Draft3DCaption(yaw, pitch), 8, 6);
        DrawTriad3D(context, vp, size, origin, new Point(34, size.Height - 34));
    }

    public static float WrapYaw(float yaw)
    {
        var twoPi = MathF.PI * 2f;
        yaw %= twoPi;
        if (yaw > MathF.PI)
            yaw -= twoPi;
        if (yaw < -MathF.PI)
            yaw += twoPi;
        return yaw;
    }

    private static void DrawTriad3D(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        Vector3 worldOrigin,
        Point screenOrigin)
    {
        var axes = new AxisTip[3];
        axes[0] = Tip(vp, size, worldOrigin, Vector3.UnitX, XPen, XBrush, "X");
        axes[1] = Tip(vp, size, worldOrigin, Vector3.UnitY, YPen, YBrush, "Y");
        axes[2] = Tip(vp, size, worldOrigin, Vector3.UnitZ, ZPen, ZBrush, "Z");

        var maxLen = 0f;
        foreach (var item in axes)
        {
            if (item.Ok)
                maxLen = MathF.Max(maxLen, item.Delta.Length());
        }

        if (maxLen < 1e-3f)
            return;

        SortFarToNear(axes);
        foreach (var item in axes)
        {
            if (!item.Ok)
                continue;

            var len = item.Delta.Length();
            if (len < maxLen * 0.18f)
            {
                DrawToward(context, screenOrigin, item.Pen, item.Brush, item.Label);
                continue;
            }

            var dir = item.Delta / len;
            DrawAxis(
                context,
                screenOrigin,
                new Point(dir.X * AxisPixels, dir.Y * AxisPixels),
                item.Pen,
                item.Brush,
                item.Label);
        }

        context.DrawEllipse(OriginFill, null, screenOrigin, 2.2, 2.2);
    }

    private static AxisTip Tip(
        Matrix4x4 vp,
        Size size,
        Vector3 origin,
        Vector3 axis,
        Pen pen,
        IBrush brush,
        string label)
    {
        var ok = TryAxisDelta(vp, size, origin, axis, out var delta, out var depth);
        return new AxisTip(pen, brush, label, delta, depth, ok);
    }

    private static void SortFarToNear(AxisTip[] axes)
    {
        if (axes[0].Depth < axes[1].Depth)
            (axes[0], axes[1]) = (axes[1], axes[0]);
        if (axes[1].Depth < axes[2].Depth)
            (axes[1], axes[2]) = (axes[2], axes[1]);
        if (axes[0].Depth < axes[1].Depth)
            (axes[0], axes[1]) = (axes[1], axes[0]);
    }

    private static bool TryAxisDelta(
        Matrix4x4 vp,
        Size size,
        Vector3 origin,
        Vector3 axis,
        out Vector2 delta,
        out float depth)
    {
        delta = default;
        depth = 0f;
        if (!CadDraft3DProjection.TryProject(vp, size, origin, out var a, out var wa)
            || !CadDraft3DProjection.TryProject(vp, size, origin + axis, out var b, out var wb))
            return false;

        delta = new Vector2((float)(b.X - a.X), (float)(b.Y - a.Y));
        depth = (wa + wb) * 0.5f;
        return true;
    }

    private static void DrawAxis(
        DrawingContext context,
        Point origin,
        Point delta,
        Pen pen,
        IBrush brush,
        string label)
    {
        var tip = origin + delta;
        context.DrawLine(pen, origin, tip);
        var formatted = new FormattedText(
            label,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            Face,
            LabelSize,
            brush);
        var len = System.Math.Max(1.0, System.Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y));
        var lx = tip.X + delta.X / len * 4 - formatted.Width * 0.5;
        var ly = tip.Y + delta.Y / len * 4 - formatted.Height * 0.5;
        context.DrawText(formatted, new Point(lx, ly));
    }

    private static void DrawToward(
        DrawingContext context,
        Point origin,
        Pen pen,
        IBrush brush,
        string label)
    {
        context.DrawEllipse(null, pen, origin, 5.5, 5.5);
        var formatted = new FormattedText(
            label,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            Face,
            LabelSize,
            brush);
        context.DrawText(formatted, new Point(origin.X + 7, origin.Y - 14));
    }

    private static void DrawCaption(DrawingContext context, string text, double x, double y)
    {
        var formatted = new FormattedText(
            text,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            Face,
            11,
            CaptionBrush);
        context.DrawText(formatted, new Point(x, y));
    }

    private static bool Near(float value, float expected) =>
        MathF.Abs(value - expected) <= MatchRadians;

    private readonly record struct AxisTip(
        Pen Pen,
        IBrush Brush,
        string Label,
        Vector2 Delta,
        float Depth,
        bool Ok);
}
