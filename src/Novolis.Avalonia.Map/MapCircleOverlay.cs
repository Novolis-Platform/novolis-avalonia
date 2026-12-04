using Avalonia.Media;
using Novolis.IO.Maps;
using Novolis.Math.Geometry;

namespace Novolis.Avalonia.Map;

/// <summary>A geographic circle rendered by <see cref="MapControl" />.</summary>
public sealed record MapCircleOverlay(
    string Id,
    GeoCircle Circle,
    string? Label = null,
    Color? Ink = null) : IMapOverlay
{
    GeoCoordinate? IMapOverlay.SelectionAnchor => Circle.Center;
}
