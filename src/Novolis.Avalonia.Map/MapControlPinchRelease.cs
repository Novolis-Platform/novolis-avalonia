using Avalonia;
using Avalonia.Input;

namespace Novolis.Avalonia.Map;

internal static class MapControlPinchRelease
{
    internal static void Handle(MapControl map, PointerReleasedEventArgs e, Point point)
    {
        var g = map.Gesture;
        e.PreventGestureRecognition();
        e.Handled = true;
        if (g.Contacts.Count >= 2)
            return;

        g.IsPinching = false;
        if (g.Contacts.Count == 1)
        {
            var remaining = g.Contacts.Keys.First();
            g.PanPointerId = remaining;
            g.PanOrigin = g.Contacts[remaining];
            g.PanFromTouch = true;
            g.IsPanning = false;
            g.PanVelocity = default;
            g.LastMoveTicks = Environment.TickCount64;
        }

        map.FinishGesture();
    }
}