using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Cad.Session;

namespace Novolis.Avalonia.Unit.Cad;

/// <summary>Agent parity gate for Cad session catalog + drafting smoke.</summary>
public sealed class AgentParityCatalogTests
{
    public static readonly string[] CadProductActions =
    [
        CadSessionActionIds.New,
        CadSessionActionIds.Open,
        CadSessionActionIds.Save,
        CadSessionActionIds.Undo,
        CadSessionActionIds.Redo,
        CadSessionActionIds.DeleteSelection,
        CadSessionActionIds.Select,
        CadSessionActionIds.Fit,
        CadSessionActionIds.SetTool,
        CadSessionActionIds.SetWorkspace,
        CadSessionActionIds.SetStudioWorkspace,
        CadSessionActionIds.ExportPlanPng,
        CadSessionActionIds.ExportScene,
        CadSessionActionIds.BridgeScene,
        CadSessionActionIds.SetMaterial,
        CadSessionActionIds.ListMaterials,
        CadSessionActionIds.SetMaterialFinish,
        CadSessionActionIds.Paint,
        CadSessionActionIds.Decal,
        CadSessionActionIds.Looks,
        CadSessionActionIds.SetWallSide,
        CadSessionActionIds.AddWall,
        CadSessionActionIds.ExtrudeProfile,
        CadSessionActionIds.AddDimension,
        CadSessionActionIds.AddLine,
        CadSessionActionIds.AddCircle,
        CadSessionActionIds.AddRect,
        CadSessionActionIds.AddSpline,
        CadSessionActionIds.AddPolyline,
        CadSessionActionIds.AddArc,
        CadSessionActionIds.AddBox,
        CadSessionActionIds.AddCylinder,
        CadSessionActionIds.AddSphere,
        CadSessionActionIds.AddCone,
        CadSessionActionIds.AddTube,
        CadSessionActionIds.AddWedge,
        CadSessionActionIds.Copy,
        CadSessionActionIds.Rotate,
        CadSessionActionIds.Scale,
        CadSessionActionIds.PolarArray,
        CadSessionActionIds.Offset,
        CadSessionActionIds.Trim,
        CadSessionActionIds.Extend,
        CadSessionActionIds.AddSketch,
        CadSessionActionIds.ExtrudeCut,
        CadSessionActionIds.Revolve,
        CadSessionActionIds.Hole,
        CadSessionActionIds.Fillet,
        CadSessionActionIds.Chamfer,
        CadSessionActionIds.Sweep,
        CadSessionActionIds.Loft,
        CadSessionActionIds.Shell,
        CadSessionActionIds.SetFeatureSize,
        CadSessionActionIds.SolveSketch,
        CadSessionActionIds.AddMannequin,
        CadSessionActionIds.PoseMannequin,
        CadSessionActionIds.RigMannequin,
        CadSessionActionIds.SetSnap,
        CadSessionActionIds.SetGrid,
        CadSessionActionIds.SetAxisLock,
        CadSessionActionIds.AddMaterial,
        CadSessionActionIds.AddLight,
        CadSessionActionIds.AddCamera,
        CadSessionActionIds.IsolateSubgraph,
        CadSessionActionIds.IsolateSpace,
        CadSessionActionIds.IsolateObjects,
        CadSessionActionIds.IsolateAsFile,
        CadSessionActionIds.Move,
        CadSessionActionIds.Align,
        CadSessionActionIds.Ungroup,
        CadSessionActionIds.Reparent,
        CadSessionActionIds.Reorder,
        CadSessionActionIds.MoveOut,
        CadSessionActionIds.SelectChildren,
        CadSessionActionIds.CommitWorkingSet,
        CadSessionActionIds.SetWorkingSpace,
        CadSessionActionIds.LeaveWorkingSet,
        CadSessionActionIds.FrameSelection,
        CadSessionActionIds.Rename,
        CadSessionActionIds.Hide,
        CadSessionActionIds.Show,
        CadSessionActionIds.SetLayer,
        CadSessionActionIds.SetTags,
        CadSessionActionIds.SetSpace,
        CadSessionActionIds.SetLevel,
        CadSessionActionIds.SetPose,
        CadSessionActionIds.SetStandardView,
        CadSessionActionIds.SetDisplayMode,
        CadSessionActionIds.SetDraft3DLayout,
        CadSessionActionIds.Measure,
        CadSessionActionIds.ExportStl,
        CadSessionActionIds.ExportObj,
        CadSessionActionIds.ExportStep,
        CadSessionActionIds.ExportDxf,
        CadSessionActionIds.ImportDxf,
        CadSessionActionIds.ImportStl,
        CadSessionActionIds.ImportObj,
        CadSessionActionIds.ImportStep,
        CadSessionActionIds.ExportShadedPng,
        CadSessionActionIds.ExportContactSheet,
        CadSessionActionIds.ExportSvg,
        CadSessionActionIds.ExportCycles,
        CadSessionActionIds.RenderStill,
        CadSessionActionIds.SetIsolateLevel,
    ];

    [Test]
    public async Task CadActions_ContainProductAllowlist()
    {
        var settings = new CadEditorSettings(Path.Combine(Path.GetTempPath(), "novolis-parity-cad"));
        var document = new CadDocumentSession(settings);
        var bus = new CadCommandBus(document);
        var dispatcher = new CadCommandDispatcher(document, bus, settings);
        var session = new CadSessionService(document, settings, bus, dispatcher);
        var ids = session.Actions().Actions.Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var required in CadProductActions)
            await Assert.That(ids.Contains(required)).IsTrue().Because($"missing Cad action '{required}'");
    }

    [Test]
    public async Task Cad_AddRect_Extrude_SetMaterial_ExportScene_Smoke()
    {
        var settings = new CadEditorSettings(Path.Combine(Path.GetTempPath(), "novolis-parity-smoke"));
        var document = new CadDocumentSession(settings);
        var bus = new CadCommandBus(document);
        var dispatcher = new CadCommandDispatcher(document, bus, settings);
        var session = new CadSessionService(document, settings, bus, dispatcher);

        var rect = session.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.AddRect,
            Properties = new Dictionary<string, string>
            {
                ["a"] = "0,0,0",
                ["b"] = "4,0,3",
            },
        });
        await Assert.That(rect.Ok).IsTrue();

        var extrude = session.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.ExtrudeProfile,
            Properties = new Dictionary<string, string>
            {
                ["points"] = "0,0,0;4,0,0;4,0,3;0,0,3",
                ["height"] = "2.4",
            },
        });
        await Assert.That(extrude.Ok).IsTrue();
        await Assert.That(document.Document.Entities.Any(e => e.Kind == "extrude")).IsTrue();

        var sized = session.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.SetFeatureSize,
            EntityId = document.SelectedId,
            Properties = new Dictionary<string, string>
            {
                ["field"] = "height",
                ["value"] = "1.2",
            },
        });
        await Assert.That(sized.Ok).IsTrue().Because(sized.Message);
        await Assert.That(document.SelectedEntity?.Height).IsEqualTo(1.2f);

        var hole = session.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Hole,
            TargetId = document.Document.Entities.Last(e => e.Kind == "extrude").Id,
            Center = [2f, 1.2f, 1.5f],
            Properties = new Dictionary<string, string> { ["diameter"] = "0.4" },
        });
        await Assert.That(hole.Ok).IsTrue().Because(hole.Message);
        await Assert.That(document.Document.Entities.Any(e => e.Kind == "hole")).IsTrue();

        var undo = session.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Undo });
        await Assert.That(undo.Ok).IsTrue();
        await Assert.That(document.Document.Entities.Any(e => e.Kind == "hole")).IsFalse();

        var extrudeId = document.Document.Entities.Last(e => e.Kind == "extrude").Id;
        var mat = session.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.SetMaterial,
            EntityId = extrudeId,
            Kind = "Concrete",
        });
        await Assert.That(mat.Ok).IsTrue().Because(mat.Message);

        var path = Path.Combine(Path.GetTempPath(), $"parity-{Guid.NewGuid():N}.nov3djson");
        try
        {
            var export = session.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.ExportScene,
                Path = path,
            });
            await Assert.That(export.Ok).IsTrue();
            await Assert.That(File.Exists(path)).IsTrue();
            await Assert.That(new FileInfo(path).Length).IsGreaterThan(100);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
