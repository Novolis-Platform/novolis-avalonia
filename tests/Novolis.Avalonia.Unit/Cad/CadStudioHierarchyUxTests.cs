using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Cad.Session;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadStudioHierarchyUxTests
{
    [Test]
    public async Task Reparent_NestsSelectionUnderTarget()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var crate = AddBox(doc, "Crate");
            var lid = AddBox(doc, "Lid");

            var result = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Reparent,
                MemberIds = [lid.Id],
                TargetId = crate.Id,
            });
            await Assert.That(result.Ok).IsTrue().Because(result.Message);
            await Assert.That(CadEntityOwnership.ParentOf(lid)).IsEqualTo(crate.Id);

            cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Undo });
            var restored = doc.Document.Entities.First(entity => entity.Name == "Lid");
            await Assert.That(CadEntityOwnership.ParentOf(restored)).IsNull();
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task Group_And_Ungroup_RoundTrip()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var a = AddBox(doc, "A");
            var b = AddBox(doc, "B");
            doc.SelectEntities([a.Id, b.Id]);

            var grouped = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Group });
            await Assert.That(grouped.Ok).IsTrue().Because(grouped.Message);
            var group = doc.Document.Entities.Single(entity => entity.Kind == "group");
            await Assert.That(CadEntityOwnership.ParentOf(a)).IsEqualTo(group.Id);

            doc.SelectEntities([group.Id]);
            var ungrouped = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Ungroup });
            await Assert.That(ungrouped.Ok).IsTrue().Because(ungrouped.Message);
            await Assert.That(doc.Document.Entities.Any(entity => entity.Kind == "group")).IsFalse();
            await Assert.That(CadEntityOwnership.ParentOf(doc.Document.Entities.First(entity => entity.Name == "A"))).IsNull();
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task Reorder_And_MoveOut_ChangeHierarchy()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var parent = AddBox(doc, "Parent");
            var child = AddBox(doc, "Child");
            var other = AddBox(doc, "Other");
            cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Reparent,
                MemberIds = [child.Id],
                TargetId = parent.Id,
            });

            var moved = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.MoveOut,
                MemberIds = [child.Id],
            });
            await Assert.That(moved.Ok).IsTrue().Because(moved.Message);
            await Assert.That(CadEntityOwnership.ParentOf(doc.Document.Entities.First(entity => entity.Name == "Child"))).IsNull();

            var reordered = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Reorder,
                MemberIds = [other.Id],
                TargetId = parent.Id,
                Mode = "before",
            });
            await Assert.That(reordered.Ok).IsTrue().Because(reordered.Message);
            await Assert.That(doc.Document.Entities.First(entity => entity.Name == "Other").Order).IsNotNull();
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task RefreshMembership_RewritesCachedSpaceIds()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var space = new CadEntity
            {
                Kind = "space",
                Name = "BRIDGE",
                Points = [CadVec.Xyz(0, 0, 0), CadVec.Xyz(4, 0, 0), CadVec.Xyz(4, 0, 4), CadVec.Xyz(0, 0, 4)],
                Height = 3,
            };
            var chair = AddBox(doc, "Chair");
            chair.Center = [1f, 0.5f, 1f];
            chair.HalfExtents = [0.3f, 0.4f, 0.3f];
            doc.Document.Entities.Add(space);
            chair.SpaceIds = null;

            var result = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.RefreshMembership });
            await Assert.That(result.Ok).IsTrue().Because(result.Message);
            await Assert.That(chair.SpaceIds).IsNotNull();
            await Assert.That(chair.SpaceIds!).Contains(space.Id);
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task TreeSelection_UsesAllSelectedIdsAndDistinguishesGroupsWithTheSameLabel()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var selected = new HashSet<Guid> { first, second };
        var firstRow = new CadHierarchyNode { Id = "part1", Name = "Panel", Kind = "entity", EntityId = first };
        var secondRow = new CadHierarchyNode { Id = "part2", Name = "Panel", Kind = "entity", EntityId = second };
        var group = new CadHierarchyNode { Id = "group1", Name = "Panels", Kind = "group" };
        var sameName = new CadHierarchyNode { Id = "group2", Name = "Panels", Kind = "group" };
        await Assert.That(CadSceneTree.MatchesSelection(firstRow, null, selected.Contains)).IsTrue();
        await Assert.That(CadSceneTree.MatchesSelection(secondRow, null, selected.Contains)).IsTrue();
        selected.Remove(first);
        await Assert.That(CadSceneTree.MatchesSelection(firstRow, null, selected.Contains)).IsFalse();
        await Assert.That(CadSceneTree.MatchesSelection(group, "group1", selected.Contains)).IsTrue();
        await Assert.That(CadSceneTree.MatchesSelection(sameName, "group1", selected.Contains)).IsFalse();
        await Assert.That(CadSceneTree.MatchesSelection(secondRow, "group1", selected.Contains)).IsFalse();
    }

    private static (CadDocumentSession Doc, CadSessionService Cad) OpenSession(string root)
    {
        var settings = new CadEditorSettings(root);
        var doc = new CadDocumentSession(settings);
        doc.NewDocument();
        var bus = new CadCommandBus(doc);
        var dispatcher = new CadCommandDispatcher(doc, bus, settings);
        return (doc, new CadSessionService(doc, settings, bus, dispatcher));
    }

    private static CadEntity AddBox(CadDocumentSession doc, string name)
    {
        var box = new CadEntity
        {
            Kind = "box",
            Name = name,
            Center = [0f, 0.5f, 0f],
            HalfExtents = [0.4f, 0.5f, 0.4f],
            LayerId = doc.Document.Layers[0].Id,
        };
        doc.Document.Entities.Add(box);
        return box;
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-hierarchy-ux-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void TryDelete(string root)
    {
        try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
    }
}
