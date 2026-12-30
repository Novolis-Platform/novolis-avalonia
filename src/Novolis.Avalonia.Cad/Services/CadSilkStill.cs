using System.Drawing;
using System.Numerics;
using Novolis.Cad.Primitives;
using Novolis.Cad.Query;
using Novolis.Silk;

namespace Novolis.Avalonia.Cad.Services;

/// <summary>Headless Novolis Silk stills of a CAD document or selection.</summary>
public static class CadSilkStill
{
    public static void WritePng(
        CadDocument document,
        string path,
        CadView? view = null,
        Guid? solidId = null,
        CadClassificationFilter? classification = null,
        IReadOnlyCollection<Guid>? solidIds = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        view ??= new CadView();
        var solids = CadTourSolids.Remaining(document, solidId, classification, solidIds);
        if (solids.Count == 0)
            throw new InvalidOperationException("Document has no evaluable mesh for Silk.");

        var (eye, target, up, fov) = Camera(solids, view);
        var aspect = view.PixelWidth / (float)view.PixelHeight;
        var distance = Vector3.Distance(eye, target);
        var near = System.Math.Max(0.01f, distance * 0.01f);
        var far = System.Math.Max(near + 1f, distance * 20f);
        var viewMatrix = Matrix4x4.CreateLookAt(eye, target, up) * Matrix4x4.CreateScale(-1f, 1f, 1f);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, near, far);
        var mvp = viewMatrix * proj;
        var light = Vector3.Normalize(new Vector3(0.35f, 0.8f, 0.45f));
        var world = new SilkCadWorld();
        var library = CadMaterialLibrary.For(document);
        var entities = document.Entities.ToDictionary(entity => entity.Id);

        SilkHeadlessCapture.CaptureSequence(
            view.PixelWidth,
            view.PixelHeight,
            [(path, () => { })],
            frame =>
            {
                frame.Clear(SilkCadWorld.ToRgba(Color.FromArgb(255, 236, 238, 242)));
                world.Begin();
                foreach (var solid in solids)
                    DrawSolid(world, solid, light, eye, library, entities);
                world.Flush(frame, mvp);
            });
    }

    private static void DrawSolid(
        SilkCadWorld world,
        CadTourSolid solid,
        Vector3 light,
        Vector3 eye,
        CadMaterialLibrary library,
        IReadOnlyDictionary<Guid, CadEntity> entities)
    {
        var material = entities.TryGetValue(solid.EntityId, out var entity)
            ? library.Resolve(entity)
            : new CadResolvedMaterial
            {
                Albedo =
                [
                    solid.Color.X / 255f,
                    solid.Color.Y / 255f,
                    solid.Color.Z / 255f,
                ],
            };
        for (var i = 0; i + 2 < solid.Indices.Length; i += 3)
        {
            var a = solid.Vertices[solid.Indices[i]];
            var b = solid.Vertices[solid.Indices[i + 1]];
            var c = solid.Vertices[solid.Indices[i + 2]];
            var normal = Vector3.Cross(b - a, c - a);
            if (normal.LengthSquared() < 1e-12f)
                continue;
            normal = Vector3.Normalize(normal);
            var centroid = (a + b + c) / 3f;
            var shaded = CadMaterialShade.Evaluate(material, normal, light, Vector3.Normalize(eye - centroid));
            world.DrawTriangle(a, b, c, Color.FromArgb(255, Channel(shaded[0]), Channel(shaded[1]), Channel(shaded[2])));
        }
    }

    private static (Vector3 Eye, Vector3 Target, Vector3 Up, float Fov) Camera(
        IReadOnlyList<CadTourSolid> solids,
        CadView view)
    {
        var min = solids[0].Center - solids[0].Half;
        var max = solids[0].Center + solids[0].Half;
        foreach (var solid in solids)
        {
            min = Vector3.Min(min, solid.Center - solid.Half);
            max = Vector3.Max(max, solid.Center + solid.Half);
        }

        var target = view.Aim ?? (min + max) * 0.5f;
        var radius = MathF.Max((max - min).Length() * 0.5f, 1e-4f);
        var fov = view.FieldOfViewDegrees * (MathF.PI / 180f);
        var distance = view.DistanceMeters ?? radius / MathF.Sin(fov * 0.5f) * 1.2f;
        var yaw = view.OrbitDegrees * (MathF.PI / 180f);
        var pitch = view.ElevationDegrees * (MathF.PI / 180f);
        var eye = target + new Vector3(
            MathF.Sin(yaw) * MathF.Cos(pitch),
            MathF.Sin(pitch),
            MathF.Cos(yaw) * MathF.Cos(pitch)) * distance;
        var forward = Vector3.Normalize(target - eye);
        var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, forward));
        if (right.LengthSquared() < 1e-8f)
            right = Vector3.UnitX;
        var up = Vector3.Normalize(Vector3.Cross(forward, right));
        return (eye, target, up, fov);
    }

    private static byte Channel(float value) =>
        (byte)System.Math.Clamp((int)MathF.Round(value * 255f), 0, 255);
}
