using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Novolis.Avalonia.Agent;

internal static class AgentPointerClick
{
    private static readonly Pointer Mouse = new(1, PointerType.Mouse, true);

    internal static void Click(Window window, Control target, double x, double y, int clickCount)
    {
        var root = TopLevel.GetTopLevel(target) ?? window;
        var point = new Point(x, y);
        var pressed = new PointerPointProperties(
            RawInputModifiers.LeftMouseButton,
            PointerUpdateKind.LeftButtonPressed);
        var released = new PointerPointProperties(
            RawInputModifiers.None,
            PointerUpdateKind.LeftButtonReleased);
        var stamp = (ulong)Environment.TickCount64;
        target.RaiseEvent(new PointerPressedEventArgs(
            target,
            Mouse,
            root,
            point,
            stamp,
            pressed,
            KeyModifiers.None,
            clickCount));
        target.RaiseEvent(new PointerReleasedEventArgs(
            target,
            Mouse,
            root,
            point,
            stamp + 1,
            released,
            KeyModifiers.None,
            MouseButton.Left));
    }
}
