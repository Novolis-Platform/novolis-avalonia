using Avalonia.Controls;
using Novolis.Avalonia.Agent.Protocol.Dto;

namespace Novolis.Avalonia.Agent;

internal static class AgentClickTargetResolver
{
    internal readonly record struct ResolvedClick(Control Target, string ClickedId);

    internal static (UiClickResponseDto? Error, ResolvedClick? Ok) Resolve(Window window, UiClickRequestDto request)
    {
        if (!string.IsNullOrWhiteSpace(request.ControlId))
        {
            var target = AgentTreeWalker.FindById(window, request.ControlId);
            if (target is null)
                return (new UiClickResponseDto(request.RequestId, false, $"Control not found: {request.ControlId}", null), null);
            return (null, new ResolvedClick(target, request.ControlId));
        }

        if (request.X is double x && request.Y is double y)
        {
            var target = AgentTreeWalker.HitTest(window, x, y);
            if (target is null)
                return (new UiClickResponseDto(request.RequestId, false, $"No control at ({x}, {y}).", null), null);
            var clickedId = AgentProperties.GetId(target) ?? target.Name ?? target.GetType().Name;
            return (null, new ResolvedClick(target, clickedId));
        }

        return (new UiClickResponseDto(request.RequestId, false, "Provide ControlId or X/Y.", null), null);
    }
}