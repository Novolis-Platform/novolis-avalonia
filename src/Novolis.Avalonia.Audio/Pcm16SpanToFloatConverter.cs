namespace Novolis.Avalonia.Audio;

internal static class Pcm16SpanToFloatConverter
{
    internal static int WriteSamples(ReadOnlySpan<byte> pcm, Span<float> destination)
    {
        var count = Math.Min(pcm.Length / 2, destination.Length);
        for (var i = 0; i < count; i++)
        {
            var offset = i * 2;
            var sample = (short)(pcm[offset] | (pcm[offset + 1] << 8));
            destination[i] = sample / 32768f;
        }

        return count;
    }
}