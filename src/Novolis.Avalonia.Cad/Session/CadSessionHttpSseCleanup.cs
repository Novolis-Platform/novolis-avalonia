using System.Net;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadSessionHttpSseCleanup
{
    internal static void Release(CadSessionHttpSseRegistry registry, StreamWriter writer, HttpListenerResponse response)
    {
        registry.Remove(writer);
        try { writer.Dispose(); } catch { /* ignore */ }
        try { response.Close(); } catch { /* ignore */ }
    }
}