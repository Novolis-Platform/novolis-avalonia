using Avalonia;

namespace Novolis.Avalonia.Audio;

internal static class PianoRollPointerMoveRouter
{
    internal static bool Route(PianoRollControl host, Point p)
    {
        if (!host.CanApplyDrag())
            return false;

        host.ApplyDragDelta(p);
        return true;
    }
}