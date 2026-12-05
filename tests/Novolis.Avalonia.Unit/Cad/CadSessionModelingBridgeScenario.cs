using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Session;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

internal static class CadSessionModelingBridgeScenario
{
    internal static async Task RunAsync(CadDocumentSession doc, CadSessionService cad)
    {
        var box = new CadEntity { Kind = "box", Center = [0f, 0f, 0f], HalfExtents = [0.5f, 0.5f, 0.5f] };
        cad.Bus.Execute(new AddEntityCommand(box));
        doc.SelectedId = box.Id;

        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Split, SourceId = box.Id }).Ok).IsTrue();
        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Group, MemberIds = [box.Id] }).Ok).IsTrue();
        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Connect, MemberIds = [box.Id], Mode = "group" }).Ok).IsTrue();
        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.AddMaterial }).Ok).IsTrue();
        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.AddCamera }).Ok).IsTrue();

        var mesh = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.MeshFromSolid, SourceId = box.Id });
        await Assert.That(mesh.Ok).IsTrue();
        var meshEntity = doc.Document.Entities.First(e => e.Kind == "meshFromSolid");
        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Weld, SourceId = meshEntity.Id }).Ok).IsTrue();
        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Optimize, SourceId = meshEntity.Id }).Ok).IsTrue();
        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Bridge, SourceId = meshEntity.Id }).Ok).IsTrue();
    }
}