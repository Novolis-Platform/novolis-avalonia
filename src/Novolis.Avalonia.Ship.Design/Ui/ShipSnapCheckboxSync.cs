using Avalonia.Controls;
using Novolis.Avalonia.Ship.Design.Session;

namespace Novolis.Avalonia.Ship.Design.Ui;

internal static class ShipSnapCheckboxSync
{
    internal static void Ortho(ShipDesignSession session, CheckBox ortho) =>
        ortho.IsChecked = session.OrthoLocked;

    internal static void AngleLock(ShipDesignSession session, CheckBox ang15) =>
        ang15.IsChecked = session.AngleLockEnabled;

    internal static void Snap(ShipDesignSession session, CheckBox snap) =>
        snap.IsChecked = session.SnapEnabled;
}