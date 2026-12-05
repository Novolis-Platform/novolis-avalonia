using System.Net;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadSessionHttpErrorResponse
{
    internal static async Task TryWriteAsync(
        HttpListenerResponse response,
        Exception exception,
        CancellationToken cancellationToken)
    {
        try
        {
            await CadSessionHttpResponseWriter.WriteJsonAsync(
                    response,
                    500,
                    new { ok = false, error = exception.Message },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
        }
    }
}