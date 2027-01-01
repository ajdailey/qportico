namespace QPortico.App.View;

/// <summary>The open Preferences dialog.</summary>
public interface IPreferencesView
{
    /// <summary>Raised when the dialog closed, in any way.</summary>
    event Action? Ended;

    /// <summary>Fills the list of fonts, which has the default font and the chosen one until then.</summary>
    /// <param name="families">The installed fixed-width fonts, in their order; empty when they could not be read.</param>
    void ShowFonts(IReadOnlyList<string> families);
}
