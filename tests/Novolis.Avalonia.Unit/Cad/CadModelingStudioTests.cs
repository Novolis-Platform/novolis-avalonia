using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Cad.Session;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadModelingStudioTests
{
    private static (CadDocumentSession Doc, CadCommandDispatcher Dispatcher, CadSessionService Cad) Create()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-model-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var doc = new CadDocumentSession(settings);
        doc.NewDocument();
        var bus = new CadCommandBus(doc);
        var dispatcher = new CadCommandDispatcher(doc, bus, settings);
        var cad = new CadSessionService(doc, settings, bus, dispatcher);
        dispatcher.SessionExecute = cad.Execute;
        return (doc, dispatcher, cad);
    }

    [Test]
    public async Task Session_CreatesPrimitives_And_CopiesRotatesScales()
    {
        var (doc, _, cad) = Create();
        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.AddCylinder }).Ok).IsTrue();
        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.AddSphere }).Ok).IsTrue();
        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.AddCone }).Ok).IsTrue();
        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.AddTube }).Ok).IsTrue();
        await Assert.That(cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.AddWedge }).Ok).IsTrue();
        await Assert.That(doc.Document.Entities.Count(e => e.Kind is "cylinder" or "sphere" or "cone" or "tube" or "wedge")).IsEqualTo(5);

        var box = cad.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.AddBox,
            Center = [0f, 0.5f, 0f],
            Spacing = [0.5f, 0.5f, 0.5f],
        });
        await Assert.That(box.Ok).IsTrue();
        var copy = cad.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Copy,
            Spacing = [2f, 0f, 0f],
        });
        await Assert.That(copy.Ok).IsTrue();
        await Assert.That(doc.Document.Entities.Count(e => e.Kind == "box")).IsEqualTo(2);

        var rotate = cad.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Rotate,
            Properties = new Dictionary<string, string> { ["degrees"] = "90" },
        });
        await Assert.That(rotate.Ok).IsTrue();

        var scale = cad.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Scale,
            Properties = new Dictionary<string, string> { ["factor"] = "2" },
        });
        await Assert.That(scale.Ok).IsTrue();
        var scaled = doc.Document.Entities.First(e => e.Id == doc.SelectedId);
        await Assert.That(scaled.HalfExtents![0]).IsEqualTo(1f);
    }

    [Test]
    public async Task Session_AddsPolylineAndArc_And_OffsetsLine()
    {
        var (doc, dispatcher, cad) = Create();
        await Assert.That(dispatcher.TryDispatch("Polyline(Point(0,0), Point(2,0), Point(2,2))")).IsNull();
        await Assert.That(dispatcher.TryDispatch("Arc(0,0,0,1,0,90)")).IsNull();
        await Assert.That(doc.Document.Entities.Any(e => e.Kind == "polyline")).IsTrue();
        await Assert.That(doc.Document.Entities.Any(e => e.Kind == "arc")).IsTrue();

        var line = cad.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.AddLine,
            Properties = new Dictionary<string, string>
            {
                ["a"] = "0,0,0",
                ["b"] = "2,0,0",
            },
        });
        await Assert.That(line.Ok).IsTrue();
        var offset = cad.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Offset,
            Properties = new Dictionary<string, string> { ["distance"] = "0.5" },
        });
        await Assert.That(offset.Ok).IsTrue();
        var moved = doc.Document.Entities.First(e => e.Kind == "line");
        await Assert.That(moved.A![2]).IsEqualTo(0.5f);
    }

    [Test]
    public async Task Dispatch_ConeWedgeCopyRotate()
    {
        var (doc, dispatcher, _) = Create();
        await Assert.That(dispatcher.TryDispatch("Cone(0.4, 1.2)")).IsNull();
        await Assert.That(dispatcher.TryDispatch("Wedge(1, 0.5, 1)")).IsNull();
        await Assert.That(doc.Document.Entities.Any(e => e.Kind == "cone")).IsTrue();
        await Assert.That(doc.Document.Entities.Any(e => e.Kind == "wedge")).IsTrue();
        await Assert.That(dispatcher.TryDispatch("Copy(1,0,0)")).IsNull();
        await Assert.That(doc.Document.Entities.Count(e => e.Kind == "wedge")).IsEqualTo(2);
        await Assert.That(dispatcher.TryDispatch("Rotate(90)")).IsNull();
        await Assert.That(dispatcher.TryDispatch("Scale(1.5)")).IsNull();
        await Assert.That(doc.Document.Entities.Count(e => e.Kind == "wedge")).IsEqualTo(2);
    }
}
