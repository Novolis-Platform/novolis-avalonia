using System.Numerics;
using System.Runtime.CompilerServices;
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
    private readonly List<ShadePart> _parts = [];
    private readonly List<Face> _opaque = [];
    private readonly List<Face> _transparent = [];
    private CadDocument? _document;
    private WriteableBitmap? _bitmap;
    private int _bitmapWidth;
    private int _bitmapHeight;
    private float[] _depth = [];
    private float? _clipY;
    private bool _sceneDirty = true;
    private int _sceneRebuilds;

    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(0.38f, 0.86f, 0.34f));
    private static readonly Vector3 FillLight = Vector3.Normalize(new Vector3(-0.46f, 0.28f, -0.52f));
    private static readonly Color Canvas = Color.FromRgb(18, 22, 28);

    internal int SceneRebuilds => _sceneRebuilds;

    public void Invalidate()
    {
        _sceneDirty = true;
        _evaluator.Invalidate();
    }

    internal void PrepareScene(
        CadDocument document,
        Func<CadEntity, bool> visible,
        float? clipY = null) =>
        EnsureScene(document, visible, clipY);

    public WriteableBitmap Draw(
        Matrix4x4 vp,
        Size size,
        Vector3 eye,
        CadDocument document,
        Func<CadEntity, bool> visible,
        Func<Guid, bool> selected,
        Func<Guid, bool> hover,
        bool fillCanvas,
        bool drawEdges,
        bool lightEdges = false,
        float? clipY = null,
        Func<Guid, bool>? finding = null,
        float pixelScale = 1f)
    {
        EnsureScene(document, visible, clipY);

        var scale = pixelScale is > 0.2f and < 0.999f ? pixelScale : 1f;
        var width = System.Math.Max(1, (int)System.Math.Ceiling(size.Width * scale));
        var height = System.Math.Max(1, (int)System.Math.Ceiling(size.Height * scale));
        var drawSize = scale < 0.999f ? new Size(width, height) : size;
        CollectFaces(eye, vp, size, drawSize, selected, hover, fillCanvas, finding);
        EnsureBitmap(width, height);
        Rasterize(width, height);
        if (drawEdges)
            DrawEdges(eye, vp, size, drawSize, width, height, lightEdges);
        return _bitmap!;
    }

    private void EnsureScene(CadDocument document, Func<CadEntity, bool> visible, float? clipY)
    {
        if (!_sceneDirty
            && ReferenceEquals(_document, document)
            && Nullable.Equals(_clipY, clipY))
            return;

        _parts.Clear();
        _document = document;
        _clipY = clipY;
        _sceneDirty = false;
        _sceneRebuilds++;

        var cache = _evaluator.Evaluate(document);
        var consumed = CadConsumedOperands.Collect(document);
        foreach (var entity in document.Entities)
        {
            if (!entity.Visible || !visible(entity) || consumed.Contains(entity.Id))
                continue;
            if (SkipShade(entity.Kind))
                continue;
            if (!TryMesh(cache, entity, out var mesh) || mesh.TriangleCount == 0)
                continue;

            var minY = float.PositiveInfinity;
            foreach (var vertex in mesh.Vertices)
            {
                if (vertex.Y < minY)
                    minY = vertex.Y;
            }

            if (clipY is { } clip && CadMeshSectionClip.Crosses(mesh, clip))
                mesh = CadMeshSectionClip.ClipBelow(mesh, clip);
            else if (clipY is { } hideAbove && mesh.Vertices.Count > 0 && minY > hideAbove)
                continue;
            if (mesh.TriangleCount == 0)
                continue;

            var look = CadLook.Resolve(document, entity, mesh.Vertices, mesh.Indices);
            AtlasPixels? atlas = null;
            float[][]? uv = null;
            if (CadLookAtlas.TryBake(document, mesh.Vertices, mesh.Indices, entity, out var texture, out uv))
            {
                using var decoded = SKBitmap.Decode(texture);
                if (decoded is not null)
                    atlas = AtlasPixels.FromBitmap(decoded);
            }

            var frames = new CadFaceInfo[look.Faces.Count];
            var shades = new CadResolvedMaterial[look.Faces.Count];
            for (var i = 0; i < look.Faces.Count; i++)
            {
                frames[i] = look.Faces[i].Frame;
                shades[i] = look.Faces[i].Shade;
            }

            _parts.Add(new ShadePart(
                entity.Id,
                BuildTriangles(mesh, look.Material, frames, shades, uv),
                atlas,
                BuildEdges(mesh),
                GlassAlpha(look.Material),
                AlbedoOf(look.Material)));
        }
    }

    private void CollectFaces(
        Vector3 eye,
        Matrix4x4 vp,
        Size projectSize,
        Size rasterSize,
        Func<Guid, bool> selected,
        Func<Guid, bool> hover,
        bool fillCanvas,
        Func<Guid, bool>? finding)
    {
        _opaque.Clear();
        _transparent.Clear();
        var scaleX = projectSize.Width <= 1e-3 ? 1f : (float)(rasterSize.Width / projectSize.Width);
        var scaleY = projectSize.Height <= 1e-3 ? 1f : (float)(rasterSize.Height / projectSize.Height);
        foreach (var part in _parts)
        {
            var highlight = Highlight(selected, hover, finding, part.Id);
            Collect(part, eye, vp, projectSize, scaleX, scaleY, highlight, fillCanvas);
        }
    }

    private void Collect(
        ShadePart part,
        Vector3 eye,
        Matrix4x4 vp,
        Size size,
        float scaleX,
        float scaleY,
        Color? highlight,
        bool fillCanvas)
    {
        foreach (var tri in part.Triangles)
        {
            if (!TryFace(part, tri, eye, vp, size, scaleX, scaleY, highlight, fillCanvas, out var face))
                continue;
            if (face.Alpha == 255)
                _opaque.Add(face);
            else
                _transparent.Add(face);
        }
    }

    private static bool TryFace(
        ShadePart part,
        CachedTri tri,
        Vector3 eye,
        Matrix4x4 vp,
        Size size,
        float scaleX,
        float scaleY,
        Color? highlight,
        bool fillCanvas,
        out Face face)
    {
        face = default;
        var centroid = (tri.A + tri.B + tri.C) / 3f;
        var toEye = eye - centroid;
        if (Vector3.Dot(tri.Normal, toEye) <= 0f)
            return false;
        if (!CadDraft3DProjection.TryProject(vp, size, tri.A, out var sa, out var wa)
            || !CadDraft3DProjection.TryProject(vp, size, tri.B, out var sb, out var wb)
            || !CadDraft3DProjection.TryProject(vp, size, tri.C, out var sc, out var wc))
            return false;

        byte cr, cg, cb;
        if (fillCanvas)
        {
            cr = Canvas.R;
            cg = Canvas.G;
            cb = Canvas.B;
        }
        else
        {
            var view = Vector3.Normalize(toEye);
            CadMaterialShade.EvaluateRgb(tri.Material, tri.Normal, Light, view, out var kr, out var kg, out var kb);
            CadMaterialShade.EvaluateRgb(tri.Material, tri.Normal, FillLight, view, out var fr, out var fg, out var fb);
            cr = Chan(kr * 0.78f + fr * 0.22f);
            cg = Chan(kg * 0.78f + fg * 0.22f);
            cb = Chan(kb * 0.78f + fb * 0.22f);
        }

        face = new Face(
            (float)sa.X * scaleX, (float)sa.Y * scaleY,
            (float)sb.X * scaleX, (float)sb.Y * scaleY,
            (float)sc.X * scaleX, (float)sc.Y * scaleY,
            wa, wb, wc,
            cr, cg, cb,
            fillCanvas ? null : highlight,
            fillCanvas ? (byte)255 : part.Alpha,
            fillCanvas ? null : part.Atlas,
            tri.Ua, tri.Va, tri.Ub, tri.Vb, tri.Uc, tri.Vc,
            part.Albedo);
        return true;
    }

    private static CachedTri[] BuildTriangles(
        EditableMesh mesh,
        CadResolvedMaterial stock,
        CadFaceInfo[] frames,
        CadResolvedMaterial[] shades,
        float[][]? uv)
    {
        var verts = mesh.Vertices;
        var inds = mesh.Indices;
        var triangles = new List<CachedTri>(mesh.TriangleCount);
        for (var i = 0; i + 2 < inds.Count; i += 3)
        {
            var a = verts[inds[i]];
            var b = verts[inds[i + 1]];
            var c = verts[inds[i + 2]];
            var normal = Vector3.Cross(b - a, c - a);
            if (normal.LengthSquared() < 1e-12f)
                continue;
            normal = Vector3.Normalize(normal);
            var material = stock;
            if (frames.Length > 0)
            {
                var hit = CadLookFaces.Match(frames, normal);
                if (hit is { } frame)
                {
                    for (var f = 0; f < frames.Length; f++)
                    {
                        if (!string.Equals(frames[f].Name, frame.Name, StringComparison.OrdinalIgnoreCase))
                            continue;
                        material = shades[f];
                        break;
                    }
                }
            }

            triangles.Add(new CachedTri(
                a, b, c, normal, material,
                Uv(uv, inds, verts, i, 0),
                Uv(uv, inds, verts, i, 1),
                Uv(uv, inds, verts, i + 1, 0),
                Uv(uv, inds, verts, i + 1, 1),
                Uv(uv, inds, verts, i + 2, 0),
                Uv(uv, inds, verts, i + 2, 1)));
        }

        return [.. triangles];
    }

    private static float Uv(float[][]? uv, IReadOnlyList<int> indices, IReadOnlyList<Vector3> vertices, int corner, int axis)
    {
        if (uv is null)
            return 0f;
        var pair = CadLookAtlas.CornerUv(uv, indices, vertices, corner);
        return pair.Length > axis ? pair[axis] : 0f;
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

    private void Rasterize(int width, int height)
    {
        using var frame = _bitmap!.Lock();
        unsafe
        {
            var pixels = (byte*)frame.Address;
            var stride = frame.RowBytes;
            var bytes = stride * height;
            new Span<byte>(pixels, bytes).Clear();
            if (_depth.Length != width * height)
                _depth = new float[width * height];
            Array.Fill(_depth, float.PositiveInfinity);
            foreach (var face in _opaque)
                FillTriangle(pixels, stride, width, height, face);
            if (_transparent.Count > 1)
            {
                _transparent.Sort(static (left, right) =>
                    ((right.ClipWA + right.ClipWB + right.ClipWC) / 3f)
                    .CompareTo((left.ClipWA + left.ClipWB + left.ClipWC) / 3f));
            }

            foreach (var face in _transparent)
                FillTriangle(pixels, stride, width, height, face);
        }
    }

    private unsafe void FillTriangle(byte* pixels, int stride, int width, int height, Face face)
    {
        var minX = System.Math.Max(0, (int)System.Math.Floor(System.Math.Min(face.Ax, System.Math.Min(face.Bx, face.Cx))));
        var maxX = System.Math.Min(width - 1, (int)System.Math.Ceiling(System.Math.Max(face.Ax, System.Math.Max(face.Bx, face.Cx))));
        var minY = System.Math.Max(0, (int)System.Math.Floor(System.Math.Min(face.Ay, System.Math.Min(face.By, face.Cy))));
        var maxY = System.Math.Min(height - 1, (int)System.Math.Ceiling(System.Math.Max(face.Ay, System.Math.Max(face.By, face.Cy))));
        if (minX > maxX || minY > maxY)
            return;

        var ax = face.Ax;
        var ay = face.Ay;
        var bx = face.Bx;
        var by = face.By;
        var cx = face.Cx;
        var cy = face.Cy;
        var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        if (System.Math.Abs(area) < 1e-4f)
            return;

        var invZa = 1f / System.Math.Max(face.ClipWA, 1e-5f);
        var invZb = 1f / System.Math.Max(face.ClipWB, 1e-5f);
        var invZc = 1f / System.Math.Max(face.ClipWC, 1e-5f);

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

                var invZ = wA * invZa + wB * invZb + wC * invZc;
                if (invZ <= 1e-8f)
                    continue;
                var z = 1f / invZ;
                var depthIndex = y * width + x;
                if (z >= _depth[depthIndex])
                    continue;

                var r = face.R;
                var g = face.G;
                var b = face.B;
                if (face.Atlas is { } atlas)
                {
                    var u = (wA * face.Ua * invZa + wB * face.Ub * invZb + wC * face.Uc * invZc) / invZ;
                    var v = (wA * face.Va * invZa + wB * face.Vb * invZb + wC * face.Vc * invZc) / invZ;
                    atlas.Sample(u, v, out var ir, out var ig, out var ib);
                    Tint(ir, ig, ib, r, g, b, face.Albedo, out r, out g, out b);
                }

                if (face.Highlight is { } tint)
                    Mix(r, g, b, tint, 0.28f, out r, out g, out b);

                var offset = y * stride + x * 4;
                if (face.Alpha == 255)
                {
                    _depth[depthIndex] = z;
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

    private void DrawEdges(
        Vector3 eye,
        Matrix4x4 vp,
        Size projectSize,
        Size rasterSize,
        int width,
        int height,
        bool lightEdges)
    {
        using var frame = _bitmap!.Lock();
        unsafe
        {
            var pixels = (byte*)frame.Address;
            var color = lightEdges ? Color.FromRgb(226, 232, 238) : Color.FromRgb(16, 18, 22);
            var scaleX = projectSize.Width <= 1e-3 ? 1f : (float)(rasterSize.Width / projectSize.Width);
            var scaleY = projectSize.Height <= 1e-3 ? 1f : (float)(rasterSize.Height / projectSize.Height);
            foreach (var part in _parts)
            {
                foreach (var edge in part.Edges)
                {
                    var mid = (edge.A + edge.B) * 0.5f;
                    var facing = Vector3.Dot(edge.NormalA, eye - mid) > 0f
                        || (edge.HasB && Vector3.Dot(edge.NormalB, eye - mid) > 0f);
                    if (!facing)
                        continue;
                    if (!CadDraft3DProjection.TryProject(vp, projectSize, edge.A, out var sa, out var wa)
                        || !CadDraft3DProjection.TryProject(vp, projectSize, edge.B, out var sb, out var wb))
                        continue;
                    DrawEdgeLine(
                        pixels,
                        frame.RowBytes,
                        width,
                        height,
                        (float)sa.X * scaleX,
                        (float)sa.Y * scaleY,
                        (float)sb.X * scaleX,
                        (float)sb.Y * scaleY,
                        wa,
                        wb,
                        color);
                }
            }
        }
    }

    private unsafe void DrawEdgeLine(
        byte* pixels,
        int stride,
        int width,
        int height,
        float ax,
        float ay,
        float bx,
        float by,
        float wa,
        float wb,
        Color color)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var steps = System.Math.Max(1, (int)System.Math.Ceiling(System.Math.Max(System.Math.Abs(dx), System.Math.Abs(dy))));
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)steps;
            var x = (int)System.Math.Round(ax + dx * t);
            var y = (int)System.Math.Round(ay + dy * t);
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

    private static FeatureEdge[] BuildEdges(EditableMesh mesh)
    {
        var edges = new Dictionary<EdgeKey, EdgeAccum>();
        var verts = mesh.Vertices;
        var inds = mesh.Indices;
        for (var i = 0; i + 2 < inds.Count; i += 3)
        {
            var a = verts[inds[i]];
            var b = verts[inds[i + 1]];
            var c = verts[inds[i + 2]];
            var normal = Vector3.Cross(b - a, c - a);
            if (normal.LengthSquared() < 1e-12f)
                continue;
            normal = Vector3.Normalize(normal);
            AddEdge(edges, a, b, normal);
            AddEdge(edges, b, c, normal);
            AddEdge(edges, c, a, normal);
        }

        var feature = new List<FeatureEdge>(edges.Count);
        foreach (var edge in edges.Values)
        {
            if (edge.Count > 1 && Vector3.Dot(edge.NormalA, edge.NormalB) > 0.906f)
                continue;
            feature.Add(new FeatureEdge(edge.A, edge.B, edge.NormalA, edge.NormalB, edge.Count > 1));
        }

        return [.. feature];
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

    private static Color? Highlight(
        Func<Guid, bool> selected,
        Func<Guid, bool> hover,
        Func<Guid, bool>? finding,
        Guid id)
    {
        if (finding?.Invoke(id) == true)
            return Color.FromRgb(220, 72, 72);
        if (selected(id))
            return Color.FromRgb(232, 176, 72);
        if (hover(id))
            return Color.FromRgb(96, 168, 220);
        return null;
    }

    private static Color AlbedoOf(CadResolvedMaterial material) =>
        Color.FromRgb(
            (byte)System.Math.Clamp((int)System.Math.Round(material.Albedo[0] * 255f), 0, 255),
            (byte)System.Math.Clamp((int)System.Math.Round(material.Albedo[1] * 255f), 0, 255),
            (byte)System.Math.Clamp((int)System.Math.Round(material.Albedo[2] * 255f), 0, 255));

    private static byte Chan(float value) =>
        (byte)System.Math.Clamp((int)MathF.Round(value * 255f), 0, 255);

    private static byte GlassAlpha(CadResolvedMaterial material)
    {
        var alpha = System.Math.Clamp(material.Alpha, 0f, 1f);
        if (material.Transmission > 0.01f)
            alpha = System.Math.Min(alpha, 1f - 0.75f * System.Math.Clamp(material.Transmission, 0f, 1f));
        return (byte)System.Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255);
    }

    private static void Tint(
        byte inkR, byte inkG, byte inkB,
        byte litR, byte litG, byte litB,
        Color albedo,
        out byte r, out byte g, out byte b)
    {
        r = ChanTint(inkR, litR, albedo.R);
        g = ChanTint(inkG, litG, albedo.G);
        b = ChanTint(inkB, litB, albedo.B);
    }

    private static byte ChanTint(byte ink, byte lit, byte stock) =>
        (byte)System.Math.Clamp(
            (int)System.Math.Round(ink * (stock <= 1 ? lit / 255f : lit / (float)stock)),
            0,
            255);

    private static void Mix(byte r, byte g, byte b, Color to, float amount, out byte or, out byte og, out byte ob)
    {
        var t = System.Math.Clamp(amount, 0f, 1f);
        or = MixChan(r, to.R, t);
        og = MixChan(g, to.G, t);
        ob = MixChan(b, to.B, t);
    }

    private static byte MixChan(byte a, byte b, float t) =>
        (byte)System.Math.Clamp((int)MathF.Round(a + (b - a) * t), 0, 255);

    private readonly record struct CachedTri(
        Vector3 A,
        Vector3 B,
        Vector3 C,
        Vector3 Normal,
        CadResolvedMaterial Material,
        float Ua,
        float Va,
        float Ub,
        float Vb,
        float Uc,
        float Vc);

    private readonly record struct Face(
        float Ax, float Ay, float Bx, float By, float Cx, float Cy,
        float ClipWA, float ClipWB, float ClipWC,
        byte R, byte G, byte B,
        Color? Highlight,
        byte Alpha,
        AtlasPixels? Atlas,
        float Ua, float Va, float Ub, float Vb, float Uc, float Vc,
        Color Albedo);

    private readonly record struct FeatureEdge(Vector3 A, Vector3 B, Vector3 NormalA, Vector3 NormalB, bool HasB);

    private sealed class ShadePart(
        Guid id,
        CachedTri[] triangles,
        AtlasPixels? atlas,
        FeatureEdge[] edges,
        byte alpha,
        Color albedo)
    {
        public Guid Id { get; } = id;
        public CachedTri[] Triangles { get; } = triangles;
        public AtlasPixels? Atlas { get; } = atlas;
        public FeatureEdge[] Edges { get; } = edges;
        public byte Alpha { get; } = alpha;
        public Color Albedo { get; } = albedo;
    }

    private sealed class AtlasPixels
    {
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required byte[] Rgba { get; init; }

        public static AtlasPixels FromBitmap(SKBitmap bitmap)
        {
            var rgba = new byte[bitmap.Width * bitmap.Height * 4];
            var i = 0;
            for (var y = 0; y < bitmap.Height; y++)
            {
                for (var x = 0; x < bitmap.Width; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    rgba[i++] = pixel.Red;
                    rgba[i++] = pixel.Green;
                    rgba[i++] = pixel.Blue;
                    rgba[i++] = pixel.Alpha;
                }
            }

            return new AtlasPixels { Width = bitmap.Width, Height = bitmap.Height, Rgba = rgba };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Sample(float u, float v, out byte r, out byte g, out byte b)
        {
            var x = (int)System.Math.Clamp(MathF.Round(u * (Width - 1)), 0, Width - 1);
            var y = (int)System.Math.Clamp(MathF.Round(v * (Height - 1)), 0, Height - 1);
            var offset = (y * Width + x) * 4;
            r = Rgba[offset];
            g = Rgba[offset + 1];
            b = Rgba[offset + 2];
        }
    }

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
