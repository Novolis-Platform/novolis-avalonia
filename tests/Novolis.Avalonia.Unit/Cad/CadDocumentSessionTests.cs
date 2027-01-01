using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Hierarchy;
using Novolis.Cad.Primitives;
using Novolis.Cad.Visibility;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadDocumentSessionTests
{
    [Test]
    public async Task SaveTo_And_OpenFromPath_RoundTrip()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-doc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = new CadEditorSettings(root);
            var session = new CadDocumentSession(settings);
            session.NewDocument();
            session.Document.Entities.Add(new CadEntity
            {
                Name = "Seed",
                Kind = "line",
                A = [0f, 0f, 0f],
                B = [1f, 0f, 0f],
            });
            var path = Path.Combine(root, "test.cadjson");
            session.SaveTo(path);
            await Assert.That(File.Exists(path)).IsTrue();

            session.SliceTopY = 3.2f;
            settings.Save();
            var reloaded = new CadEditorSettings(root);
            reloaded.Load();
            await Assert.That(reloaded.Settings.SliceTopY).IsNull();
            session.OpenFromPath(path);
            await Assert.That(session.IsDirty).IsFalse();
            await Assert.That(session.Document.Format).IsEqualTo("novolis.cad");
            await Assert.That(session.Document.Entities.Count).IsGreaterThan(0);
            await Assert.That(session.SliceTopY).IsNull();
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
        }
    }

    [Test]
    public async Task SetSelection_Additive_KeepsPriorSelection()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-sel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var session = new CadDocumentSession(settings);
        session.NewDocument();
        session.Document.Entities.Add(new CadEntity { Name = "A", Kind = "line", A = [0f, 0f, 0f], B = [1f, 0f, 0f] });
        session.Document.Entities.Add(new CadEntity { Name = "B", Kind = "line", A = [0f, 0f, 1f], B = [1f, 0f, 1f] });
        var a = session.Document.Entities[0].Id;
        var b = session.Document.Entities[1].Id;

        session.SetSelection(a);
        session.SetSelection(b, additive: true);
        await Assert.That(session.SelectedId).IsEqualTo(b);
        await Assert.That(session.SelectedIds).Contains(a);
        await Assert.That(session.SelectedIds).Contains(b);
    }

    [Test]
    public async Task SelectEntities_NotifiesListeners()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-seln-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var session = new CadDocumentSession(settings);
        session.NewDocument();
        session.Document.Entities.Add(new CadEntity { Name = "Seed", Kind = "line", A = [0f, 0f, 0f], B = [1f, 0f, 0f] });
        var id = session.Document.Entities[0].Id;
        var notified = 0;
        var selectionOnly = false;
        session.Changed += () =>
        {
            notified++;
            selectionOnly = session.LastChangeWasSelection;
        };

        session.SelectEntities([id]);
        await Assert.That(session.SelectedId).IsEqualTo(id);
        await Assert.That(notified).IsGreaterThan(0);
        await Assert.That(selectionOnly).IsTrue();
        await Assert.That(session.LastChangeWasSelection).IsFalse();
    }

    [Test]
    public async Task OpenOrCreateDefault_CreatesStarterWhenMissing()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-open-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = new CadEditorSettings(root);
            var session = new CadDocumentSession(settings);
            session.OpenOrCreateDefault();
            await Assert.That(File.Exists(settings.DocumentPath)).IsTrue();
            await Assert.That(session.Document.Layers.Count).IsGreaterThan(0);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
        }
    }

    [Test]
    public async Task MarkDirty_RaisesChanged()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-dirty-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var session = new CadDocumentSession(settings);
        session.NewDocument();
        var fired = false;
        session.Changed += () => fired = true;
        session.MarkDirty();
        await Assert.That(fired).IsTrue();
        await Assert.That(session.IsDirty).IsTrue();
    }

    [Test]
    public async Task SelectedEntity_ReturnsEntityOrNull()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-entity-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var session = new CadDocumentSession(settings);
        session.NewDocument();
        await Assert.That(session.SelectedEntity).IsNull();
        session.Document.Entities.Add(new CadEntity { Name = "Seed", Kind = "line", A = [0f, 0f, 0f], B = [1f, 0f, 0f] });
        var id = session.Document.Entities[0].Id;
        session.SelectedId = id;
        await Assert.That(session.SelectedEntity).IsNotNull();
        await Assert.That(session.SelectedEntity!.Id).IsEqualTo(id);
        await Assert.That(session.SelectedIds).Contains(id);
    }

    [Test]
    public async Task BindHierarchy_BindsVisibility_AndNewDocumentClearsIt()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-hierarchy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var session = new CadDocumentSession(new CadEditorSettings(root));
            session.NewDocument();
            session.Document.Entities.Add(new CadEntity { Name = "Seed", Kind = "line", A = [0f, 0f, 0f], B = [1f, 0f, 0f] });
            var entityId = session.Document.Entities[0].Id;
            var hierarchy = new CadHierarchyRegistry { RootId = "DOC" };
            hierarchy.RegisterAssembly(new CadHierarchyAssembly(AssemblyId.Of("DOC"), "Document"));
            hierarchy.RegisterPart(new CadHierarchyPart(
                PartId.Of("PART-BASELINE"),
                AssemblyId.Of("DOC"),
                "Baseline",
                entityId));

            session.BindHierarchy(hierarchy);
            session.Visibility.SetLocal("PART-BASELINE", LocalVisibility.Hidden);

            await Assert.That(session.Hierarchy).IsEqualTo(hierarchy);
            await Assert.That(session.Visibility.IsEntityEffectivelyVisible(entityId)).IsFalse();

            session.NewDocument();
            session.Document.Entities.Add(new CadEntity { Name = "Seed", Kind = "line", A = [0f, 0f, 0f], B = [1f, 0f, 0f] });

            await Assert.That(session.Hierarchy).IsNotNull();
            await Assert.That(session.Visibility.IsEntityEffectivelyVisible(session.Document.Entities[0].Id)).IsTrue();
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
        }
    }

    [Test]
    public async Task IsolateSave_WritesParentDocumentNotTheWorkingSet()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-workset-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = new CadEditorSettings(root);
            var session = new CadDocumentSession(settings);
            session.NewDocument();
            session.Document.Entities.Add(new CadEntity { Name = "Seed", Kind = "line", A = [0f, 0f, 0f], B = [1f, 0f, 0f] });
            var parentCount = session.Document.Entities.Count;
            var path = Path.Combine(root, "ship.cadjson");
            session.SaveTo(path);

            session.SetSelection(session.Document.Entities[0].Id);
            session.IsolateSelection(local: true);
            await Assert.That(session.InWorkingSet).IsTrue();
            await Assert.That(session.Document.Entities.Count).IsEqualTo(1);
            await Assert.That(CadWorkFrame.IsLocal(session.Document)).IsTrue();

            session.Save();
            var saved = CadDocumentFile.Open(path);
            await Assert.That(saved.Entities.Count).IsEqualTo(parentCount);
            await Assert.That(session.InWorkingSet).IsTrue();
            await Assert.That(session.Document.Entities.Count).IsEqualTo(1);

            session.CommitWorkingSet();
            await Assert.That(session.InWorkingSet).IsFalse();
            await Assert.That(session.Document.Entities.Count).IsEqualTo(parentCount);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
        }
    }

    [Test]
    public async Task IncludeSupports_AddsPlatformInsideOpenWorkingSet()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-support-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var floor = SupportBox("floor", [0f, -0.025f, 0f], [4.0f, 0.025f, 4.0f]);
            var dais = SupportCylinder("dais", [0f, 0.05f, 0f], 1.3f, 0.1f, floor.Id);
            var plinth = SupportBox("plinth", [0f, 0.265f, 0f], [0.225f, 0.165f, 0.2f], dais.Id);
            var path = Path.Combine(root, "station.cadjson");
            var document = new CadDocument { Name = "station", Entities = [floor, dais, plinth] };
            CadVec.EnsureDefaultLayer(document);
            CadDocumentFile.Save(document, path);

            var settings = new CadEditorSettings(root);
            var session = new CadDocumentSession(settings);
            session.OpenFromPath(path);
            session.SetSelection(plinth.Id);
            session.IsolateSelection(local: true);
            await Assert.That(session.Document.Entities.Select(entity => entity.Name!).ToArray())
                .IsEquivalentTo(["plinth"]);

            var added = session.IncludeSupports();
            await Assert.That(added).IsEqualTo(1);
            await Assert.That(session.InWorkingSet).IsTrue();
            await Assert.That(session.Document.Entities.Select(entity => entity.Name!).OrderBy(name => name).ToArray())
                .IsEquivalentTo(["dais", "plinth"]);
            await Assert.That(session.DocumentPath).IsEqualTo(path);

            session.CommitWorkingSet();
            await Assert.That(session.InWorkingSet).IsFalse();
            await Assert.That(session.Document.Entities.Count).IsEqualTo(3);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
        }
    }

    [Test]
    public async Task NestedIsolate_CommitReturnsToParentWorkingSet()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-nested-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var floor = SupportBox("floor", [0f, -0.025f, 0f], [4.0f, 0.025f, 4.0f]);
            var dais = SupportCylinder("dais", [0f, 0.05f, 0f], 1.3f, 0.1f, floor.Id);
            var plinth = SupportBox("plinth", [0f, 0.265f, 0f], [0.225f, 0.165f, 0.2f], dais.Id);
            var path = Path.Combine(root, "station.cadjson");
            var document = new CadDocument { Name = "station", Entities = [floor, dais, plinth] };
            CadVec.EnsureDefaultLayer(document);
            CadDocumentFile.Save(document, path);

            var settings = new CadEditorSettings(root);
            var session = new CadDocumentSession(settings);
            session.OpenFromPath(path);
            session.SetSelection(dais.Id);
            session.IsolateSelection(local: true);
            await Assert.That(session.WorkingSetDepth).IsEqualTo(1);

            session.SetSelection(session.Document.Entities.First(entity => entity.Name == "plinth").Id);
            session.IsolateSelection(local: true);
            await Assert.That(session.WorkingSetDepth).IsEqualTo(2);
            await Assert.That(session.Document.Entities.Any(entity => entity.Name == "plinth")).IsTrue();

            session.CommitWorkingSet();
            await Assert.That(session.WorkingSetDepth).IsEqualTo(1);
            await Assert.That(session.Document.Entities.Any(entity => entity.Name == "dais")).IsTrue();

            session.CommitWorkingSet();
            await Assert.That(session.InWorkingSet).IsFalse();
            await Assert.That(session.Document.Entities.Count).IsEqualTo(3);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
        }
    }

    private static CadEntity SupportBox(string name, float[] center, float[] half, Guid? parent = null) =>
        new()
        {
            Name = name,
            Kind = "box",
            Center = center,
            HalfExtents = half,
            ParentId = parent,
        };

    private static CadEntity SupportCylinder(string name, float[] center, float radius, float height, Guid parent) =>
        new()
        {
            Name = name,
            Kind = "cylinder",
            Center = center,
            Radius = radius,
            Height = height,
            ParentId = parent,
        };

    [Test]
    public async Task NewDocument_ResetsPlanElevationAfterStackedDocument()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-elev-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = new CadEditorSettings(root);
            var session = new CadDocumentSession(settings);
            session.NewDocument();
            for (var i = 0; i < 8; i++)
            {
                session.Document.Entities.Add(new CadEntity
                {
                    Kind = i % 2 == 0 ? "wall" : "space",
                    Name = i % 2 == 0 ? $"wall-{i}" : $"space-{i}",
                    Points = i % 2 == 0
                        ? [[0f, 4.4f, 0f], [2f, 4.4f, 0f]]
                        : [[-1f, 4.4f, -1f], [1f, 7f, 1f]],
                });
            }

            settings.Settings.DrawElevation = 4.4f;
            session.NewDocument();
            await Assert.That(session.Document.Name).IsEqualTo("Untitled");
            await Assert.That(settings.Settings.DrawElevation).IsEqualTo(0f);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
        }
    }

    [Test]
    public async Task IsolateSpace_KeepsNamedSpaceMembers()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-space-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = new CadEditorSettings(root);
            var session = new CadDocumentSession(settings);
            session.NewDocument();
            var member = new CadEntity { Name = "Seed", Kind = "line", A = [0f, 0f, 0f], B = [1f, 0f, 0f] };
            session.Document.Entities.Add(member);
            session.Document.Entities.Add(new CadEntity { Name = "Outside", Kind = "line", A = [20f, 0f, 0f], B = [21f, 0f, 0f] });
            var spaceId = Guid.NewGuid();
            session.Document.Entities.Add(new CadEntity
            {
                Id = spaceId,
                Kind = "space",
                Name = "ROOM",
                Points = [[-2f, 4.4f, 22f], [2f, 7.2f, 28f]],
                Hooks = [new CadHook { Id = Guid.NewGuid(), Tag = "origin", Position = [0f, 6f, 25f] }],
            });
            member.SpaceIds = [spaceId];
            session.SetSelection(spaceId);
            session.IsolateSpace(local: true);
            await Assert.That(session.Document.Entities.Any(entity => entity.Name == "ROOM")).IsTrue();
            await Assert.That(session.Document.Entities.Any(entity => entity.Id == member.Id)).IsTrue();
            await Assert.That(session.Document.Entities.Count).IsLessThan(session.ParentDocument!.Entities.Count);
            await Assert.That(CadWorkFrame.SpaceOf(session.Document)).IsEqualTo("ROOM");
            await Assert.That(session.Document.Entities.First(entity => entity.Name == "ROOM").Points![0][1]).IsEqualTo(0f);
            await Assert.That(settings.Settings.DrawElevation).IsEqualTo(0f);
            await Assert.That(session.DocumentPath).IsNotEmpty();
            await Assert.That(CadMaterialLibrary.For(session.Document).DocumentDirectory)
                .IsEqualTo(Path.GetDirectoryName(session.DocumentPath));
            await Assert.That(session.SliceTopY).IsNotNull();
            await Assert.That(session.SliceTopY!.Value).IsEqualTo(2.8f).Within(1e-4f);
            session.DiscardWorkingSet();
            await Assert.That(session.SliceTopY).IsNull();
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
        }
    }
}
