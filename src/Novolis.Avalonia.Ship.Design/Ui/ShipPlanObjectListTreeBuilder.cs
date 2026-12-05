using Avalonia.Controls;
using Novolis.Avalonia.Ship.Design.Session;
using Novolis.Ship.Design;

namespace Novolis.Avalonia.Ship.Design.Ui;

internal static class ShipPlanObjectListTreeBuilder
{
    internal static void Refresh(
        ShipDesignSession session,
        TreeView tree,
        Dictionary<Guid, TreeViewItem> leaves,
        ref bool syncing)
    {
        var d = session.Design;
        var roots = new List<TreeViewItem>();
        leaves.Clear();
        if (!session.HasShip)
        {
            ApplyRoots(tree, roots, null, ref syncing);
            return;
        }

        roots.Add(ShipPlanObjectListItems.Leaf("Hull", d.Hull.Id.AsObject(), session, leaves));
        roots.Add(BuildStructure(d, session, leaves));
        roots.AddRange(BuildDeckRoots(d, session, leaves));
        roots.Add(BuildEquipment(d, session, leaves));

        TreeViewItem? selected = null;
        if (session.SelectedObjectId is { } sel && leaves.TryGetValue(sel.Value, out var item))
            selected = item;

        ApplyRoots(tree, roots, selected, ref syncing);
    }

    static TreeViewItem BuildStructure(
        ShipDesign d,
        ShipDesignSession session,
        Dictionary<Guid, TreeViewItem> leaves)
    {
        var structure = new TreeViewItem { Header = "Structure", IsExpanded = true };
        var frames = new TreeViewItem { Header = "Frames", IsExpanded = false };
        foreach (var f in d.Frames)
            frames.Items.Add(ShipPlanObjectListItems.Leaf(f.Name, f.Id.AsObject(), session, leaves));
        var longs = new TreeViewItem { Header = "Longitudinals", IsExpanded = false };
        foreach (var l in d.Longitudinals)
            longs.Items.Add(ShipPlanObjectListItems.Leaf(l.Name, l.Id.AsObject(), session, leaves));
        var decksNode = new TreeViewItem { Header = "Decks", IsExpanded = false };
        foreach (var deck in d.Decks)
            decksNode.Items.Add(ShipPlanObjectListItems.Leaf(deck.Name, deck.Id.AsObject(), session, leaves));
        var bhNode = new TreeViewItem { Header = "Bulkheads", IsExpanded = true };
        foreach (var b in d.Bulkheads)
            bhNode.Items.Add(ShipPlanObjectListItems.Leaf(b.Name, b.Id.AsObject(), session, leaves));
        structure.Items.Add(frames);
        structure.Items.Add(longs);
        structure.Items.Add(decksNode);
        structure.Items.Add(bhNode);
        return structure;
    }

    static List<TreeViewItem> BuildDeckRoots(
        ShipDesign d,
        ShipDesignSession session,
        Dictionary<Guid, TreeViewItem> leaves)
    {
        var roots = new List<TreeViewItem>();
        foreach (var deck in d.Decks)
        {
            var deckItem = new TreeViewItem
            {
                Header = deck.Name,
                IsExpanded = deck.Index == session.ActiveDeckIndex,
                Tag = deck.Id.AsObject(),
            };
            AppendDeckChildren(deckItem, deck, d, session, leaves);
            roots.Add(deckItem);
        }

        return roots;
    }

    static void AppendDeckChildren(
        TreeViewItem deckItem,
        DeckDesign deck,
        ShipDesign d,
        ShipDesignSession session,
        Dictionary<Guid, TreeViewItem> leaves)
    {
        foreach (var c in d.Compartments.Where(x => x.DeckId.Value == deck.Id.Value))
            deckItem.Items.Add(ShipPlanObjectListItems.Leaf($"Room · {c.Name}", c.Id.AsObject(), session, leaves));
        foreach (var p in d.Passages.Where(x => x.DeckId.Value == deck.Id.Value))
            deckItem.Items.Add(ShipPlanObjectListItems.Leaf($"Pass · {p.Name}", p.Id.AsObject(), session, leaves));
        foreach (var o in d.Openings)
        {
            var bh = d.Bulkheads.FirstOrDefault(b => b.Id.Value == o.HostId.Value);
            if (bh?.DeckId is { } bid && bid.Value == deck.Id.Value)
                deckItem.Items.Add(ShipPlanObjectListItems.Leaf($"Open · {o.Name}", o.Id.AsObject(), session, leaves));
        }
    }

    static TreeViewItem BuildEquipment(
        ShipDesign d,
        ShipDesignSession session,
        Dictionary<Guid, TreeViewItem> leaves)
    {
        var equip = new TreeViewItem { Header = "Equipment", IsExpanded = true };
        foreach (var e in d.Equipment)
            equip.Items.Add(ShipPlanObjectListItems.Leaf(e.Name, e.Id.AsObject(), session, leaves));
        return equip;
    }

    static void ApplyRoots(
        TreeView tree,
        List<TreeViewItem> roots,
        TreeViewItem? selected,
        ref bool syncing)
    {
        syncing = true;
        try
        {
            tree.ItemsSource = roots;
            if (selected is not null)
                tree.SelectedItem = selected;
        }
        finally
        {
            syncing = false;
        }
    }
}