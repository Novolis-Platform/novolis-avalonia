using Avalonia.Controls;
using Avalonia.Input;
using Novolis.Avalonia.Agent.Protocol.Dto;

namespace Novolis.Avalonia.Agent;

internal static class AgentTypeHandler
{
    internal static UiTypeResponseDto? ApplyText(Control target, UiTypeRequestDto request)
    {
        if (request.Text is null)
            return null;

        return target switch
        {
            TextBox textBox => ApplyTextBox(textBox, request),
            NumericUpDown numeric => ApplyNumeric(numeric, request),
            TextBlock => new UiTypeResponseDto(request.RequestId, false, "Cannot type into TextBlock."),
            ContentControl { Content: string } contentControl => ApplyContentString(contentControl, request),
            _ => null
        };
    }

    static UiTypeResponseDto? ApplyTextBox(TextBox textBox, UiTypeRequestDto request)
    {
        textBox.Text = request.Clear
            ? request.Text
            : (textBox.Text ?? string.Empty) + request.Text;
        return null;
    }

    static UiTypeResponseDto? ApplyContentString(ContentControl contentControl, UiTypeRequestDto request)
    {
        contentControl.Content = request.Text;
        return null;
    }

    static UiTypeResponseDto? ApplyNumeric(NumericUpDown numeric, UiTypeRequestDto request)
    {
        var text = request.Clear
            ? request.Text
            : (numeric.Text ?? string.Empty) + request.Text;
        if (!decimal.TryParse(text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var value)
            && !decimal.TryParse(text, out value))
        {
            return new UiTypeResponseDto(request.RequestId, false, "Numeric value required.");
        }

        numeric.Value = value;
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