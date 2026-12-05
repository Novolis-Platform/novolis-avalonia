using Avalonia.Input;

namespace Novolis.Avalonia.Map;

internal static class MapControlPointerRelease
{
    internal static void Handle(MapControl map, PointerReleasedEventArgs e)
    {
        var g = map.Gesture;
        if (g.DrawingPointerId == e.Pointer.Id)
        {
            g.DrawingPointerId = null;
            if (map.IsTwoPointDrawing && map.DrawingPoints.Count > 0)
                map.DrawingAddPointFromScreen(e.GetPosition(map));

            e.Pointer.Capture(null);
            map.CompleteDrawing();
            e.Handled = true;
            return;
        }

        if (!g.Contacts.Remove(e.Pointer.Id))
            return;

        g.Pointers.Remove(e.Pointer.Id);
        var point = e.GetPosition(map);
        e.Pointer.Capture(null);

        if (g.IsPinching)
        {
            MapControlPinchRelease.Handle(map, e, point);
            return;
        }

        if (g.PanFromTouch)
        {
            MapControlTouchPanRelease.Handle(map, e, point);
            return;
        }

        MapControlMousePanRelease.Handle(map, e, point);
    }
}