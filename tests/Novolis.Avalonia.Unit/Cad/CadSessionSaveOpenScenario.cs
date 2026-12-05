using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Session;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

internal static class CadSessionSaveOpenScenario
{
    internal static async Task RunAsync(CadDocumentSession doc, CadSessionService cad, string root)
    {
        var path = Path.Combine(root, "saved.cadjson");
        cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.New });
        var before = doc.Document.Entities.Count;

        var box = new CadEntity { Kind = "box", Center = [0f, 0f, 0f], HalfExtents = [0.5f, 0.5f, 0.5f] };
        cad.Bus.Execute(new AddEntityCommand(box));
        doc.SelectedId = box.Id;

        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Save, Path = path }).Ok).IsTrue();
        await Assert.That(File.Exists(path)).IsTrue();

        cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.DeleteSelection });
        await Assert.That(doc.Document.Entities.Any(e => e.Id == box.Id)).IsFalse();

        cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Undo });
        await Assert.That(doc.Document.Entities.Any(e => e.Id == box.Id)).IsTrue();

        cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Open, Path = path });
        await Assert.That(doc.Document.Entities.Count).IsGreaterThanOrEqualTo(before);
    }
}