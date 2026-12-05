using Avalonia;
using Avalonia.Input;

namespace Novolis.Avalonia.Map;

internal static class MapControlTouchPanRelease
{
    internal static void Handle(MapControl map, PointerReleasedEventArgs e, Point point)
    {
        var g = map.Gesture;
        if (g.PanPointerId != e.Pointer.Id)
            return;

        var movedX = point.X - g.PanOrigin.X;
        var movedY = point.Y - g.PanOrigin.Y;
        g.PanPointerId = null;
        g.PanFromTouch = false;
        if (g.IsPanning)
        {
            e.Handled = true;
            map.BeginInertia(g.PanVelocity);
            return;
        }

        if (movedX * movedX + movedY * movedY < 576)
            map.SelectAt(point);
        map.FinishGesture();
    }
}