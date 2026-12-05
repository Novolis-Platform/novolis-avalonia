using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;
using Novolis.Avalonia.Ship.Design.Session;
using Novolis.Ship.Design;

namespace Novolis.Avalonia.Ship.Design.Ui;

/// <summary>Semantic hierarchy: Hull / Structure / Deck N / Equipment (§30).</summary>
public static class ShipPlanObjectList
{
    public static Control Build(ShipDesignSession session)
    {
        var tree = new TreeView
        {
            MinHeight = 220,
            Background = Profile.SurfaceBrush,
        };
        var syncing = false;
        var leaves = new Dictionary<Guid, TreeViewItem>();

        void Refresh() =>
            ShipPlanObjectListTreeBuilder.Refresh(session, tree, leaves, ref syncing);

        tree.SelectionChanged += (_, _) =>
        {
            if (syncing)
                return;
            if (tree.SelectedItem is TreeViewItem { Tag: ShipObjectId id })
            {
                session.Select(id);
                session.SetHighlighted([]);
            }
        };

        session.Changed += Refresh;
        Refresh();

        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(8) };
        panel.Children.Add(new TextBlock
        {
            Text = "Hierarchy",
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.LightGray,
        });
        panel.Children.Add(tree);
        return panel;
    }
}