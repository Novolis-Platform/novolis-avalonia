using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Novolis.Avalonia.Ship.Design;

internal static class ShipDesignChromeExportButton
{
    internal static Button Build(ShipDesignChromeShellCallbacks callbacks)
    {
        var exportScene = new Button { Content = "Export scene", Padding = new Thickness(10, 4) };
        var sink = new ShipDesignChromeExportClickSink(callbacks, exportScene);
        exportScene.Click += sink.OnClick;
        return exportScene;
    }

    private sealed class ShipDesignChromeExportClickSink
    {
        private readonly ShipDesignChromeShellCallbacks _callbacks;

        internal ShipDesignChromeExportClickSink(ShipDesignChromeShellCallbacks callbacks, Button _)
        {
            _callbacks = callbacks;
        }

        internal void OnClick(object? sender, RoutedEventArgs e) =>
            _callbacks.OnExportScene();
    }
}