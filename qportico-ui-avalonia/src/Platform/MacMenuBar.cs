using Avalonia;
using Avalonia.Controls;
using QPortico.App.Command;
using QPortico.App.I18n;

namespace QPortico.Ui.Platform;

/// <summary>
/// macOS: the system menu bar. About is in the application menu, where Avalonia adds Services, Hide
/// and Quit.
/// </summary>
internal sealed class MacMenuBar : MenuBar
{
    private readonly Dictionary<CommandId, NativeMenuItem> _items = [];

    /// <inheritdoc/>
    internal override void Attach(Window window, Decorator host, Action<CommandId> choose)
    {
        var bar = new NativeMenu();
        foreach (var group in MenuTable.Menus(applicationMenu: true))
        {
            bar.Items.Add(Build(group, choose));
        }
        NativeMenu.SetMenu(window, bar);
        var application = new NativeMenu();
        application.Items.Add(Build(new MenuCommand(CommandId.About, UiText.CommandAbout), choose));
        NativeMenu.SetMenu(Application.Current!, application);
    }

    /// <inheritdoc/>
    internal override void SetMark(CommandId command, bool marked) =>
        _items[command].IsChecked = marked;

    /// <summary>macOS has no access keys, so their <c>_</c> goes.</summary>
    private static string Label(UiText text) =>
        Messages.Get(text).Replace("_", "", StringComparison.Ordinal);

    private NativeMenuItemBase Build(MenuEntry entry, Action<CommandId> choose)
    {
        switch (entry)
        {
            case MenuGroup group:
                var menu = new NativeMenu();
                foreach (var child in group.Entries)
                {
                    menu.Items.Add(Build(child, choose));
                }
                return new NativeMenuItem(Label(group.Text)) { Menu = menu };
            case MenuCommand command:
                var item = new NativeMenuItem(Label(command.Text))
                {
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
                return new NativeMenuItemSeparator();
        }
    }
}
