using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Cad.Session;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadStudioIsolationUxTests
{
    [Test]
    public async Task OpenFromPath_KeepsLiveInsert()
    {
        var root = NewRoot();
        try
        {
            var unit = Path.Combine(root, "panel.cadjson");
            var parent = Path.Combine(root, "room.cadjson");
            SaveBox(unit, "panel");
            SaveInsert(parent, unit, "stall");

            var session = new CadDocumentSession(new CadEditorSettings(root));
            session.OpenFromPath(parent);
            await Assert.That(session.Document.Entities.Any(CadInsert.Is)).IsTrue();
            await Assert.That(session.Document.Entities.Any(entity => entity.Name == "stall/panel")).IsTrue();

            session.Save();
            var saved = CadDocumentFile.Open(parent);
            await Assert.That(saved.Entities.Count(CadInsert.Is)).IsEqualTo(1);
            await Assert.That(saved.Entities.Any(entity => entity.Name == "stall/panel")).IsFalse();
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task AsyncOpenAndReload_PreserveImportsSelectionAndActiveDocumentOnFailure()
    {
        var root = NewRoot();
        try
        {
            var unit = Path.Combine(root, "panel.cadjson");
            var parent = Path.Combine(root, "room.cadjson");
            SaveBox(unit, "panel");
            SaveInsert(parent, unit, "stall");
            var (doc, cad) = OpenSession(root);
            ICadSession session = cad;
            var opened = await session.ExecuteAsync(new() { ActionId = CadSessionActionIds.Open, Path = parent });
            await Assert.That(opened.Ok).IsTrue().Because(opened.Message);
            // The authored insert keeps its ID. Its live display members are regenerated on load.
            var insertId = doc.Document.Entities.Single(CadInsert.Is).Id;
            doc.SelectEntities([insertId]);
            var reload = await session.ExecuteAsync(new() { ActionId = CadSessionActionIds.Reload });
            await Assert.That(reload.Ok).IsTrue().Because(reload.Message);
            await Assert.That(doc.SelectedId).IsEqualTo(insertId);
            await Assert.That(doc.Document.Entities.Any(e => e.Name == "stall/panel")).IsTrue();

            var active = doc.Document;
            var failed = await session.ExecuteAsync(new()
            {
                ActionId = CadSessionActionIds.Open, Path = Path.Combine(root, "missing.cadjson"),
            });
            await Assert.That(failed.Ok).IsFalse();
            await Assert.That(ReferenceEquals(active, doc.Document)).IsTrue();
            await Assert.That(doc.SelectedId).IsEqualTo(insertId);
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task ViewportVisibility_ForAnImportDoesNotChangeTheSavedFile()
    {
        var root = NewRoot();
        try
        {
            var unit = Path.Combine(root, "panel.cadjson");
            var parent = Path.Combine(root, "room.cadjson");
            SaveBox(unit, "panel");
            SaveInsert(parent, unit, "stall");
            var (doc, cad) = OpenSession(root);
            doc.OpenFromPath(parent);
            var member = doc.Document.Entities.Single(e => e.Name == "stall/panel");
            var hidden = cad.Execute(new() { ActionId = CadSessionActionIds.Hide, MemberIds = [member.Id], Mode = "viewport" });
            await Assert.That(hidden.Ok).IsTrue().Because(hidden.Message);
            await Assert.That(CadViewVisibility.IsShown(doc, member)).IsFalse();
            await Assert.That(member.Visible).IsTrue();
            await Assert.That(doc.IsDirty).IsFalse();
            doc.Save();
            var saved = CadDocumentFile.Open(parent);
            await Assert.That(saved.Entities.Count(CadInsert.Is)).IsEqualTo(1);
            await Assert.That(saved.Entities.Any(e => e.Name == "stall/panel")).IsFalse();
            var shown = cad.Execute(new() { ActionId = CadSessionActionIds.Show, MemberIds = [member.Id], Mode = "viewport" });
            await Assert.That(shown.Ok).IsTrue().Because(shown.Message);
            await Assert.That(CadViewVisibility.IsShown(doc, member)).IsTrue();
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task IsolateAsFile_WritesSiblingAndInsert()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var box = AddBox(doc, "Chair");
            doc.SaveTo(Path.Combine(root, "room.cadjson"));
            doc.SelectEntities([box.Id]);

            var result = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.IsolateAsFile });
            await Assert.That(result.Ok).IsTrue().Because(result.Message);
            await Assert.That(doc.Document.Entities.Any(CadInsert.Is)).IsTrue();
            await Assert.That(File.Exists(Path.Combine(root, "Chair.cadjson"))).IsTrue();
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task MoveAndAlign_UseSelectionDistance()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var box = AddBox(doc, "Crate");
            doc.SelectEntities([box.Id]);

            var moved = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Move,
                Prompt = "1, 0, 0",
            });
            await Assert.That(moved.Ok).IsTrue().Because(moved.Message);
            await Assert.That(doc.Document.Entities.Single(entity => entity.Id == box.Id).Center![0]).IsEqualTo(1f);

            var aligned = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Align,
                Prompt = "0, 0.5, 0",
            });
            await Assert.That(aligned.Ok).IsTrue().Because(aligned.Message);
            await Assert.That(doc.Document.Entities.Single(entity => entity.Id == box.Id).Center![0]).IsEqualTo(0f);
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task IsolateObjects_HidesTheRest()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var keep = AddBox(doc, "Keep");
            var hide = AddBox(doc, "Hide");
            hide.Center = [3f, 0.5f, 0f];
            doc.SelectEntities([keep.Id]);

            var isolated = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.IsolateObjects });
            await Assert.That(isolated.Ok).IsTrue().Because(isolated.Message);
            await Assert.That(CadViewVisibility.IsShown(doc, keep)).IsTrue();
            await Assert.That(CadViewVisibility.IsShown(doc, hide)).IsFalse();

            var ended = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.EndIsolateObjects });
            await Assert.That(ended.Ok).IsTrue();
            await Assert.That(CadViewVisibility.IsShown(doc, hide)).IsTrue();
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task IsolateExplicitBranch_PreservesSelectionCameraAndSavedVisibility()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var parent = AddBox(doc, "Parent");
            var keep = AddBox(doc, "Keep");
            var hidden = AddBox(doc, "Already hidden");
            hidden.Visible = false;
            var sibling = AddBox(doc, "Other child");
            keep.ParentId = hidden.ParentId = sibling.ParentId = parent.Id;
            doc.SaveTo(Path.Combine(root, "scene.cadjson"));
            doc.SelectEntities([sibling.Id]);
            var fits = 0;
            cad.FitHandler = () => fits++;

            var isolated = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.IsolateObjects,
                MemberIds = [keep.Id, hidden.Id],
            });
            await Assert.That(isolated.Ok).IsTrue().Because(isolated.Message);
            await Assert.That(CadViewVisibility.IsShown(doc, keep)).IsTrue();
            await Assert.That(CadViewVisibility.IsShown(doc, sibling)).IsFalse();
            await Assert.That(CadViewVisibility.IsShown(doc, parent)).IsFalse();
            await Assert.That(CadViewVisibility.IsShown(doc, hidden)).IsFalse();
            await Assert.That(doc.SelectedId).IsEqualTo(sibling.Id);
            await Assert.That(doc.InWorkingSet).IsFalse();

            var empty = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.IsolateObjects, MemberIds = [] });
            await Assert.That(empty.Ok).IsFalse();
            await Assert.That(CadViewVisibility.IsShown(doc, keep)).IsTrue();
            await Assert.That(CadViewVisibility.IsShown(doc, sibling)).IsFalse();

            var restored = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.EndIsolateObjects,
                Mode = "keep-view",
            });
            await Assert.That(restored.Ok).IsTrue();
            await Assert.That(CadViewVisibility.IsShown(doc, sibling)).IsTrue();
            await Assert.That(CadViewVisibility.IsShown(doc, hidden)).IsFalse();
            await Assert.That(doc.IsDirty).IsFalse();
            await Assert.That(fits).IsEqualTo(0);
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task LayerView_HidesLayerMembers()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var box = AddBox(doc, "Wall");
            var layer = doc.Document.Layers[0];
            var hidden = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.SetLayerVisible,
                Kind = layer.Name,
                Mode = "false",
            });
            await Assert.That(hidden.Ok).IsTrue().Because(hidden.Message);
            await Assert.That(CadViewVisibility.IsShown(doc, box)).IsFalse();
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task IsolationMessages_DoNotSayWorkingSet()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var box = AddBox(doc, "Dais");
            doc.SelectEntities([box.Id]);
            var isolated = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.IsolateSubgraph });
            await Assert.That(isolated.Ok).IsTrue().Because(isolated.Message);
            await Assert.That(isolated.Message.Contains("Working set", StringComparison.OrdinalIgnoreCase)).IsFalse();
            var applied = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.CommitWorkingSet });
            await Assert.That(applied.Message).Contains("Applied");
        }
        finally { TryDelete(root); }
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

    private static void SaveBox(string path, string name)
    {
        var document = new CadDocument { Name = Path.GetFileNameWithoutExtension(path) };
        CadVec.EnsureDefaultLayer(document);
        document.Entities.Add(new CadEntity
        {
            Kind = "box",
            Name = name,
            Center = [0f, 0.5f, 0f],
            HalfExtents = [0.4f, 0.5f, 0.1f],
        }.WithLayer(document));
        CadDocumentFile.Save(document, path);
    }

    private static void SaveInsert(string path, string unitPath, string name)
    {
        var document = new CadDocument { Name = Path.GetFileNameWithoutExtension(path) };
        CadVec.EnsureDefaultLayer(document);
        document.Entities.Add(CadInsert.Create(name, CadInsert.RelativeSource(path, unitPath), System.Numerics.Vector3.Zero).WithLayer(document));
        CadDocumentFile.Save(document, path);
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-isolation-ux-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void TryDelete(string root)
    {
        try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
    }
}
