using System.Numerics;
using Novolis.Rendering.Materials;
using Novolis.Rendering.Scene;

namespace Novolis.Avalonia.AssetStudio;

internal static class UvSphereMeshBuilder
{
    internal static void AddToScene(
        SceneBuilder builder,
        Vector3 center,
        float radius,
        IMaterial material,
        int segments = 28,
        int rings = 16)
    {
        segments = System.Math.Max(8, segments);
        rings = System.Math.Max(4, rings);
        var verts = BuildVertices(center, radius, segments, rings);
        var indices = BuildIndices(segments, rings);
        builder.AddMesh(verts, indices, material);
    }

    static Vector3[] BuildVertices(Vector3 center, float radius, int segments, int rings)
    {
        var verts = new List<Vector3>((rings + 1) * (segments + 1));
        for (var ring = 0; ring <= rings; ring++)
            AppendRing(verts, center, radius, segments, rings, ring);
        return verts.ToArray();
    }

    static void AppendRing(List<Vector3> verts, Vector3 center, float radius, int segments, int rings, int ring)
    {
        var v = ring / (float)rings;
        var phi = v * MathF.PI;
        var y = MathF.Cos(phi);
        var ringRadius = MathF.Sin(phi);
        for (var seg = 0; seg <= segments; seg++)
        {
            var u = seg / (float)segments;
            var theta = u * MathF.PI * 2f;
            verts.Add(
                center + new Vector3(
                    ringRadius * MathF.Cos(theta),
                    y,
                    ringRadius * MathF.Sin(theta)) * radius);
        }
    }

    static int[] BuildIndices(int segments, int rings)
    {
        var indices = new List<int>(rings * segments * 6);
        var stride = segments + 1;
        for (var ring = 0; ring < rings; ring++)
        {
            for (var seg = 0; seg < segments; seg++)
                AppendQuad(indices, ring, seg, stride);
        }

        return indices.ToArray();
    }

    static void AppendQuad(List<int> indices, int ring, int seg, int stride)
    {
        var i0 = ring * stride + seg;
        var i1 = i0 + 1;
        var i2 = i0 + stride;
        var i3 = i2 + 1;
        indices.Add(i0);
        indices.Add(i2);
        indices.Add(i1);
        indices.Add(i1);
        indices.Add(i2);
        indices.Add(i3);
    }
}