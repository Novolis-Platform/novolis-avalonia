namespace Novolis.Avalonia.Torrent;

internal static class TorrentStreamChunkComparer
{
    internal static bool EqualAt(Stream a, Stream b, long offset, int length)
    {
        var len = EffectiveLength(a, offset, length);
        if (len <= 0)
            return true;

        return BytesEqual(a, b, offset, len);
    }

    private static int EffectiveLength(Stream a, long offset, int length) =>
        (int)Math.Min(length, a.Length - offset);

    private static bool BytesEqual(Stream a, Stream b, long offset, int len)
    {
        var ba = new byte[len];
        var bb = new byte[len];
        ReadChunk(a, offset, ba);
        ReadChunk(b, offset, bb);
        return ba.AsSpan().SequenceEqual(bb);
    }

    private static void ReadChunk(Stream stream, long offset, byte[] buffer)
    {
        stream.Position = offset;
        stream.ReadExactly(buffer);
    }
}