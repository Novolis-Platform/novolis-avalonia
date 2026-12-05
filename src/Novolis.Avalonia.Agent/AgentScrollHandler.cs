using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Novolis.Avalonia.Agent.Protocol.Dto;

namespace Novolis.Avalonia.Agent;

internal static class AgentScrollHandler
{
    internal static UiScrollResponseDto Execute(Window window, UiScrollRequestDto request, Control? target)
    {
        if (target is null)
            return new UiScrollResponseDto(request.RequestId, false, $"Control not found: {request.ControlId}", null, null);

        if (request.BringIntoView)
        {
            target.BringIntoView();
            var viewer = FindScrollViewer(target);
            return new UiScrollResponseDto(
                request.RequestId, true, null,
                viewer?.Offset.X, viewer?.Offset.Y);
        }

        var scrollViewer = FindScrollViewer(target);
        if (scrollViewer is null)
            return new UiScrollResponseDto(request.RequestId, false, "No ScrollViewer found for target.", null, null);

        if (!TryScrollDelta(request, scrollViewer, out var afterOffset))
            return new UiScrollResponseDto(request.RequestId, false, "Provide DeltaX/DeltaY or BringIntoView.", null, null);
        return new UiScrollResponseDto(
            request.RequestId, true, null,
            afterOffset.X, afterOffset.Y);
    }

    static bool TryScrollDelta(UiScrollRequestDto request, ScrollViewer scrollViewer, out Vector afterOffset)
    {
        var dx = request.DeltaX ?? 0;
        var dy = request.DeltaY ?? 0;
        if (dx == 0 && dy == 0)
        {
            afterOffset = default;
            return false;
        }

        afterOffset = new Vector(scrollViewer.Offset.X + dx, scrollViewer.Offset.Y + dy);
        scrollViewer.Offset = afterOffset;
        return true;
    }

    static ScrollViewer? FindScrollViewer(Control control) =>
        control as ScrollViewer ?? control.FindAncestorOfType<ScrollViewer>();
}