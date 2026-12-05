using Avalonia.Controls;
using Novolis.Avalonia.Ship.Design.Session;

namespace Novolis.Avalonia.Ship.Design;

internal sealed class ShipDesignChromeStatusLine
{
    private readonly ShipDesignSession _design;
    private readonly TextBlock _status;

    internal ShipDesignChromeStatusLine(ShipDesignSession design, TextBlock status)
    {
        _design = design;
        _status = status;
    }

    internal void Set(string text)
    {
        _design.SetStatusMessage(text);
        _status.Text = text;
    }
}