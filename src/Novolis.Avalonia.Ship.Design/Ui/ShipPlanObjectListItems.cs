using Avalonia.Controls;
using Avalonia.Input;
using Novolis.Avalonia.Ship.Design.Session;
using Novolis.Ship.Design;

namespace Novolis.Avalonia.Ship.Design.Ui;

internal static class ShipPlanObjectListItems
{
    internal static TreeViewItem Leaf(
        string label,
        ShipObjectId id,
        ShipDesignSession session,
        Dictionary<Guid, TreeViewItem> leaves)
    {
        var item = new TreeViewItem { Header = label, Tag = id };
        leaves[id.Value] = item;
        item.PointerPressed += (_, _) =>
        {
            session.Select(id);
            session.SetHighlighted([]);
        };
        return item;
    }
}