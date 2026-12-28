using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Novolis.Cad.Evaluation;
using Novolis.Cad.Primitives;
using Novolis.Cad.Query;
using Novolis.Cad.SceneBridge;
using Novolis.Math.Geometry;
using SkiaSharp;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Painter-sorted shaded triangles for the Draft 3D viewport.</summary>
internal sealed class CadDraft3DShadePainter
{
    private readonly CadModelEvaluator _evaluator = new();
    private CadDocument? _document;
    private WriteableBitmap? _bitmap;
    private int _bitmapWidth;
    private int _bitmapHeight;
    private float[] _depth = [];

    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(0.38f, 0.86f, 0.34f));
    private static readonly Vector3 FillLight = Vector3.Normalize(new Vector3(-0.46f, 0.28f, -0.52f));
    private static readonly Color Canvas = Color.FromRgb(18, 22, 28);

    public void Invalidate()
    {
        // Selection and view changes redraw from the cached evaluation.
        // Geometry edits change the document stamp and rebuild on the next draw.
    }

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
        if (!ReferenceEquals(_document, document))
        {
            _evaluator.Invalidate();
            _document = document;
        }

        var cache = _evaluator.Evaluate(document);
        var consumed = CadConsumedOperands.Collect(document);
        var faces = new List<Face>(256);
        var atlases = new List<SKBitmap>();
        var edgeMeshes = drawEdges ? new List<EditableMesh>(32) : null;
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
            var look = CadLook.Resolve(document, entity);
            SKBitmap? atlas = null;
            float[][]? uv = null;
            if (CadLookAtlas.TryBake(document, mesh.Vertices, mesh.Indices, entity, out var texture, out uv))
            {
                atlas = SKBitmap.Decode(texture);
                if (atlas is not null)
                    atlases.Add(atlas);
            }

            Collect(faces, mesh, eye, vp, size, highlight, look, fillCanvas, GlassAlpha(look.Material), atlas, uv);
            edgeMeshes?.Add(mesh);
        }

        var width = System.Math.Max(1, (int)System.Math.Ceiling(size.Width));
        var height = System.Math.Max(1, (int)System.Math.Ceiling(size.Height));
        EnsureBitmap(width, height);
        try
        {
            Rasterize(faces, width, height);
            if (edgeMeshes is not null)
                DrawEdges(edgeMeshes, eye, vp, size, width, height, lightEdges);
            return _bitmap!;
        }
        finally
        {
            foreach (var atlas in atlases)
                atlas.Dispose();
        }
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
        _depth = new float[width * height];
    }

    private void Rasterize(List<Face> faces, int width, int height)
    {
        using var frame = _bitmap!.Lock();
        var pixels = new byte[frame.RowBytes * height];
        if (_depth.Length != width * height)
            _depth = new float[width * height];
        Array.Fill(_depth, float.PositiveInfinity);
        foreach (var face in faces)
        {
            if (face.Alpha == 255)
                FillTriangle(pixels, _depth, frame.RowBytes, width, height, face);
        }

        foreach (var face in faces
                     .Where(face => face.Alpha < 255)
                     .OrderByDescending(face => (face.ClipWA + face.ClipWB + face.ClipWC) / 3f))
            FillTriangle(pixels, _depth, frame.RowBytes, width, height, face);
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

        for (var y = minY; y <= maxY; y++)
        {
            var py = y + 0.5f;
            for (var x = minX; x <= maxX; x++)
            {
                var px = x + 0.5f;
                var wA = (cx - bx) * (py - by) - (cy - by) * (px - bx);
                var wB = (ax - cx) * (py - cy) - (ay - cy) * (px - cx);
                var wC = (bx - ax) * (py - ay) - (by - ay) * (px - ax);
                if (area < 0f)
                {
                    wA = -wA;
                    wB = -wB;
                    wC = -wC;
                }

                if (wA < 0f || wB < 0f || wC < 0f)
                    continue;

                var denom = wA + wB + wC;
                if (denom <= 1e-8f)
                    continue;
                wA /= denom;
                wB /= denom;
                wC /= denom;

                var invZa = 1f / System.Math.Max(face.ClipWA, 1e-5f);
                var invZb = 1f / System.Math.Max(face.ClipWB, 1e-5f);
                var invZc = 1f / System.Math.Max(face.ClipWC, 1e-5f);
                var invZ = wA * invZa + wB * invZb + wC * invZc;
                if (invZ <= 1e-8f)
                    continue;
                var z = 1f / invZ;
                var depthIndex = y * width + x;
                if (z >= depth[depthIndex])
                    continue;
                var color = face.Color;
                if (face.Atlas is { } atlas)
                {
                    var u = (wA * face.Ua * invZa + wB * face.Ub * invZb + wC * face.Uc * invZc) / invZ;
                    var v = (wA * face.Va * invZa + wB * face.Vb * invZb + wC * face.Vc * invZc) / invZ;
                    color = Tint(CadLookAtlas.Sample(atlas, u, v), face.Color, face.Albedo);
                }

                if (face.Highlight is { } tint)
                    color = Mix(color, tint, 0.28f);

                var b = color.B;
                var g = color.G;
                var r = color.R;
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

    private static Color Tint(SKColor ink, Color shaded, Color albedo)
    {
        float Scale(byte lit, byte stock) => stock <= 1 ? lit / 255f : lit / (float)stock;
        byte Chan(byte inkChan, byte lit, byte stock) =>
            (byte)System.Math.Clamp((int)System.Math.Round(inkChan * Scale(lit, stock)), 0, 255);
        return Color.FromRgb(Chan(ink.Red, shaded.R, albedo.R), Chan(ink.Green, shaded.G, albedo.G), Chan(ink.Blue, shaded.B, albedo.B));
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
        CadResolvedLook look,
        bool fillCanvas,
        byte alpha,
        SKBitmap? atlas,
        float[][]? uv)
    {
        var verts = mesh.Vertices;
        var inds = mesh.Indices;
        for (var i = 0; i + 2 < inds.Count; i += 3)
        {
            var ia = inds[i];
            var ib = inds[i + 1];
            var ic = inds[i + 2];
            var a = verts[ia];
            var b = verts[ib];
            var c = verts[ic];
            var normal = Vector3.Cross(b - a, c - a);
            var material = look.Material;
            if (normal.LengthSquared() > 1e-12f)
            {
                var hit = CadLookFaces.Match(look.Faces.Select(item => item.Frame).ToArray(), Vector3.Normalize(normal));
                if (hit is { } frame)
                {
                    var resolved = look.Faces.FirstOrDefault(item =>
                        string.Equals(item.Name, frame.Name, StringComparison.OrdinalIgnoreCase));
                    if (resolved is not null)
                        material = resolved.Shade;
                }
            }

            if (TryFace(a, b, c, eye, vp, size, highlight, material, fillCanvas, alpha, atlas, uv, mesh.Indices, mesh.Vertices, i, out var face))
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
        SKBitmap? atlas,
        float[][]? uv,
        IReadOnlyList<int> indices,
        IReadOnlyList<Vector3> vertices,
        int corner,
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
        if (!CadDraft3DProjection.TryProject(vp, size, a, out var sa, out var wa)
            || !CadDraft3DProjection.TryProject(vp, size, b, out var sb, out var wb)
            || !CadDraft3DProjection.TryProject(vp, size, c, out var sc, out var wc))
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
        var albedo = material is null
            ? Color.FromRgb(160, 176, 188)
            : Color.FromRgb(
                (byte)System.Math.Clamp((int)System.Math.Round(material.Albedo[0] * 255f), 0, 255),
                (byte)System.Math.Clamp((int)System.Math.Round(material.Albedo[1] * 255f), 0, 255),
                (byte)System.Math.Clamp((int)System.Math.Round(material.Albedo[2] * 255f), 0, 255));
        face = new Face(
            sa, sb, sc,
            wa, wb, wc,
            color,
            fillCanvas ? null : highlight,
            fillCanvas ? (byte)255 : alpha,
            atlas,
            uv is null ? 0f : CadLookAtlas.CornerUv(uv, indices, vertices, corner)[0],
            uv is null ? 0f : CadLookAtlas.CornerUv(uv, indices, vertices, corner)[1],
            uv is null ? 0f : CadLookAtlas.CornerUv(uv, indices, vertices, corner + 1)[0],
            uv is null ? 0f : CadLookAtlas.CornerUv(uv, indices, vertices, corner + 1)[1],
            uv is null ? 0f : CadLookAtlas.CornerUv(uv, indices, vertices, corner + 2)[0],
            uv is null ? 0f : CadLookAtlas.CornerUv(uv, indices, vertices, corner + 2)[1],
            albedo);
        return true;
    }

    private void DrawEdges(
        List<EditableMesh> meshes,
        Vector3 eye,
        Matrix4x4 vp,
        Size size,
        int width,
        int height,
        bool lightEdges)
    {
        using var frame = _bitmap!.Lock();
        var pixels = new byte[frame.RowBytes * height];
        Marshal.Copy(frame.Address, pixels, 0, pixels.Length);
        var color = lightEdges ? Color.FromRgb(226, 232, 238) : Color.FromRgb(16, 18, 22);
        foreach (var mesh in meshes)
            DrawMeshEdges(pixels, frame.RowBytes, width, height, mesh, eye, vp, size, color);
        Marshal.Copy(pixels, 0, frame.Address, pixels.Length);
    }

    private void DrawMeshEdges(
        byte[] pixels,
        int stride,
        int width,
        int height,
        EditableMesh mesh,
        Vector3 eye,
        Matrix4x4 vp,
        Size size,
        Color color)
    {
        var edges = new Dictionary<EdgeKey, EdgeAccum>();
        var verts = mesh.Vertices;
        var inds = mesh.Indices;
        for (var i = 0; i + 2 < inds.Count; i += 3)
        {
            var ia = inds[i];
            var ib = inds[i + 1];
            var ic = inds[i + 2];
            var a = verts[ia];
            var b = verts[ib];
            var c = verts[ic];
            var normal = Vector3.Cross(b - a, c - a);
            if (normal.LengthSquared() < 1e-12f)
                continue;
            normal = Vector3.Normalize(normal);
            AddEdge(edges, a, b, normal);
            AddEdge(edges, b, c, normal);
            AddEdge(edges, c, a, normal);
        }

        foreach (var edge in edges.Values)
        {
            if (edge.Count > 1 && Vector3.Dot(edge.NormalA, edge.NormalB) > 0.906f)
                continue;
            var mid = (edge.A + edge.B) * 0.5f;
            var facing = Vector3.Dot(edge.NormalA, eye - mid) > 0f
                || (edge.Count > 1 && Vector3.Dot(edge.NormalB, eye - mid) > 0f);
            if (!facing)
                continue;
            if (!CadDraft3DProjection.TryProject(vp, size, edge.A, out var sa, out var wa)
                || !CadDraft3DProjection.TryProject(vp, size, edge.B, out var sb, out var wb))
                continue;
            DrawEdgeLine(pixels, stride, width, height, sa, sb, wa, wb, color);
        }
    }

    private void DrawEdgeLine(
        byte[] pixels,
        int stride,
        int width,
        int height,
        Point a,
        Point b,
        float wa,
        float wb,
        Color color)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var steps = System.Math.Max(1, (int)System.Math.Ceiling(System.Math.Max(System.Math.Abs(dx), System.Math.Abs(dy))));
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)steps;
            var x = (int)System.Math.Round(a.X + dx * t);
            var y = (int)System.Math.Round(a.Y + dy * t);
            if ((uint)x >= (uint)width || (uint)y >= (uint)height)
                continue;
            var invW = (1f - t) / wa + t / wb;
            if (invW <= 1e-8f)
                continue;
            var w = 1f / invW;
            var depthIndex = y * width + x;
            if (w > _depth[depthIndex] + 0.0015f)
                continue;
            var offset = y * stride + x * 4;
            pixels[offset] = color.B;
            pixels[offset + 1] = color.G;
            pixels[offset + 2] = color.R;
            pixels[offset + 3] = 255;
        }
    }

    private static void AddEdge(Dictionary<EdgeKey, EdgeAccum> edges, Vector3 a, Vector3 b, Vector3 normal)
    {
        var key = EdgeKey.Create(a, b);
        if (!edges.TryGetValue(key, out var edge))
        {
            edges[key] = new EdgeAccum(a, b, normal);
            return;
        }

        edge.Count++;
        edge.NormalB = normal;
        edges[key] = edge;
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
        var alpha = System.Math.Clamp(material.Alpha, 0f, 1f);
        if (material.Transmission > 0.01f)
            alpha = System.Math.Min(alpha, 1f - 0.75f * System.Math.Clamp(material.Transmission, 0f, 1f));
        return (byte)System.Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255);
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
        float ClipWA,
        float ClipWB,
        float ClipWC,
        Color Color,
        Color? Highlight,
        byte Alpha,
        SKBitmap? Atlas,
        float Ua,
        float Va,
        float Ub,
        float Vb,
        float Uc,
        float Vc,
        Color Albedo);

    private readonly record struct EdgeKey(int Ax, int Ay, int Az, int Bx, int By, int Bz)
    {
        public static EdgeKey Create(Vector3 a, Vector3 b)
        {
            var ak = Quantize(a);
            var bk = Quantize(b);
            return Less(ak, bk)
                ? new EdgeKey(ak.X, ak.Y, ak.Z, bk.X, bk.Y, bk.Z)
                : new EdgeKey(bk.X, bk.Y, bk.Z, ak.X, ak.Y, ak.Z);
        }

        private static (int X, int Y, int Z) Quantize(Vector3 p) =>
            ((int)MathF.Round(p.X * 10000f), (int)MathF.Round(p.Y * 10000f), (int)MathF.Round(p.Z * 10000f));

        private static bool Less((int X, int Y, int Z) a, (int X, int Y, int Z) b) =>
            a.X < b.X || (a.X == b.X && (a.Y < b.Y || (a.Y == b.Y && a.Z <= b.Z)));
    }

    private struct EdgeAccum
    {
        public EdgeAccum(Vector3 a, Vector3 b, Vector3 normal)
        {
            A = a;
            B = b;
            NormalA = normal;
            NormalB = normal;
            Count = 1;
        }

        public Vector3 A;
        public Vector3 B;
        public Vector3 NormalA;
        public Vector3 NormalB;
        public int Count;
    }
}
