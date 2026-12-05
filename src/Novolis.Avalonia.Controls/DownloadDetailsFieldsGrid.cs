using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Novolis.Avalonia.GraphicalProfile;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;
using ProfileBinding = Novolis.Avalonia.GraphicalProfile.GraphicalProfileBinding;

namespace Novolis.Avalonia.Controls;

internal static class DownloadDetailsFieldsGrid
{
    internal static Grid Build(params (string Label, object? Value, bool Mono)[] fields)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = GraphicalProfileColors.SectionGap,
            RowSpacing = GraphicalProfileColors.ControlGap,
        };

        foreach (var (label, value, mono) in fields)
            AppendRow(grid, label, value, mono);

        return grid;
    }

    static void AppendRow(Grid grid, string label, object? value, bool mono)
    {
        var row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var labelText = CreateText(label, Profile.MutedResourceKey);
        labelText.FontSize = GraphicalProfileColors.MetaSize;
        var valueText = value is TextBlock existing
            ? existing
            : CreateText(
                DownloadDisplayFormatter.ValueOrPlaceholder(value?.ToString()),
                Profile.TextResourceKey);
        valueText.TextWrapping = TextWrapping.Wrap;
        if (mono)
            valueText.FontFamily = Profile.MonoFont;

        Grid.SetRow(labelText, row);
        Grid.SetColumn(labelText, 0);
        Grid.SetRow(valueText, row);
        Grid.SetColumn(valueText, 1);
        grid.Children.Add(labelText);
        grid.Children.Add(valueText);
    }

    static TextBlock CreateText(string text, string resourceKey)
    {
        var block = new TextBlock
        {
            Text = text,
            FontFamily = Profile.BodyFont,
        };
        ProfileBinding.Bind(block, TextBlock.ForegroundProperty, resourceKey);
        return block;
    }
}