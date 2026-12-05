using Avalonia;
using Avalonia.Input;

namespace Novolis.Avalonia.Map;

internal static class MapControlMousePanRelease
{
    internal static void Handle(MapControl map, PointerReleasedEventArgs e, Point point)
    {
        var g = map.Gesture;
        e.Handled = true;
        if (g.PanPointerId != e.Pointer.Id)
            return;

        g.PanPointerId = null;
        if (g.IsPanning)
        {
            map.BeginInertia(g.PanVelocity);
            return;
        }

        map.SelectAt(point);
        map.FinishGesture();
    }
}