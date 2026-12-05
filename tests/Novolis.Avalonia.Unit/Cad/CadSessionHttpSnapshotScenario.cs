using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Cad.Session;

namespace Novolis.Avalonia.Unit.Cad;

internal static class CadSessionHttpSnapshotScenario
{
    internal static async Task RunAsync(string root)
    {
        var settings = new CadEditorSettings(root);
        var session = new CadDocumentSession(settings);
        session.NewDocument();
        var bus = new CadCommandBus(session);
        var dispatcher = new CadCommandDispatcher(session, bus, settings);
        var cad = new CadSessionService(session, settings, bus, dispatcher);
        var port = 18875 + Random.Shared.Next(0, 200);
        await using var host = CadSessionHttpHost.Attach(cad, port);
        using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl + "/") };

        var snapJson = await client.GetStringAsync("session/snapshot");
        await Assert.That(snapJson.Contains("entityCount", StringComparison.Ordinal)).IsTrue();

        using var content = new StringContent(
            """{"actionId":"setTool","tool":"circle"}""",
            System.Text.Encoding.UTF8,
            "application/json");
        using var response = await client.PostAsync("session/command", content);
        var body = await response.Content.ReadAsStringAsync();
        await Assert.That(response.IsSuccessStatusCode).IsTrue();
        await Assert.That(body.Contains("\"ok\":true", StringComparison.Ordinal)).IsTrue();
        await Assert.That(cad.Dispatcher.ActiveTool).IsEqualTo(CadToolKind.Circle);
    }
}