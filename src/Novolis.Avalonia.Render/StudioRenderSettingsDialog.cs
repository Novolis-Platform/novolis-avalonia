using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Novolis.Avalonia.Agent;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;

namespace Novolis.Avalonia.Render;

/// <summary>Modal Cinema 4D-style render settings editor.</summary>
public static class StudioRenderSettingsDialog
{
    public static async Task<bool> ShowAsync(Window owner, StudioRenderSettings settings, string settingsPath, StudioRenderIds ids, IReadOnlyList<string>? cameras = null)
    {
        var accepted = false;
        var form = new StudioRenderSettingsForm(settings, ids, cameras);
        var dialog = new Window
        {
            Title = "Render settings",
            Width = 440,
            Height = 760,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Profile.BackgroundBrush,
        };
        AgentProperties.SetId(dialog, ids.Settings);
        var ok = new Button { Content = "OK", Padding = new Thickness(12, 4) };
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(12, 4) };
        AgentProperties.SetId(ok, ids.SettingsOk);
        AgentProperties.SetId(cancel, ids.SettingsCancel);
        ok.Click += (_, _) =>
        {
            form.WriteTo(settings);
            settings.Save(settingsPath);
            accepted = true;
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { ok, cancel },
        };
        var layout = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        layout.Children.Add(buttons);
        layout.Children.Add(new ScrollViewer { Content = form });
        dialog.Content = layout;
        await dialog.ShowDialog(owner);
        return accepted;
    }
}
