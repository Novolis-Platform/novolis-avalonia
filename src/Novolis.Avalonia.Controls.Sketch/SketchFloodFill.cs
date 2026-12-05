namespace Novolis.Avalonia.Controls.Sketch;

/// <summary>
/// Raster flood-fill for paint-bucket: strokes are barriers; returns a closed polygon in world space.
/// </summary>
public static class SketchFloodFill
{
    internal const int MaxDimension = 768;
    internal const int MaxPixels = 250_000;
    internal const double PadWorld = 8;

    /// <summary>
    /// Flood-fills from <paramref name="seed"/> treating visible stroke polylines (and closed edges)
    /// as barriers. Returns contour points (closed, first≈last) or null when unbounded / empty.
    /// </summary>
    public static IReadOnlyList<SketchPoint>? TryCreateRegion(
        IEnumerable<StrokeShape> elements,
        Func<string?, bool> isLayerVisible,
        SketchPoint seed)
    {
        ArgumentNullException.ThrowIfNull(elements);
        ArgumentNullException.ThrowIfNull(isLayerVisible);

        var strokes = SketchFloodFillRaster.CollectStrokes(elements, isLayerVisible);
        if (strokes.Count == 0)
            return null;

        var layout = SketchFloodFillRaster.CreateLayout(strokes, seed);
        var barriers = SketchFloodFillRaster.BuildBarriers(layout, strokes);
        if (!SketchFloodFillRaster.TryResolveSeedIndex(barriers, layout, seed, out var sx, out var sy))
            return null;

        var filled = SketchFloodFillRaster.FloodFill(barriers, layout, sx, sy);
        if (filled is null)
            return null;

        return SketchFloodFillRaster.ToWorldRegion(filled, layout);
    }

    internal static IReadOnlyList<SketchPoint>? BoundsOfFilled(
        bool[] filled,
        int width,
        int height,
        double minX,
        double minY,
        double scale)
    {
        if (!TryGetFilledExtents(filled, width, height, out var minFX, out var minFY, out var maxFX, out var maxFY))
            return null;
        return FilledBoundsRect(minX, minY, scale, minFX, minFY, maxFX, maxFY);
    }

    static bool TryGetFilledExtents(
        bool[] filled,
        int width,
        int height,
        out int minFX,
        out int minFY,
        out int maxFX,
        out int maxFY)
    {
        minFX = width;
        minFY = height;
        maxFX = 0;
        maxFY = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
                IncludeFilledPixel(filled, width, x, y, ref minFX, ref minFY, ref maxFX, ref maxFY);
        }

        return maxFX > minFX && maxFY > minFY;
    }

    static void IncludeFilledPixel(
        bool[] filled,
        int width,
        int x,
        int y,
        ref int minFX,
        ref int minFY,
        ref int maxFX,
        ref int maxFY)
    {
        if (!filled[y * width + x])
            return;
        if (x < minFX) minFX = x;
        if (y < minFY) minFY = y;
        if (x > maxFX) maxFX = x;
        if (y > maxFY) maxFY = y;
    }

    static SketchPoint[] FilledBoundsRect(double minX, double minY, double scale, int minFX, int minFY, int maxFX, int maxFY) =>
    [
        new SketchPoint(minX + (minFX + 0.5) / scale, minY + (minFY + 0.5) / scale),
        new SketchPoint(minX + (maxFX + 0.5) / scale, minY + (minFY + 0.5) / scale),
        new SketchPoint(minX + (maxFX + 0.5) / scale, minY + (maxFY + 0.5) / scale),
        new SketchPoint(minX + (minFX + 0.5) / scale, minY + (maxFY + 0.5) / scale),
        new SketchPoint(minX + (minFX + 0.5) / scale, minY + (minFY + 0.5) / scale)
    ];

    internal static void Dilate(bool[] map, int width, int height)
    {
        var copy = (bool[])map.Clone();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (copy[y * width + x])
                    DilateNeighborhood(map, width, height, x, y);
            }
        }
    }

    static void DilateNeighborhood(bool[] map, int width, int height, int x, int y)
    {
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
                SetDilated(map, width, height, x + dx, y + dy);
        }
    }

    static void SetDilated(bool[] map, int width, int height, int xx, int yy)
    {
        if ((uint)xx >= (uint)width || (uint)yy >= (uint)height)
            return;
        map[yy * width + xx] = true;
    }

    internal static bool TryFindEmptyNear(bool[] barriers, int width, int height, int sx, int sy, out int x, out int y)
    {
        for (var r = 1; r <= 6; r++)
        {
            if (TryFindEmptyInRing(barriers, width, height, sx, sy, r, out x, out y))
                return true;
        }

        x = sx;
        y = sy;
        return false;
    }

    static bool TryFindEmptyInRing(bool[] barriers, int width, int height, int sx, int sy, int r, out int x, out int y)
    {
        for (var dy = -r; dy <= r; dy++)
        {
            for (var dx = -r; dx <= r; dx++)
            {
                if (TryBarrierCell(barriers, width, height, sx + dx, sy + dy, out x, out y))
                    return true;
            }
        }

        x = sx;
        y = sy;
        return false;
    }

    static bool TryBarrierCell(bool[] barriers, int width, int height, int xx, int yy, out int x, out int y)
    {
        if ((uint)xx >= (uint)width || (uint)yy >= (uint)height || barriers[yy * width + xx])
        {
            x = xx;
            y = yy;
            return false;
        }

        x = xx;
        y = yy;
        return true;
    }

    internal static bool IsNearlyClosed(IReadOnlyList<SketchPoint> pts) =>
        pts.Count >= 3 && Distance(pts[0], pts[^1]) < 1e-6;

    internal static double Distance(SketchPoint a, SketchPoint b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    internal static List<(int X, int Y)> TraceOuterContour(bool[] filled, int width, int height)
    {
        if (!TryFindContourStart(filled, width, height, out var startX, out var startY))
            return [];

        // Moore neighborhood clockwise from west.
        ReadOnlySpan<(int Dx, int Dy)> dirs =
        [
            (1, 0), (1, 1), (0, 1), (-1, 1),
            (-1, 0), (-1, -1), (0, -1), (1, -1)
        ];

        return WalkOuterContour(filled, width, height, dirs, startX, startY);
    }

    static bool TryFindContourStart(bool[] filled, int width, int height, out int startX, out int startY)
    {
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (!filled[y * width + x])
                    continue;
                startX = x;
                startY = y;
                return true;
            }
        }

        startX = -1;
        startY = -1;
        return false;
    }

    static List<(int X, int Y)> WalkOuterContour(
        bool[] filled,
        int width,
        int height,
        ReadOnlySpan<(int Dx, int Dy)> dirs,
        int startX,
        int startY)
    {
        var path = new List<(int X, int Y)>();
        var cx = startX;
        var cy = startY;
        var dir = 4; // came from west → look from west
        var guard = width * height * 4;
        do
        {
            path.Add((cx, cy));
            if (!TryContourStep(filled, width, height, dirs, cx, cy, dir, out cx, out cy, out dir))
                break;
            guard--;
        } while ((cx != startX || cy != startY) && guard > 0);

        return path;
    }

    static bool TryContourStep(
        bool[] filled,
        int width,
        int height,
        ReadOnlySpan<(int Dx, int Dy)> dirs,
        int cx,
        int cy,
        int dir,
        out int nextX,
        out int nextY,
        out int nextDir)
    {
        var startDir = (dir + 6) % 8; // turn left relative to incoming
        for (var k = 0; k < 8; k++)
        {
            var d = (startDir + k) % 8;
            nextX = cx + dirs[d].Dx;
            nextY = cy + dirs[d].Dy;
            if ((uint)nextX >= (uint)width || (uint)nextY >= (uint)height)
                continue;
            if (!filled[nextY * width + nextX])
                continue;
            nextDir = d;
            return true;
        }

        nextX = cx;
        nextY = cy;
        nextDir = dir;
        return false;
    }

    internal static List<SketchPoint> Simplify(IReadOnlyList<SketchPoint> points, double epsilon)
    {
        if (points.Count < 3)
            return [.. points];

        var keep = new bool[points.Count];
        keep[0] = true;
        keep[^1] = true;
        SimplifySection(points, 0, points.Count - 1, epsilon, keep);

        var result = new List<SketchPoint>();
        for (var i = 0; i < points.Count; i++)
        {
            if (keep[i])
                result.Add(points[i]);
        }

        return result;
    }

    static void SimplifySection(
        IReadOnlyList<SketchPoint> points,
        int first,
        int last,
        double epsilon,
        bool[] keep)
    {
        if (last <= first + 1)
            return;

        var index = FindFarthestPoint(points, first, last, out var maxDist);
        if (index < 0 || maxDist <= epsilon)
            return;

        keep[index] = true;
        SimplifySection(points, first, index, epsilon, keep);
        SimplifySection(points, index, last, epsilon, keep);
    }

    static int FindFarthestPoint(IReadOnlyList<SketchPoint> points, int first, int last, out double maxDist)
    {
        maxDist = 0.0;
        var index = -1;
        var a = points[first];
        var b = points[last];
        for (var i = first + 1; i < last; i++)
        {
            var d = PerpDistance(points[i], a, b);
            if (d <= maxDist)
                continue;
            maxDist = d;
            index = i;
        }

        return index;
    }

    static double PerpDistance(SketchPoint p, SketchPoint a, SketchPoint b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len2 = dx * dx + dy * dy;
        if (len2 < 1e-12)
            return Distance(p, a);
        var t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2;
        var proj = new SketchPoint(a.X + t * dx, a.Y + t * dy);
        return Distance(p, proj);
    }
}
