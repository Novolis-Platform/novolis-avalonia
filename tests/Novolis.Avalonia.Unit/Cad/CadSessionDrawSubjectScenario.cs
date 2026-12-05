using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Session;
using Novolis.Cad.Hierarchy;

namespace Novolis.Avalonia.Unit.Cad;

internal static class CadSessionDrawSubjectScenario
{
    internal static async Task RunAsync(CadDocumentSession doc, CadSessionService cad, string root)
    {
        var entityId = doc.Document.Entities[0].Id;
        var hierarchy = new CadHierarchyRegistry { RootId = "DOC" };
        hierarchy.RegisterAssembly(new CadHierarchyAssembly(AssemblyId.Of("DOC"), "Document"));
        hierarchy.RegisterPart(new CadHierarchyPart(
            PartId.Of("PART-BASELINE"),
            AssemblyId.Of("DOC"),
            "Baseline",
            entityId));
        doc.BindHierarchy(hierarchy);
        cad.ExportRoot = Path.Combine(root, "drawings");

        var result = cad.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.DrawSubject,
            SubjectId = "PART-BASELINE",
        });

        await Assert.That(result.Ok).IsTrue();
        await Assert.That(result.Paths).IsNotNull();
        await Assert.That(File.Exists(result.Paths![0])).IsTrue();
        await Assert.That(File.ReadAllText(result.Paths[0])).Contains("PART-BASELINE", StringComparison.Ordinal);
    }
}