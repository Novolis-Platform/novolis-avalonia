using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Cad.Session;
using Novolis.Cad.Evaluation;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

internal static class CadSessionBooleanRadialScenario
{
    internal static async Task RunAsync(string root)
    {
        var settings = new CadEditorSettings(root);
        var session = new CadDocumentSession(settings);
        session.NewDocument();
        var target = new CadEntity { Kind = "box", Center = [0f, 0.5f, 0f], HalfExtents = [1f, 0.5f, 1f] };
        var cutter = new CadEntity { Kind = "box", Center = [0.4f, 0.5f, 0f], HalfExtents = [0.3f, 0.3f, 0.3f] };
        var bus = new CadCommandBus(session);
        bus.Execute(new AddEntityCommand(target));
        bus.Execute(new AddEntityCommand(cutter));
        var cad = new CadSessionService(session, settings, bus, new CadCommandDispatcher(session, bus, settings));

        await Assert.That(cad.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Boolean,
            TargetId = target.Id,
            CutterId = cutter.Id,
            Operation = "subtract",
        }).Ok).IsTrue();

        var boolEntity = session.Document.Entities.Single(e => e.Kind == "boolean");

        await Assert.That(cad.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Instance,
            PrototypeId = target.Id,
            Center = [3f, 0f, 0f],
        }).Ok).IsTrue();
        await Assert.That(session.Document.Entities.Any(e => e.Kind == "instance")).IsTrue();

        await Assert.That(cad.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Clone,
            SourceId = target.Id,
            Counts = [6],
            Axis = [0f, 1f, 0f],
            StepRadians = MathF.PI / 3f,
            Realization = "instances",
        }).Ok).IsTrue();

        var cloner = session.Document.Entities.Single(e => e.Kind == "arrayInstance");
        await Assert.That(cloner.Axis).IsNotNull();
        await Assert.That(cloner.StepRadians).IsEqualTo(MathF.PI / 3f);

        var cache = new CadModelEvaluator().Evaluate(session.Document);
        await Assert.That(cache.CadMeshes.ContainsKey(boolEntity.Id)).IsTrue();
        await Assert.That(cache.Instances.Count).IsGreaterThanOrEqualTo(7);
    }
}