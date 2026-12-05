using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Avalonia.GraphicalProfile;
using Novolis.Commands.Navigation;

namespace Novolis.Avalonia.Navigation;

internal static class MobileNavigationNodeButtonComposer
{
    internal static string BuildLabel(MobileMenuNode node, bool primary, bool iconsOnly)
    {
        var label = primary && iconsOnly
            ? MobileNavigationPrimaryGlyph.ForNode(node)
            : node.Label;
        if (!primary && !string.IsNullOrWhiteSpace(node.Subtitle))
            label += $"\n{node.Subtitle}";
        if (!primary && node.Kind == MobileMenuNodeKind.Group)
            label += "  ›";
        if (node.Kind == MobileMenuNodeKind.Toggle)
            label += node.IsChecked ? "  On" : "  Off";
        return label;
    }

    internal static void ApplyPrimaryLayout(Button button, bool iconsOnly)
    {
        button.Padding = new Thickness(iconsOnly ? 4 : 6, 6);
        button.FontSize = iconsOnly
            ? GraphicalProfileColors.NavigationSize
            : GraphicalProfileColors.CaptionSize;
    }

    internal static void ApplyButtonAlignment(Button button, bool primary)
    {
        button.HorizontalContentAlignment = primary
            ? Layout.HorizontalAlignment.Center
            : Layout.HorizontalAlignment.Left;
        button.HorizontalAlignment = Layout.HorizontalAlignment.Stretch;
    }

    internal static void ApplyLabelBlockAlignment(Button button, bool primary)
    {
        if (button.Content is not TextBlock labelBlock)
            return;

        labelBlock.TextAlignment = primary ? TextAlignment.Center : TextAlignment.Left;
        labelBlock.HorizontalAlignment = Layout.HorizontalAlignment.Stretch;
    }

    internal static void ApplyStyleClasses(Button button, MobileMenuNode node, bool primary)
    {
        button.IsEnabled = node.IsEnabled;
        button.Classes.Clear();
        if (node.IsSelected)
            button.Classes.Add("primary-button");
        else if (primary)
            button.Classes.Add("nav-button");
        else
            button.Classes.Add("action-button");
    }

    internal static string AutomationName(MobileMenuNode node) =>
        node.IsEnabled
            ? node.Label
            : $"{node.Label}. {node.DisabledReason ?? "Unavailable"}";
}