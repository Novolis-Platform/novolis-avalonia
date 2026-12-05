using Avalonia.Controls;
using Novolis.Avalonia.Ship.Design.Session;

namespace Novolis.Avalonia.Ship.Design.Ui;

internal static class ShipSnapSettingsSessionBinder
{
    internal static ShipSnapSettingsChangedSink Subscribe(
        ShipDesignSession session,
        CheckBox ortho,
        CheckBox ang15,
        CheckBox snap)
    {
        var sink = new ShipSnapSettingsChangedSink(session, ortho, ang15, snap);
        sink.OnSessionChanged();
        session.Changed += sink.OnSessionChanged;
        return sink;
    }
}