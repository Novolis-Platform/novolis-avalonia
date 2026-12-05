using Avalonia.Platform;
using Novolis.Math.Geometry;

namespace Novolis.Avalonia.Rendering;

internal static class Rgba32LockedFrameCopier
{
    internal static unsafe void CopyAllRows(
        ILockedFramebuffer frame,
        ReadOnlySpan<Rgba32> pixels,
        int width,
        int height)
    {
        var dstBase = (byte*)frame.Address;
        var stride = frame.RowBytes;
        for (var y = 0; y < height; y++)
            CopyRow(dstBase + y * stride, pixels.Slice(y * width, width), width);
    }

    private static unsafe void CopyRow(byte* rowDst, ReadOnlySpan<Rgba32> rowSrc, int width)
    {
        for (var x = 0; x < width; x++)
        {
            var p = rowSrc[x];
            var offset = x * 4;
            rowDst[offset] = p.B;
            rowDst[offset + 1] = p.G;
            rowDst[offset + 2] = p.R;
            rowDst[offset + 3] = p.A;
        }
    }
}