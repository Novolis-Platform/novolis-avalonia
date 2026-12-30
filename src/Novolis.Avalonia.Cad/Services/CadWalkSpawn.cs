using System.Numerics;
using Novolis.Cad.Query;

namespace Novolis.Avalonia.Cad.Services;

/// <summary>Finds a standing walkabout eye that clears nearby solids.</summary>
public static class CadWalkSpawn
{
    const float BodyRadius = 0.45f;
    const float PreferredForward = 6f;
    const float PreferredSide = 0.8f;

    /// <summary>Stand 1.80 m above a clear floor near the origin and look forward.</summary>
    public static Vector3 Find(IReadOnlyList<CadTourSolid> solids)
    {
        ArgumentNullException.ThrowIfNull(solids);
        if (solids.Count == 0)
            return new Vector3(0f, CadWalkCamera.EyeHeightMeters, 0f);

        var high = solids.Max(solid => solid.Center.Y + solid.Half.Y) + 1f;
        var origin = Standing(solids, 0f, 0f, high);
        if (origin is { } stand && OpenEnough(solids, stand))
            return stand;

        Vector3? best = origin;
        var bestScore = origin is { } first ? Score(solids, first) : float.NegativeInfinity;
        var bestDist = origin is { } start ? DistSq(start) : float.PositiveInfinity;
        for (var radius = 2; radius <= 16; radius += 2)
        {
            foreach (var (x, z) in Ring(radius))
            {
                var eye = Standing(solids, x, z, high);
                if (eye is not { } candidate)
                    continue;
                var score = Score(solids, candidate);
                var dist = DistSq(candidate);
                if (score < bestScore - 0.05f || (MathF.Abs(score - bestScore) <= 0.05f && dist >= bestDist))
                    continue;
                best = candidate;
                bestScore = score;
                bestDist = dist;
            }

            if (best is { } found && OpenEnough(solids, found) && radius >= 4)
                return found;
        }

        return best ?? new Vector3(0f, CadWalkCamera.EyeHeightMeters, 0f);
    }

    static Vector3? Standing(IReadOnlyList<CadTourSolid> solids, float x, float z, float high)
    {
        var hits = RaycastAll(solids, new Vector3(x, high, z), -Vector3.UnitY);
        Vector3? best = null;
        var bestScore = float.NegativeInfinity;
        foreach (var down in hits)
        {
            var floor = high - down;
            var ceiling = CeilingAbove(hits, high, floor);
            if (ceiling - floor < CadWalkCamera.EyeHeightMeters + 0.2f)
                continue;
            var eye = new Vector3(x, floor + CadWalkCamera.EyeHeightMeters, z);
            if (!ClearBody(solids, eye))
                continue;
            var score = Score(solids, eye);
            if (score <= bestScore)
                continue;
            best = eye;
            bestScore = score;
        }

        return best;
    }

    static float CeilingAbove(List<float> hits, float high, float floor)
    {
        var ceiling = high;
        foreach (var down in hits)
        {
            var y = high - down;
            if (y > floor + 0.05f && y < ceiling)
                ceiling = y;
        }

        return ceiling;
    }

    static bool OpenEnough(IReadOnlyList<CadTourSolid> solids, Vector3 eye) =>
        Hit(solids, eye, Vector3.UnitZ) >= PreferredForward
        && Hit(solids, eye, Vector3.UnitX) >= PreferredSide
        && Hit(solids, eye, -Vector3.UnitX) >= PreferredSide;

    static float Score(IReadOnlyList<CadTourSolid> solids, Vector3 eye)
    {
        var forward = MathF.Min(Hit(solids, eye, Vector3.UnitZ), 12f);
        var side = MathF.Min(Hit(solids, eye, Vector3.UnitX), Hit(solids, eye, -Vector3.UnitX));
        return forward + side;
    }

    static bool ClearBody(IReadOnlyList<CadTourSolid> solids, Vector3 eye) =>
        Hit(solids, eye, Vector3.UnitX) >= BodyRadius
        && Hit(solids, eye, -Vector3.UnitX) >= BodyRadius
        && Hit(solids, eye, Vector3.UnitZ) >= BodyRadius
        && Hit(solids, eye, -Vector3.UnitZ) >= BodyRadius
        && Hit(solids, eye, Vector3.UnitY) >= 0.2f
        && Hit(solids, eye, -Vector3.UnitY) >= 1.2f;

    static float Hit(IReadOnlyList<CadTourSolid> solids, Vector3 eye, Vector3 dir) =>
        Raycast(solids, eye, dir, out var t) ? t : 40f;

    static float DistSq(Vector3 eye) => eye.X * eye.X + eye.Z * eye.Z;

    static IEnumerable<(float X, float Z)> Ring(int radius)
    {
        for (var i = -radius; i <= radius; i++)
        {
            yield return (i, radius);
            yield return (i, -radius);
            if (i == -radius || i == radius)
                continue;
            yield return (radius, i);
            yield return (-radius, i);
        }
    }

    static bool Raycast(IReadOnlyList<CadTourSolid> solids, Vector3 origin, Vector3 dir, out float best)
    {
        best = float.PositiveInfinity;
        foreach (var solid in solids)
        {
            if (!RayAabb(origin, dir, solid.Center - solid.Half, solid.Center + solid.Half, out var bound) || bound > best)
                continue;
            for (var i = 0; i + 2 < solid.Indices.Length; i += 3)
            {
                if (!RayTriangle(
                        origin,
                        dir,
                        solid.Vertices[solid.Indices[i]],
                        solid.Vertices[solid.Indices[i + 1]],
                        solid.Vertices[solid.Indices[i + 2]],
                        out var t)
                    || t <= 0.02f
                    || t >= best)
                    continue;
                best = t;
            }
        }

        return float.IsFinite(best);
    }

    static List<float> RaycastAll(IReadOnlyList<CadTourSolid> solids, Vector3 origin, Vector3 dir)
    {
        var hits = new List<float>();
        foreach (var solid in solids)
        {
            if (!RayAabb(origin, dir, solid.Center - solid.Half, solid.Center + solid.Half, out _))
                continue;
            for (var i = 0; i + 2 < solid.Indices.Length; i += 3)
            {
                if (!RayTriangle(
                        origin,
                        dir,
                        solid.Vertices[solid.Indices[i]],
                        solid.Vertices[solid.Indices[i + 1]],
                        solid.Vertices[solid.Indices[i + 2]],
                        out var t)
                    || t <= 0.02f)
                    continue;
                if (hits.Exists(existing => MathF.Abs(existing - t) < 0.03f))
                    continue;
                hits.Add(t);
            }
        }

        hits.Sort();
        return hits;
    }

    static bool RayAabb(Vector3 origin, Vector3 dir, Vector3 min, Vector3 max, out float t)
    {
        t = 0f;
        var tmin = 0f;
        var tmax = float.PositiveInfinity;
        if (!Slab(origin.X, dir.X, min.X, max.X, ref tmin, ref tmax)
            || !Slab(origin.Y, dir.Y, min.Y, max.Y, ref tmin, ref tmax)
            || !Slab(origin.Z, dir.Z, min.Z, max.Z, ref tmin, ref tmax))
            return false;
        t = tmin;
        return true;
    }

    static bool Slab(float origin, float dir, float min, float max, ref float tmin, ref float tmax)
    {
        if (MathF.Abs(dir) < 1e-8f)
            return origin >= min && origin <= max;
        var t1 = (min - origin) / dir;
        var t2 = (max - origin) / dir;
        if (t1 > t2)
            (t1, t2) = (t2, t1);
        tmin = MathF.Max(tmin, t1);
        tmax = MathF.Min(tmax, t2);
        return tmin <= tmax;
    }

    static bool RayTriangle(Vector3 origin, Vector3 dir, Vector3 a, Vector3 b, Vector3 c, out float t)
    {
        t = 0f;
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(dir, e2);
        var det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-8f)
            return false;
        var inv = 1f / det;
        var tv = origin - a;
        var u = Vector3.Dot(tv, p) * inv;
        if (u < 0f || u > 1f)
            return false;
        var q = Vector3.Cross(tv, e1);
        var v = Vector3.Dot(dir, q) * inv;
        if (v < 0f || u + v > 1f)
            return false;
        t = Vector3.Dot(e2, q) * inv;
        return t > 0f;
    }
}
