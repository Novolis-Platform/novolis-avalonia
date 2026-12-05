using Avalonia.Input;

namespace Novolis.Avalonia.Map;

internal static class MapControlDrawingPress
{
    internal static void Handle(MapControl map, PointerPressedEventArgs e)
    {
        var drawingPosition = e.GetPosition(map);
        var coordinate = map.CreateTransform().ScreenToGeo(drawingPosition);
        map.Focus();
        e.PreventGestureRecognition();
        e.Handled = true;
        if (map.IsTwoPointDrawing)
        {
            map.Gesture.DrawingPointerId = e.Pointer.Id;
            e.Pointer.Capture(map);
        }

        map.AddDrawingPoint(coordinate);
    }
}