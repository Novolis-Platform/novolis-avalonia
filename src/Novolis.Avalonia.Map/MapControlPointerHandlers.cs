using Avalonia.Input;

namespace Novolis.Avalonia.Map;

internal static class MapControlPointerHandlers
{
    internal static void HandlePressed(MapControl map, PointerPressedEventArgs e)
    {
        if (!map.IsMapContact(e))
            return;

        if (map.InteractionOptions.EnableDrawing && map.IsDrawing)
        {
            MapControlDrawingPress.Handle(map, e);
            return;
        }

        map.StopInertia();
        var position = e.GetPosition(map);
        var g = map.Gesture;
        g.Contacts[e.Pointer.Id] = position;
        g.Pointers[e.Pointer.Id] = e.Pointer;
        var touch = MapControl.IsTouch(e);

        if (touch && g.Contacts.Count >= 2)
        {
            map.OwnTwoFingerGesture(e);
            map.BeginPinch();
            return;
        }

        if (touch)
        {
            e.PreventGestureRecognition();
            e.Pointer.Capture(map);
            e.Handled = true;
            g.PanPointerId = e.Pointer.Id;
            g.PanOrigin = position;
            g.PanFromTouch = true;
            g.IsPanning = false;
            g.PanVelocity = default;
            g.LastMoveTicks = Environment.TickCount64;
            return;
        }

        map.Focus();
        e.PreventGestureRecognition();
        e.Pointer.Capture(map);
        e.Handled = true;
        g.PanPointerId = e.Pointer.Id;
        g.PanOrigin = position;
        g.PanFromTouch = false;
        g.IsPanning = false;
        g.PanVelocity = default;
        g.LastMoveTicks = Environment.TickCount64;
    }

    internal static void HandleMoved(MapControl map, PointerEventArgs e)
    {
        var g = map.Gesture;
        if (g.DrawingPointerId == e.Pointer.Id
            && map.IsTwoPointDrawing
            && map.DrawingPoints.Count > 0)
        {
            map.AddDrawingPoint(map.CreateTransform().ScreenToGeo(e.GetPosition(map)));
            e.Handled = true;
            return;
        }

        if (!g.Contacts.ContainsKey(e.Pointer.Id))
            return;

        var current = e.GetPosition(map);
        var previous = g.Contacts[e.Pointer.Id];
        g.Contacts[e.Pointer.Id] = current;

        if (g.Contacts.Count >= 2)
        {
            if (!g.IsPinching)
                map.BeginPinch();
            map.OwnTwoFingerGesture(e);
            map.ApplyPinch();
            return;
        }

        if (g.PanPointerId != e.Pointer.Id)
            return;

        var delta = current - previous;
        if (!g.IsPanning)
        {
            if (!MapControlPanMove.ShouldStartPan(g, current))
            {
                e.Handled = true;
                return;
            }

            g.IsPanning = true;
            map.SuspendTileRefresh();
        }

        g.PanVelocity = MapControlPanMove.ComputeVelocity(g, delta);
        g.LastMoveTicks = Environment.TickCount64;
        map.TranslateBy(delta);
        e.Handled = true;
    }

    internal static void HandleReleased(MapControl map, PointerReleasedEventArgs e) =>
        MapControlPointerRelease.Handle(map, e);

    internal static void HandleCaptureLost(MapControl map, PointerCaptureLostEventArgs e) =>
        MapControlPointerCaptureLost.Handle(map, e);
}