using Avalonia.Input;
using Novolis.IO.Maps;

namespace Novolis.Avalonia.Map;

internal static class MapKeyboardCommandResolver
{
    internal static MapKeyboardCommand? Resolve(KeyEventArgs e) => e.Key switch
    {
        Key.C when e.KeyModifiers.HasFlag(KeyModifiers.Control) =>
            e.KeyModifiers.HasFlag(KeyModifiers.Shift)
                ? MapKeyboardCommand.CopyJson
                : MapKeyboardCommand.CopyCoordinate,
        Key.Escape => MapKeyboardCommand.CancelDrawing,
        Key.Enter => MapKeyboardCommand.CompleteDrawing,
        Key.Delete or Key.Back => MapKeyboardCommand.EraseSelectedOverlay,
        Key.Add or Key.OemPlus => MapKeyboardCommand.ZoomIn,
        Key.Subtract or Key.OemMinus => MapKeyboardCommand.ZoomOut,
        Key.Left => MapKeyboardCommand.PanLeft,
        Key.Right => MapKeyboardCommand.PanRight,
        Key.Up => MapKeyboardCommand.PanUp,
        Key.Down => MapKeyboardCommand.PanDown,
        _ => null,
    };
}