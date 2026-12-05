using System.Numerics;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Evaluation;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Cad.Session;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadBooleanArrayInstanceTests
{
    [Test]
    public async Task Boolean_Union_Intersect_Difference_Semantics()
    {
        var (doc, ids) = CadBooleanSemanticsFixtures.CreateUnionIntersectDifference();
        var cache = new CadModelEvaluator().Evaluate(doc);
        await CadBooleanSemanticsFixtures.AssertUnionIntersectDifferenceAsync(cache, ids);
    }

    [Test]
    public async Task NestedBoolean_EvaluatesWhenConsumerListedFirst()
    {
        var (doc, ids) = CadBooleanNestedFixtures.CreateConsumerListedFirst();
        await CadBooleanNestedFixtures.AssertEvaluatesAsync(doc, ids);
    }

    [Test]
    public async Task Connect_FuseSolid_UsesEvaluatedBooleanMeshes()
    {
        var aId = Guid.NewGuid();
        var bId = Guid.NewGuid();
        var boolId = Guid.NewGuid();
        var connectId = Guid.NewGuid();
        var a = CadBooleanTestEntities.Box(aId, [0f, 0f, 0f], [1f, 1f, 1f]);
        var b = CadBooleanTestEntities.Box(bId, [3f, 0f, 0f], [0.5f, 0.5f, 0.5f]);
        var boolean = new CadEntity
        {
            Id = boolId, Kind = "boolean", Operation = "union", Mode = "solid",
            TargetId = aId, CutterId = bId, LeftId = aId, RightId = bId,
        };
        var connect = new CadEntity
        {
            Id = connectId, Kind = "connect", Mode = "fuseSolid",
            MemberIds = [boolId, bId],
        };
        var doc = new CadDocument();
        doc.Entities.AddRange([a, b, boolean, connect]);

        var cache = new CadModelEvaluator().Evaluate(doc);
        await Assert.That(cache.CadMeshes.ContainsKey(connectId)).IsTrue();
        await Assert.That(cache.CadMeshes[connectId].TriangleCount)
            .IsGreaterThanOrEqualTo(cache.CadMeshes[boolId].TriangleCount);
    }

    [Test]
    public async Task Array_LinearInstances_FusedSolid_SeparateCopies()
    {
        var srcId = Guid.NewGuid();

        var instanceOnly = new CadDocument();
        instanceOnly.Entities.AddRange(
        [
            CadBooleanTestEntities.Box(srcId, [0f, 0f, 0f], [0.2f, 0.2f, 0.2f]),
            new CadEntity
            {
                Id = Guid.NewGuid(), Kind = "arrayInstance", PrototypeId = srcId, SourceId = srcId,
                Counts = [3, 1, 1], Spacing = [1f, 0f, 0f], Realization = "instances",
            },
        ]);
        var instCache = new CadModelEvaluator().Evaluate(instanceOnly);
        await Assert.That(instCache.Instances.Count).IsEqualTo(3);
        await Assert.That(instCache.Instances.All(i => i.Mesh is not null)).IsTrue();
        await Assert.That(ReferenceEquals(instCache.Instances[0].Mesh, instCache.Instances[1].Mesh)).IsTrue();

        var fusedId = Guid.NewGuid();
        var fusedOnly = new CadDocument();
        fusedOnly.Entities.AddRange(
        [
            CadBooleanTestEntities.Box(srcId, [0f, 0f, 0f], [0.2f, 0.2f, 0.2f]),
            new CadEntity
            {
                Id = fusedId, Kind = "arrayInstance", PrototypeId = srcId, SourceId = srcId,
                Counts = [2, 2, 1], Spacing = [1f, 1f, 0f], Realization = "fusedSolid",
            },
        ]);
        var fusedCache = new CadModelEvaluator().Evaluate(fusedOnly);
        await Assert.That(fusedCache.ModeledMeshes.ContainsKey(fusedId)).IsTrue();
        await Assert.That(fusedCache.ModeledMeshes[fusedId].TriangleCount)
            .IsEqualTo(fusedCache.CadMeshes[srcId].TriangleCount * 4);
        await Assert.That(fusedCache.Instances.Count).IsEqualTo(0);

        var sepId = Guid.NewGuid();
        var sepOnly = new CadDocument();
        sepOnly.Entities.AddRange(
        [
            CadBooleanTestEntities.Box(srcId, [0f, 0f, 0f], [0.2f, 0.2f, 0.2f]),
            new CadEntity
            {
                Id = sepId, Kind = "arrayInstance", PrototypeId = srcId, SourceId = srcId,
                Counts = [2, 1, 1], Spacing = [2f, 0f, 0f], Realization = "separateCopies",
            },
        ]);
        var sepCache = new CadModelEvaluator().Evaluate(sepOnly);
        await Assert.That(sepCache.Instances.Count).IsEqualTo(2);
        await Assert.That(sepCache.Instances[0].Mesh).IsNotNull();
        await Assert.That(sepCache.Instances[1].Mesh).IsNotNull();
        await Assert.That(ReferenceEquals(sepCache.Instances[0].Mesh, sepCache.Instances[1].Mesh)).IsFalse();
        await Assert.That(sepCache.ModeledMeshes.ContainsKey(sepId)).IsTrue();
    }

    [Test]
    public async Task Array_Radial_ExpandPattern()
    {
        var srcId = Guid.NewGuid();
        var arrId = Guid.NewGuid();
        var doc = new CadDocument();
        doc.Entities.AddRange(
        [
            CadBooleanTestEntities.Box(srcId, [1f, 0f, 0f], [0.1f, 0.1f, 0.1f]),
            new CadEntity
            {
                Id = arrId, Kind = "arrayInstance", PrototypeId = srcId, SourceId = srcId,
                Counts = [4], Axis = [0f, 1f, 0f], StepRadians = MathF.PI / 2f, Realization = "instances",
            },
        ]);
        var cache = new CadModelEvaluator().Evaluate(doc);
        await Assert.That(cache.Instances.Count).IsEqualTo(4);
    }

    [Test]
    public async Task SingleInstance_PlacesPrototype()
    {
        var srcId = Guid.NewGuid();
        var instId = Guid.NewGuid();
        var doc = new CadDocument();
        doc.Entities.AddRange(
        [
            CadBooleanTestEntities.Box(srcId, [0f, 0f, 0f], [0.5f, 0.5f, 0.5f]),
            new CadEntity
            {
                Id = instId, Kind = "instance", PrototypeId = srcId,
                Transform = new CadTransform { Center = [2f, 0f, 0f] },
            },
        ]);
        var cache = new CadModelEvaluator().Evaluate(doc);
        await Assert.That(cache.Instances.Count).IsEqualTo(1);
        await Assert.That(cache.Instances[0].SourceId).IsEqualTo(srcId);
        await Assert.That(cache.Instances[0].Transform.M41).IsEqualTo(2f);
    }

    [Test]
    public async Task Session_Boolean_Instance_RadialClone()
    {
        using var temp = new CadUnitTestTempDirectory("novolis-cad-bool-");
        await CadSessionBooleanRadialScenario.RunAsync(temp.Path);
    }
}
