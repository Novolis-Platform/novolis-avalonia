using System.Numerics;
using Avalonia;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Cad.Primitives;
using Novolis.Cad.SceneBridge;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadDraft3DPickerTests
{
    [Test]
    public async Task Hit_SelectsBoxFromFaceInterior()
    {
        var box = Box("hull", [0f, 0.5f, 0f], [1f, 0.5f, 1f]);
        var document = Document(box);
        var eye = new Vector3(4f, 3f, 4f);
        var target = new Vector3(0f, 0.5f, 0f);
        var size = new Size(800, 600);
        var vp = ViewProjection(eye, target, size);
        var screen = FrontFaceCenter(box, eye, vp, size);

        var vertexDist = CadDraft3DEntityScreenDistance.Measure(box, screen, vp, size);
        await Assert.That(vertexDist).IsGreaterThan(14f);

        var picker = new CadDraft3DPicker();
        var hit = picker.Hit(
            document,
            static _ => true,
            eye,
            target,
            50f,
            size,
            screen,
            vp,
            14f,
            clipY: null,
            includeVolumes: false);
        await Assert.That(hit).IsNotNull();
        await Assert.That(hit!.Id).IsEqualTo(box.Id);
    }

    [Test]
    public async Task Hit_PrefersNearerSolidWhenFacesOverlap()
    {
        var back = Box("back", [0f, 0.5f, -1.2f], [1.2f, 0.5f, 0.3f]);
        var front = Box("front", [0f, 0.5f, 1.2f], [1.2f, 0.5f, 0.3f]);
        var document = Document(back, front);
        var eye = new Vector3(0f, 0.5f, 6f);
        var target = new Vector3(0f, 0.5f, 0f);
        var size = new Size(800, 600);
        var vp = ViewProjection(eye, target, size);
        var screen = FrontFaceCenter(front, eye, vp, size);

        var picker = new CadDraft3DPicker();
        var hit = picker.Hit(
            document,
            static _ => true,
            eye,
            target,
            50f,
            size,
            screen,
            vp,
            14f,
            clipY: null,
            includeVolumes: false);
        await Assert.That(hit).IsNotNull();
        await Assert.That(hit!.Id).IsEqualTo(front.Id);
    }

    [Test]
    public async Task Hit_SelectsOpenGratingProxyFromFaceInterior()
    {
        var grating = new CadEntity
        {
            Kind = "mesh",
            Name = "hold-rigging-port-crawlway",
            SolidKernel = "grating",
            MeshVertices =
            [
                CadVec.Xyz(-1f, 0f, -1f),
                CadVec.Xyz(1f, 0f, -1f),
                CadVec.Xyz(0f, 0.2f, 1f),
            ],
            MeshIndices = [0, 1, 2],
        };
        var document = Document(grating);
        var eye = new Vector3(0f, 2f, 4f);
        var target = new Vector3(0f, 0.1f, 0f);
        var size = new Size(800, 600);
        var vp = ViewProjection(eye, target, size);
        CadDraft3DProjection.TryProject(vp, size, new Vector3(0f, 0.1f, 0f), out var screen);

        var picker = new CadDraft3DPicker();
        var hit = picker.Hit(
            document,
            static _ => true,
            eye,
            target,
            50f,
            size,
            screen,
            vp,
            14f,
            clipY: null,
            includeVolumes: false);
        await Assert.That(hit).IsNotNull();
        await Assert.That(hit!.Id).IsEqualTo(grating.Id);
    }

    [Test]
    public async Task Hit_IgnoresShadedSpaces()
    {
        var space = new CadEntity
        {
            Kind = "space",
            Name = "bay",
            Points = [[-2f, 0f, -2f], [2f, 0f, -2f], [2f, 0f, 2f], [-2f, 0f, 2f]],
            Height = 2f,
        };
        var document = Document(space);
        var eye = new Vector3(0f, 1f, 6f);
        var target = new Vector3(0f, 1f, 0f);
        var size = new Size(800, 600);
        var vp = ViewProjection(eye, target, size);
        CadDraft3DProjection.TryProject(vp, size, new Vector3(0f, 1f, 2f), out var screen);

        var picker = new CadDraft3DPicker();
        var shaded = picker.Hit(
            document,
            static _ => true,
            eye,
            target,
            50f,
            size,
            screen,
            vp,
            14f,
            clipY: null,
            includeVolumes: false);
        await Assert.That(shaded).IsNull();
    }

    [Test]
    public async Task Hit_SelectsTheBoxDrawnUnderTheCursor()
    {
        var port = Box("port", [-3f, 0.5f, 0f], [0.6f, 0.5f, 0.6f]);
        var starboard = Box("starboard", [3f, 0.5f, 0f], [0.6f, 0.5f, 0.6f]);
        var document = Document(port, starboard);
        var eye = new Vector3(0f, 1.2f, -8f);
        var target = new Vector3(0f, 0.5f, 0f);
        var size = new Size(800, 600);
        var vp = ViewProjection(eye, target, size);
        CadDraft3DProjection.TryProject(vp, size, new Vector3(3f, 0.5f, 0f), out var starboardScreen);
        CadDraft3DProjection.TryProject(vp, size, new Vector3(-3f, 0.5f, 0f), out var portScreen);

        await Assert.That(starboardScreen.X).IsGreaterThan(portScreen.X);

        var picker = new CadDraft3DPicker();
        var starboardHit = picker.Hit(
            document,
            static _ => true,
            eye,
            target,
            50f,
            size,
            starboardScreen,
            vp,
            14f,
            clipY: null,
            includeVolumes: false);
        var portHit = picker.Hit(
            document,
            static _ => true,
            eye,
            target,
            50f,
            size,
            portScreen,
            vp,
            14f,
            clipY: null,
            includeVolumes: false);

        await Assert.That(starboardHit).IsNotNull();
        await Assert.That(starboardHit!.Id).IsEqualTo(starboard.Id);
        await Assert.That(portHit).IsNotNull();
        await Assert.That(portHit!.Id).IsEqualTo(port.Id);
    }

    [Test]
    public async Task Hit_MissesEmptySpaceBesideBox()
    {
        var box = Box("hull", [0f, 0.5f, 0f], [1f, 0.5f, 1f]);
        var document = Document(box);
        var eye = new Vector3(4f, 3f, 4f);
        var target = new Vector3(0f, 0.5f, 0f);
        var size = new Size(800, 600);
        var vp = ViewProjection(eye, target, size);

        var picker = new CadDraft3DPicker();
        var hit = picker.Hit(
            document,
            static _ => true,
            eye,
            target,
            50f,
            size,
            new Point(20, 20),
            vp,
            14f,
            clipY: null,
            includeVolumes: false);
        await Assert.That(hit).IsNull();
    }

    private static CadDocument Document(params CadEntity[] entities)
    {
        var document = new CadDocument { Name = "pick" };
        var layer = CadVec.EnsureDefaultLayer(document);
        foreach (var entity in entities)
        {
            entity.LayerId = layer;
            document.Entities.Add(entity);
        }

        return document;
    }

    private static CadEntity Box(string name, float[] center, float[] halfExtents) =>
        new()
        {
            Kind = "box",
            Name = name,
            Center = center,
            HalfExtents = halfExtents,
        };

    private static Matrix4x4 ViewProjection(Vector3 eye, Vector3 target, Size size)
    {
        var view = CadDraft3DProjection.CreateLookAt(eye, target, Vector3.UnitY);
        var aspect = (float)(size.Width / System.Math.Max(1, size.Height));
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(50f * (MathF.PI / 180f), aspect, 0.05f, 2000f);
        return view * proj;
    }

    private static Point FrontFaceCenter(CadEntity box, Vector3 eye, Matrix4x4 vp, Size size)
    {
        var mesh = CadEntityTessellator.TryTessellate(box)!;
        var best = Point.Parse("0,0");
        var bestDot = float.NegativeInfinity;
        for (var t = 0; t + 2 < mesh.Indices.Count; t += 3)
        {
            var a = mesh.Vertices[mesh.Indices[t]];
            var b = mesh.Vertices[mesh.Indices[t + 1]];
            var c = mesh.Vertices[mesh.Indices[t + 2]];
            var centroid = (a + b + c) / 3f;
            var normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            var facing = Vector3.Dot(normal, eye - centroid);
            if (facing <= bestDot)
                continue;
            if (!CadDraft3DProjection.TryProject(vp, size, centroid, out var screen))
                continue;
            bestDot = facing;
            best = screen;
        }

        return best;
    }
}
