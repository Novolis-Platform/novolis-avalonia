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
    public async Task StructureFingerprint_ChangesWhenRegistryOrInstancesChange()
    {
        var document = new CadDocument { Name = "Calypso" };
        document.Entities.Add(new CadEntity { Id = Guid.NewGuid(), Kind = "box", Name = "liner" });
        var before = CadSceneTree.StructureFingerprint(document);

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
        var afterRegistry = CadSceneTree.StructureFingerprint(document);
        await Assert.That(afterRegistry).IsNotEqualTo(before);

        document.Instances =
        [
            new CadInstance(
                Guid.Parse("04e242e7-3498-3c3b-ad73-20c9a8cc7eda"),
                Guid.NewGuid(),
                "C40-c0-t0",
                [0, 0, 0],
                new Dictionary<Guid, Guid>()),
        ];
        var afterInstance = CadSceneTree.StructureFingerprint(document);
        await Assert.That(afterInstance).IsNotEqualTo(afterRegistry);
    }
}
