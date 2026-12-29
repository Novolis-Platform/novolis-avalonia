using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Avalonia.GraphicalProfile;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;

namespace Novolis.Avalonia.Modeling.Ui;

internal static class Chrome
{
    public static Button Btn(string label, Action onClick) => MakeBtn(label, onClick, primary: false);

    public static Button PrimaryBtn(string label, Action onClick) => MakeBtn(label, onClick, primary: true);

    private static Button MakeBtn(string label, Action onClick, bool primary)
    {
        var b = new Button
        {
            Content = label,
            Padding = new Thickness(8, 4),
            FontSize = 12,
        };
        GraphicalProfileBinding.Bind(
            b,
            Button.BackgroundProperty,
            primary ? Profile.AccentFillResourceKey : Profile.RaisedResourceKey);
        GraphicalProfileBinding.Bind(
            b,
            Button.ForegroundProperty,
            primary ? Profile.OnAccentFillResourceKey : Profile.TextResourceKey);
        GraphicalProfileBinding.Bind(b, Button.BorderBrushProperty, Profile.BorderResourceKey);
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>Labeled cluster for toolbar sections (CAD-style group box).</summary>
    public static Control Group(string title, params Control[] children)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(children);

        var body = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var child in children)
        {
            if (child is Layoutable layout)
                layout.Margin = new Thickness(0);
            body.Children.Add(child);
        }

        var caption = new TextBlock
        {
            Text = title.ToUpperInvariant(),
            FontSize = 9,
            LetterSpacing = 0.6,
            FontWeight = FontWeight.SemiBold,
            Opacity = 0.72,
        };
        GraphicalProfileBinding.Bind(caption, TextBlock.ForegroundProperty, Profile.MutedResourceKey);

        var group = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Margin = new Thickness(4, 3),
            Padding = new Thickness(8, 4, 8, 5),
            Child = new StackPanel
            {
                Spacing = 3,
                Children =
                {
                    caption,
                    body,
                },
            },
        };
        GraphicalProfileBinding.Bind(group, Border.BorderBrushProperty, Profile.BorderResourceKey);
        GraphicalProfileBinding.Bind(group, Border.BackgroundProperty, Profile.SurfaceResourceKey);
        return group;
    }

    public static Border Sep()
    {
        var sep = new Border
        {
            Width = 1,
            Margin = new Thickness(4, 2),
        };
        GraphicalProfileBinding.Bind(sep, Border.BackgroundProperty, Profile.BorderResourceKey);
        return sep;
    }

    public static TextBlock Label(string text)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
        };
        GraphicalProfileBinding.Bind(label, TextBlock.ForegroundProperty, Profile.TextResourceKey);
        return label;
    }
}
