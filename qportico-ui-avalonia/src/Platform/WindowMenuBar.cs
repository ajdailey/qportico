using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using QPortico.App.Command;
using QPortico.App.I18n;

namespace QPortico.Ui.Platform;

/// <summary>Windows and Linux: a menu bar at the top of the window.</summary>
internal sealed class WindowMenuBar : MenuBar
{
    private readonly Dictionary<CommandId, CommandMenuItem> _items = [];
    private readonly Menu _menu = new();
    private Window? _window;

    /// <inheritdoc/>
    internal override event Action? Opened;

    /// <inheritdoc/>
    internal override event Action? Closed;

    /// <inheritdoc/>
    internal override void Attach(
        Window window,
        Decorator host,
        Keymap keymap,
        Action<CommandId> choose
    )
    {
        _window = window;
        foreach (var group in MenuTable.Menus(applicationMenu: false))
        {
            _menu.Items.Add(Build(group, keymap, choose));
        }
        _menu.Opened += (_, _) => Opened?.Invoke();
        _menu.Closed += (_, _) => Closed?.Invoke();
        host.Child = _menu;
    }

    /// <inheritdoc/>
    internal override void SetMark(CommandId command, bool marked)
    {
        // The menu has no command for the Option key.
        if (_items.TryGetValue(command, out var item))
        {
            item.IsChecked = marked;
        }
    }

    /// <inheritdoc/>
    internal override void SetEnabled(CommandId command, bool enabled) =>
        _items[command].IsEnabled = enabled;

    /// <inheritdoc/>
    internal override bool IsEnabled(CommandId command) => _items[command].IsEnabled;

    /// <inheritdoc/>
    internal override void Open()
    {
        _window!.SetValue(AccessText.ShowAccessKeyProperty, true);
        _menu.Open();
        ((MenuItem)_menu.Items[0]!).Focus(NavigationMethod.Directional);
    }

    /// <summary>Returns the item of a command.</summary>
    /// <param name="command">The command.</param>
    internal CommandMenuItem Item(CommandId command) => _items[command];

    private Control Build(MenuEntry entry, Keymap keymap, Action<CommandId> choose)
    {
        switch (entry)
        {
            case MenuGroup group:
                var parent = new MenuItem { Header = Messages.Get(group.Text) };
                foreach (var child in group.Entries)
                {
                    parent.Items.Add(Build(child, keymap, choose));
                }
                return parent;
            case MenuCommand command:
                var item = new CommandMenuItem(command, keymap, choose);
                _items.Add(command.Command, item);
                return item;
            default:
                return new Separator();
        }
    }
}
