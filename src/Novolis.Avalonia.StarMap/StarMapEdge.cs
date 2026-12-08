using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Novolis.Avalonia.StarMap;

/// <summary>A route edge between two point ids.</summary>
public sealed class StarMapEdge
{
    /// <summary>From id.</summary>
    public required string FromId { get; init; }

    /// <summary>To id.</summary>
    public required string ToId { get; init; }

    /// <summary>Optional stroke band (e.g. lane / corridor class).</summary>
    public string? BandTag { get; init; }

    /// <summary>Stable id for selection. Empty when the edge is not selectable.</summary>
    public string? Id { get; init; }

    /// <summary>
    /// Perpendicular lane in screen pixels of spacing. Repeated trips on the same stars sit beside each other.
    /// </summary>
    public double Lane { get; init; }

    /// <summary>Gradient start, at <see cref="FromId"/>. Empty uses <see cref="BandTag"/>.</summary>
    public Color? FromColor { get; init; }

    /// <summary>Gradient end, at <see cref="ToId"/>.</summary>
    public Color? ToColor { get; init; }

    /// <summary>Stroke width in screen pixels. Empty uses the map default.</summary>
    public double Width { get; init; }
}
