using System.Net;
using System.Text;
using System.Text.Json;

namespace Novolis.Avalonia.Cad.Session;

/// <summary>Localhost HTTP REST + SSE for CAD session (Sins <c>SessionHttpHost</c> pattern).</summary>
public sealed class CadSessionHttpHost : IAsyncDisposable, ICadSessionTransport
{
    private readonly ICadSession _session;
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private readonly CadSessionHttpSseRegistry _sseRegistry = new();
    private readonly Action<CadChangedEventDto> _onChanged;
    private readonly Action<CadActionResultEventDto> _onActionResult;

    private CadSessionHttpHost(ICadSession session, string prefix)
    {
        _session = session;
        BaseUrl = prefix.TrimEnd('/');
        var listenPrefix = prefix.EndsWith('/') ? prefix : prefix + "/";
        _listener = new HttpListener();
        _listener.Prefixes.Add(listenPrefix);
        _onChanged = e => BroadcastSse(CadSessionMethodNames.Changed, e);
        _onActionResult = e => BroadcastSse(CadSessionMethodNames.ActionResult, e);
        _session.Changed += _onChanged;
        _session.ActionResult += _onActionResult;
        _listener.Start();
        _loop = Task.Run(() => ListenAsync(_cts.Token));
        try
        {
            File.WriteAllText(CadSessionEndpoints.HttpMarkerPath, $"{Environment.ProcessId}\n{BaseUrl}\n");
        }
        catch
        {
            // ignore marker failures
        }
    }

    public string Kind => "http";

    public string BaseUrl { get; }

    public static CadSessionHttpHost Attach(ICadSession session, int? port = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        var p = port ?? CadSessionEndpoints.ResolveHttpPort();
        return new CadSessionHttpHost(session, $"http://127.0.0.1:{p}/");
    }

    public ValueTask StartAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    public async ValueTask StopAsync(CancellationToken cancellationToken = default) =>
        await DisposeAsync().ConfigureAwait(false);

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var context = await _listener.GetContextAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
                _ = Task.Run(() => HandleAsync(context, cancellationToken), cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (HttpListenerException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            try
            {
                await File.WriteAllTextAsync(
                    CadSessionEndpoints.HttpMarkerPath + ".error",
                    ex.ToString(),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    private async Task HandleAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        try
        {
            await DispatchRequestAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await CadSessionHttpErrorResponse.TryWriteAsync(context.Response, ex, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task DispatchRequestAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        var req = context.Request;
        var path = CadSessionHttpPath.Normalize(req.Url?.AbsolutePath);

        if (req.HttpMethod == "OPTIONS")
        {
            CadSessionHttpResponseWriter.WriteCors(context.Response);
            context.Response.StatusCode = 204;
            context.Response.Close();
            return;
        }

        if (path is "/health" or "/session/health")
        {
            await CadSessionHttpResponseWriter.WriteJsonAsync(
                    context.Response,
                    200,
                    new { ok = true, transport = Kind, baseUrl = BaseUrl },
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (path == "/session/events" && req.HttpMethod == "GET")
        {
            await CadSessionHttpSseSession.RunAsync(_session, _sseRegistry, context, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (await CadSessionHttpSessionRoutes.TryDispatchAsync(_session, path, req, context.Response, cancellationToken)
                .ConfigureAwait(false))
            return;

        await CadSessionHttpResponseWriter.WriteJsonAsync(
                context.Response,
                404,
                new { ok = false, error = $"not found {path}" },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private void BroadcastSse(string eventName, object payload)
    {
        string data;
        try
        {
            data = JsonSerializer.Serialize(payload, CadSessionJsonDispatcher.JsonOptions);
        }
        catch
        {
            return;
        }

        var frame = $"event: {eventName}\ndata: {data}\n\n";
        foreach (var client in _sseRegistry.Snapshot())
        {
            try
            {
                client.Write(frame);
            }
            catch
            {
                _sseRegistry.Remove(client);
                try { client.Dispose(); } catch { /* ignore */ }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _session.Changed -= _onChanged;
        _session.ActionResult -= _onActionResult;
        await _cts.CancelAsync().ConfigureAwait(false);
        try { _listener.Stop(); } catch { /* ignore */ }
        try { _listener.Close(); } catch { /* ignore */ }
        _sseRegistry.DisposeAll();

        try { await _loop.ConfigureAwait(false); } catch { /* ignore */ }
        _cts.Dispose();
        try { File.Delete(CadSessionEndpoints.HttpMarkerPath); } catch { /* ignore */ }
    }
}
