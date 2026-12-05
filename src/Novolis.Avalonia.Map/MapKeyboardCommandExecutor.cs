using Avalonia;
using Avalonia.Input;
using Novolis.IO.Maps;

namespace Novolis.Avalonia.Map;

internal static class MapKeyboardCommandExecutor
{
    internal static bool TryExecute(MapControl map, MapKeyboardCommand mapped, KeyEventArgs e)
    {
        var plan = MapKeyboardPlan.Interpret(mapped, map.InteractionOptions, map.IsDrawing);
        switch (plan.Action)
        {
            case MapKeyboardAction.CopyCoordinate:
                _ = map.CopySelectedCoordinateAsync();
                break;
            case MapKeyboardAction.CopyJson:
                _ = map.CopySelectedJsonAsync();
                break;
            case MapKeyboardAction.CancelDrawing:
                map.CancelDrawing();
                break;
            case MapKeyboardAction.CompleteDrawing when map.IsDrawing:
                map.CompleteDrawing();
                break;
            case MapKeyboardAction.EraseSelectedOverlay:
                if (!map.RequestEraseSelectedOverlay())
                    return false;
                break;
            case MapKeyboardAction.Zoom:
                map.ZoomFromCenter(plan.ZoomDelta);
                break;
            case MapKeyboardAction.Pan:
                map.TranslateBy(new Vector(-plan.PanX, -plan.PanY));
                break;
            default:
                return false;
        }

        e.Handled = true;
        return true;
    }
}