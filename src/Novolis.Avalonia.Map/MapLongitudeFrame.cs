using Novolis.Math.Geometry;

namespace Novolis.Avalonia.Map;

internal static class MapLongitudeFrame
{
    internal static (double Center, double Span) Compute(IReadOnlyList<GeoCoordinate> points)
    {
        var longitudes = points
            .Select(point => point.Longitude < 0 ? point.Longitude + 360 : point.Longitude)
            .OrderBy(longitude => longitude)
            .ToArray();
        if (longitudes.Length == 1)
            return (NormalizeLongitude(longitudes[0]), 0.00001);

        var largestGap = -1d;
        var largestGapIndex = 0;
        for (var index = 0; index < longitudes.Length; index++)
        {
            var next = index + 1 < longitudes.Length
                ? longitudes[index + 1]
                : longitudes[0] + 360;
            var gap = next - longitudes[index];
            if (gap > largestGap)
            {
                largestGap = gap;
                largestGapIndex = index;
            }
        }

        var start = longitudes[(largestGapIndex + 1) % longitudes.Length];
        var span = global::System.Math.Clamp(360 - largestGap, 0.00001, 360);
        return (NormalizeLongitude(start + span / 2), span);
    }

    static double NormalizeLongitude(double longitude)
    {
        var normalized = longitude % 360;
        if (normalized > 180)
            normalized -= 360;
        if (normalized < -180)
            normalized += 360;
        return normalized;
    }
}