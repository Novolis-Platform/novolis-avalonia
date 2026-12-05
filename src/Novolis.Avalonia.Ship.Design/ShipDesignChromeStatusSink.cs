using Avalonia.Controls;
using Novolis.Avalonia.Ship.Design.Session;

namespace Novolis.Avalonia.Ship.Design;

internal sealed class ShipDesignChromeStatusSink
{
    private readonly TextBlock _inspector;
    private readonly TextBlock _status;
    private readonly Control _analysisPanel;
    private readonly ShipDesignSession _design;

    internal ShipDesignChromeStatusSink(
        TextBlock inspector,
        TextBlock status,
        Control analysisPanel,
        ShipDesignSession design)
    {
        _inspector = inspector;
        _status = status;
        _analysisPanel = analysisPanel;
        _design = design;
    }

    internal void OnDesignChanged() =>
        ShipDesignChromeRefresh.Refresh(_inspector, _status, _analysisPanel, _design);
}