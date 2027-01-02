using System.Text.Json;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadSceneTreeContainmentTests
{
    [Test]
    public async Task DefaultExpanded_KeepsSiblingRootsCollapsedUntilOpened()
    {
        await Assert.That(CadSceneTree.DefaultExpanded(0, expandMatches: false, matchingChildren: 8)).IsTrue();
        await Assert.That(CadSceneTree.DefaultExpanded(1, expandMatches: false, matchingChildren: 8)).IsFalse();
        await Assert.That(CadSceneTree.DefaultExpanded(2, expandMatches: false, matchingChildren: 3)).IsFalse();
        await Assert.That(CadSceneTree.DefaultExpanded(1, expandMatches: true, matchingChildren: 3)).IsTrue();
    }

    [Test]
    public async Task ModelCache_ReusesUnchangedHierarchyAndInvalidatesOnRegistryOrInstanceEdits()
    {
        var document = new CadDocument { Name = "Calypso" };
        document.Entities.Add(new CadEntity { Id = Guid.NewGuid(), Kind = "box", Name = "liner" });
        var builds = 0;
        var cache = new CadSceneTreeModelCache(doc =>
        {
            builds++;
            return CadDocumentHierarchy.Build(doc);
        });
        await Assert.That(cache.Refresh(document)).IsTrue();
        await Assert.That(cache.Refresh(document)).IsFalse();

        document.Properties = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
        {
            [CadSemanticRegistry.DocumentPropertyKey] = JsonSerializer.SerializeToElement(
                new CadSemanticRegistry
                {
                    Assemblies = [new CadSemanticAssembly { Id = "PASSAGEWAYS", DisplayName = "Passageways", Kind = "Containment" }],
                    InstanceBindings =
                    [
                        new CadSemanticInstanceBinding
                        {
                            Id = "BIND-C40",
                            AssemblyId = "PASSAGEWAYS",
                            InstanceId = Guid.Parse("04e242e7-3498-3c3b-ad73-20c9a8cc7eda"),
                            DisplayName = "C40-c0-t0",
                        },
                    ],
                },
                CadJson.Options),
        };
        await Assert.That(cache.Refresh(document)).IsTrue();
        await Assert.That(cache.Refresh(document)).IsFalse();

        document.Instances =
        [
            new CadInstance(
                Guid.Parse("04e242e7-3498-3c3b-ad73-20c9a8cc7eda"),
                Guid.NewGuid(),
                "C40-c0-t0",
                [0, 0, 0],
                new Dictionary<Guid, Guid>()),
        ];
        await Assert.That(cache.Refresh(document)).IsTrue();
        document.Instances[0] = document.Instances[0] with { Name = "C40-c1-t0" };
        await Assert.That(cache.Refresh(document)).IsTrue();
        await Assert.That(cache.Refresh(document)).IsFalse();
        await Assert.That(builds).IsEqualTo(4);
    }

    [Test]
    public async Task ModelCache_RefreshesOnDocumentRevisionAndReload()
    {
        var document = new CadDocument { Name = "Calypso" };
        var cache = new CadSceneTreeModelCache(CadDocumentHierarchy.Build);
        await Assert.That(cache.Refresh(document)).IsTrue();
        document.ModifiedAt = "2027-01-02T18:00:00Z";
        await Assert.That(cache.Refresh(document)).IsTrue();
        await Assert.That(cache.Refresh(new CadDocument { Name = document.Name, ModifiedAt = document.ModifiedAt })).IsTrue();
    }
}
