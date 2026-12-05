using Avalonia.Controls;
using Novolis.Avalonia.Ship.Design.Session;

namespace Novolis.Avalonia.Ship.Design.Ui;

internal sealed class ShipSnapSettingsChangedSink
{
    private readonly ShipDesignSession _session;
    private readonly CheckBox _ortho;
    private readonly CheckBox _ang15;
    private readonly CheckBox _snap;

    internal ShipSnapSettingsChangedSink(
        ShipDesignSession session,
        CheckBox ortho,
        CheckBox ang15,
        CheckBox snap)
    {
        _session = session;
        _ortho = ortho;
        _ang15 = ang15;
        _snap = snap;
    }

    internal void OnSessionChanged()
    {
        ShipSnapCheckboxSync.Ortho(_session, _ortho);
        ShipSnapCheckboxSync.AngleLock(_session, _ang15);
        ShipSnapCheckboxSync.Snap(_session, _snap);
    }
}