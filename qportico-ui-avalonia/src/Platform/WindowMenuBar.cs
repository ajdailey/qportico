using Avalonia.Controls;
using QPortico.App.Command;
using QPortico.App.I18n;

namespace QPortico.Ui.Platform;

/// <summary>Windows and Linux: a menu bar at the top of the window.</summary>
internal sealed class WindowMenuBar : MenuBar
{
    private readonly Dictionary<CommandId, MenuItem> _items = [];

    /// <inheritdoc/>
    internal override void Attach(Window window, Decorator host, Action<CommandId> choose)
    {
        var menu = new Menu();
        foreach (var group in MenuTable.Menus(applicationMenu: false))
        {
            menu.Items.Add(Build(group, choose));
        }
        host.Child = menu;
    }

    /// <inheritdoc/>
    internal override void SetMark(CommandId command, bool marked) =>
        _items[command].IsChecked = marked;

    /// <summary>Returns the item of a command.</summary>
    /// <param name="command">The command.</param>
    internal MenuItem Item(CommandId command) => _items[command];

    private Control Build(MenuEntry entry, Action<CommandId> choose)
    {
        switch (entry)
        {
            case MenuGroup group:
                var parent = new MenuItem { Header = Messages.Get(group.Text) };
                foreach (var child in group.Entries)
                {
                    parent.Items.Add(Build(child, choose));
                }
                return parent;
            case MenuCommand command:
                var item = new MenuItem
                {
                    Header = Messages.Get(command.Text),
                    ToggleType = command.Mark switch
                    {
                        MenuMark.Check => MenuItemToggleType.CheckBox,
                        MenuMark.Radio => MenuItemToggleType.Radio,
                        _ => MenuItemToggleType.None,
                    },
                };
                item.Click += (_, _) => choose(command.Command);
                _items.Add(command.Command, item);
                return item;
            default:
                return new Separator();
        }
    }
}
