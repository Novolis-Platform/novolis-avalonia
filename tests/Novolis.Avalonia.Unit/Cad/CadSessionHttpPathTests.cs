using Novolis.Avalonia.Cad.Session;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadSessionHttpPathTests
{
    [Test]
    public async Task Normalize_MapsAgentAliasesOntoSessionRoutes()
    {
        await Assert.That(CadSessionHttpPath.Normalize("/agent/snapshot")).IsEqualTo("/session/snapshot");
        await Assert.That(CadSessionHttpPath.Normalize("/agent/hello")).IsEqualTo("/session/hello");
        await Assert.That(CadSessionHttpPath.Normalize("/agent/command")).IsEqualTo("/session/command");
        await Assert.That(CadSessionHttpPath.Normalize("/session/snapshot")).IsEqualTo("/session/snapshot");
    }
}
