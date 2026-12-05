using Avalonia.Input;

namespace Novolis.Avalonia.Audio;

internal static class AudioEditWorkspaceKeyRouter
{
    internal static bool TryHandle(AudioEditWorkspace host, KeyEventArgs e)
    {
        if (TryHandlePlayback(host, e))
            return true;

        if (TryHandleDelete(host, e))
            return true;

        return TryHandleHistory(host, e);
    }

    private static bool TryHandlePlayback(AudioEditWorkspace host, KeyEventArgs e)
    {
        if (e.Key != Key.Space)
            return false;

        host.RequestTogglePlayback();
        e.Handled = true;
        return true;
    }

    private static bool TryHandleDelete(AudioEditWorkspace host, KeyEventArgs e)
    {
        if (e.Key is not (Key.Delete or Key.Back))
            return false;

        if (host.SelectedClipId is { } id)
            host.RequestDeleteClip(id);

        e.Handled = true;
        return true;
    }

    private static bool TryHandleHistory(AudioEditWorkspace host, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Z)
        {
            host.TryUndo();
            e.Handled = true;
            return true;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Y)
        {
            host.TryRedo();
            e.Handled = true;
            return true;
        }

        return false;
    }
}