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
