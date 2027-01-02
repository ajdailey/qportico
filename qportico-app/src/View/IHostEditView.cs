using QPortico.App.Hosts;

namespace QPortico.App.View;

/// <summary>The fields of the edit window, as text.</summary>
/// <param name="Name">The name.</param>
/// <param name="Address">The address; empty for a group.</param>
/// <param name="User">The user; empty to inherit it.</param>
/// <param name="Port">The port; empty to inherit it.</param>
public sealed record HostEditForm(string Name, string Address, string User, string Port)
{
    /// <summary>The id of the group; null for none.</summary>
    public string? GroupId { get; init; }

    /// <summary>Whether the host is a favorite.</summary>
    public bool IsFavorite { get; init; }
}

/// <summary>A group to choose.</summary>
/// <param name="Id">Its id; null for none.</param>
/// <param name="Name">Its name.</param>
public sealed record HostGroupChoice(string? Id, string Name);

/// <summary>What the edit window has.</summary>
/// <param name="Title">Its title.</param>
public sealed record HostEditOptions(string Title)
{
    /// <summary>The groups to choose from; null for a window that edits a group.</summary>
    public IReadOnlyList<HostGroupChoice>? Groups { get; init; }

    /// <summary>The fields to mark.</summary>
    public HostFlaws Flaws { get; init; }

    /// <summary>What shows first as an error; null for nothing.</summary>
    public string? Error { get; init; }
}

/// <summary>Where the values of the fields come from.</summary>
/// <param name="Address">The line below the address.</param>
/// <param name="User">The line below the user.</param>
/// <param name="Port">The line below the port.</param>
public sealed record HostSourceTexts(string Address, string User, string Port);

/// <summary>The open edit window.</summary>
public interface IHostEditView
{
    /// <summary>Raised when the user changed a field.</summary>
    event Action<HostEditForm>? Edited;

    /// <summary>Raised when the user wants to save.</summary>
    event Action<HostEditForm>? Submitted;

    /// <summary>Raised when the window has closed, in any way.</summary>
    event Action? Ended;

    /// <summary>Shows where the values come from.</summary>
    void ShowSources(HostSourceTexts texts);

    /// <summary>Shows an error, or takes it away.</summary>
    /// <param name="text">The text; null for none.</param>
    /// <param name="fields">The fields to mark.</param>
    void ShowError(string? text, HostFlaws fields);

    /// <summary>Lets the user save, or not while a save runs.</summary>
    void SetSaving(bool isSaving);

    /// <summary>Closes the window.</summary>
    void CloseWindow();
}
