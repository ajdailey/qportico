using QPortico.App.I18n;
using QPortico.App.Theme;

namespace QPortico.App.Command;

/// <summary>The main window's menus, in one place for every platform.</summary>
public static class MenuTable
{
    private static readonly IReadOnlyList<MenuGroup> _menus =
    [
        new(
            UiText.MenuFile,
            [
                new MenuCommand(CommandId.Connect, UiText.CommandConnect),
                new MenuCommand(CommandId.OpenSavedHost, UiText.CommandOpenSavedHost),
                new MenuCommand(CommandId.SaveHost, UiText.CommandSaveHost),
                new MenuCommand(CommandId.ConnectAgain, UiText.CommandConnectAgain),
                new MenuSeparator(),
                new MenuCommand(CommandId.CloseTab, UiText.CommandCloseTab),
                new MenuSeparator(),
                new MenuCommand(CommandId.Preferences, UiText.CommandPreferences),
                new MenuSeparator(),
                new MenuCommand(CommandId.Exit, UiText.CommandExit),
            ]
        ),
        new(
            UiText.MenuEdit,
            [
                new MenuCommand(CommandId.Copy, UiText.CommandCopy),
                new MenuCommand(CommandId.Paste, UiText.CommandPaste),
                new MenuCommand(CommandId.SelectAll, UiText.CommandSelectAll),
                new MenuSeparator(),
                new MenuCommand(CommandId.CopyPicture, UiText.CommandCopyPicture),
                new MenuCommand(CommandId.SavePicture, UiText.CommandSavePicture),
                new MenuSeparator(),
                new MenuCommand(CommandId.ResetTerminal, UiText.CommandResetTerminal),
            ]
        ),
        new(
            UiText.MenuView,
            [
                new MenuCommand(CommandId.HostsPanel, UiText.CommandHostsPanel, MenuMark.Check),
                new MenuSeparator(),
                new MenuGroup(
                    UiText.MenuTheme,
                    [
                        new MenuCommand(
                            CommandId.ThemeSystem,
                            UiText.CommandThemeSystem,
                            MenuMark.Radio
                        ),
                        new MenuCommand(
                            CommandId.ThemeLight,
                            UiText.CommandThemeLight,
                            MenuMark.Radio
                        ),
                        new MenuCommand(
                            CommandId.ThemeDark,
                            UiText.CommandThemeDark,
                            MenuMark.Radio
                        ),
                    ]
                ),
                new MenuGroup(
                    UiText.MenuViewColors,
                    [
                        new MenuCommand(
                            CommandId.ColorsFollowTheme,
                            UiText.ColorsFollowTheme,
                            MenuMark.Radio
                        ),
                        .. ColorSchemes.All.Select(scheme => new MenuCommand(
                            scheme.Command,
                            scheme.Name,
                            MenuMark.Radio
                        )),
                    ]
                ),
                new MenuSeparator(),
                new MenuCommand(CommandId.ZoomIn, UiText.CommandZoomIn),
                new MenuCommand(CommandId.ZoomOut, UiText.CommandZoomOut),
                new MenuCommand(CommandId.ZoomReset, UiText.CommandZoomReset),
                new MenuSeparator(),
                new MenuCommand(CommandId.Pictures, UiText.CommandPictures, MenuMark.Check),
                new MenuCommand(
                    CommandId.LeftOptionAsAlt,
                    UiText.CommandLeftOptionAsAlt,
                    MenuMark.Check
                ),
                new MenuCommand(CommandId.HostBanner, UiText.CommandHostBanner, MenuMark.Check),
                new MenuCommand(CommandId.GoToQuestion, UiText.CommandGoToQuestion),
                new MenuCommand(CommandId.DismissMessage, UiText.CommandDismissMessage),
            ]
        ),
        new(
            UiText.MenuWindow,
            [
                new MenuCommand(CommandId.NextTab, UiText.CommandNextTab),
                new MenuCommand(CommandId.PreviousTab, UiText.CommandPreviousTab),
            ]
        ),
        new(
            UiText.MenuHelp,
            [
                new MenuCommand(CommandId.CommandLineOptions, UiText.CommandCommandLineOptions),
                new MenuSeparator(),
                new MenuCommand(CommandId.ShowLog, UiText.CommandShowLog),
                new MenuCommand(CommandId.DebugLogFile, UiText.CommandDebugLogFile, MenuMark.Check),
                new MenuCommand(CommandId.OpenLogFolder, UiText.CommandOpenLogFolder),
                new MenuCommand(CommandId.OpenSettingsFolder, UiText.CommandOpenSettingsFolder),
                new MenuSeparator(),
                new MenuCommand(CommandId.ReportIssue, UiText.CommandReportIssue),
                new MenuCommand(CommandId.CheckForUpdates, UiText.CommandCheckForUpdates),
                new MenuSeparator(),
                new MenuCommand(CommandId.About, UiText.CommandAbout),
            ]
        ),
    ];

    /// <summary>The context menu of a terminal: the Edit menu.</summary>
    public static IReadOnlyList<MenuEntry> TerminalMenu { get; } =
        _menus.Single(menu => menu.Text == UiText.MenuEdit).Entries;

    /// <summary>Returns the menus of the menu bar.</summary>
    /// <param name="applicationMenu">
    /// True on macOS, whose application menu holds About, Preferences and Exit; the menu bar leaves them out, and a menu
    /// left empty with them. Elsewhere it leaves out the command for the Option key.
    /// </param>
    public static IReadOnlyList<MenuGroup> Menus(bool applicationMenu) =>
        [
            .. _menus
                .Select(menu =>
                    applicationMenu
                        ? Without(menu, CommandId.About, CommandId.Preferences, CommandId.Exit)
                        : Without(menu, CommandId.LeftOptionAsAlt)
                )
                .Where(menu => menu.Entries.Count > 0),
        ];

    private static MenuGroup Without(MenuGroup menu, params CommandId[] commands)
    {
        var entries = menu
            .Entries.Where(entry =>
                entry is not MenuCommand command || !commands.Contains(command.Command)
            )
            .ToList();
        while (entries.Count > 0 && entries[^1] is MenuSeparator)
        {
            entries.RemoveAt(entries.Count - 1);
        }
        return menu with { Entries = entries };
    }
}
