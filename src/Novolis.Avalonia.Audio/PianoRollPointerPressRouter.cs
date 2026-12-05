using Avalonia;
using Avalonia.Input;
using Novolis.Audio.Midi;

namespace Novolis.Avalonia.Audio;

internal static class PianoRollPointerPressRouter
{
    internal static void Route(PianoRollControl host, PointerPressedEventArgs e)
    {
        if (host.BoundScore is null)
            return;

        var p = e.GetPosition(host);
        if (p.Y < PianoRollControl.LayoutHeaderHeight || p.X < PianoRollControl.LayoutKeyWidth)
            return;

        var props = e.GetCurrentPoint(host).Properties;
        var hit = host.HitNoteAt(p);

        if (TryHandleDelete(host, e, props, hit))
            return;

        if (TryHandleExistingNote(host, e, hit, p))
            return;

        TryPlaceNewNote(host, e, p);
    }

    private static bool TryHandleDelete(
        PianoRollControl host,
        PointerPressedEventArgs e,
        PointerPointProperties props,
        ScoreNote? hit)
    {
        if (!props.IsRightButtonPressed && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            return false;

        if (hit is not null)
            host.RemoveHitNote(hit);

        e.Handled = true;
        return true;
    }

    private static bool TryHandleExistingNote(
        PianoRollControl host,
        PointerPressedEventArgs e,
        ScoreNote? hit,
        Point p)
    {
        if (hit is null)
            return false;

        host.BeginDragOnHit(hit, p, e.Pointer);
        e.Handled = true;
        return true;
    }

    private static void TryPlaceNewNote(PianoRollControl host, PointerPressedEventArgs e, Point p)
    {
        var beat = host.SnapBeatAtX(p.X);
        var midi = host.MidiAt(p);
        if (midi is null)
            return;

        if (host.TryPlaceChordAt(e, midi.Value, beat))
        {
            e.Handled = true;
            return;
        }

        host.PlaceSingleNote(midi.Value, beat);
        e.Handled = true;
    }
}