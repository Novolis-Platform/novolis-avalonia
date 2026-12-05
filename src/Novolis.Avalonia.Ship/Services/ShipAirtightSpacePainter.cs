using System.Drawing;
using Novolis.Cad.Primitives;
using Novolis.Ship.Primitives;
using Novolis.Ship.Topology;

namespace Novolis.Avalonia.Ship.Services;

internal static class ShipAirtightSpacePainter
{
    internal static void PaintSpaces(CadDocument document, ShipTopologyResult topology)
    {
        foreach (var space in ShipCad.Spaces(document))
        {
            var fill = ShipAirtightOverlay.SpaceFill(space, topology);
            space.Color = ToEntityColor(fill);
        }
    }

    internal static void PaintOrphanOpenings(CadDocument document, ShipTopologyResult topology)
    {
        foreach (var oid in topology.OrphanOpeningIds)
        {
            var opening = document.Entities.FirstOrDefault(e => e.Id == oid);
            if (opening is null)
                continue;

            opening.Color = ToEntityColor(ShipAirtightOverlay.OrphanOpening);
        }
    }

    private static float[] ToEntityColor(Color c) =>
        [c.R / 255f, c.G / 255f, c.B / 255f];
}