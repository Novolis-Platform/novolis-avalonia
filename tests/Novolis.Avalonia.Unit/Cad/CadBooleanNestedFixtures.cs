using Novolis.Avalonia.Cad.Services;
using Novolis.Cad.Evaluation;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

internal static class CadBooleanNestedFixtures
{
    internal static (CadDocument Document, NestedBooleanIds Ids) CreateConsumerListedFirst()
    {
        var aId = Guid.NewGuid();
        var bId = Guid.NewGuid();
        var cId = Guid.NewGuid();
        var innerId = Guid.NewGuid();
        var outerId = Guid.NewGuid();

        var inner = CadBooleanTestEntities.Boolean(innerId, "subtract", aId, bId);
        var outer = CadBooleanTestEntities.Boolean(outerId, "subtract", innerId, cId);

        var doc = new CadDocument();
        doc.Entities.AddRange(
        [
            outer,
            CadBooleanTestEntities.Box(aId, [0f, 0f, 0f], [2f, 1f, 1f]),
            CadBooleanTestEntities.Box(bId, [0.5f, 0f, 0f], [0.5f, 0.5f, 0.5f]),
            CadBooleanTestEntities.Box(cId, [-0.5f, 0f, 0f], [0.4f, 0.4f, 0.4f]),
            inner,
        ]);

        return (doc, new NestedBooleanIds(aId, bId, cId, innerId, outerId));
    }

    internal static async Task AssertEvaluatesAsync(CadDocument doc, NestedBooleanIds ids)
    {
        var ordered = CadModelEvaluator.OrderForCadEvaluation(doc.Entities);
        var outerIdx = ordered.FindIndex(e => e.Id == ids.Outer);
        var innerIdx = ordered.FindIndex(e => e.Id == ids.Inner);
        await Assert.That(innerIdx).IsLessThan(outerIdx);

        var cache = new CadModelEvaluator().Evaluate(doc);
        await Assert.That(cache.CadMeshes.ContainsKey(ids.Inner)).IsTrue();
        await Assert.That(cache.CadMeshes.ContainsKey(ids.Outer)).IsTrue();
        await Assert.That(cache.CadMeshes[ids.Outer].TriangleCount).IsGreaterThan(0);
    }
}