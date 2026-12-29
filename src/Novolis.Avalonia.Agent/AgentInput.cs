using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Novolis.Avalonia.Agent.Protocol.Dto;

namespace Novolis.Avalonia.Agent;

internal static class AgentInput
{
    public static UiClickResponseDto Click(Window window, UiClickRequestDto request)
    {
        var (error, resolved) = AgentClickTargetResolver.Resolve(window, request);
        if (error is not null)
            return error;
        var target = resolved!.Value.Target;
        var clickedId = resolved.Value.ClickedId;

        if (!target.IsEnabled)
            return new UiClickResponseDto(request.RequestId, false, "Control is disabled.", clickedId);

        var button = NormalizeButton(request.Button);
        var clickCount = request.ClickCount <= 0 ? 1 : request.ClickCount;

        if (request.X is double x && request.Y is double y && button == "left")
        {
            target.Focus();
            AgentPointerClick.Click(window, target, x, y, clickCount);
            return new UiClickResponseDto(request.RequestId, true, null, clickedId);
        }

        if (string.IsNullOrWhiteSpace(request.ControlId) == false
            && button == "left"
            && target is not Button
            && target is not CheckBox
            && target is not ToggleButton
            && target is not MenuItem)
        {
            var bounds = AgentTreeWalker.GetWindowBounds(window, target);
            target.Focus();
            AgentPointerClick.Click(
                window,
                target,
                bounds.X + bounds.Width * 0.5,
                bounds.Y + bounds.Height * 0.5,
                clickCount);
            return new UiClickResponseDto(request.RequestId, true, null, clickedId);
        }

        if (button == "right")
        {
            target.Focus();
            target.RaiseEvent(new ContextRequestedEventArgs());
            return new UiClickResponseDto(request.RequestId, true, null, clickedId);
        }

        if (button == "middle")
        {
            target.Focus();
            return new UiClickResponseDto(request.RequestId, true, null, clickedId);
        }

        for (var i = 0; i < clickCount; i++)
            AgentPrimaryClickInvoker.Invoke(target);

        return new UiClickResponseDto(request.RequestId, true, null, clickedId);
    }

    public static UiFocusResponseDto Focus(Window window, UiFocusRequestDto request)
    {
        if (string.IsNullOrWhiteSpace(request.ControlId))
            return new UiFocusResponseDto(request.RequestId, false, "ControlId is required.", null);

        var target = AgentTreeWalker.FindById(window, request.ControlId);
        if (target is null)
            return new UiFocusResponseDto(request.RequestId, false, $"Control not found: {request.ControlId}", null);

        if (!target.IsEnabled)
            return new UiFocusResponseDto(request.RequestId, false, "Control is disabled.", request.ControlId);

        var focused = target.Focus();
        return focused
            ? new UiFocusResponseDto(request.RequestId, true, null, request.ControlId)
            : new UiFocusResponseDto(request.RequestId, false, "Focus() returned false.", request.ControlId);
    }

    public static UiScrollResponseDto Scroll(Window window, UiScrollRequestDto request)
    {
        Control? target;
        if (!string.IsNullOrWhiteSpace(request.ControlId))
            target = AgentTreeWalker.FindById(window, request.ControlId);
        else
            target = window;

        return AgentScrollHandler.Execute(window, request, target);
    }

    public static UiSelectResponseDto Select(Window window, UiSelectRequestDto request)
    {
        if (string.IsNullOrWhiteSpace(request.ControlId))
            return new UiSelectResponseDto(request.RequestId, false, "ControlId is required.");

        var target = AgentTreeWalker.FindById(window, request.ControlId);
        if (target is null)
            return new UiSelectResponseDto(request.RequestId, false, $"Control not found: {request.ControlId}");

        if (!target.IsEnabled)
            return new UiSelectResponseDto(request.RequestId, false, "Control is disabled.");

        if (request.Index is null && string.IsNullOrWhiteSpace(request.ItemText))
            return new UiSelectResponseDto(request.RequestId, false, "Provide Index or ItemText.");

        return target switch
        {
            ListBox list => SelectSelectingItemsControl(list, request),
            ComboBox combo => SelectSelectingItemsControl(combo, request),
            TabControl tabs => SelectTabControl(tabs, request),
            _ => new UiSelectResponseDto(
                request.RequestId, false,
                $"Select not supported on {target.GetType().Name} (need ListBox, ComboBox, or TabControl).")
        };
    }

    public static UiTypeResponseDto Type(Window window, UiTypeRequestDto request)
    {
        Control? target = null;
        if (!string.IsNullOrWhiteSpace(request.ControlId))
        {
            target = AgentTreeWalker.FindById(window, request.ControlId);
            if (target is null)
                return new UiTypeResponseDto(request.RequestId, false, $"Control not found: {request.ControlId}");
        }
        else
        {
            target = TopLevel.GetTopLevel(window)?.FocusManager?.GetFocusedElement() as Control;
        }

        if (target is null)
            return new UiTypeResponseDto(request.RequestId, false, "No focus target.");

        target.Focus();

        var textError = AgentTypeHandler.ApplyText(target, request);
        if (textError is not null)
            return textError;

        var keyError = AgentTypeHandler.RaiseKeys(target, request);
        if (keyError is not null)
            return keyError;

        return new UiTypeResponseDto(request.RequestId, true, null);
    }

    private static string NormalizeButton(string? button)
    {
        if (string.IsNullOrWhiteSpace(button))
            return "left";
        return button.Trim().ToLowerInvariant() switch
        {
            "right" or "context" or "secondary" => "right",
            "middle" or "center" or "wheel" => "middle",
            _ => "left",
        };
    }

    private static UiSelectResponseDto SelectSelectingItemsControl(
        SelectingItemsControl control,
        UiSelectRequestDto request)
    {
        var count = control.ItemCount;
        if (count <= 0)
            return new UiSelectResponseDto(request.RequestId, false, "Control has no items.");

        var index = ResolveIndex(control, count, request.Index, request.ItemText);
        if (index is null)
            return new UiSelectResponseDto(request.RequestId, false, "Item not found.");

        control.SelectedIndex = index.Value;
        var text = ItemTextAt(control, index.Value);
        return new UiSelectResponseDto(request.RequestId, true, null, index.Value, text);
    }

    private static UiSelectResponseDto SelectTabControl(TabControl tabs, UiSelectRequestDto request)
    {
        var count = tabs.ItemCount;
        if (count <= 0)
            return new UiSelectResponseDto(request.RequestId, false, "TabControl has no tabs.");

        var index = ResolveIndex(tabs, count, request.Index, request.ItemText, tabHeader: true);
        if (index is null)
            return new UiSelectResponseDto(request.RequestId, false, "Tab not found.");

        tabs.SelectedIndex = index.Value;
        var text = TabHeaderAt(tabs, index.Value);
        return new UiSelectResponseDto(request.RequestId, true, null, index.Value, text);
    }

    private static int? ResolveIndex(
        ItemsControl control,
        int count,
        int? index,
        string? itemText,
        bool tabHeader = false)
    {
        if (index is int i)
        {
            if (i < 0 || i >= count)
                return null;
            return i;
        }

        if (string.IsNullOrWhiteSpace(itemText))
            return null;

        for (var n = 0; n < count; n++)
        {
            var text = tabHeader && control is TabControl tabs
                ? TabHeaderAt(tabs, n)
                : ItemTextAt(control, n);
            if (text is not null
                && text.Contains(itemText, StringComparison.OrdinalIgnoreCase))
            {
                return n;
            }
        }

        return null;
    }

    internal static string? ItemTextAt(ItemsControl control, int index) =>
        FormatItemText(control.Items[index]);

    internal static string? TabHeaderAt(TabControl tabs, int index) =>
        FormatTabHeader(tabs.Items[index]);

    /// <summary>Pure item→label mapping (unit-testable without Avalonia UI thread).</summary>
    internal static string? FormatItemText(object? item) =>
        item switch
        {
            null => null,
            string s => s,
            HeaderedContentControl { Header: string h } => h,
            HeaderedContentControl hc => hc.Header?.ToString(),
            _ => item.ToString()
        };

    /// <summary>Pure tab item→header mapping (unit-testable without Avalonia UI thread).</summary>
    internal static string? FormatTabHeader(object? item) =>
        item switch
        {
            TabItem { Header: string h } => h,
            TabItem ti => ti.Header?.ToString(),
            string s => s,
            _ => item?.ToString()
        };

}
