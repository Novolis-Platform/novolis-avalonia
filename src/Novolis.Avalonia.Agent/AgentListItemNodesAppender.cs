using Avalonia.Controls;
using Novolis.Avalonia.Agent.Protocol;
using Novolis.Avalonia.Agent.Protocol.Dto;

namespace Novolis.Avalonia.Agent;

internal static class AgentListItemNodesAppender
{
    internal static void Append(
        Window window,
        Control control,
        string parentId,
        string path,
        List<UiTreeNodeDto> nodes)
    {
        try
        {
            switch (control)
            {
                case ListBox list:
                    AppendList(window, list, parentId, path, nodes);
                    break;
                case ComboBox combo:
                    AppendCombo(window, combo, parentId, path, nodes);
                    break;
                case TabControl tabs:
                    AppendTabs(window, tabs, parentId, path, nodes);
                    break;
            }
        }
        catch
        {
            // ignore item enumeration faults
        }
    }

    static void AppendList(Window window, ListBox list, string parentId, string path, List<UiTreeNodeDto> nodes)
    {
        for (var i = 0; i < list.ItemCount && i < 64; i++)
            nodes.Add(ItemNode(window, list, parentId, path, i, "ListItem", AgentInput.ItemTextAt(list, i) ?? "", list.SelectedIndex == i));
    }

    static void AppendCombo(Window window, ComboBox combo, string parentId, string path, List<UiTreeNodeDto> nodes)
    {
        for (var i = 0; i < combo.ItemCount && i < 64; i++)
            nodes.Add(ItemNode(window, combo, parentId, path, i, "ComboItem", AgentInput.ItemTextAt(combo, i) ?? "", combo.SelectedIndex == i));
    }

    static void AppendTabs(Window window, TabControl tabs, string parentId, string path, List<UiTreeNodeDto> nodes)
    {
        for (var i = 0; i < tabs.ItemCount && i < 32; i++)
        {
            nodes.Add(new UiTreeNodeDto(
                $"{parentId}[{i}]",
                "tab",
                "TabItem",
                AgentTreeWalker.GetWindowBounds(window, tabs),
                tabs.IsEnabled,
                tabs.IsVisible,
                tabs.SelectedIndex == i,
                AgentInput.TabHeaderAt(tabs, i) ?? "",
                $"{path}/Tab[{i}]"));
        }
    }

    static UiTreeNodeDto ItemNode(
        Window window,
        ItemsControl control,
        string parentId,
        string path,
        int index,
        string typeName,
        string text,
        bool selected) =>
        new(
            $"{parentId}[{index}]",
            Novolis.Avalonia.Agent.Protocol.AgentRoleNames.ListItem,
            typeName,
            AgentTreeWalker.GetWindowBounds(window, control),
            control.IsEnabled,
            control.IsVisible,
            selected,
            text,
            $"{path}/Item[{index}]");
}