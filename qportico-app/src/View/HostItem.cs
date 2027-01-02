using QPortico.App.I18n;

namespace QPortico.App.View;

/// <summary>What a row of the panel is.</summary>
public enum HostItemKind
{
    /// <summary>The head of a group, which opens and closes.</summary>
    Group,

    /// <summary>A host.</summary>
    Host,

    /// <summary>A text.</summary>
    Message,
}

/// <summary>A row of the panel, ready to show.</summary>
/// <param name="Key">Names the row.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Name">The name.</param>
public sealed record HostItem(string Key, HostItemKind Kind, string Name)
{
    /// <summary>The address below the name, or the number of hosts of a group.</summary>
    public string Detail { get; init; } = "";

    /// <summary>The number of connected sessions.</summary>
    public int Sessions { get; init; }

    /// <summary>Whether a group shows its hosts.</summary>
    public bool IsOpen { get; init; }

    /// <summary>Whether it cannot be used.</summary>
    public bool IsWarning { get; init; }

    /// <summary>The whole row for a screen reader.</summary>
    public string Spoken { get; init; } = "";
}

/// <summary>What the panel shows.</summary>
/// <param name="Items">The rows.</param>
/// <param name="Note">What shows in place of rows, or above them; null for nothing.</param>
/// <param name="Actions">The buttons below the note.</param>
public sealed record HostPanelContent(
    IReadOnlyList<HostItem> Items,
    string? Note,
    IReadOnlyList<HostAction> Actions
)
{
    /// <summary>A warning above everything else, with a button for <see cref="HostAction.Checked"/>; null for none.</summary>
    public string? Warning { get; init; }
}

/// <summary>What the user can do with a row.</summary>
public enum HostAction
{
    /// <summary>Opens a session.</summary>
    Connect,

    /// <summary>Shows the tab of a session.</summary>
    GoToSession,

    /// <summary>Opens the edit window.</summary>
    Edit,

    /// <summary>Opens the edit window with a copy.</summary>
    Duplicate,

    /// <summary>Puts a host among the favorites, or takes it from there.</summary>
    Favorite,

    /// <summary>Gives a host another group.</summary>
    Move,

    /// <summary>Puts the address on the clipboard.</summary>
    CopyAddress,

    /// <summary>Deletes after a question.</summary>
    Delete,

    /// <summary>Opens the edit window for a new host.</summary>
    NewHost,

    /// <summary>Opens the edit window for a new group; a host goes into it.</summary>
    NewGroup,

    /// <summary>Opens the edit window for a host that is not saved yet.</summary>
    Save,

    /// <summary>Forgets the recent hosts.</summary>
    ClearRecent,

    /// <summary>Reads the file again.</summary>
    TryAgain,

    /// <summary>Gives the damaged file another name and begins a new one.</summary>
    StartNew,

    /// <summary>Hides the warning: the user has checked the addresses.</summary>
    Checked,
}

/// <summary>An entry of the menu of a row.</summary>
/// <param name="Action">What it does.</param>
/// <param name="Text">The label.</param>
public sealed record HostMenuEntry(HostAction Action, UiText Text)
{
    /// <summary>Whether it can be chosen.</summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>Whether it has a mark; null for an entry that never has one.</summary>
    public bool? IsChecked { get; init; }

    /// <summary>The group of <see cref="HostAction.Move"/>; null for none.</summary>
    public string? GroupId { get; init; }

    /// <summary>The name of that group, in place of <see cref="Text"/>.</summary>
    public string? GroupName { get; init; }

    /// <summary>The entries of a submenu.</summary>
    public IReadOnlyList<HostMenuEntry?> Entries { get; init; } = [];
}
