using System.Net;
using System.Text;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadSessionHttpSseSession
{
    internal static async Task RunAsync(
        ICadSession session,
        CadSessionHttpSseRegistry registry,
        HttpListenerContext context,
        CancellationToken cancellationToken)
    {
        session.Subscribe();
        ConfigureResponse(context.Response);
        var writer = new StreamWriter(context.Response.OutputStream, new UTF8Encoding(false)) { AutoFlush = true };
        registry.Add(writer);

        try
        {
            await StreamEventsAsync(writer, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
        finally
        {
            CadSessionHttpSseCleanup.Release(registry, writer, context.Response);
        }
    }

    private static void ConfigureResponse(HttpListenerResponse response)
    {
        CadSessionHttpResponseWriter.WriteCors(response);
        response.StatusCode = 200;
        response.ContentType = "text/event-stream";
        response.Headers["Cache-Control"] = "no-cache";
        response.Headers["Connection"] = "keep-alive";
        response.SendChunked = true;
    }

    private static async Task StreamEventsAsync(StreamWriter writer, CancellationToken cancellationToken)
    {
        await writer.WriteAsync(": connected\n\n").ConfigureAwait(false);
        await PingLoopAsync(writer, cancellationToken).ConfigureAwait(false);
    }

    private static async Task PingLoopAsync(StreamWriter writer, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(15000, cancellationToken).ConfigureAwait(false);
            await writer.WriteAsync(": ping\n\n").ConfigureAwait(false);
        }
    }
}