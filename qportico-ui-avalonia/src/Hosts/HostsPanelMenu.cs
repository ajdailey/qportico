using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using QPortico.App.View;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Hosts;

/// <summary>The menus of the panel with the hosts.</summary>
/// <param name="panel">The panel.</param>
/// <param name="choose">Called with the key of the row, and what the user chose in its menu.</param>
internal sealed class HostsPanelMenu(HostsPanel panel, Action<string?, HostAction, string?> choose)
{
    private bool _isOfRow;

    /// <summary>The menu that opened last.</summary>
    internal ContextMenu? Last { get; private set; }

    /// <summary>
    /// Closes the menu of a row. Call it before the rows are replaced: the toolkit otherwise closes the menu while it
    /// takes the rows out, and the focus that then goes back to the list lays it out in the middle of that.
    /// </summary>
    internal void CloseOfRow()
    {
        if (_isOfRow)
        {
            Last?.Close();
        }
    }

    /// <summary>Opens the menu of a row, or that of the add button for no key.</summary>
    internal void Open(string? key, Control target, bool atPointer)
    {
        var entries = panel.Menu(key);
        if (entries.Count == 0)
        {
            return;
        }
        var menu = new ContextMenu
        {
            Placement = atPointer ? PlacementMode.Pointer : PlacementMode.BottomEdgeAlignedLeft,
        };
        var goesToSession = false;
        HostMenuItems.Fill(menu.Items, entries, entry =>
        {
            goesToSession = entry.Action is HostAction.Connect or HostAction.GoToSession;
            choose(key, entry.Action, entry.GroupId);
        });
        // Windows has Shift+F10 in the toolkit too, which closes an open menu when that key goes up.
        menu.Opened += (_, _) =>
            (menu.Parent as Popup)?.AddHandler(
                InputElement.KeyUpEvent,
                (_, e) => e.Handled |= e.Key == Key.F10,
                RoutingStrategies.Tunnel
            );
        menu.Closed += (_, _) =>
        {
            // Only now: until the menu has closed, the focus goes back to the row.
            if (goesToSession && TopLevel.GetTopLevel(panel) is Window { OwnedWindows.Count: 0 })
            {
                panel.Leave();
            }
            else if (panel.IsVisible && (panel.IsKeyboardFocusWithin || target is ListBoxItem))
            {
                panel.FocusAgain();
            }
        };
        Last = menu;
        _isOfRow = target is ListBoxItem;
        if (!atPointer)
        {
            // Its repeats would choose an item.
            HeldKey.Spend();
        }
        menu.Open(target);
    }
}
