using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace Novolis.Avalonia.Agent;

internal static class AgentPrimaryClickInvoker
{
    internal static void Invoke(Control target)
    {
        if (TryToggleCheck(target))
            return;
        if (TryToggleButton(target))
            return;
        if (TryRaiseButtonClick(target))
            return;
        if (TryRaiseMenuClick(target))
            return;
        target.Focus();
    }

    static bool TryToggleCheck(Control target)
    {
        if (target is not CheckBox check)
            return false;
        check.IsChecked = !(check.IsChecked ?? false);
        return true;
    }

    static bool TryToggleButton(Control target)
    {
        if (target is not ToggleButton toggle)
            return false;
        toggle.IsChecked = !(toggle.IsChecked ?? false);
        return true;
    }

    static bool TryRaiseButtonClick(Control target)
    {
        if (target is not Button button)
            return false;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        return true;
    }

    static bool TryRaiseMenuClick(Control target)
    {
        if (target is not MenuItem menu)
            return false;
        menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        return true;
    }
}