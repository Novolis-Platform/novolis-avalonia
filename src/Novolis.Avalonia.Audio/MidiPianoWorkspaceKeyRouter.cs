using Avalonia.Input;

namespace Novolis.Avalonia.Audio;

internal static class MidiPianoWorkspaceKeyRouter
{
    internal static bool TryHandle(MidiPianoWorkspace host, KeyEventArgs e)
    {
        if (TryHandleTransport(host, e))
            return true;

        if (TryHandleEdit(host, e))
            return true;

        return TryHandleOctaveOrKeyboard(host, e);
    }

    private static bool TryHandleTransport(MidiPianoWorkspace host, KeyEventArgs e)
    {
        if (e.Key == Key.Space)
        {
            _ = host.RequestPlayScoreAsync();
            e.Handled = true;
            return true;
        }

        if (e.Key == Key.R && !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            _ = host.RequestToggleRecordAsync();
            e.Handled = true;
            return true;
        }

        return false;
    }

    private static bool TryHandleEdit(MidiPianoWorkspace host, KeyEventArgs e)
    {
        if (e.Key is not (Key.Delete or Key.Back))
            return false;

        host.RequestDeleteSelected();
        e.Handled = true;
        return true;
    }

    private static bool TryHandleOctaveOrKeyboard(MidiPianoWorkspace host, KeyEventArgs e)
    {
        if (e.Key == Key.OemOpenBrackets)
        {
            host.ShiftOctave(-12);
            e.Handled = true;
            return true;
        }

        if (e.Key == Key.OemCloseBrackets)
        {
            host.ShiftOctave(12);
            e.Handled = true;
            return true;
        }

        if (!PianoComputerKeyboard.TryMap(e.Key, out _) || !host.RegisterKeyDown(e.Key))
            return false;

        var midi = PianoComputerKeyboard.ToMidi(e.Key, host.OctaveOffset);
        if (midi >= 0)
            host.NotifyKeyboardNoteOn(midi);
        e.Handled = true;
        return true;
    }
}