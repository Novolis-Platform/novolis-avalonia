using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Cad.Session;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadCommandDispatcherExtendedTests
{
    private static (CadDocumentSession Doc, CadCommandDispatcher Dispatcher) Create()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-disp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var doc = new CadDocumentSession(settings);
        doc.NewDocument();
        var bus = new CadCommandBus(doc);
        return (doc, new CadCommandDispatcher(doc, bus, settings));
    }

    [Test]
    public async Task TryDispatch_WallSplineDimension_BoxSphereCylinder()
    {
        var (doc, dispatcher) = Create();
        await Assert.That(dispatcher.TryDispatch("Wall(Point(0,0), Point(4,0), 0.2, 2.5)")).IsNull();
        await Assert.That(doc.Document.Entities.Any(e => e.Kind == "wall")).IsTrue();

        await Assert.That(dispatcher.TryDispatch("Spline(Point(0,0), Point(1,0), Point(1,1))")).IsNull();
        await Assert.That(doc.Document.Entities.Any(e => e.Kind == "spline")).IsTrue();

        await Assert.That(dispatcher.TryDispatch("Dim(Point(0,0), Point(3,0), 0.5)")).IsNull();
        await Assert.That(doc.Document.Entities.Any(e => e.Kind == "dimension")).IsTrue();

        await Assert.That(dispatcher.TryDispatch("Box(2,1,1)")).IsNull();
        await Assert.That(dispatcher.TryDispatch("Sphere(0.5)")).IsNull();
        await Assert.That(dispatcher.TryDispatch("Cylinder(0.4, 2)")).IsNull();
        await Assert.That(doc.Document.Entities.Count(e => e.Kind is "box" or "sphere" or "cylinder")).IsEqualTo(3);
    }

    [Test]
    public async Task TryDispatch_UndoRedo_Delete_FitEvents()
    {
        var (doc, dispatcher) = Create();
        dispatcher.TryDispatch("Line(Point(0,0), Point(1,0))");
        var count = doc.Document.Entities.Count;

        var fitFired = false;
        dispatcher.FitRequested += () => fitFired = true;
        await Assert.That(dispatcher.TryDispatch("Fit")).IsNull();
        await Assert.That(fitFired).IsTrue();

        doc.SelectedId = doc.Document.Entities.Last().Id;
        await Assert.That(dispatcher.TryDispatch("Delete")).IsNull();
        await Assert.That(doc.Document.Entities.Count).IsLessThan(count);

        await Assert.That(dispatcher.TryDispatch("Undo")).IsNull();
        await Assert.That(doc.Document.Entities.Count).IsEqualTo(count);

        await Assert.That(dispatcher.TryDispatch("Redo")).IsNull();
        await Assert.That(doc.Document.Entities.Count).IsLessThan(count);
    }

    [Test]
    public async Task TryDispatch_SnapLevelAxisWorkspaceViaSession()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-disp2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var doc = new CadDocumentSession(settings);
        doc.NewDocument();
        var bus = new CadCommandBus(doc);
        var dispatcher = new CadCommandDispatcher(doc, bus, settings);
        var cad = new CadSessionService(doc, settings, bus, dispatcher);
        dispatcher.SessionExecute = cad.Execute;

        await Assert.That(dispatcher.TryDispatch("Snap(true)")).IsNull();
        await Assert.That(dispatcher.TryDispatch("Level(1.25)")).IsNull();
        await Assert.That(dispatcher.TryDispatch("AxisLock(y)")).IsNull();
        await Assert.That(dispatcher.TryDispatch("Workspace(modeling)")).IsNull();
        await Assert.That(cad.Snapshot().Workspace).IsEqualTo("modeling");
    }

    [Test]
    public async Task TryDispatch_ForwardsRenameAndPoseArguments()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-disp3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var doc = new CadDocumentSession(settings);
        doc.NewDocument();
        var bus = new CadCommandBus(doc);
        var dispatcher = new CadCommandDispatcher(doc, bus, settings);
        _ = new CadSessionService(doc, settings, bus, dispatcher);

        await Assert.That(dispatcher.TryDispatch("Box(0.4,0.2,0.6); Rename(\"Cabin walking plate\"); Material(\"Hull-steel\");")).IsNull();
        var box = doc.Document.Entities.Last(e => e.Kind == "box");
        await Assert.That(box.Name).IsEqualTo("Cabin walking plate");

        await Assert.That(dispatcher.TryDispatch("SetPose(1.25, 0.4, -0.8);")).IsNull();
        await Assert.That(box.Center![0]).IsEqualTo(1.25f);
        await Assert.That(box.Center![1]).IsEqualTo(0.4f);
        await Assert.That(box.Center![2]).IsEqualTo(-0.8f);

        var unknown = dispatcher.TryDispatch("NotARealCommand(\"x\")");
        await Assert.That(unknown).IsEqualTo("Unknown command 'NotARealCommand'.");
    }

    [Test]
    public async Task TryDispatch_CylinderSelectsThenRenameAndSelectByName()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-disp4-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var doc = new CadDocumentSession(settings);
        doc.NewDocument();
        var bus = new CadCommandBus(doc);
        var dispatcher = new CadCommandDispatcher(doc, bus, settings);
        _ = new CadSessionService(doc, settings, bus, dispatcher);

        await Assert.That(dispatcher.TryDispatch("Box(0,0.2,0,0.4,0.2,0.4); Rename(\"Floor pressure plate\");")).IsNull();
        await Assert.That(dispatcher.TryDispatch("Cylinder(0,0.4,0,0.05,0.2,1,0,0); Rename(\"Hardpoint pin -1,-1\"); Material(\"Stainless\");")).IsNull();
        var pin = doc.Document.Entities.Last(e => e.Kind == "cylinder");
        await Assert.That(pin.Name).IsEqualTo("Hardpoint pin -1,-1");
        await Assert.That(pin.Normal).IsEquivalentTo(new[] { 1f, 0f, 0f });
        await Assert.That(doc.SelectedIds).Contains(pin.Id);

        await Assert.That(dispatcher.TryDispatch("Select(\"Floor pressure plate\");")).IsNull();
        await Assert.That(doc.SelectedEntity!.Name).IsEqualTo("Floor pressure plate");

        await Assert.That(dispatcher.TryDispatch("Select(\"Floor pressure plate\",\"Hardpoint pin -1,-1\");")).IsNull();
        await Assert.That(doc.SelectedIds.Count).IsEqualTo(2);
        await Assert.That(dispatcher.TryDispatch("Select(\"Hardpoint pin -1,-1\",\"cylinder\");")).IsNull();
        await Assert.That(doc.SelectedEntity!.Name).IsEqualTo("Hardpoint pin -1,-1");
    }

    [Test]
    public async Task TryDispatch_PoseMannequinAndUnparentedLight()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-disp5-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var doc = new CadDocumentSession(settings);
        doc.NewDocument();
        var bus = new CadCommandBus(doc);
        var dispatcher = new CadCommandDispatcher(doc, bus, settings);
        _ = new CadSessionService(doc, settings, bus, dispatcher);

        await Assert.That(dispatcher.TryDispatch("Box(0,0.2,0,0.4,0.2,0.4); Rename(\"Seat starboard cushion\");")).IsNull();
        await Assert.That(dispatcher.TryDispatch("AddLight(); Rename(\"Cabin dome light\");")).IsNull();
        var light = doc.Document.Entities.Last(e => e.Kind == "light");
        await Assert.That(light.ParentId).IsNull();

        await Assert.That(dispatcher.TryDispatch("AddMannequin(); Rename(\"Pilot starboard\"); PoseMannequin(\"sit\");")).IsNull();
        var pilot = doc.Document.Entities.Last(e => e.Kind == "mannequin");
        await Assert.That(pilot.Name).IsEqualTo("Pilot starboard");
        await Assert.That(pilot.Mode).IsEqualTo("sit");
    }

    [Test]
    public async Task TryDispatch_MoveSelectedEntity()
    {
        var (doc, dispatcher) = Create();
        dispatcher.TryDispatch("Box(1,1,1)");
        var box = doc.Document.Entities.Last(e => e.Kind == "box");
        doc.SelectedId = box.Id;
        var before = box.Center![0];

        await Assert.That(dispatcher.TryDispatch("Move(1,0,0)")).IsNull();
        await Assert.That(box.Center![0]).IsEqualTo(before + 1f);
    }

    [Test]
    public async Task TryDispatch_NormalOrientsSelectedCylinder()
    {
        var (doc, dispatcher) = Create();
        await Assert.That(dispatcher.TryDispatch("Cylinder(0,0.4,0,0.05,0.2)")).IsNull();
        await Assert.That(dispatcher.TryDispatch("Normal(1,0,0)")).IsNull();
        var cylinder = doc.Document.Entities.Last(e => e.Kind == "cylinder");
        await Assert.That(cylinder.Normal).IsEquivalentTo(new[] { 1f, 0f, 0f });
    }

    [Test]
    public async Task TryDispatch_HatchSwingsOpen()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-disp6-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var doc = new CadDocumentSession(settings);
        doc.NewDocument();
        var bus = new CadCommandBus(doc);
        var dispatcher = new CadCommandDispatcher(doc, bus, settings);
        _ = new CadSessionService(doc, settings, bus, dispatcher);
        await Assert.That(dispatcher.TryDispatch("Hatch(-0.6,0.015,-1.83,0.6,0.015,-1.83,1.985); Rename(\"Aft hatch\");")).IsNull();
        var hatch = doc.Document.Entities.Last(e => e.Kind == "opening");
        await Assert.That(hatch.Name).IsEqualTo("Aft hatch");
        await Assert.That(hatch.Leaves!.Count).IsEqualTo(2);
        await Assert.That(hatch.Properties!["clearWidth"].GetDouble()).IsEqualTo(1.2).Within(0.0001);
        await Assert.That(hatch.Properties["clearHeight"].GetDouble()).IsEqualTo(1.985).Within(0.0001);
        await Assert.That(dispatcher.TryDispatch("Swing(100);")).IsNull();
        await Assert.That(hatch.Leaves[0].Swing.Degrees).IsGreaterThan(0f);
        await Assert.That(hatch.Leaves[1].Swing.Degrees).IsGreaterThan(0f);
        await Assert.That(dispatcher.TryDispatch("Hatch(-0.4,0.4,-1.73,0.4,0.4,-1.73,1.45,in);")).IsNull();
        var inward = doc.Document.Entities.Last(e => e.Kind == "opening");
        await Assert.That(inward.Leaves![0].Face).IsEqualTo("in");
        await Assert.That(inward.Properties!["clearHeight"].GetDouble()).IsEqualTo(1.45).Within(0.0001);
    }

    [Test]
    public async Task TryDispatch_InsertPlaceAndSize()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-disp7-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var unit = Path.Combine(root, "collar.cadjson");
            var collar = new CadDocument { Name = "Collar" };
            collar.Entities.Add(new CadEntity
            {
                Name = "Ring",
                Kind = "box",
                Center = [0f, 0.5f, 0f],
                HalfExtents = [0.4f, 0.5f, 0.1f],
            });
            CadDocumentFile.Save(collar, unit);

            var settings = new CadEditorSettings(root);
            var doc = new CadDocumentSession(settings);
            doc.NewDocument();
            var bus = new CadCommandBus(doc);
            var dispatcher = new CadCommandDispatcher(doc, bus, settings);
            _ = new CadSessionService(doc, settings, bus, dispatcher);

            var script = $"Insert(\"{unit.Replace("\\", "/")}\", \"PC collar\", 0, 0, -2.39);";
            await Assert.That(dispatcher.TryDispatch(script)).IsNull();
            var ring = doc.Document.Entities.Single(e => e.Name == "PC collar/Ring");
            await Assert.That(ring.Center![2]).IsEqualTo(-2.39f).Within(0.0001f);

            await Assert.That(dispatcher.TryDispatch("Select(\"PC collar/Ring\"); Place(1, 0.5, -2); Size(0.2, 0.4, 0.3);")).IsNull();
            await Assert.That(ring.Center![0]).IsEqualTo(1f).Within(0.0001f);
            await Assert.That(ring.HalfExtents![0]).IsEqualTo(0.1f).Within(0.0001f);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
        }
    }

    [Test]
    public async Task TryDispatch_TubeKeepsOpenCollarHousing()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-disp8-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var doc = new CadDocumentSession(settings);
        doc.NewDocument();
        var bus = new CadCommandBus(doc);
        var dispatcher = new CadCommandDispatcher(doc, bus, settings);
        _ = new CadSessionService(doc, settings, bus, dispatcher);

        await Assert.That(dispatcher.TryDispatch("Tube(0,1.3875,-1.675,1.43,1.25,0.79,0,0,1); Rename(\"Collar housing\"); Material(\"Steel\");")).IsNull();
        var tube = doc.Document.Entities.Single(e => e.Kind == "tube");
        await Assert.That(tube.Name).IsEqualTo("Collar housing");
        await Assert.That(tube.Radius).IsEqualTo(1.43f);
        await Assert.That(tube.RadiusTop).IsEqualTo(1.25f);
        await Assert.That(tube.Normal).IsEquivalentTo(new[] { 0f, 0f, 1f });
        await Assert.That(dispatcher.TryDispatch("Tube(1.43,1.43,0.79)")).IsNotNull();
    }

    [Test]
    public async Task TryDispatch_FrontHexSketchLoftAndShell()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-disp9-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var doc = new CadDocumentSession(settings);
        doc.NewDocument();
        var bus = new CadCommandBus(doc);
        var dispatcher = new CadCommandDispatcher(doc, bus, settings);
        _ = new CadSessionService(doc, settings, bus, dispatcher);

        await Assert.That(dispatcher.TryDispatch(
            "Sketch(Point(0.9,2.4,-1.2), Point(1.4,1.2,-1.2), Point(0.9,0.1,-1.2), Point(-0.9,0.1,-1.2), Point(-1.4,1.2,-1.2), Point(-0.9,2.4,-1.2)); Rename(\"Aft hex\");")).IsNull();
        await Assert.That(dispatcher.TryDispatch(
            "Sketch(Point(0.6,1.8,1.1), Point(1.0,1.0,1.1), Point(0.6,0.3,1.1), Point(-0.6,0.3,1.1), Point(-1.0,1.0,1.1), Point(-0.6,1.8,1.1)); Rename(\"Bow hex\");")).IsNull();
        var aft = doc.Document.Entities.Single(e => e.Name == "Aft hex");
        await Assert.That(aft.Kind).IsEqualTo("sketch");
        await Assert.That(aft.Normal![2]).IsEqualTo(1f).Within(0.001f);

        await Assert.That(dispatcher.TryDispatch("Loft(\"Aft hex\", \"Bow hex\"); Rename(\"Hex hull\"); Material(\"Industrial-yellow\");")).IsNull();
        var hull = doc.Document.Entities.Single(e => e.Name == "Hex hull");
        await Assert.That(hull.Kind).IsEqualTo("loft");

        await Assert.That(dispatcher.TryDispatch("Select(\"Hex hull\"); Shell(0.04);")).IsNull();
        await Assert.That(doc.Document.Entities.Any(e => e.Kind == "shell")).IsTrue();
    }

    [Test]
    public async Task TryDispatch_JointReportsLiveGap()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-joint-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var doc = new CadDocumentSession(settings);
        doc.NewDocument();
        var bus = new CadCommandBus(doc);
        var dispatcher = new CadCommandDispatcher(doc, bus, settings);
        _ = new CadSessionService(doc, settings, bus, dispatcher);
        await Assert.That(dispatcher.TryDispatch("Box(0,0,0,0.02,0.02,0.02); Rename(\"left\");")).IsNull();
        await Assert.That(dispatcher.TryDispatch("Box(0.02001,0,0,0.02,0.02,0.02); Rename(\"right\");")).IsNull();
        await Assert.That(dispatcher.TryDispatch("Joint(\"left\", \"right\")")).IsNull();
        await Assert.That(dispatcher.LastReport).Contains("min");
        await Assert.That(dispatcher.LastReport).Contains("hits");
    }

    [Test]
    public async Task TryDispatch_InvalidCommand_ReturnsMessage()
    {
        var (_, dispatcher) = Create();
        var err = dispatcher.TryDispatch("NotARealCommand()");
        await Assert.That(err).IsNotNull();
    }

    [Test]
    public async Task EnterTool_FiresToolChanged()
    {
        var (_, dispatcher) = Create();
        var changed = false;
        dispatcher.ToolChanged += () => changed = true;
        await Assert.That(dispatcher.EnterTool(CadToolKind.Wall)).IsNull();
        await Assert.That(dispatcher.ActiveTool).IsEqualTo(CadToolKind.Wall);
        await Assert.That(changed).IsTrue();
    }

    [Test]
    public async Task EnterTool_MoveIsAvailable()
    {
        var (_, dispatcher) = Create();
        await Assert.That(dispatcher.TryDispatch("Move")).IsNull();
        await Assert.That(dispatcher.ActiveTool).IsEqualTo(CadToolKind.Move);
        await Assert.That(dispatcher.TryDispatch("Select")).IsNull();
        await Assert.That(dispatcher.ActiveTool).IsEqualTo(CadToolKind.Select);
    }
}
