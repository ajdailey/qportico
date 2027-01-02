using QPortico.App.About;
using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.Core.Terminal;

namespace QPortico.App.View;

/// <summary>The main window, as its controller sees it. Call on the UI thread.</summary>
public interface IMainView
{
    /// <summary>Raised when the user chooses a command.</summary>
    event Action<CommandId>? CommandChosen;

    /// <summary>Raised once the window has closed.</summary>
    event EventHandler? Closed;

    /// <summary>
    /// Raised when the user asks the window to close, which it then leaves to
    /// <see cref="CloseNow"/>. Not raised when the system ends the program.
    /// </summary>
    event Action? CloseRequested;

    /// <summary>Raised when another tab is selected.</summary>
    event Action? SessionSelected;

    /// <summary>Raised when <see cref="IsDark"/> changed.</summary>
    event Action? DarkChanged;

    /// <summary>True while the window is in dark mode.</summary>
    bool IsDark { get; }

    /// <summary>The selected tab, or null without one.</summary>
    ISessionView? SelectedSession { get; }

    /// <summary>The panel with the hosts.</summary>
    IHostsView Hosts { get; }

    /// <summary>The UI toolkit's name and version, for the About dialog.</summary>
    string Toolkit { get; }

    /// <summary>Sets the window title.</summary>
    /// <param name="title">The title.</param>
    void SetTitle(string title);

    /// <summary>Applies the light or dark mode to every window and marks its menu item.</summary>
    /// <param name="mode">The mode.</param>
    void SetTheme(ThemeMode mode);

    /// <summary>
    /// Shows the icon of the program in the previews of the taskbar, or the windows. It has no effect on a system
    /// where this is no choice.
    /// </summary>
    /// <param name="isOn">True for the icon.</param>
    void SetPreviewIcon(bool isOn);

    /// <summary>Sets or clears the mark of a menu item.</summary>
    /// <param name="command">The item's command.</param>
    /// <param name="marked">True to set it.</param>
    void SetMark(CommandId command, bool marked);

    /// <summary>Enables or disables a menu item and its shortcut.</summary>
    /// <param name="command">The item's command.</param>
    /// <param name="enabled">True to enable it.</param>
    void SetEnabled(CommandId command, bool enabled);

    /// <summary>Adds a tab and selects it.</summary>
    ISessionView AddSession();

    /// <summary>Removes a tab.</summary>
    /// <param name="session">The tab.</param>
    void RemoveSession(ISessionView session);

    /// <summary>Selects a tab, which gets the focus.</summary>
    /// <param name="session">The tab.</param>
    void SelectSession(ISessionView session);

    /// <summary>Selects the tab some places further, going around at the end.</summary>
    /// <param name="places">1 for the next, -1 for the previous.</param>
    void SelectNeighbor(int places);

    /// <summary>Shows in the status bar what protects the selected session.</summary>
    /// <param name="text">The text, or null to hide it.</param>
    /// <param name="warning">True when the protection is weak.</param>
    void ShowProtection(string? text, bool warning);

    /// <summary>Opens the Connect dialog.</summary>
    /// <param name="fields">What the fields start with.</param>
    /// <param name="groups">The groups in which the host can be saved.</param>
    /// <param name="submit">
    /// Takes the fields, and a function for the error to show, or for null to close the dialog. It can be called later; until
    /// then the dialog takes no other answer. A dialog that the user has closed ignores it.
    /// </param>
    void AskConnect(
        ConnectForm fields,
        IReadOnlyList<HostGroupChoice> groups,
        Action<ConnectForm, Action<string?>> submit
    );

    /// <summary>Opens the Preferences dialog, unless it is open.</summary>
    /// <param name="current">What it shows first.</param>
    /// <param name="submit">
    /// Takes the choice after OK; returns the error to show, or null to close the dialog.
    /// </param>
    /// <param name="isFontRefused">True when the terminal uses the default font in place of the chosen one.</param>
    /// <returns>The dialog, or null when one is open.</returns>
    IPreferencesView? ShowPreferences(
        Preferences current,
        Func<Preferences, string?> submit,
        bool isFontRefused
    );

    /// <summary>Reads the installed fonts.</summary>
    IFontReader Fonts { get; }

    /// <summary>Asks whether to close the window. Not called again before it is answered.</summary>
    /// <param name="text">The question.</param>
    /// <param name="answered">Takes true to close.</param>
    void AskClose(string text, Action<bool> answered);

    /// <summary>Shows the busy cursor on the window and every window it owns, or clears it.</summary>
    /// <param name="busy">True to show it.</param>
    void SetBusy(bool busy);

    /// <summary>Shows a message in the status bar until the next one.</summary>
    /// <param name="message">The message.</param>
    void ShowNotice(string message);

    /// <summary>Shows or hides the status bar's link to new warnings in the log.</summary>
    /// <param name="shown">True to show it.</param>
    void ShowWarningMarker(bool shown);

    /// <summary>Opens the About dialog over the window.</summary>
    /// <param name="about">What it shows.</param>
    /// <param name="licenses">The license notices its Licenses button shows.</param>
    void ShowAbout(AboutInfo about, string licenses);

    /// <summary>Opens a window with read-only text.</summary>
    /// <param name="title">The window's title.</param>
    /// <param name="text">The text.</param>
    /// <param name="atEnd">True to show the end of the text first.</param>
    void ShowText(string title, string text, bool atEnd);

    /// <summary>
    /// Tells whether a font suits a terminal: all its letters are equally wide. For the UI thread; a choice of fonts
    /// measures with <see cref="Fonts"/>.
    /// </summary>
    /// <param name="family">
    /// The font family. A missing one is judged by the font the toolkit takes instead.
    /// </param>
    bool IsFixedWidth(string family);

    /// <summary>Puts text on the clipboard.</summary>
    /// <param name="text">The text.</param>
    /// <param name="failed">
    /// Called on the UI thread when the clipboard did not take it, after the reason was logged.
    /// </param>
    /// <param name="kind">Which one; nothing happens without a primary selection.</param>
    void CopyText(string text, Action? failed, ClipboardKind kind = ClipboardKind.Clipboard);

    /// <summary>Reads text from the clipboard.</summary>
    /// <param name="read">
    /// Called on the UI thread with the text, unless there is none. A failure is logged.
    /// </param>
    /// <param name="kind">Which one.</param>
    void ReadClipboard(Action<string> read, ClipboardKind kind = ClipboardKind.Clipboard);

    /// <summary>
    /// Makes a picture ready for the clipboard: the whole one, one pixel for one, with its transparency. Call it
    /// on a worker, unlike the other members; a large picture takes seconds.
    /// </summary>
    /// <param name="picture">The picture.</param>
    /// <param name="cancel">Cancels it.</param>
    /// <exception cref="OperationCanceledException">It was canceled.</exception>
    IClipboardPicture PreparePicture(TerminalPicture picture, CancellationToken cancel);

    /// <summary>Puts a picture on the clipboard. The view disposes it once the clipboard lets it go.</summary>
    /// <param name="picture">What <see cref="PreparePicture"/> returned.</param>
    /// <param name="failed">
    /// Called on the UI thread when the clipboard did not take it, after the reason was logged.
    /// </param>
    void CopyPicture(IClipboardPicture picture, Action failed);

    /// <summary>
    /// Asks for the PNG file to save a picture in. The dialog asks before it returns a file that exists.
    /// </summary>
    /// <param name="name">The name it suggests.</param>
    /// <param name="chosen">Called on the UI thread with the full path, or null when the user declined.</param>
    /// <param name="failed">
    /// Called on the UI thread when the dialog failed or its answer is no local file, after the reason was
    /// logged.
    /// </param>
    void AskPictureFile(string name, Action<string?> chosen, Action failed);

    /// <summary>Opens a folder in the file manager.</summary>
    /// <param name="folder">An existing folder.</param>
    /// <param name="failed">
    /// Called on the UI thread when nothing opened it, after the reason was logged.
    /// </param>
    void OpenFolder(string folder, Action failed);

    /// <summary>Opens a page in the user's browser.</summary>
    /// <param name="page">The page.</param>
    /// <param name="failed">
    /// Called on the UI thread when nothing opened it, after the reason was logged.
    /// </param>
    void OpenPage(Uri page, Action failed);

    /// <summary>Closes the window and the dialogs over it without a question.</summary>
    void CloseNow();
}
