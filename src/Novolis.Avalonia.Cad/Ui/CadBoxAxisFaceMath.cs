using System.Numerics;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadBoxAxisFaceMath
{
    internal static (Vector3 Center, float Half) MinFaceX(Vector3 c, float halfX, float worldX)
    {
        var maxX = c.X + halfX;
        var newHalf = System.Math.Max(0.05f, (maxX - worldX) * 0.5f);
        return (new Vector3(maxX - newHalf, c.Y, c.Z), newHalf);
    }

    internal static (Vector3 Center, float Half) MaxFaceX(Vector3 c, float halfX, float worldX)
    {
        var minX = c.X - halfX;
        var newHalf = System.Math.Max(0.05f, (worldX - minX) * 0.5f);
        return (new Vector3(minX + newHalf, c.Y, c.Z), newHalf);
    }

    internal static (Vector3 Center, float Half) MinFaceZ(Vector3 c, float halfZ, float worldZ)
    {
        var maxZ = c.Z + halfZ;
        var newHalf = System.Math.Max(0.05f, (maxZ - worldZ) * 0.5f);
        return (new Vector3(c.X, c.Y, maxZ - newHalf), newHalf);
    }

    internal static (Vector3 Center, float Half) MaxFaceZ(Vector3 c, float halfZ, float worldZ)
    {
        var minZ = c.Z - halfZ;
        var newHalf = System.Math.Max(0.05f, (worldZ - minZ) * 0.5f);
        return (new Vector3(c.X, c.Y, minZ + newHalf), newHalf);
    }
}