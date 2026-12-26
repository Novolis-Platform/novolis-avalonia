using System.Numerics;
using Avalonia;
using Avalonia.Media;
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

    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(0.38f, 0.86f, 0.34f));
    private static readonly Color Canvas = Color.FromRgb(18, 22, 28);

    public void Invalidate() => _document = null;

    public void Draw(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        Vector3 eye,
        CadDocument document,
        Func<CadEntity, bool> visible,
        Func<CadEntity, bool> selected,
        Func<CadEntity, bool> hover,
        bool fillCanvas,
        bool drawEdges,
        bool lightEdges = false)
    {
        if (!ReferenceEquals(_document, document))
        {
            _evaluator.Invalidate();
            _document = document;
        }

        var cache = _evaluator.Evaluate(document);
        var faces = new List<Face>(256);
        foreach (var entity in document.Entities)
        {
            if (!entity.Visible || !visible(entity))
                continue;
            if (entity.Kind.Equals("space", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!TryMesh(cache, entity, out var mesh) || mesh.TriangleCount == 0)
                continue;

            var highlight = Highlight(selected(entity), hover(entity));
            var material = highlight is null ? CadMaterialLibrary.For(document).Resolve(entity) : null;
            Collect(faces, mesh, eye, vp, size, highlight, material, fillCanvas);
        }

        faces.Sort(static (a, b) => b.Depth.CompareTo(a.Depth));
        foreach (var face in faces)
            Fill(context, face, drawEdges, lightEdges);
    }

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
        bool fillCanvas)
    {
        var verts = mesh.Vertices;
        var inds = mesh.Indices;
        for (var i = 0; i + 2 < inds.Count; i += 3)
        {
            if (TryFace(verts[inds[i]], verts[inds[i + 1]], verts[inds[i + 2]], eye, vp, size, highlight, material, fillCanvas, out var face))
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

        var color = fillCanvas
            ? Canvas
            : highlight is { } tint
                ? Shade(tint, MathF.Max(0.22f, Vector3.Dot(normal, Light)))
                : FromShade(CadMaterialShade.Evaluate(
                    material ?? new CadResolvedMaterial(),
                    normal,
                    Light,
                    Vector3.Normalize(toEye)));
        face = new Face(sa, sb, sc, toEye.Length(), color);
        return true;
    }

    private static void Fill(DrawingContext context, Face face, bool drawEdges, bool lightEdges)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(face.A, true);
            ctx.LineTo(face.B);
            ctx.LineTo(face.C);
            ctx.EndFigure(true);
        }

        var brush = new SolidColorBrush(face.Color);
        IPen? pen = drawEdges
            ? new Pen(
                new SolidColorBrush(lightEdges
                    ? Color.FromArgb(220, 210, 218, 228)
                    : Color.FromArgb(160, 20, 24, 30)),
                lightEdges ? 1.1 : 0.8)
            : null;
        context.DrawGeometry(brush, pen, geo);
    }

    private static Color? Highlight(bool selected, bool hover)
    {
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

    private static Color Shade(Color color, float lambert)
    {
        byte Chan(byte c) => (byte)System.Math.Clamp((int)(c * lambert), 0, 255);
        return Color.FromRgb(Chan(color.R), Chan(color.G), Chan(color.B));
    }

    private readonly record struct Face(Point A, Point B, Point C, float Depth, Color Color);
}
