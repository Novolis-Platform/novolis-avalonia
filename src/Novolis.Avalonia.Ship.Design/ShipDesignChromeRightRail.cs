using Avalonia.Controls;

namespace Novolis.Avalonia.Ship.Design;

internal static class ShipDesignChromeRightRail
{
    internal static StackPanel Assemble(
        Control create,
        Control analysisPanel,
        Control decks,
        Control objects,
        Control props,
        Control inspector)
    {
        var rightStack = new StackPanel { Spacing = 8 };
        rightStack.Children.Add(create);
        rightStack.Children.Add(new Separator());
        rightStack.Children.Add(analysisPanel);
        rightStack.Children.Add(new Separator());
        rightStack.Children.Add(decks);
        rightStack.Children.Add(new Separator());
        rightStack.Children.Add(objects);
        rightStack.Children.Add(new Separator());
        rightStack.Children.Add(props);
        rightStack.Children.Add(new Separator());
        rightStack.Children.Add(inspector);
        return rightStack;
    }
}