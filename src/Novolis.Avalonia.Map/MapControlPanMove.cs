using Avalonia;

namespace Novolis.Avalonia.Map;

internal static class MapControlPanMove
{
    internal static bool ShouldStartPan(MapGestureState g, Point current)
    {
        var movedX = current.X - g.PanOrigin.X;
        var movedY = current.Y - g.PanOrigin.Y;
        return movedX * movedX + movedY * movedY >= 36;
    }

    internal static Vector ComputeVelocity(MapGestureState g, Vector delta)
    {
        var now = Environment.TickCount64;
        var elapsed = now - g.LastMoveTicks;
        if (elapsed is > 0 and < 80)
            return delta / (elapsed / 1000d);
        return default;
    }
}