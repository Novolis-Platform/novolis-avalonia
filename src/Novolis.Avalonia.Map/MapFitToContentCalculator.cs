using Novolis.IO.Maps;
using Novolis.Math.Geometry;

namespace Novolis.Avalonia.Map;

internal static class MapFitToContentCalculator
{
    internal static bool TryComputeViewport(
        double width,
        double height,
        GeoCoordinate[] points,
        double paddingPixels,
        out (GeoCoordinate Center, double Zoom) viewport)
    {
        viewport = default;
        if (points.Length == 0 || width <= 0 || height <= 0)
            return false;

        var minLatitude = points.Min(point => point.Latitude);
        var maxLatitude = points.Max(point => point.Latitude);
        var (centerLongitude, longitudeSpan) = MapLongitudeFrame.Compute(points);
        var center = new GeoCoordinate((minLatitude + maxLatitude) / 2, centerLongitude);
        var latitudeSpan = global::System.Math.Max(0.00001, maxLatitude - minLatitude);
        var usableWidth = global::System.Math.Max(64, width - paddingPixels * 2);
        var usableHeight = global::System.Math.Max(64, height - paddingPixels * 2);
        var zoomByLongitude = global::System.Math.Log(
            usableWidth * 360 / (MapViewportTransform.TileSizePixels * longitudeSpan),
            2);
        var zoomByLatitude = global::System.Math.Log(
            usableHeight * 170 / (MapViewportTransform.TileSizePixels * latitudeSpan),
            2);
        viewport = (center, global::System.Math.Min(zoomByLongitude, zoomByLatitude));
        return true;
    }
}