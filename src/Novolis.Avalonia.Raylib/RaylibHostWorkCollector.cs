using System.Threading.Channels;

namespace Novolis.Avalonia.Raylib;

internal static class RaylibHostWorkCollector
{
    internal static bool DrainPending(
        ChannelReader<HostRenderRequest> reader,
        ref bool resize,
        out HostRenderRequestKind shutdown)
    {
        shutdown = HostRenderRequestKind.Redraw;
        while (reader.TryRead(out var pending))
        {
            if (pending.Kind == HostRenderRequestKind.Shutdown)
            {
                shutdown = HostRenderRequestKind.Shutdown;
                return true;
            }

            if (pending.Kind == HostRenderRequestKind.Resize)
                resize = true;
        }

        return false;
    }

    internal static HostRenderRequestKind ResolveKind(bool resize) =>
        resize ? HostRenderRequestKind.Resize : HostRenderRequestKind.Redraw;
}