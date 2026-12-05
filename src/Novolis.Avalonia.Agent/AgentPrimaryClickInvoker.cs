using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace Novolis.Avalonia.Agent;

internal static class AgentPrimaryClickInvoker
{
    internal static void Invoke(Control target)
    {
        switch (target)
        {
            case CheckBox check:
                check.IsChecked = !(check.IsChecked ?? false);
                break;
            case ToggleButton toggle:
                toggle.IsChecked = !(toggle.IsChecked ?? false);
                break;
            case Button button:
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                break;
            case MenuItem menu:
                menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                break;
            default:
                target.Focus();
                break;
        }
    }
}