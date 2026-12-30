using System.Numerics;
using Avalonia;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadDraft3DProjection
{
    /// <summary>
    /// Right-handed look-at with screen-right = up × forward, so +X starboard stays on the right when looking +Z.
    /// </summary>
    internal static Matrix4x4 CreateLookAt(Vector3 eye, Vector3 target, Vector3 up) =>
        Matrix4x4.CreateLookAt(eye, target, up) * Matrix4x4.CreateScale(-1f, 1f, 1f);

    internal static bool TryProject(Matrix4x4 vp, Size size, Vector3 world, out Point screen) =>
        TryProject(vp, size, world, out screen, out _);

    internal static bool TryProject(Matrix4x4 vp, Size size, Vector3 world, out Point screen, out float clipW)
    {
        screen = default;
        clipW = 0f;
        var clip = Vector4.Transform(new Vector4(world, 1f), vp);
        if (clip.W <= 1e-5f)
            return false;

        var ndc = new Vector3(clip.X, clip.Y, clip.Z) / clip.W;
        if (ndc.Z < -1.05f || ndc.Z > 1.05f)
            return false;

        var x = (ndc.X * 0.5f + 0.5f) * size.Width;
        var y = (1f - (ndc.Y * 0.5f + 0.5f)) * size.Height;
        screen = new Point(x, y);
        clipW = clip.W;
        return true;
    }

    internal static float ScreenDistSegment(Point screen, Matrix4x4 vp, Size size, Vector3 a, Vector3 b)
    {
        if (!TryProject(vp, size, a, out var sa) || !TryProject(vp, size, b, out var sb))
            return float.MaxValue;

        return DistPointSeg2D(screen, sa, sb);
    }

    private static float DistPointSeg2D(Point p, Point a, Point b)
    {
        var abx = b.X - a.X;
        var aby = b.Y - a.Y;
        var len2 = abx * abx + aby * aby;
        if (len2 < 1e-8)
            return (float)Point.Distance(p, a);

        var t = ((p.X - a.X) * abx + (p.Y - a.Y) * aby) / len2;
        t = System.Math.Clamp(t, 0, 1);
        var qx = a.X + abx * t;
        var qy = a.Y + aby * t;
        var dx = p.X - qx;
        var dy = p.Y - qy;
        return MathF.Sqrt((float)(dx * dx + dy * dy));
    }
}