using Avalonia.Input;

namespace Novolis.Avalonia.Map;

internal static class MapControlPointerCaptureLost
{
    internal static void Handle(MapControl map, PointerCaptureLostEventArgs e)
    {
        var g = map.Gesture;
        if (g.DrawingPointerId == e.Pointer.Id)
        {
            g.DrawingPointerId = null;
            map.CancelDrawing();
            return;
        }

        if (!g.Contacts.Remove(e.Pointer.Id))
            return;

        g.Pointers.Remove(e.Pointer.Id);
        if (g.PanPointerId == e.Pointer.Id)
            g.PanPointerId = null;

        if (g.Contacts.Count < 2)
            g.IsPinching = false;

        if (g.Contacts.Count != 0)
            return;

        map.StopInertia();
        map.FinishGesture();
    }
}