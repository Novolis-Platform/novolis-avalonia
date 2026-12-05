using Avalonia.Controls;
using Novolis.Avalonia.Ship.Design.Session;

namespace Novolis.Avalonia.Ship.Design.Ui;

internal static class ShipObjectToolStripSessionBinder
{
    internal static void RefreshDeckChrome(
        ShipDesignSession session,
        NumericUpDown deckBox,
        Control undo,
        Action refreshHighlight)
    {
        deckBox.IsEnabled = session.HasShip;
        deckBox.Maximum = System.Math.Max(0, session.Design.Decks.Count - 1);
        deckBox.Value = session.ActiveDeckIndex;
        undo.IsEnabled = session.HasShip;
        refreshHighlight();
    }

    internal static void SubscribeSessionChanged(
        ShipDesignSession session,
        NumericUpDown deckBox,
        Control undo,
        Action refreshHighlight) =>
        session.Changed += () => RefreshDeckChrome(session, deckBox, undo, refreshHighlight);
}