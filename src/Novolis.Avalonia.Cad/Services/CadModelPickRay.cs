using System.Numerics;
using Avalonia;

namespace Novolis.Avalonia.Cad.Services;

internal static class CadModelPickRay
{
    internal static bool TryBuild(
        Vector3 eye,
        Vector3 target,
        float fieldOfViewDegrees,
        Size viewportSize,
        Point screen,
        out Vector3 dir)
    {
        dir = default;
        if (viewportSize.Width < 1 || viewportSize.Height < 1)
            return false;

        if (!TryCameraBasis(eye, target, out var forward, out var right, out var up))
            return false;

        var aspect = (float)(viewportSize.Width / viewportSize.Height);
        var tanHalf = MathF.Tan(fieldOfViewDegrees * (MathF.PI / 360f));
        var ndcX = (float)((2.0 * screen.X / viewportSize.Width) - 1.0);
        var ndcY = (float)(1.0 - (2.0 * screen.Y / viewportSize.Height));
        dir = Vector3.Normalize(forward + right * (ndcX * tanHalf * aspect) + up * (ndcY * tanHalf));
        return true;
    }

    internal static bool TryCameraBasis(
        Vector3 eye,
        Vector3 target,
        out Vector3 forward,
        out Vector3 right,
        out Vector3 up)
    {
        forward = target - eye;
        if (forward.LengthSquared() < 1e-10f)
        {
            right = default;
            up = default;
            return false;
        }

        forward = Vector3.Normalize(forward);
        var worldUp = Vector3.UnitY;
        right = Vector3.Cross(forward, worldUp);
        if (right.LengthSquared() < 1e-10f)
            right = Vector3.Cross(forward, Vector3.UnitZ);
        right = Vector3.Normalize(right);
        up = Vector3.Normalize(Vector3.Cross(right, forward));
        return true;
    }
}