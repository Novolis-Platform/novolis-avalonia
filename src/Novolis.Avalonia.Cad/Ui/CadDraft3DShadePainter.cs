using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Novolis.Cad.Evaluation;
using Novolis.Cad.Primitives;
using Novolis.Cad.SceneBridge;
using Novolis.Math.Geometry;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Painter-sorted shaded triangles for the Draft 3D viewport.</summary>
internal sealed class CadDraft3DShadePainter
{
    private readonly CadModelEvaluator _evaluator = new();
    private CadDocument? _document;
    private WriteableBitmap? _bitmap;
    private int _bitmapWidth;
    private int _bitmapHeight;

    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(0.38f, 0.86f, 0.34f));
    private static readonly Vector3 FillLight = Vector3.Normalize(new Vector3(-0.46f, 0.28f, -0.52f));
    private static readonly Color Canvas = Color.FromRgb(18, 22, 28);

    public void Invalidate() => _document = null;

    public WriteableBitmap Draw(
        Matrix4x4 vp,
        Size size,
        Vector3 eye,
        CadDocument document,
        Func<CadEntity, bool> visible,
        Func<CadEntity, bool> selected,
        Func<CadEntity, bool> hover,
        bool fillCanvas,
        bool drawEdges,
        bool lightEdges = false,
        float? clipY = null,
        Func<CadEntity, bool>? finding = null)
    {
        _ = drawEdges;
        _ = lightEdges;
        if (!ReferenceEquals(_document, document))
        {
            _evaluator.Invalidate();
            _document = document;
        }

        var cache = _evaluator.Evaluate(document);
        var consumed = CadConsumedOperands.Collect(document);
        var faces = new List<Face>(256);
        foreach (var entity in document.Entities)
        {
            if (!entity.Visible || !visible(entity) || consumed.Contains(entity.Id))
                continue;
            if (SkipShade(entity.Kind))
                continue;
            if (!TryMesh(cache, entity, out var mesh) || mesh.TriangleCount == 0)
                continue;
            if (clipY is { } clip && CadMeshSectionClip.Crosses(mesh, clip))
                mesh = CadMeshSectionClip.ClipBelow(mesh, clip);
            else if (clipY is { } hideAbove && mesh.Vertices.Count > 0 && mesh.Vertices.Min(vertex => vertex.Y) > hideAbove)
                continue;
            if (mesh.TriangleCount == 0)
                continue;

            var highlight = Highlight(selected(entity), hover(entity), finding?.Invoke(entity) == true);
            var material = CadMaterialLibrary.For(document).Resolve(entity);
            Collect(faces, mesh, eye, vp, size, highlight, material, fillCanvas, GlassAlpha(material));
        }

        var width = System.Math.Max(1, (int)System.Math.Ceiling(size.Width));
        var height = System.Math.Max(1, (int)System.Math.Ceiling(size.Height));
        EnsureBitmap(width, height);
        Rasterize(faces, width, height);
        return _bitmap!;
    }

    private void EnsureBitmap(int width, int height)
    {
        if (_bitmap is not null && _bitmapWidth == width && _bitmapHeight == height)
            return;
        _bitmap?.Dispose();
        _bitmap = new WriteableBitmap(
            new PixelSize(width, height),
            new global::Avalonia.Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Unpremul);
        _bitmapWidth = width;
        _bitmapHeight = height;
    }

    private void Rasterize(List<Face> faces, int width, int height)
    {
        using var frame = _bitmap!.Lock();
        var pixels = new byte[frame.RowBytes * height];
        var depth = new float[width * height];
        Array.Fill(depth, float.PositiveInfinity);
        foreach (var face in faces)
        {
            if (face.Alpha == 255)
                FillTriangle(pixels, depth, frame.RowBytes, width, height, face);
        }

        foreach (var face in faces
                     .Where(face => face.Alpha < 255)
                     .OrderByDescending(face => (face.DepthA + face.DepthB + face.DepthC) / 3f))
            FillTriangle(pixels, depth, frame.RowBytes, width, height, face);
        Marshal.Copy(pixels, 0, frame.Address, pixels.Length);
    }

    private static void FillTriangle(byte[] pixels, float[] depth, int stride, int width, int height, Face face)
    {
        var minX = System.Math.Max(0, (int)System.Math.Floor(System.Math.Min(face.A.X, System.Math.Min(face.B.X, face.C.X))));
        var maxX = System.Math.Min(width - 1, (int)System.Math.Ceiling(System.Math.Max(face.A.X, System.Math.Max(face.B.X, face.C.X))));
        var minY = System.Math.Max(0, (int)System.Math.Floor(System.Math.Min(face.A.Y, System.Math.Min(face.B.Y, face.C.Y))));
        var maxY = System.Math.Min(height - 1, (int)System.Math.Ceiling(System.Math.Max(face.A.Y, System.Math.Max(face.B.Y, face.C.Y))));
        if (minX > maxX || minY > maxY)
            return;

        var ax = (float)face.A.X;
        var ay = (float)face.A.Y;
        var bx = (float)face.B.X;
        var by = (float)face.B.Y;
        var cx = (float)face.C.X;
        var cy = (float)face.C.Y;
        var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        if (System.Math.Abs(area) < 1e-4f)
            return;

        var b = face.Color.B;
        var g = face.Color.G;
        var r = face.Color.R;
        for (var y = minY; y <= maxY; y++)
        {
            var py = y + 0.5f;
            for (var x = minX; x <= maxX; x++)
            {
                var px = x + 0.5f;
                var w0 = (bx - ax) * (py - ay) - (by - ay) * (px - ax);
                var w1 = (cx - bx) * (py - by) - (cy - by) * (px - bx);
                var w2 = (ax - cx) * (py - cy) - (ay - cy) * (px - cx);
                if (area < 0f)
                {
                    if (w0 > 0f || w1 > 0f || w2 > 0f)
                        continue;
                }
                else if (w0 < 0f || w1 < 0f || w2 < 0f)
                {
                    continue;
                }

                var z = (w0 * face.DepthC + w1 * face.DepthA + w2 * face.DepthB) / area;
                var depthIndex = y * width + x;
                if (z >= depth[depthIndex])
                    continue;
                var offset = y * stride + x * 4;
                if (face.Alpha == 255)
                {
                    depth[depthIndex] = z;
                    pixels[offset] = b;
                    pixels[offset + 1] = g;
                    pixels[offset + 2] = r;
                    pixels[offset + 3] = 255;
                    continue;
                }

                var keep = 255 - face.Alpha;
                pixels[offset] = (byte)((b * face.Alpha + pixels[offset] * keep) / 255);
                pixels[offset + 1] = (byte)((g * face.Alpha + pixels[offset + 1] * keep) / 255);
                pixels[offset + 2] = (byte)((r * face.Alpha + pixels[offset + 2] * keep) / 255);
                pixels[offset + 3] = 255;
            }
        }
    }

    private static bool SkipShade(string kind) =>
        kind.Equals("space", StringComparison.OrdinalIgnoreCase)
        || kind.Equals("reference", StringComparison.OrdinalIgnoreCase)
        || kind.Equals("pressureVolume", StringComparison.OrdinalIgnoreCase);

    private static bool TryMesh(CadEvaluationCache cache, CadEntity entity, out EditableMesh mesh)
    {
        if (cache.ModeledMeshes.TryGetValue(entity.Id, out mesh!))
            return true;
        if (cache.CadMeshes.TryGetValue(entity.Id, out mesh!))
            return true;
        mesh = CadEntityTessellator.TryTessellate(entity)!;
        return mesh is not null;
    }

    private static void Collect(
        List<Face> faces,
        EditableMesh mesh,
        Vector3 eye,
        Matrix4x4 vp,
        Size size,
        Color? highlight,
        CadResolvedMaterial? material,
        bool fillCanvas,
        byte alpha)
    {
        var verts = mesh.Vertices;
        var inds = mesh.Indices;
        for (var i = 0; i + 2 < inds.Count; i += 3)
        {
            if (TryFace(verts[inds[i]], verts[inds[i + 1]], verts[inds[i + 2]], eye, vp, size, highlight, material, fillCanvas, alpha, out var face))
                faces.Add(face);
        }
    }

    private static bool TryFace(
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 eye,
        Matrix4x4 vp,
        Size size,
        Color? highlight,
        CadResolvedMaterial? material,
        bool fillCanvas,
        byte alpha,
        out Face face)
    {
        face = default;
        var normal = Vector3.Cross(b - a, c - a);
        if (normal.LengthSquared() < 1e-12f)
            return false;
        normal = Vector3.Normalize(normal);
        var centroid = (a + b + c) / 3f;
        var toEye = eye - centroid;
        if (Vector3.Dot(normal, toEye) <= 0f)
            return false;
        if (!CadDraft3DProjection.TryProject(vp, size, a, out var sa)
            || !CadDraft3DProjection.TryProject(vp, size, b, out var sb)
            || !CadDraft3DProjection.TryProject(vp, size, c, out var sc))
            return false;

        var view = Vector3.Normalize(toEye);
        var key = CadMaterialShade.Evaluate(material ?? new CadResolvedMaterial(), normal, Light, view);
        var fill = CadMaterialShade.Evaluate(material ?? new CadResolvedMaterial(), normal, FillLight, view);
        var color = fillCanvas
            ? Canvas
            : FromShade(
            [
                key[0] * 0.78f + fill[0] * 0.22f,
                key[1] * 0.78f + fill[1] * 0.22f,
                key[2] * 0.78f + fill[2] * 0.22f,
            ]);
        if (!fillCanvas && highlight is { } tint)
            color = Mix(color, tint, 0.28f);
        face = new Face(
            sa, sb, sc,
            (eye - a).Length(),
            (eye - b).Length(),
            (eye - c).Length(),
            color,
            highlight,
            fillCanvas ? (byte)255 : alpha);
        return true;
    }

    private static Color? Highlight(bool selected, bool hover, bool finding)
    {
        if (finding)
            return Color.FromRgb(220, 72, 72);
        if (selected)
            return Color.FromRgb(232, 176, 72);
        if (hover)
            return Color.FromRgb(96, 168, 220);
        return null;
    }

    private static Color FromShade(float[] shaded) =>
        Color.FromRgb(Chan(shaded[0]), Chan(shaded[1]), Chan(shaded[2]));

    private static byte Chan(float value) =>
        (byte)System.Math.Clamp((int)MathF.Round(value * 255f), 0, 255);

    private static byte GlassAlpha(CadResolvedMaterial material)
    {
        if (material.Name.Contains("Glass", StringComparison.OrdinalIgnoreCase)
            || (material.Surface?.Contains("Glass", StringComparison.OrdinalIgnoreCase) ?? false))
            return 56;
        return 255;
    }

    private static Color Mix(Color from, Color to, float amount)
    {
        var t = System.Math.Clamp(amount, 0f, 1f);
        byte MixChan(byte a, byte b) => (byte)System.Math.Clamp((int)MathF.Round(a + (b - a) * t), 0, 255);
        return Color.FromRgb(MixChan(from.R, to.R), MixChan(from.G, to.G), MixChan(from.B, to.B));
    }

    private readonly record struct Face(
        Point A,
        Point B,
        Point C,
        float DepthA,
        float DepthB,
        float DepthC,
        Color Color,
        Color? Highlight,
        byte Alpha);
}
