using Novolis.Commands.Navigation;

namespace Novolis.Avalonia.Navigation;

internal static class MobileNavigationPrimaryGlyph
{
    internal static string ForNode(MobileMenuNode node)
    {
        if (!string.IsNullOrWhiteSpace(node.IconKey))
        {
            var key = node.IconKey.Trim();
            return key.Length <= 2 ? key.ToUpperInvariant() : key[..1].ToUpperInvariant();
        }

        var label = node.Label.Trim();
        return string.IsNullOrEmpty(label)
            ? "?"
            : char.ToUpperInvariant(label[0]).ToString();
    }
}