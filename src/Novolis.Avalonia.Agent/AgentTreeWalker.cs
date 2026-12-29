using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Novolis.Avalonia.Agent.Protocol;
using Novolis.Avalonia.Agent.Protocol.Dto;

namespace Novolis.Avalonia.Agent;

internal static class AgentTreeWalker
{
    public static UiTreeNodeDto[] Collect(Window window, bool interactiveOnly)
    {
        var nodes = new List<UiTreeNodeDto>();
        var seen = new HashSet<Control>();
        foreach (var root in Roots(window))
            Walk(window, root, root == window ? "Window" : $"Dialog/{root.Title}", interactiveOnly, nodes, seen);
        return nodes.ToArray();
    }

    public static Control? FindById(Window window, string id)
    {
        Control? found = null;
        var seen = new HashSet<Control>();
        foreach (var root in Roots(window))
        {
            WalkFind(window, root, root == window ? "Window" : $"Dialog/{root.Title}", id, ref found, seen);
            if (found is not null)
                return found;
        }

        return found;
    }

    static IEnumerable<Window> Roots(Window window)
    {
        yield return window;
        foreach (var owned in window.OwnedWindows)
        {
            yield return owned;
            foreach (var nested in owned.OwnedWindows)
                yield return nested;
        }
    }

    public static Control? HitTest(Window window, double x, double y)
    {
        Control? best = null;
        var bestArea = double.MaxValue;
        foreach (var control in window.GetVisualDescendants().OfType<Control>())
        {
            if (!control.IsVisible || !control.IsHitTestVisible || AgentProperties.GetIgnore(control))
                continue;
            if (!AncestorsVisible(control))
                continue;
            var bounds = GetWindowBounds(window, control);
            if (x < bounds.X || y < bounds.Y || x > bounds.X + bounds.Width || y > bounds.Y + bounds.Height)
                continue;
            var area = bounds.Width * bounds.Height;
            if (area < bestArea && area > 0)
            {
                bestArea = area;
                best = control;
            }
        }

        return best;
    }

    /// <summary>Human-readable text for agents (includes list/combo item summaries).</summary>
    public static string? DescribeText(Control control)
    {
        var baseText = GetText(control);
        if (control is ListBox or ComboBox or TabControl)
        {
            var summary = SummarizeItems(control);
            if (summary is null)
                return baseText;
            return string.IsNullOrWhiteSpace(baseText) ? summary : $"{baseText} · {summary}";
        }

        return baseText;
    }

    private static string? SummarizeItems(Control control)
    {
        try
        {
            return control switch
            {
                ListBox list => FormatItems("list", list.ItemCount, list.SelectedIndex, i => AgentInput.ItemTextAt(list, i)),
                ComboBox combo => FormatItems("combo", combo.ItemCount, combo.SelectedIndex, i => AgentInput.ItemTextAt(combo, i)),
                TabControl tabs => FormatItems("tabs", tabs.ItemCount, tabs.SelectedIndex, i => AgentInput.TabHeaderAt(tabs, i)),
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    private static string FormatItems(string kind, int count, int selected, Func<int, string?> textAt)
    {
        if (count <= 0)
            return $"{kind}:0";

        var take = Math.Min(count, 12);
        var parts = new List<string>(take);
        for (var i = 0; i < take; i++)
        {
            var t = textAt(i) ?? "";
            if (t.Length > 80)
                t = t[..77] + "...";
            var mark = i == selected ? "*" : "";
            parts.Add($"[{i}{mark}]{t}");
        }

        var more = count > take ? $"; +{count - take} more" : "";
        return $"{kind}:{count} {string.Join(" | ", parts)}{more}";
    }

    private static void Walk(
        Window window,
        Control control,
        string path,
        bool interactiveOnly,
        List<UiTreeNodeDto> nodes,
        HashSet<Control> seen)
    {
        if (!seen.Add(control) || AgentProperties.GetIgnore(control))
            return;

        var include = !interactiveOnly || IsInteractive(control) || AgentProperties.GetId(control) is not null;
        if (include)
        {
            var bounds = GetWindowBounds(window, control);
            var id = ResolveId(control, path);
            var role = AgentProperties.GetRole(control) ?? AgentProperties.InferRole(control);
            var focused = TopLevel.GetTopLevel(control)?.FocusManager?.GetFocusedElement() == control;
            nodes.Add(new UiTreeNodeDto(
                id,
                role,
                control.GetType().Name,
                bounds,
                control.IsEnabled,
                control.IsVisible,
                focused,
                DescribeText(control),
                path));

            // Emit compact list-item rows under agent-tagged lists so agents can read options without Select.
            if (AgentProperties.GetId(control) is not null)
                AgentListItemNodesAppender.Append(window, control, id, path, nodes);
        }

        foreach (var (child, childPath) in Children(control, path))
            Walk(window, child, childPath, interactiveOnly, nodes, seen);
    }

    private static void WalkFind(
        Window window,
        Control control,
        string path,
        string id,
        ref Control? found,
        HashSet<Control> seen)
    {
        if (found is not null || !seen.Add(control) || AgentProperties.GetIgnore(control))
            return;

        if (string.Equals(ResolveId(control, path), id, StringComparison.Ordinal))
        {
            found = control;
            return;
        }

        foreach (var (child, childPath) in Children(control, path))
        {
            WalkFind(window, child, childPath, id, ref found, seen);
            if (found is not null)
                return;
        }
    }

    static IEnumerable<(Control Child, string Path)> Children(Control control, string path)
    {
        var siblingCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var child in control.GetVisualChildren().OfType<Control>())
        {
            var typeName = child.GetType().Name;
            siblingCounts.TryGetValue(typeName, out var index);
            siblingCounts[typeName] = index + 1;
            yield return (child, $"{path}/{typeName}[{index}]");
        }

        if (control is not MenuItem menu)
            yield break;

        var itemIndex = 0;
        foreach (var item in menu.Items.OfType<Control>())
        {
            yield return (item, $"{path}/Items[{itemIndex}]");
            itemIndex++;
        }
    }

    private static bool IsInteractive(Control control) =>
        control is Button or TextBox or ListBox or CheckBox or ToggleButton or MenuBase or MenuItem or ComboBox
            or TabControl or Slider or NumericUpDown or TabItem;

    private static string ResolveId(Control control, string path)
    {
        var attached = AgentProperties.GetId(control);
        if (!string.IsNullOrWhiteSpace(attached))
            return attached!;

        var automation = AutomationProperties.GetName(control);
        if (!string.IsNullOrWhiteSpace(automation))
            return automation!;

        if (!string.IsNullOrWhiteSpace(control.Name))
            return control.Name!;

        return path;
    }

    private static bool AncestorsVisible(Control control)
    {
        for (var current = control.Parent as Control; current is not null; current = current.Parent as Control)
        {
            if (!current.IsVisible)
                return false;
        }

        return true;
    }

    internal static UiBoundsDto GetWindowBounds(Window window, Control control)
    {
        var host = TopLevel.GetTopLevel(control) as Visual ?? window;
        var topLeft = control.TranslatePoint(new Point(0, 0), host) ?? new Point(0, 0);
        return new UiBoundsDto(topLeft.X, topLeft.Y, control.Bounds.Width, control.Bounds.Height);
    }

    private static string? GetText(Control control) => control switch
    {
        TextBox tb => tb.Text,
        TextBlock block => block.Text,
        ContentControl { Content: string s } => s,
        ContentControl { Content: TextBlock tb } => tb.Text,
        ContentControl cc => cc.Content?.ToString(),
        _ => null
    };
}
