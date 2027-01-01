using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using QPortico.App.Command;
using QPortico.App.I18n;

namespace QPortico.Ui.Platform;

/// <summary>
/// macOS: the system menu bar. About and Preferences are in the application menu, <see cref="MacApplicationMenu"/>.
/// </summary>
internal sealed class MacMenuBar : MenuBar
{
    private readonly Dictionary<CommandId, NativeMenuItem> _items = [];

    /// <summary>
    /// Never raised, as no end would follow. A command for pictures means the one that shows when it is chosen.
    /// </summary>
    internal override event Action? Opened
    {
        add { }
        remove { }
    }

    /// <summary>Never raised: the system's menus leave the focus where it is.</summary>
    internal override event Action? Closed
    {
        add { }
        remove { }
    }

    /// <inheritdoc/>
    internal override void Attach(
        Window window,
        Decorator host,
        Keymap keymap,
        Action<CommandId> choose
    )
    {
        var bar = new NativeMenu();
        foreach (var group in MenuTable.Menus(applicationMenu: true))
        {
            var item = (NativeMenuItem)Build(group, keymap, choose);
            bar.Items.Add(item);
            if (group.Text == UiText.MenuWindow)
            {
                MacWindowMenu.Complete(item.Menu!, window);
            }
        }
        NativeMenu.SetMenu(window, bar);
        MacApplicationMenu.SetAbout(
            Application.Current!,
            Build(new MenuCommand(CommandId.About, UiText.CommandAbout), keymap, choose),
            new NativeMenuItemSeparator(),
            Build(new MenuCommand(CommandId.Preferences, UiText.CommandPreferences), keymap, choose)
        );
    }

    /// <inheritdoc/>
    internal override void SetMark(CommandId command, bool marked) =>
        _items[command].IsChecked = marked;

    /// <inheritdoc/>
    internal override void SetEnabled(CommandId command, bool enabled) =>
        _items[command].IsEnabled = enabled;

    /// <inheritdoc/>
    internal override bool IsEnabled(CommandId command) =>
        !_items.TryGetValue(command, out var item) || item.IsEnabled;

    /// <inheritdoc/>
    internal override void Open() { }

    /// <summary>
    /// Returns the item's shortcut. The view gets a key before the menu does, so the shortcut runs
    /// the command once, from the window.
    /// </summary>
    internal static KeyGesture? Gesture(KeyStroke? stroke)
    {
        if (stroke is not { } keys)
        {
            return null;
        }
        var key = keys.Key switch
        {
            StrokeKey.Comma => Key.OemComma,
            StrokeKey.Equal or StrokeKey.Plus => Key.OemPlus,
            StrokeKey.Minus => Key.OemMinus,
            StrokeKey.Zero => Key.D0,
            StrokeKey.KeypadPlus => Key.Add,
            StrokeKey.KeypadMinus => Key.Subtract,
            _ => Enum.Parse<Key>(keys.Key.ToString()),
        };
        return new KeyGesture(
            key,
            KeyModifiers.Meta | (keys.Shift ? KeyModifiers.Shift : KeyModifiers.None)
        );
    }

    /// <summary>macOS has no access keys, so their <c>_</c> goes.</summary>
    private static string Label(UiText text) => Mnemonics.Plain(Messages.Get(text));

    private NativeMenuItemBase Build(MenuEntry entry, Keymap keymap, Action<CommandId> choose)
    {
        switch (entry)
        {
            case MenuGroup group:
                var menu = new NativeMenu();
                foreach (var child in group.Entries)
                {
                    menu.Items.Add(Build(child, keymap, choose));
                }
                return new NativeMenuItem(Label(group.Text)) { Menu = menu };
            case MenuCommand command:
                return Build(command, keymap, choose);
            default:
                return new NativeMenuItemSeparator();
        }
    }

    private NativeMenuItem Build(MenuCommand command, Keymap keymap, Action<CommandId> choose)
    {
        var item = new NativeMenuItem(Label(command.Text))
        {
            Gesture = Gesture(keymap.Accelerator(command.Command)),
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
    }
}
