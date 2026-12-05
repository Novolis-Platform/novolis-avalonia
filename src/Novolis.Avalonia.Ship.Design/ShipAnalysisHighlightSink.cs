using Novolis.Avalonia.Ship.Design.Plan;
using Novolis.Avalonia.Ship.Design.Session;
using Novolis.Ship.Design;

namespace Novolis.Avalonia.Ship.Design;

internal sealed class ShipAnalysisHighlightSink
{
    private readonly ShipDesignSession _design;
    private readonly ShipDeckPlanViewport _planViewport;

    internal ShipAnalysisHighlightSink(ShipDesignSession design, ShipDeckPlanViewport planViewport)
    {
        _design = design;
        _planViewport = planViewport;
    }

    internal void OnHighlight(IReadOnlyList<ShipObjectId> ids)
    {
        _design.SetHighlighted(ids);
        if (ids.Count > 0)
            _design.Select(ids[0]);
        _planViewport.InvalidateVisual();
    }
}