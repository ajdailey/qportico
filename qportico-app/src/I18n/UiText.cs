namespace QPortico.App.I18n;

/// <summary>Every text a user sees; each constant names an entry in <c>Messages.resx</c>.</summary>
public enum UiText
{
    /// <summary>The File menu.</summary>
    MenuFile,

    /// <summary>The Help menu.</summary>
    MenuHelp,

    /// <summary>The About dialog's title.</summary>
    AboutTitle,

    /// <summary>What the program is, in one line.</summary>
    AboutSummary,

    /// <summary>The license line.</summary>
    AboutLicense,

    /// <summary>The button that closes a dialog.</summary>
    ButtonClose,

    /// <summary>The main window before a session is open.</summary>
    MainEmpty,

    /// <summary>The <c>--help</c> text.</summary>
    CliUsage,

    /// <summary>An unknown option; 0 is the option.</summary>
    CliUnknownOption,

    /// <summary>An option without its value; 0 is the option.</summary>
    CliMissingValue,

    /// <summary>An argument that is not an option; 0 is the argument.</summary>
    CliUnexpectedArgument,

    /// <summary>The View menu.</summary>
    MenuView,

    /// <summary>View, Theme.</summary>
    MenuTheme,

    /// <summary>Ends the program.</summary>
    CommandExit,

    /// <summary>Follow the system's mode.</summary>
    CommandThemeSystem,

    /// <summary>Light mode.</summary>
    CommandThemeLight,

    /// <summary>Dark mode.</summary>
    CommandThemeDark,

    /// <summary>Shows the command-line options.</summary>
    CommandCommandLineOptions,

    /// <summary>Shows the recent log lines.</summary>
    CommandShowLog,

    /// <summary>Switches the debug log file.</summary>
    CommandDebugLogFile,

    /// <summary>Opens the log folder.</summary>
    CommandOpenLogFolder,

    /// <summary>Opens the settings folder.</summary>
    CommandOpenSettingsFolder,

    /// <summary>Opens the issue page.</summary>
    CommandReportIssue,

    /// <summary>Opens the latest release's page.</summary>
    CommandCheckForUpdates,

    /// <summary>Shows the About dialog.</summary>
    CommandAbout,

    /// <summary>Ends the program, in the application menu of macOS.</summary>
    MacQuit,

    /// <summary>The copyright line.</summary>
    AboutCopyright,

    /// <summary>The name and version; 0 is the version.</summary>
    DetailsVersion,

    /// <summary>The runtime; 0 is its name and version.</summary>
    DetailsRuntime,

    /// <summary>The operating system; 0 describes it.</summary>
    DetailsSystem,

    /// <summary>The UI toolkit; 0 is its name and version.</summary>
    DetailsToolkit,

    /// <summary>The settings folder; 0 is the folder, 1 why it was chosen.</summary>
    DetailsSettings,

    /// <summary>The folder came from the command line.</summary>
    SettingsRequested,

    /// <summary>The folder is the program's own.</summary>
    SettingsPortable,

    /// <summary>The folder is the user's own.</summary>
    SettingsUser,

    /// <summary>The license window's title.</summary>
    LicensesTitle,

    /// <summary>The command-line options window's title.</summary>
    CommandLineTitle,

    /// <summary>The log window's title.</summary>
    ShowLogTitle,

    /// <summary>The log window without a line.</summary>
    ShowLogEmpty,

    /// <summary>The status bar's link to new warnings.</summary>
    StatusWarnings,

    /// <summary>Explains the link.</summary>
    StatusWarningsTip,

    /// <summary>Accepts a dialog.</summary>
    ButtonOk,

    /// <summary>Copies a window's text.</summary>
    ButtonCopy,

    /// <summary>Copies the About details.</summary>
    ButtonCopyDetails,

    /// <summary>Shows the license notices.</summary>
    ButtonLicenses,

    /// <summary>The debug log started; 0 is the file.</summary>
    NoticeLogFileOn,

    /// <summary>The debug log stopped.</summary>
    NoticeLogFileOff,

    /// <summary>The debug log could not start.</summary>
    NoticeLogFileFailed,

    /// <summary>A folder could not be created; 0 is the folder.</summary>
    NoticeFolderFailed,

    /// <summary>No application took a folder or page; 0 names it.</summary>
    NoticeNotOpened,

    /// <summary>The details are on the clipboard.</summary>
    NoticeIssueDetails,

    /// <summary>The settings file could not be written.</summary>
    NoticeNotSaved,

    /// <summary>The settings file is of a later version.</summary>
    NoticeNewerSettings,

    /// <summary>The clipboard did not take a text.</summary>
    NoticeNotCopied,

    /// <summary>A log level that is not known; 0 is the value.</summary>
    CliBadLevel,

    /// <summary>The Edit menu.</summary>
    MenuEdit,

    /// <summary>The Window menu.</summary>
    MenuWindow,

    /// <summary>View, View Colors: the terminal's color scheme.</summary>
    MenuViewColors,

    /// <summary>Asks for a host and opens a session.</summary>
    CommandConnect,

    /// <summary>Shows the saved hosts, ready for a search.</summary>
    CommandOpenSavedHost,

    /// <summary>Saves the host of the session in the list.</summary>
    CommandSaveHost,

    /// <summary>Connects an ended session again.</summary>
    CommandConnectAgain,

    /// <summary>Closes the session's tab.</summary>
    CommandCloseTab,

    /// <summary>Copies the selected text.</summary>
    CommandCopy,

    /// <summary>Pastes the clipboard's text.</summary>
    CommandPaste,

    /// <summary>Selects the scrollback and the screen.</summary>
    CommandSelectAll,

    /// <summary>Shows or hides the panel with the hosts.</summary>
    CommandHostsPanel,

    /// <summary>Copies a picture that shows in the terminal.</summary>
    CommandCopyPicture,

    /// <summary>Saves a picture that shows in the terminal.</summary>
    CommandSavePicture,

    /// <summary>Ends what a program turned on in the terminal and did not turn off.</summary>
    CommandResetTerminal,

    /// <summary>The title of the dialog that asks for the file of a picture.</summary>
    SavePictureTitle,

    /// <summary>The kind of file in that dialog.</summary>
    PictureFileType,

    /// <summary>The name that dialog suggests; 0 is the date and time.</summary>
    PictureFileName,

    /// <summary>A copy of a picture takes a while.</summary>
    PictureCopying,

    /// <summary>A picture takes a while to save.</summary>
    PictureSaving,

    /// <summary>A picture was saved; 0 is the file.</summary>
    NoticePictureSaved,

    /// <summary>Saving a picture was canceled.</summary>
    NoticePictureNotSaved,

    /// <summary>Copying a picture was canceled.</summary>
    NoticePictureNotCopied,

    /// <summary>One picture is copied or saved at a time.</summary>
    NoticePictureBusy,

    /// <summary>No room for the file of a picture.</summary>
    NoticePictureDriveFull,

    /// <summary>The system refused the file of a picture.</summary>
    NoticePictureNotAllowed,

    /// <summary>The folder for a picture went away.</summary>
    NoticePictureNoFolder,

    /// <summary>A picture was not saved for another reason.</summary>
    NoticePictureFailed,

    /// <summary>Larger terminal text.</summary>
    CommandZoomIn,

    /// <summary>Smaller terminal text.</summary>
    CommandZoomOut,

    /// <summary>The default size of the terminal text.</summary>
    CommandZoomReset,

    /// <summary>Moves the focus into a question that came while the session runs.</summary>
    CommandGoToQuestion,

    /// <summary>Hides the message below the terminal.</summary>
    CommandDismissMessage,

    /// <summary>Shows or hides the text the host sent before the login.</summary>
    CommandHostBanner,

    /// <summary>Shows the pictures that programs send, or not.</summary>
    CommandPictures,

    /// <summary>Makes the left Option key work as Alt in terminals, on macOS.</summary>
    CommandLeftOptionAsAlt,

    /// <summary>Shows the next tab.</summary>
    CommandNextTab,

    /// <summary>Shows the previous tab.</summary>
    CommandPreviousTab,

    /// <summary>The scheme of the light or dark mode.</summary>
    ColorsFollowTheme,

    /// <summary>The Light scheme.</summary>
    ColorsLight,

    /// <summary>The Dark scheme.</summary>
    ColorsDark,

    /// <summary>The Sandstone scheme.</summary>
    ColorsSandstone,

    /// <summary>The Nightwater scheme.</summary>
    ColorsNightwater,

    /// <summary>The Garden Light scheme.</summary>
    ColorsGardenLight,

    /// <summary>The Garden Dark scheme.</summary>
    ColorsGardenDark,

    /// <summary>The Legal Pad scheme.</summary>
    ColorsLegalPad,

    /// <summary>The Paper scheme.</summary>
    ColorsPaper,

    /// <summary>The Midnight scheme.</summary>
    ColorsMidnight,

    /// <summary>The Phosphor scheme.</summary>
    ColorsPhosphor,

    /// <summary>The Graphite scheme.</summary>
    ColorsGraphite,

    /// <summary>A destination that is not one; 0 is the argument.</summary>
    CliBadDestination,

    /// <summary>The window's title; 0 is the tab's title.</summary>
    WindowTitle,

    /// <summary>Leaves a dialog without a change.</summary>
    ButtonCancel,

    /// <summary>Connects.</summary>
    ButtonConnect,

    /// <summary>Trusts the host's key for one connection.</summary>
    ButtonConnectOnce,

    /// <summary>Connects an ended session again.</summary>
    ButtonConnectAgain,

    /// <summary>Closes the session's tab.</summary>
    ButtonCloseTab,

    /// <summary>Closes the window and its sessions.</summary>
    ButtonCloseWindow,

    /// <summary>Hides a message.</summary>
    ButtonDismiss,

    /// <summary>Lets the host ask about the agent again.</summary>
    ButtonAllowQuestions,

    /// <summary>Ends what hides the output.</summary>
    ButtonShowOutput,

    /// <summary>Sends the answers.</summary>
    ButtonLogIn,

    /// <summary>Pastes the text shown.</summary>
    ButtonPaste,

    /// <summary>Goes on without the key.</summary>
    ButtonSkipKey,

    /// <summary>Trusts the host's key and remembers it.</summary>
    ButtonTrust,

    /// <summary>The Connect dialog's title.</summary>
    ConnectTitle,

    /// <summary>The label of the host field.</summary>
    ConnectHost,

    /// <summary>The label of the user field.</summary>
    ConnectUser,

    /// <summary>The label of the port field.</summary>
    ConnectPort,

    /// <summary>What an empty user or port means.</summary>
    ConnectHint,

    /// <summary>The host field is not a host.</summary>
    ConnectBadHost,

    /// <summary>The user field is not a user name.</summary>
    ConnectBadUser,

    /// <summary>A check box of the Connect dialog.</summary>
    ConnectSave,

    /// <summary>The host field has the name of a saved host, and the user wants to save it.</summary>
    ConnectIsSaved,

    /// <summary>The port field is not a port.</summary>
    ConnectBadPort,

    /// <summary>The title of the question before the window closes.</summary>
    CloseWindowTitle,

    /// <summary>Asks before the window closes; 0 is the number of open sessions.</summary>
    CloseWindowText,

    /// <summary>An attempt runs; 0 is the destination.</summary>
    SessionConnecting,

    /// <summary>The program at the far end has ended.</summary>
    SessionEnded,

    /// <summary>The program ended with a status; 0 is the status.</summary>
    SessionEndedStatus,

    /// <summary>A signal ended the program; 0 is its name.</summary>
    SessionEndedSignal,

    /// <summary>The connection was lost.</summary>
    SessionLost,

    /// <summary>The connection to a jump host was lost; 0 is that host, 1 the destination.</summary>
    SessionJumpHostLost,

    /// <summary>The user canceled the attempt.</summary>
    SessionCanceled,

    /// <summary>The terminal failed.</summary>
    SessionBroken,

    /// <summary>A key exchange without post-quantum protection; 0 is its name.</summary>
    SessionClassical,

    /// <summary>The connection uses the weak algorithms 0.</summary>
    SessionWeak,

    /// <summary>Both: 0 is the key exchange, 1 the weak algorithms.</summary>
    SessionClassicalWeak,

    /// <summary>In a list of weak algorithms: the host's RSA key has only 0 bits.</summary>
    WeakHostKeySize,

    /// <summary>Other accounts can read private keys; 0 is the files, one a line.</summary>
    SessionReadableKeyFile,

    /// <summary>A trusted host key could not be remembered; 0 is the known-hosts file.</summary>
    SessionHostNotRemembered,

    /// <summary>The same without a known-hosts file.</summary>
    SessionHostNotRememberedNoFile,

    /// <summary>A certificate vouched for a changed key; 0 is the authority's key type, 1 its fingerprint.</summary>
    SessionHostKeyReplaced,

    /// <summary>The same for a jump host, which is 2.</summary>
    SessionJumpKeyReplaced,

    /// <summary>Jump host 0 agreed only to the classical key exchange 1.</summary>
    SessionJumpClassical,

    /// <summary>The connection to jump host 0 uses the weak algorithms 1.</summary>
    SessionJumpWeak,

    /// <summary>Both: 0 is the jump host, 1 the key exchange, 2 the weak algorithms.</summary>
    SessionJumpClassicalWeak,

    /// <summary>A line that revokes a key has no effect; 0 is its number, 1 the file.</summary>
    SessionRevocationIgnored,

    /// <summary>A line with an unknown marker has no effect; 0 is its number, 1 the file.</summary>
    SessionMarkerIgnored,

    /// <summary>A picture has been arriving for a while.</summary>
    SessionPictureArriving,

    /// <summary>No questions about the agent for a while; 0 is the length in minutes.</summary>
    SessionAgentPaused,

    /// <summary>A control string that does not end hides the output.</summary>
    SessionOutputHidden,

    /// <summary>The tunnels of the SSH configuration that are open; 0 is the list.</summary>
    SessionTunnels,

    /// <summary>Those that listen for other computers; 0 is the list.</summary>
    SessionTunnelsForOthers,

    /// <summary>Those that did not open; 0 is the list.</summary>
    SessionTunnelsFailed,

    /// <summary>A tunnel from here; 0 is where it listens, 1 where it leads.</summary>
    TunnelLocal,

    /// <summary>A tunnel from the host; 0 is where it listens, 1 where it leads.</summary>
    TunnelRemote,

    /// <summary>A SOCKS proxy; 0 is where it listens.</summary>
    TunnelDynamic,

    /// <summary>The end of a list; 0 is the number left out.</summary>
    ListMore,

    /// <summary>Lines of the SSH configuration without an effect; 0 is the list.</summary>
    SessionConfigNotes,

    /// <summary>A line of a file; 0 is the file, 1 the number.</summary>
    ConfigPlace,

    /// <summary>A keyword that is not supported; 0 is the place, 1 the keyword.</summary>
    ConfigNoteNotUsed,

    /// <summary>An unknown keyword; 0 is the place, 1 the keyword.</summary>
    ConfigNoteUnknown,

    /// <summary>A Match line with a command; 0 is the place.</summary>
    ConfigNoteCommand,

    /// <summary>A Match line with a version; 0 is the place.</summary>
    ConfigNoteVersion,

    /// <summary>A value that lacks something; 0 is the place, 1 the keyword.</summary>
    ConfigNoteUnusable,

    /// <summary>No attempt; 0 is the destination, 1 the place.</summary>
    ConfigDamaged,

    /// <summary>No attempt: a file cannot be read; 0 is the destination, 1 the place.</summary>
    ConfigUnreadable,

    /// <summary>No attempt: the file is someone else's; 0 is the destination, 1 the place.</summary>
    ConfigForeignOwner,

    /// <summary>No attempt: others may write the file; 0 is the destination, 1 the place.</summary>
    ConfigOtherWriters,

    /// <summary>No attempt: a bound is reached; 0 is the destination, 1 the place.</summary>
    ConfigTooMuch,

    /// <summary>No attempt: the file refuses; 0 is the destination, 1 the place, 2 its words.</summary>
    ConfigRefused,

    /// <summary>No attempt: the user chose so; 0 is the destination, 1 the lines without an effect.</summary>
    ConfigNotAllowed,

    /// <summary>No attempt: the entry of the saved host is damaged; 0 is the destination.</summary>
    HostEntryDamaged,

    /// <summary>No attempt: the group of the saved host is missing or damaged; 0 is the destination.</summary>
    HostGroupMissing,

    /// <summary>No attempt: a newer version made the saved host; 0 is the destination.</summary>
    HostKindUnknown,

    /// <summary>The saved host was changed while its session is open.</summary>
    SessionHostChanged,

    /// <summary>An entry of the menu of a host.</summary>
    HostMenuConnect,

    /// <summary>An entry of the menu of a host: shows the tab of its session.</summary>
    HostMenuGoToSession,

    /// <summary>An entry of the menu of a host or group.</summary>
    HostMenuEdit,

    /// <summary>An entry of the menu of a host.</summary>
    HostMenuDuplicate,

    /// <summary>An entry of the menu of a host.</summary>
    HostMenuFavorite,

    /// <summary>The submenu of a host with the groups.</summary>
    HostMenuMove,

    /// <summary>An entry of the menu of a host.</summary>
    HostMenuCopyAddress,

    /// <summary>An entry of the menu of a host or group.</summary>
    HostMenuDelete,

    /// <summary>An entry of the menu of a group, and the button of an empty list.</summary>
    HostMenuNewHost,

    /// <summary>An entry of the menu of a group and of the submenu with the groups.</summary>
    HostMenuNewGroup,

    /// <summary>An entry of the menu of a recent host.</summary>
    HostMenuSave,

    /// <summary>An entry of the menu of a host of the configuration file.</summary>
    HostMenuCopyToSaved,

    /// <summary>An entry of the menu of the recent hosts.</summary>
    HostMenuClearRecent,

    /// <summary>The group of the favorites.</summary>
    HostGroupFavorites,

    /// <summary>The hosts without a group.</summary>
    HostGroupNone,

    /// <summary>The group of the hosts of the user's SSH configuration file.</summary>
    HostGroupConfig,

    /// <summary>The group of the recent hosts.</summary>
    HostGroupRecent,

    /// <summary>Stands for the name of a damaged host or group.</summary>
    HostNoName,

    /// <summary>Stands below the name of a damaged host or group.</summary>
    HostIsDamaged,

    /// <summary>Stands below the name of a host of a kind this version does not know.</summary>
    HostNeedsNewer,

    /// <summary>The row in place of the hosts of the configuration file; 0 is the place.</summary>
    HostConfigUnusable,

    /// <summary>An open group for a screen reader; 0 is the name, 1 the number of hosts.</summary>
    HostSpokenOpen,

    /// <summary>A closed group for a screen reader; 0 is the name, 1 the number of hosts.</summary>
    HostSpokenClosed,

    /// <summary>Part of a host for a screen reader.</summary>
    HostSpokenSession,

    /// <summary>Part of a host for a screen reader; 0 is the number.</summary>
    HostSpokenSessions,

    /// <summary>Part of a host for a screen reader; 0 is the group.</summary>
    HostSpokenGroup,

    /// <summary>The hint and the name of the search field.</summary>
    HostsSearch,

    /// <summary>The name of the list for a screen reader.</summary>
    HostsList,

    /// <summary>The name of the button that adds a host or group.</summary>
    HostsAdd,

    /// <summary>The panel without a host.</summary>
    HostsEmpty,

    /// <summary>The panel when a search finds nothing.</summary>
    HostsNothingFound,

    /// <summary>The panel when the file is damaged; 0 is the file.</summary>
    HostsDamaged,

    /// <summary>The panel when a newer version wrote the file; 0 is the file.</summary>
    HostsNewer,

    /// <summary>A warning in the panel. {0}: the file.</summary>
    HostsOtherWriters,

    /// <summary>The same when the rights cannot be read. {0}: the file.</summary>
    HostsWritersUnknown,

    /// <summary>The same for a file that is safe again. {0}: the file.</summary>
    HostsWritersBefore,

    /// <summary>Hides these warnings.</summary>
    ButtonHostsChecked,

    /// <summary>The edge of the panel, for a screen reader.</summary>
    HostsWidth,

    /// <summary>How to use that edge.</summary>
    HostsWidthHelp,

    /// <summary>Reads the file of the hosts again.</summary>
    ButtonTryAgain,

    /// <summary>Gives the damaged file another name.</summary>
    ButtonStartNew,

    /// <summary>The title of the edit window for a new host.</summary>
    HostNewTitle,

    /// <summary>The title of the edit window; 0 is the name.</summary>
    HostEditTitle,

    /// <summary>The title of the edit window; 0 is the name.</summary>
    HostEditGroupTitle,

    /// <summary>The title of the edit window for a new group.</summary>
    HostNewGroupTitle,

    /// <summary>A field of the edit window.</summary>
    HostFieldName,

    /// <summary>A field of the edit window.</summary>
    HostFieldAddress,

    /// <summary>A field of the edit window.</summary>
    HostFieldGroup,

    /// <summary>A check box of the edit window.</summary>
    HostFieldFavorite,

    /// <summary>A field of the edit window.</summary>
    HostFieldUser,

    /// <summary>A field of the edit window.</summary>
    HostFieldPort,

    /// <summary>Saves what the window shows.</summary>
    ButtonSave,

    /// <summary>Shows below a field until its source is known.</summary>
    HostSourceReading,

    /// <summary>Below an empty field; 0 is a value and its source.</summary>
    HostSourceEmpty,

    /// <summary>Below a field with a value; 0 is the value it replaces and its source.</summary>
    HostSourceReplaces,

    /// <summary>Below an empty field of a group.</summary>
    HostSourceOfGroup,

    /// <summary>Below a field when the configuration file cannot be used; 0 is the place.</summary>
    HostSourceFailed,

    /// <summary>Below the address; 0 is the host that the configuration file has for it.</summary>
    HostSourceAddress,

    /// <summary>A value and its source; 0 is the value, 1 the group.</summary>
    HostFromGroup,

    /// <summary>A value and its source; 0 is the value, 1 the place.</summary>
    HostFromConfig,

    /// <summary>A value and its source; 0 is the value.</summary>
    HostFromDefault,

    /// <summary>The name is empty.</summary>
    HostNameBlank,

    /// <summary>The name is too long.</summary>
    HostNameTooLong,

    /// <summary>The name has invisible characters.</summary>
    HostNameHidden,

    /// <summary>Why a name is refused.</summary>
    HostNameLikeLogin,

    /// <summary>The name reads as an address with a user or port, or as an option.</summary>
    HostNameLikeAddress,

    /// <summary>Another host or group has the name.</summary>
    HostNameTaken,

    /// <summary>The address is no host.</summary>
    HostAddressBad,

    /// <summary>The user name cannot be used.</summary>
    HostUserBad,

    /// <summary>A user name with a colon is not saved.</summary>
    HostUserColon,

    /// <summary>The edit window of a damaged entry.</summary>
    HostFieldsDamaged,

    /// <summary>The name field is empty for this reason.</summary>
    HostNameRemoved,

    /// <summary>The group of the host is missing or damaged.</summary>
    HostGroupNeeded,

    /// <summary>The file could not be written.</summary>
    HostSaveFailed,

    /// <summary>The file is damaged or newer.</summary>
    HostSaveUnusable,

    /// <summary>The list is at its limit.</summary>
    HostSaveFull,

    /// <summary>The group was deleted meanwhile.</summary>
    HostSaveGroupGone,

    /// <summary>The host was changed meanwhile.</summary>
    HostSaveChanged,

    /// <summary>The title of a question.</summary>
    HostReplaceTitle,

    /// <summary>Another program changed the host or group while the edit window was open; 0 is its name.</summary>
    HostReplaceText,

    /// <summary>Accepts the question.</summary>
    ButtonReplace,

    /// <summary>The title of a question.</summary>
    HostDeleteTitle,

    /// <summary>Asks before a host is deleted; 0 is its name.</summary>
    HostDeleteText,

    /// <summary>Asks before a group is deleted; 0 is its name, 1 the number of its hosts.</summary>
    HostDeleteGroupText,

    /// <summary>Asks before a damaged group is deleted; 0 is its name, 1 the number of its hosts.</summary>
    HostDeleteDamagedGroupText,

    /// <summary>Accepts the question.</summary>
    ButtonDelete,

    /// <summary>The title of a question.</summary>
    HostStartNewTitle,

    /// <summary>Asks before the damaged file gets another name; 0 is the file.</summary>
    HostStartNewText,

    /// <summary>Accepts the question.</summary>
    ButtonStartNewNow,

    /// <summary>The recent hosts could not be changed.</summary>
    NoticeRecentNotSaved,

    /// <summary>No ProxyCommand: its line needs a shell; 0 is the destination, 1 the place.</summary>
    CommandNeedsShell,

    /// <summary>No ProxyCommand: its line has an open quotation mark or ends with a backslash; 0 is the destination, 1 the place.</summary>
    CommandUnfinished,

    /// <summary>No ProxyCommand: its line is damaged; 0 is the destination, 1 the place.</summary>
    CommandDamaged,

    /// <summary>No ProxyCommand: its line names no program; 0 is the destination, 1 the place.</summary>
    CommandNoProgram,

    /// <summary>No ProxyCommand: a value is not safe in its line; 0 is the destination, 1 the place.</summary>
    CommandUnsafeValue,

    /// <summary>No ProxyCommand: its line is too long; 0 is the destination, 1 the place.</summary>
    CommandTooLong,

    /// <summary>No ProxyCommand: there is no such program; 0 is the destination, 1 the place.</summary>
    CommandNotFound,

    /// <summary>No ProxyCommand: the program is a batch file; 0 is the destination, 1 the place.</summary>
    CommandBatchFile,

    /// <summary>The status bar for a post-quantum key exchange; 0 is its name.</summary>
    ProtectionHybrid,

    /// <summary>The status bar for a classical key exchange; 0 is its name.</summary>
    ProtectionClassical,

    /// <summary>
    /// The status bar with a host certificate; 0 is one of the texts above, 1 the authority's fingerprint, 2 the
    /// certificate's name in quotation marks.
    /// </summary>
    ProtectionCertificate,

    /// <summary>SshFailure.Unreachable; 0 is the destination.</summary>
    FailureUnreachable,

    /// <summary>SshFailure.ProxyUnreachable; 0 is the proxy.</summary>
    FailureProxyUnreachable,

    /// <summary>SshFailure.TimedOut before the proxy answered; 0 is the proxy, 1 the seconds.</summary>
    FailureProxyTimedOut,

    /// <summary>SshFailure.ProxyRefused; 0 is the proxy, 1 the destination, 2 a sentence about its answer.</summary>
    FailureProxyRefused,

    /// <summary>SshFailure.ProxyNotUnderstood; 0 is the proxy.</summary>
    FailureProxyNotUnderstood,

    /// <summary>SshFailure.ProxyCertificateRefused; 0 is the proxy. The reasons follow, one a line.</summary>
    FailureProxyCertificate,

    /// <summary>A reason of FailureProxyCertificate.</summary>
    ProxyCertificateAuthority,

    /// <summary>A reason of FailureProxyCertificate.</summary>
    ProxyCertificateName,

    /// <summary>A reason of FailureProxyCertificate.</summary>
    ProxyCertificateNoName,

    /// <summary>A reason of FailureProxyCertificate.</summary>
    ProxyCertificateTime,

    /// <summary>A reason of FailureProxyCertificate.</summary>
    ProxyCertificateOther,

    /// <summary>The same beside ProxyCertificateName, when the log says no more.</summary>
    ProxyCertificateMore,

    /// <summary>Beside the field, when an HTTPS proxy gets the password.</summary>
    AskProxyPasswordTlsHint,

    /// <summary>The same when it gets a digest.</summary>
    AskProxyPasswordTlsDigestHint,

    /// <summary>SshFailure.ProxyPasswordUnusable; 0 is the proxy, 1 the most bytes.</summary>
    FailureProxyPassword,

    /// <summary>SshFailure.ProxyNotProven; 0 is the proxy.</summary>
    FailureProxyNotProven,

    /// <summary>SshFailure.ProxyLoginRefused; 0 is the proxy.</summary>
    FailureProxyLoginRefused,

    /// <summary>The same without a user name; 0 is the proxy.</summary>
    FailureProxyNoUser,

    /// <summary>SshFailure.ProxyLoginUnsupported; 0 is the proxy, 1 the logins it offers.</summary>
    FailureProxyOtherLogins,

    /// <summary>The same when the proxy names none; 0 is the proxy.</summary>
    FailureProxyOtherLogin,

    /// <summary>Part of FailureProxyRefused.</summary>
    ProxyNoAnswer,

    /// <summary>Part of FailureProxyRefused; 0 is the code and text of the proxy.</summary>
    ProxyAnswer,

    /// <summary>Part of FailureProxyRefused.</summary>
    ProxyNotAllowed,

    /// <summary>Part of FailureProxyRefused.</summary>
    ProxyHostUnreachable,

    /// <summary>Part of FailureProxyRefused.</summary>
    ProxyHostRefused,

    /// <summary>Asks for the password on a proxy; 0 is the proxy.</summary>
    AskProxyPasswordTitle,

    /// <summary>0 is the proxy, 1 the user name on it.</summary>
    AskProxyPasswordText,

    /// <summary>Beside the field.</summary>
    AskProxyPasswordHint,

    /// <summary>Beside the field, when only a digest goes out in the clear.</summary>
    AskProxyPasswordDigestHint,

    /// <summary>Above the question, when the proxy wants the password itself after a digest.</summary>
    AskProxyPasswordNoDigest,

    /// <summary>The same for an HTTPS proxy, where nobody on the network can cause it.</summary>
    AskProxyPasswordTlsNoDigest,

    /// <summary>Above the question, when the proxy offers a digest that cannot be used.</summary>
    AskProxyPasswordBesideDigest,

    /// <summary>The same for an HTTPS proxy.</summary>
    AskProxyPasswordTlsBesideDigest,

    /// <summary>Above the question, when the proxy asks for a digest with another hash than at first.</summary>
    AskProxyPasswordOtherDigest,

    /// <summary>The same for an HTTPS proxy.</summary>
    AskProxyPasswordTlsOtherDigest,

    /// <summary>The label of the field.</summary>
    AskProxyPasswordField,

    /// <summary>The password was wrong.</summary>
    AskProxyPasswordAgain,

    /// <summary>SshFailure.TimedOut; 0 is the destination.</summary>
    FailureTimedOut,

    /// <summary>SshFailure.TimedOut with its limit; 0 is the destination, 1 the seconds.</summary>
    FailureTimedOutAfter,

    /// <summary>SshFailure.HostNotTrusted; 0 is the destination.</summary>
    FailureHostNotTrusted,

    /// <summary>SshFailure.HostKeyChanged; 0 is the host, 1 the key type, 2 the fingerprint.</summary>
    FailureHostKeyChanged,

    /// <summary>Follows the text above when a certificate authority is known for the host.</summary>
    FailureNotCertified,

    /// <summary>SshFailure.HostKeyRevoked; 0 is the host, 1 the key type, 2 the fingerprint.</summary>
    FailureHostKeyRevoked,

    /// <summary>The same for the certificate's authority; 0 is the host, 1 the key type, 2 the fingerprint.</summary>
    FailureAuthorityRevoked,

    /// <summary>SshFailure.KnownHostsUnreadable; 0 is the destination, 1 the file.</summary>
    FailureKnownHostsUnreadable,

    /// <summary>SshFailure.HostKeyUnknown; 0 is the host, 1 the key type, 2 the fingerprint.</summary>
    FailureHostKeyUnknown,

    /// <summary>SshFailure.RevokedKeysUnreadable; 0 is the destination, 1 the file.</summary>
    FailureRevokedKeysUnreadable,

    /// <summary>SshFailure.UnsupportedVersion; 0 is the destination, 1 the host's version.</summary>
    FailureUnsupportedVersion,

    /// <summary>SshFailure.NoCommonAlgorithm; 0 is the destination.</summary>
    FailureNoCommonAlgorithm,

    /// <summary>SshFailure.ProtectionTooWeak; 0 is the destination.</summary>
    FailureProtectionTooWeak,

    /// <summary>SshFailure.LoginRefused; 0 is the destination.</summary>
    FailureLoginRefused,

    /// <summary>Behind FailureLoginRefused, when Kerberos was left out because of the route.</summary>
    FailureKerberosSkipped,

    /// <summary>SshFailure.RequestRefused; 0 is the destination.</summary>
    FailureRequestRefused,

    /// <summary>SshFailure.RequestRefused at a jump host; 0 is that host, 1 the destination.</summary>
    FailureJumpRefused,

    /// <summary>SshFailure.JumpLoop; 0 is the destination, 1 the host that is on the route twice.</summary>
    FailureJumpLoop,

    /// <summary>SshFailure.JumpLoop for a route that is too long; 0 is the destination, 1 the most hosts.</summary>
    FailureJumpTooMany,

    /// <summary>SshFailure.ConnectionLost; 0 is the destination.</summary>
    FailureConnectionLost,

    /// <summary>Any other failure; 0 is the destination.</summary>
    FailureOther,

    /// <summary>The title of the question about a signature of the agent; 0 is the host that asks.</summary>
    AskAgentTitle,

    /// <summary>A login elsewhere; 0 is the host that asks, 1 the user there, 2 and 3 that host's key.</summary>
    AskAgentLoginText,

    /// <summary>A login for which only a program names the host; 0 is the host that asks, 1 the user there, 2 and 3 the key.</summary>
    AskAgentLoginClaimedText,

    /// <summary>A login that names no host; 0 is the host that asks, 1 the user there.</summary>
    AskAgentLoginAnywhereText,

    /// <summary>Signed data; 0 is the host that asks, 1 the kind of data.</summary>
    AskAgentDataText,

    /// <summary>The strong warning about data in no known form; 0 is the host that asks.</summary>
    AskAgentUnknownText,

    /// <summary>Stands for the host that asks when the agent was passed on; 0 is the connected host.</summary>
    AskAgentBehind,

    /// <summary>Names that host; 0 is the connected host, 1 and 2 the key of the other one.</summary>
    AskAgentBehindText,

    /// <summary>Above a numbered list of several such hosts; 0 is the connected host.</summary>
    AskAgentBehindSeveral,

    /// <summary>Stands first when the question before it ended without the user's answer.</summary>
    AskAgentNew,

    /// <summary>The certificate of the key that is to sign; 0 is its name, 1 its users.</summary>
    AskAgentCertificate,

    /// <summary>The same for one that names no user; 0 is its name.</summary>
    AskAgentCertificateNobody,

    /// <summary>Marks the key that is to sign.</summary>
    AskAgentKey,

    /// <summary>Says when to allow a signature of the agent; 0 is the shortcut into the question.</summary>
    AskAgentHint,

    /// <summary>The same when the agent was passed on; 1 is the connected host.</summary>
    AskAgentBehindHint,

    /// <summary>Allows one signature. Without an access key: the terminal has the keyboard.</summary>
    ButtonAllowOnce,

    /// <summary>Refuses a signature; no access key either.</summary>
    ButtonRefuse,

    /// <summary>The title of the question about an unknown host key.</summary>
    AskHostKeyTitle,

    /// <summary>Asks about an unknown host key; 0 is the host, 1 the key type.</summary>
    AskHostKeyText,

    /// <summary>
    /// The same when an authority for every host is known and did not vouch; 0 is the host, 1 the key type.
    /// </summary>
    AskHostKeyAuthorityText,

    /// <summary>How to answer.</summary>
    AskHostKeyHint,

    /// <summary>A key is kept under another name; 0 is that name.</summary>
    HostKeyAlias,

    /// <summary>The title of the warning about a key where another one was expected.</summary>
    AskOtherKeyTitle,

    /// <summary>Warns about a host known by keys of other types; 0 is the host.</summary>
    AskOtherKeyText,

    /// <summary>The keys to compare; 0 is the one shown, 1 the known ones.</summary>
    AskOtherKeyQuote,

    /// <summary>Says that the host shows no certificate; 0 is the host.</summary>
    AskNoCertificateText,

    /// <summary>Says that the authority is not a known one; 0 is the host.</summary>
    AskCertificateAuthorityText,

    /// <summary>Says that the certificate is for other names; 0 is the host.</summary>
    AskCertificateNameText,

    /// <summary>Says that the certificate is not valid now; 0 is the host.</summary>
    AskCertificateTimeText,

    /// <summary>Says that the certificate has a condition we do not know; 0 is the host.</summary>
    AskCertificateConditionText,

    /// <summary>Says that the authority is known for another port only; 0 is the host.</summary>
    AskCertificatePortText,

    /// <summary>Follows one of the texts above when nothing else is known; the key comes next.</summary>
    AskCertificateText,

    /// <summary>Warns about a host whose known key cannot be read; 0 is the host.</summary>
    AskUnreadableKeyText,

    /// <summary>The same beside another known key; 0 is the host.</summary>
    AskUnreadableLineText,

    /// <summary>How to answer the warning.</summary>
    AskOtherKeyHint,

    /// <summary>Asks for a password; 0 is the destination.</summary>
    AskPasswordTitle,

    /// <summary>Above a question for a secret; 0 is the authority's key type, 1 its fingerprint.</summary>
    AskHostKeyReplaced,

    /// <summary>The hosts 0 behind a jump host that the same key logs in to.</summary>
    AskPassphraseAlsoFor,

    /// <summary>What a jump host is, beside a question or failure about it; 0 is that host, 1 the destination.</summary>
    JumpHostRole,

    /// <summary>In front of the banner of a jump host; 0 is that host.</summary>
    BannerJumpHost,

    /// <summary>In front of the destination's banner, when one of a jump host is before it.</summary>
    BannerDestination,

    /// <summary>The label of the password field.</summary>
    AskPasswordField,

    /// <summary>The password was wrong.</summary>
    AskPasswordAgain,

    /// <summary>Asks for a new password; 0 is the destination.</summary>
    AskNewPasswordTitle,

    /// <summary>Why a new password is asked for.</summary>
    AskNewPasswordText,

    /// <summary>The host refused the new password.</summary>
    AskNewPasswordAgain,

    /// <summary>The two fields differ.</summary>
    AskNewPasswordDiffers,

    /// <summary>The label of the first field.</summary>
    AskNewPasswordField,

    /// <summary>The label of the second field.</summary>
    AskNewPasswordRepeat,

    /// <summary>Asks for a key's passphrase.</summary>
    AskPassphraseTitle,

    /// <summary>Names the key; 0 is the file.</summary>
    AskPassphraseText,

    /// <summary>The label of the passphrase field.</summary>
    AskPassphraseField,

    /// <summary>The passphrase was wrong.</summary>
    AskPassphraseAgain,

    /// <summary>The host asks its own questions; 0 is the destination.</summary>
    AskHostTitle,

    /// <summary>Marks text that comes from the host.</summary>
    AskHostMark,

    /// <summary>Tells whose the fields are, and that no passphrase belongs there; 0 is the destination.</summary>
    AskHostFields,

    /// <summary>Asks before a paste of several lines.</summary>
    AskPasteTitle,

    /// <summary>Why it asks; 0 is the number of lines.</summary>
    AskPasteText,

    /// <summary>The name of the switch that shows a hidden text.</summary>
    SecretShow,

    /// <summary>Pastes into a hidden field.</summary>
    SecretPaste,

    /// <summary>For a screen reader: a hidden field shows its text.</summary>
    SecretShown,

    /// <summary>A warning beside a hidden field.</summary>
    SecretCapsLock,

    /// <summary>A hidden field refused a text; 0 is its largest length.</summary>
    SecretTooLong,

    /// <summary>A hidden field refused a paste.</summary>
    SecretSeveralLines,

    /// <summary>A hidden field refused a text with a control character.</summary>
    SecretControlCharacter,

    /// <summary>A hidden field holds characters such as a zero-width space.</summary>
    SecretInvisible,

    /// <summary>A hidden field could not paste.</summary>
    SecretClipboardFailed,

    /// <summary>The terminal's name for a screen reader; 0 is the destination.</summary>
    TerminalName,

    /// <summary>Stands for a picture in the text a screen reader gets.</summary>
    PictureName,

    /// <summary>The scroll bar's name for a screen reader.</summary>
    ScrollBarName,

    /// <summary>The name of a tab's close button; 0 is the tab's title.</summary>
    CloseTabName,

    /// <summary>The title of the message that the program cannot start.</summary>
    StartFailedTitle,

    /// <summary>The account has no usable home folder.</summary>
    StartNoHome,

    /// <summary>The folder of <c>--settings</c> cannot be one.</summary>
    StartBadSettings,

    /// <summary>The X display is missing or does not answer.</summary>
    StartNoDisplay,

    /// <summary>A drive does not store who may read a file; 0 names the folders.</summary>
    NoticeNoAccessRights,

    /// <summary>The font of the settings does not suit a terminal; 0 names it.</summary>
    NoticeFontRefused,

    /// <summary>A zoom; 0 is the size in points.</summary>
    NoticeFontSize,

    /// <summary>Asks before a ProxyCommand starts.</summary>
    AskProgramTitle,

    /// <summary>0 is the host, 1 the place of the line.</summary>
    AskProgramText,

    /// <summary>Marks the line.</summary>
    AskProgramLine,

    /// <summary>Marks the program and its arguments.</summary>
    AskProgramStart,

    /// <summary>What the answers mean.</summary>
    AskProgramHint,

    /// <summary>Allows a command for this connection.</summary>
    ButtonProgramOnce,

    /// <summary>Refuses a command.</summary>
    ButtonProgramRefuse,

    /// <summary>Allows a command for good.</summary>
    ButtonProgramAlways,

    /// <summary>Before a connection without lines that could change the route: the title.</summary>
    AskRouteTitle,

    /// <summary>What can go wrong; 0 is the destination.</summary>
    AskRouteText,

    /// <summary>How to answer.</summary>
    AskRouteHint,

    /// <summary>Connects without the lines.</summary>
    ButtonRouteAnyway,

    /// <summary>Does not connect.</summary>
    ButtonRouteStop,

    /// <summary>0 is the host.</summary>
    FailureProgramNotAllowed,

    /// <summary>0 is the host.</summary>
    FailureProgramNotStarted,

    /// <summary>0 is the host, 1 how.</summary>
    FailureProgramEnded,

    /// <summary>How a program ended.</summary>
    ProgramStatus,

    /// <summary>How a program ended; 0 is the name or number.</summary>
    ProgramSignal,

    /// <summary>How a program ended.</summary>
    ProgramExitUnknown,

    /// <summary>The end of its errors; 0 is that text in quotation marks.</summary>
    ProgramErrors,

    /// <summary>Window, Minimize, as the system names it.</summary>
    MacMinimize,

    /// <summary>Window, Zoom, as the system names it.</summary>
    MacZoom,

    /// <summary>Window, Bring All to Front, as the system names it.</summary>
    MacAllToFront,

    /// <summary>Opens the preferences.</summary>
    CommandPreferences,

    /// <summary>The Preferences dialog's title.</summary>
    PreferencesTitle,

    /// <summary>The list of light and dark modes.</summary>
    PreferencesTheme,

    /// <summary>The list of color schemes.</summary>
    PreferencesColors,

    /// <summary>The list of the terminal's fonts.</summary>
    PreferencesFont,

    /// <summary>The platform's font, the first one of the list.</summary>
    PreferencesFontDefault,

    /// <summary>The chosen font, which is not installed or not fixed-width. 0 is its name.</summary>
    PreferencesFontRefused,

    /// <summary>Stands last in the list of fonts until they are known.</summary>
    PreferencesFontsWait,

    /// <summary>The list of font sizes.</summary>
    PreferencesSize,

    /// <summary>The platform's font size; 0 is the size.</summary>
    PreferencesDefaultSize,

    /// <summary>A font size.</summary>
    PreferencesPoints,

    /// <summary>Shows the pictures of programs.</summary>
    PreferencesPictures,

    /// <summary>Makes the left Option key Alt, on macOS.</summary>
    PreferencesOption,

    /// <summary>Keeps windows out of the previews, on Windows.</summary>
    PreferencesPreviewIcon,

    /// <summary>The check box for the recent hosts. Off deletes their list.</summary>
    PreferencesRecentHosts,

    /// <summary>The list of limits of a tunnel.</summary>
    PreferencesConnections,

    /// <summary>The list of times for a SOCKS request.</summary>
    PreferencesSocks,

    /// <summary>A number.</summary>
    PreferencesNumber,

    /// <summary>A time.</summary>
    PreferencesSeconds,

    /// <summary>Below the two limits of a tunnel.</summary>
    PreferencesTunnelHint,

    /// <summary>Writes the debug log file.</summary>
    PreferencesDebugLog,

    /// <summary>The font is missing or unsuitable.</summary>
    PreferencesBadFont,
}
