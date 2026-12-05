using Novolis.Cad.Evaluation;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

internal static class CadBooleanSemanticsFixtures
{
    internal static (CadDocument Document, BooleanSemanticsIds Ids) CreateUnionIntersectDifference()
    {
        var aId = Guid.NewGuid();
        var bId = Guid.NewGuid();
        var cId = Guid.NewGuid();
        var unionId = Guid.NewGuid();
        var intersectId = Guid.NewGuid();
        var diffId = Guid.NewGuid();

        var doc = new CadDocument();
        doc.Entities.AddRange(
        [
            CadBooleanTestEntities.Box(aId, [0f, 0f, 0f], [1f, 1f, 1f]),
            CadBooleanTestEntities.Box(bId, [1f, 0f, 0f], [0.25f, 1.1f, 1.1f]),
            CadBooleanTestEntities.Box(cId, [1f, 0f, 0f], [0.3f, 1.2f, 1.2f]),
            CadBooleanTestEntities.Boolean(unionId, "union", aId, bId),
            CadBooleanTestEntities.Boolean(intersectId, "intersect", aId, cId),
            CadBooleanTestEntities.Boolean(diffId, "subtract", aId, bId),
        ]);

        return (doc, new BooleanSemanticsIds(aId, bId, unionId, intersectId, diffId));
    }

    internal static async Task AssertUnionIntersectDifferenceAsync(CadEvaluationCache cache, BooleanSemanticsIds ids)
    {
        var leftTris = cache.CadMeshes[ids.A].TriangleCount;
        await Assert.That(cache.CadMeshes[ids.Union].TriangleCount).IsEqualTo(leftTris + cache.CadMeshes[ids.B].TriangleCount);
        await Assert.That(cache.CadMeshes[ids.Intersect].TriangleCount).IsGreaterThan(0);
        await Assert.That(cache.CadMeshes[ids.Intersect].TriangleCount).IsLessThan(leftTris);
        await Assert.That(cache.CadMeshes[ids.Diff].TriangleCount).IsLessThan(leftTris);
    }
}