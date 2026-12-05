using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Novolis.Avalonia.Agent.Protocol.Dto;

namespace Novolis.Avalonia.Agent;

internal static class AgentTypeHandler
{
    internal static UiTypeResponseDto? ApplyText(Control target, UiTypeRequestDto request)
    {
        if (request.Text is null)
            return null;

        if (target is TextBox textBox)
        {
            textBox.Text = request.Clear
                ? request.Text
                : (textBox.Text ?? string.Empty) + request.Text;
            return null;
        }

        if (target is TextBlock)
            return new UiTypeResponseDto(request.RequestId, false, "Cannot type into TextBlock.");

        if (target is ContentControl { Content: string } contentControl)
            contentControl.Content = request.Text;

        return null;
    }

    internal static UiTypeResponseDto? RaiseKeys(Control target, UiTypeRequestDto request)
    {
        if (request.Keys is not { Length: > 0 })
            return null;

        foreach (var keyName in request.Keys)
        {
            if (!AgentKeyParse.TryParse(keyName, out var key))
                return new UiTypeResponseDto(request.RequestId, false, $"Unknown key: {keyName}");

            target.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = key
            });
            target.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyUpEvent,
                Key = key
            });
        }

        return null;
    }
}