namespace QPortico.App.View;

/// <summary>The panel with the hosts. Call on the UI thread.</summary>
public interface IHostsView
{
    /// <summary>Raised when the window becomes active: a file can have changed.</summary>
    event Action? Activated;

    /// <summary>Raised with the text of the search field.</summary>
    event Action<string>? Searched;

    /// <summary>Raised with the key of a selected row, or null.</summary>
    event Action<string?>? Selected;

    /// <summary>Raised when the user opens or closes a group; with its key and true to open it.</summary>
    event Action<string, bool>? Toggled;

    /// <summary>Raised when the user chooses an action for a row; with the key, which is null for the panel itself.</summary>
    event Action<string?, HostAction, string?>? Chosen;

    /// <summary>Raised when the user has changed the width.</summary>
    event Action<int>? Resized;

    /// <summary>
    /// Returns the menu of a row, or of the button that adds for a null key. Null stands for a line between two entries.
    /// </summary>
    Func<string?, IReadOnlyList<HostMenuEntry?>> Menu { get; set; }

    /// <summary>Shows or hides the panel. Hidden, it gives the focus back to the terminal.</summary>
    void SetShown(bool isShown);

    /// <summary>Sets the width; a small window can show less.</summary>
    void SetWidth(int width);

    /// <summary>Puts the focus into the search field and selects its text.</summary>
    void FocusSearch();

    /// <summary>Shows rows. The selected one stays when its key is still there.</summary>
    void Show(HostPanelContent content);

    /// <summary>Selects a row, if it shows.</summary>
    void SelectItem(string key);

    /// <summary>Opens the edit window.</summary>
    /// <param name="form">What the fields start with.</param>
    /// <param name="options">What the window has.</param>
    IHostEditView Edit(HostEditForm form, HostEditOptions options);

    /// <summary>Asks a question; Enter and Escape decline.</summary>
    /// <param name="question">The question.</param>
    /// <param name="accepted">Called when the user accepts.</param>
    void Ask(ConfirmQuestion question, Action accepted);
}

/// <summary>A question about hosts.</summary>
/// <param name="Title">The title of the window.</param>
/// <param name="Text">The question.</param>
/// <param name="Accept">The button that accepts.</param>
public sealed record ConfirmQuestion(string Title, string Text, I18n.UiText Accept);
