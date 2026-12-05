using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Novolis.Avalonia.Agent.Protocol.Dto;

namespace Novolis.Avalonia.Agent;

internal static class AgentGlPngCapture
{
    internal static bool TryCapture(Visual root, int? maxWidth, long requestId, out UiScreenshotResponseDto response)
    {
        response = default!;
        foreach (var visual in root.GetSelfAndVisualDescendants())
        {
            if (visual is not Control control)
                continue;
            if (!TryReadFramePng(control, out var png))
                continue;

            var (w, h) = ScaledBounds(control, maxWidth);
            response = new UiScreenshotResponseDto(requestId, true, null, png, w, h);
            return true;
        }

        return false;
    }

    static bool TryReadFramePng(Control control, out byte[]? png)
    {
        png = null;
        var method = control.GetType().GetMethod("TryGetLastFramePng", BindingFlags.Instance | BindingFlags.Public);
        if (method is null || method.ReturnType != typeof(byte[]))
            return false;
        png = method.Invoke(control, null) as byte[];
        return png is { Length: > 0 };
    }

    static (int W, int H) ScaledBounds(Control control, int? maxWidth)
    {
        var w = Math.Max(1, (int)Math.Ceiling(control.Bounds.Width));
        var h = Math.Max(1, (int)Math.Ceiling(control.Bounds.Height));
        if (maxWidth is > 0 && w > maxWidth.Value)
        {
            var scale = maxWidth.Value / (double)w;
            w = maxWidth.Value;
            h = Math.Max(1, (int)Math.Round(h * scale));
        }

        return (w, h);
    }
}