using System.Numerics;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Cad.Session;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Cad.Primitives;
using Novolis.Modeling;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadStudioSelectionModeTests
{
    [Test]
    public async Task SetSelectionMode_AcceptsPointEdgeAndFace()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var point = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.SetSelectionMode,
                SelectionMode = "point",
            });
            await Assert.That(point.Ok).IsTrue().Because(point.Message);
            await Assert.That(doc.SelectionMode).IsEqualTo(CadSelectionMode.Vertex);

            var face = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.SetSelectionMode,
                SelectionMode = "face",
            });
            await Assert.That(face.Ok).IsTrue().Because(face.Message);
            await Assert.That(doc.SelectionMode).IsEqualTo(CadSelectionMode.Face);
            await Assert.That(cad.Snapshot().SelectionMode).IsEqualTo("face");
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task Hole_UsesSelectedFacePointAndNormal()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var box = AddBox(doc, "Crate");
            doc.SetSelectionMode(CadSelectionMode.Face);
            doc.SetComponents(
            [
                new CadComponentPick
                {
                    EntityId = box.Id,
                    Kind = CadComponentKind.Face,
                    FaceName = "front",
                    Point = new Vector3(0.1f, 0.4f, 0.4f),
                    Normal = -Vector3.UnitZ,
                },
            ]);

            var result = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Hole,
                Properties = new Dictionary<string, string> { ["diameter"] = "0.02" },
            });
            await Assert.That(result.Ok).IsTrue().Because(result.Message);
            var hole = doc.Document.Entities.Single(entity => entity.Kind == "hole");
            await Assert.That(hole.Center![0]).IsEqualTo(0.1f);
            await Assert.That(hole.Center[2]).IsEqualTo(0.4f);
            await Assert.That(hole.Normal![2]).IsEqualTo(-1f);
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task Move_InPointMode_MovesTheSelectedCorner()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var box = AddBox(doc, "Crate");
            doc.SetSelectionMode(CadSelectionMode.Vertex);
            doc.SetComponents(
            [
                new CadComponentPick
                {
                    EntityId = box.Id,
                    Kind = CadComponentKind.Vertex,
                    Index = 5,
                    Point = new Vector3(0.4f, 0f, 0.4f),
                },
            ]);

            var result = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Move,
                Prompt = "0.1, 0, 0",
            });
            await Assert.That(result.Ok).IsTrue().Because(result.Message);
            var edited = doc.Document.Entities.Single(entity => entity.Id == box.Id);
            await Assert.That(edited.Kind).IsEqualTo("mesh");
            await Assert.That(edited.MeshVertices![5][0]).IsEqualTo(0.5f);
            await Assert.That(edited.MeshVertices[0][0]).IsEqualTo(-0.4f);
            await Assert.That(doc.SelectedComponent!.Point.X).IsEqualTo(0.5f);
            await Assert.That(doc.SelectedComponent.Point.Y).IsEqualTo(0f);
            await Assert.That(doc.SelectedComponent.Point.Z).IsEqualTo(0.4f);

            cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Undo });
            var restored = doc.Document.Entities.Single(entity => entity.Id == box.Id);
            await Assert.That(restored.Kind).IsEqualTo("box");
            await Assert.That(restored.Center![0]).IsEqualTo(0f);
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task Move_InFaceMode_MovesTheSelectedFace()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var box = AddBox(doc, "Crate");
            doc.SetSelectionMode(CadSelectionMode.Face);
            doc.SetComponents(
            [
                new CadComponentPick
                {
                    EntityId = box.Id,
                    Kind = CadComponentKind.Face,
                    FaceName = "right",
                    Index = 10,
                    Point = new Vector3(0.4f, 0.5f, 0f),
                    Normal = Vector3.UnitX,
                },
            ]);

            var result = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Move,
                Properties = new Dictionary<string, string>
                {
                    ["dx"] = "0.2",
                    ["dy"] = "0",
                    ["dz"] = "0",
                },
            });
            await Assert.That(result.Ok).IsTrue().Because(result.Message);
            var edited = doc.Document.Entities.Single(entity => entity.Id == box.Id);
            await Assert.That(edited.MeshVertices![1][0]).IsEqualTo(0.6f);
            await Assert.That(edited.MeshVertices[5][0]).IsEqualTo(0.6f);
            await Assert.That(edited.MeshVertices[0][0]).IsEqualTo(-0.4f);
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task Move_InObjectMode_StillMovesTheSolid()
    {
        var root = NewRoot();
        try
        {
            var (doc, cad) = OpenSession(root);
            var box = AddBox(doc, "Crate");
            doc.SetSelection(box.Id);
            var result = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Move,
                Prompt = "1, 0, 0",
            });
            await Assert.That(result.Ok).IsTrue().Because(result.Message);
            await Assert.That(box.Kind).IsEqualTo("box");
            await Assert.That(box.Center![0]).IsEqualTo(1f);
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task FeatureTopology_KeepsBoxCreasesAndDropsDiagonals()
    {
        var mesh = new EvaluatedMesh
        {
            SourceId = Guid.NewGuid(),
            Vertices =
            [
                new Vector3(0, 0, 0),
                new Vector3(1, 0, 0),
                new Vector3(1, 0, 1),
                new Vector3(0, 0, 1),
                new Vector3(0, 1, 0),
                new Vector3(1, 1, 0),
                new Vector3(1, 1, 1),
                new Vector3(0, 1, 1),
            ],
            Indices =
            [
                0, 1, 2, 0, 2, 3,
                4, 6, 5, 4, 7, 6,
                0, 4, 5, 0, 5, 1,
                1, 5, 6, 1, 6, 2,
                2, 6, 7, 2, 7, 3,
                3, 7, 4, 3, 4, 0,
            ],
            World = Matrix4x4.Identity,
        };

        var features = CadMeshFeatureTopology.Build(mesh);
        await Assert.That(features.Edges.Count).IsEqualTo(12);
        await Assert.That(features.Vertices.Count).IsEqualTo(8);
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
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-selection-mode-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void TryDelete(string root)
    {
        try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
    }
}
