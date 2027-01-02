using System.Text.Json;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadSessionTcpJsonlRequestHandler
{
    internal static async Task HandleLineAsync(
        ICadSession session,
        StreamWriter writer,
        string line,
        Action<StreamWriter> registerSubscriber,
        CancellationToken cancellationToken)
    {
        line = line.Trim();
        if (line.Length == 0 || line.StartsWith('#'))
            return;

        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            var method = root.TryGetProperty("method", out var m) ? m.GetString() : null;
            var id = root.TryGetProperty("id", out var idEl) ? idEl.GetInt64() : 0L;

            if (IsSubscribe(method))
                registerSubscriber(writer);

            var result = await CadSessionJsonDispatcher.DispatchAsync(session, method, root).ConfigureAwait(false);
            var payload = JsonSerializer.Serialize(new { id, ok = true, result }, CadSessionJsonDispatcher.JsonOptions);
            await writer.WriteLineAsync(payload.AsMemory(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var payload = JsonSerializer.Serialize(new { ok = false, error = ex.Message }, CadSessionJsonDispatcher.JsonOptions);
            await writer.WriteLineAsync(payload.AsMemory(), cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool IsSubscribe(string? method) =>
        string.Equals(method, CadSessionMethodNames.Subscribe, StringComparison.OrdinalIgnoreCase)
        || string.Equals(method, "subscribe", StringComparison.OrdinalIgnoreCase);
}