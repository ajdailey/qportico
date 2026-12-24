using QPortico.App.Command;

namespace QPortico.App.Tests.Command;

public sealed class MenuTableTests
{
    [Fact]
    public void The_window_menu_bar_holds_every_command_once() =>
        Assert.Equal(
            Enum.GetValues<CommandId>().Order(),
            Commands(MenuTable.Menus(applicationMenu: false)).Order()
        );

    [Fact]
    public void An_application_menu_takes_About_and_Exit_and_leaves_no_gap()
    {
        var menus = MenuTable.Menus(applicationMenu: true);

        Assert.Equal(
            Enum.GetValues<CommandId>().Except([CommandId.About, CommandId.Exit]).Order(),
            Commands(menus).Order()
        );
        Assert.All(menus, menu => Assert.IsNotType<MenuSeparator>(menu.Entries[^1]));
    }

    private static IEnumerable<CommandId> Commands(IEnumerable<MenuEntry> entries) =>
        entries.SelectMany(entry =>
            entry switch
            {
                MenuCommand command => [command.Command],
                MenuGroup group => Commands(group.Entries),
                _ => [],
            }
        );
}
