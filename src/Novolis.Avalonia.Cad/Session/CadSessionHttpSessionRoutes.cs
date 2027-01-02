using System.Net;
using System.Text.Json;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadSessionHttpSessionRoutes
{
    internal static async Task<bool> TryDispatchAsync(
        ICadSession session,
        string path,
        HttpListenerRequest request,
        HttpListenerResponse response,
        CancellationToken cancellationToken)
    {
        if (TryResolveGet(session, path, request, out var immediate))
        {
            await CadSessionHttpResponseWriter.WriteJsonAsync(
                    response,
                    200,
                    new { ok = true, result = immediate },
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }

        if (await TryDispatchPostAsync(session, path, request, response, cancellationToken).ConfigureAwait(false))
            return true;

        return false;
    }

    private static bool TryResolveGet(
        ICadSession session,
        string path,
        HttpListenerRequest request,
        out object result)
    {
        result = null!;
        if (request.HttpMethod != "GET")
            return false;

        if (path == "/session/hello")
        {
            result = session.Hello();
            return true;
        }

        if (path == "/session/snapshot")
        {
            result = session.Snapshot();
            return true;
        }

        if (path == "/session/actions")
        {
            result = session.Actions();
            return true;
        }

        return false;
    }

    private static async Task<bool> TryDispatchPostAsync(
        ICadSession session,
        string path,
        HttpListenerRequest request,
        HttpListenerResponse response,
        CancellationToken cancellationToken)
    {
        if (request.HttpMethod != "POST")
            return false;

        if (path == "/session/subscribe")
        {
            session.Subscribe();
            await CadSessionHttpResponseWriter.WriteJsonAsync(
                    response,
                    200,
                    new { ok = true, result = new CadSubscribeResponseDto { Ok = true } },
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }

        if (path == "/session/command")
        {
            await WriteCommandResultAsync(session, request, response, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (path == "/session/rpc")
        {
            await WriteRpcResultAsync(session, request, response, cancellationToken).ConfigureAwait(false);
            return true;
        }

        return false;
    }

    private static async Task WriteCommandResultAsync(
        ICadSession session,
        HttpListenerRequest request,
        HttpListenerResponse response,
        CancellationToken cancellationToken)
    {
        using var doc = await CadSessionHttpResponseWriter.ReadJsonAsync(request, cancellationToken).ConfigureAwait(false);
        var result = await session.ExecuteAsync(CadSessionJsonDispatcher.ParseCommand(doc.RootElement)).ConfigureAwait(false);
        await CadSessionHttpResponseWriter.WriteJsonAsync(
                response,
                200,
                new { ok = true, result },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task WriteRpcResultAsync(
        ICadSession session,
        HttpListenerRequest request,
        HttpListenerResponse response,
        CancellationToken cancellationToken)
    {
        using var doc = await CadSessionHttpResponseWriter.ReadJsonAsync(request, cancellationToken).ConfigureAwait(false);
        var method = doc.RootElement.TryGetProperty("method", out var m) ? m.GetString() : null;
        var result = await CadSessionJsonDispatcher.DispatchAsync(session, method, doc.RootElement).ConfigureAwait(false);
        await CadSessionHttpResponseWriter.WriteJsonAsync(
                response,
                200,
                new { ok = true, result },
                cancellationToken)
            .ConfigureAwait(false);
    }
}