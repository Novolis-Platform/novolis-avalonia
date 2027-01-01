using System.Numerics;
using Novolis.Modeling;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Extracts crease and boundary edges from a tessellated CAD solid.</summary>
internal static class CadMeshFeatureTopology
{
    private const float CreaseDot = 0.906f; // about 25 degrees

    public static CadMeshFeatureSet Build(EvaluatedMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        var set = new CadMeshFeatureSet();
        var faces = new Dictionary<(int, int), List<Vector3>>();
        for (var t = 0; t + 2 < mesh.Indices.Length; t += 3)
        {
            var ia = mesh.Indices[t];
            var ib = mesh.Indices[t + 1];
            var ic = mesh.Indices[t + 2];
            var normal = TriangleNormal(mesh, ia, ib, ic);
            AddFace(faces, ia, ib, normal);
            AddFace(faces, ib, ic, normal);
            AddFace(faces, ic, ia, normal);
        }

        var corners = new HashSet<int>();
        foreach (var (key, normals) in faces)
        {
            if (!IsFeature(normals))
                continue;
            var a = World(mesh, key.Item1);
            var b = World(mesh, key.Item2);
            set.Edges.Add(new CadMeshFeatureEdge(key.Item1, key.Item2, a, b));
            corners.Add(key.Item1);
            corners.Add(key.Item2);
        }

        foreach (var index in corners)
            set.Vertices.Add(new CadMeshFeatureVertex(index, World(mesh, index)));
        return set;
    }

    public static Vector3 TriangleNormal(EvaluatedMesh mesh, int ia, int ib, int ic)
    {
        var a = World(mesh, ia);
        var b = World(mesh, ib);
        var c = World(mesh, ic);
        var n = Vector3.Cross(b - a, c - a);
        return n.LengthSquared() < 1e-12f ? Vector3.UnitY : Vector3.Normalize(n);
    }

    public static Vector3 World(EvaluatedMesh mesh, int index) =>
        Vector3.Transform(mesh.Vertices[index], mesh.World);

    private static void AddFace(Dictionary<(int, int), List<Vector3>> faces, int a, int b, Vector3 normal)
    {
        var key = a < b ? (a, b) : (b, a);
        if (!faces.TryGetValue(key, out var list))
        {
            list = [];
            faces[key] = list;
        }

        list.Add(normal);
    }

    private static bool IsFeature(List<Vector3> normals)
    {
        if (normals.Count != 2)
            return true;
        return Vector3.Dot(normals[0], normals[1]) < CreaseDot;
    }
}
