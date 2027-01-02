namespace QPortico.App.Command;

/// <summary>What the user can choose in the main window.</summary>
public enum CommandId
{
    /// <summary>Asks for a host and opens a session.</summary>
    Connect,

    /// <summary>Shows the saved hosts, ready for a search.</summary>
    OpenSavedHost,

    /// <summary>Saves the host of the session in the list.</summary>
    SaveHost,

    /// <summary>Connects the ended session again.</summary>
    ConnectAgain,

    /// <summary>Closes the session's tab.</summary>
    CloseTab,

    /// <summary>Opens the dialog with the preferences.</summary>
    Preferences,

    /// <summary>Ends the program.</summary>
    Exit,

    /// <summary>Copies the selected text.</summary>
    Copy,

    /// <summary>Pastes the clipboard's text.</summary>
    Paste,

    /// <summary>Selects the scrollback and the screen.</summary>
    SelectAll,

    /// <summary>Copies a picture that shows in the terminal.</summary>
    CopyPicture,

    /// <summary>Saves a picture that shows in the terminal as a file.</summary>
    SavePicture,

    /// <summary>Ends what a program turned on in the terminal and did not turn off.</summary>
    ResetTerminal,

    /// <summary>Shows or hides the panel with the hosts.</summary>
    HostsPanel,

    /// <summary>Follows the system's light or dark mode.</summary>
    ThemeSystem,

    /// <summary>Uses the light theme.</summary>
    ThemeLight,

    /// <summary>Uses the dark theme.</summary>
    ThemeDark,

    /// <summary>Colors the terminal by the light or dark mode.</summary>
    ColorsFollowTheme,

    /// <summary>Colors the terminal with this scheme.</summary>
    ColorsLight,

    /// <summary>Colors the terminal with this scheme.</summary>
    ColorsDark,

    /// <summary>Colors the terminal with this scheme.</summary>
    ColorsSandstone,

    /// <summary>Colors the terminal with this scheme.</summary>
    ColorsNightwater,

    /// <summary>Colors the terminal with this scheme.</summary>
    ColorsGardenLight,

    /// <summary>Colors the terminal with this scheme.</summary>
    ColorsGardenDark,

    /// <summary>Colors the terminal with this scheme.</summary>
    ColorsLegalPad,

    /// <summary>Colors the terminal with this scheme.</summary>
    ColorsPaper,

    /// <summary>Colors the terminal with this scheme.</summary>
    ColorsMidnight,

    /// <summary>Colors the terminal with this scheme.</summary>
    ColorsPhosphor,

    /// <summary>Colors the terminal with this scheme.</summary>
    ColorsGraphite,

    /// <summary>Enlarges the terminal's text.</summary>
    ZoomIn,

    /// <summary>Shrinks the terminal's text.</summary>
    ZoomOut,

    /// <summary>Returns the terminal's text to its default size.</summary>
    ZoomReset,

    /// <summary>Moves the focus into a question that came while the session runs.</summary>
    GoToQuestion,

    /// <summary>Hides the message below the terminal.</summary>
    DismissMessage,

    /// <summary>Shows or hides the text the host sent before the login.</summary>
    HostBanner,

    /// <summary>Shows the pictures that programs send, or not.</summary>
    Pictures,

    /// <summary>Makes the left Option key work as Alt in terminals. Only macOS has it.</summary>
    LeftOptionAsAlt,

    /// <summary>Shows the next tab.</summary>
    NextTab,

    /// <summary>Shows the previous tab.</summary>
    PreviousTab,

    /// <summary>Shows the command-line options.</summary>
    CommandLineOptions,

    /// <summary>Shows the recent log lines.</summary>
    ShowLog,

    /// <summary>Starts or stops the debug log file.</summary>
    DebugLogFile,

    /// <summary>Opens the log folder in the file manager.</summary>
    OpenLogFolder,

    /// <summary>Opens the settings folder in the file manager.</summary>
    OpenSettingsFolder,

    /// <summary>Copies the program's details and opens the issue page.</summary>
    ReportIssue,

    /// <summary>Opens the page of the latest release.</summary>
    CheckForUpdates,

    /// <summary>Shows the About dialog.</summary>
    About,
}
