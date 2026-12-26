using Avalonia.Controls;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Session;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadViewportMenu
{
    public static ContextMenu Build(CadDocumentSession session, CadSessionService? service, Guid? hitId)
    {
        if (hitId is { } id)
            session.SetSelection(id, additive: session.SelectedIds.Contains(id));

        var menu = new ContextMenu();
        menu.Items.Add(Item("Isolate", () => service?.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.IsolateSubgraph,
            Mode = "local",
        })));
        menu.Items.Add(Item("Isolate space", () => service?.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.IsolateSpace,
            Mode = "local",
        })));
        menu.Items.Add(Item("Frame", () => service?.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.FrameSelection,
        })));
        var hidden = hitId is { } hid
                     && session.Document.Entities.FirstOrDefault(entity => entity.Id == hid) is { Visible: false };
        menu.Items.Add(Item(hidden ? "Show" : "Hide", () => service?.Execute(new CadCommandDto
        {
            ActionId = hidden ? CadSessionActionIds.Show : CadSessionActionIds.Hide,
        })));
        menu.Items.Add(Item("Delete", () => service?.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.DeleteSelection,
        })));
        return menu;
    }

    public static void Open(Control host, ContextMenu menu)
    {
        menu.Open(host);
    }

    private static MenuItem Item(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }
}
