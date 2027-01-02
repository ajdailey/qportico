using QPortico.App.Config;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.App.Controller;

/// <summary>Shows, applies and saves the preferences. Runs on the UI thread.</summary>
/// <param name="view">Shows the dialog.</param>
/// <param name="saver">Has the settings that count now, and saves a change.</param>
/// <param name="sessions">Applies what the terminals show.</param>
/// <param name="hosts">Has the recent hosts.</param>
/// <param name="help">Has the debug log file.</param>
/// <param name="fonts">Finds the fonts to choose from.</param>
/// <param name="changeTheme">Applies and saves the light or dark mode.</param>
internal sealed class PreferencesController(
    IMainView view,
    SettingsSaver saver,
    SessionsController sessions,
    HostsController hosts,
    HelpController help,
    FontList fonts,
    Action<ThemeMode> changeTheme
)
{
    /// <summary>Opens the dialog.</summary>
    internal void Show()
    {
        var shown = Preferences.Of(saver.Latest) with { DebugLogFile = help.IsLogging };
        var dialog = view.ShowPreferences(
            shown,
            chosen => Apply(shown, chosen),
            sessions.IsFontRefused
        );
        if (dialog is not null)
        {
            fonts.Fill(dialog);
        }
    }

    /// <summary>
    /// Applies what the user changed, and nothing else: a menu can have changed a setting while the dialog was open.
    /// </summary>
    /// <returns>The error to show, or null.</returns>
    private string? Apply(Preferences shown, Preferences chosen)
    {
        if (
            chosen.FontFamily != shown.FontFamily
            && chosen.FontFamily is { } family
            && !(FontSettings.IsFamily(family) && view.IsFixedWidth(family))
        )
        {
            return Messages.Get(UiText.PreferencesBadFont);
        }
        if (chosen.Theme != shown.Theme)
        {
            changeTheme(chosen.Theme);
        }
        if (chosen.Colors != shown.Colors)
        {
            sessions.SetColors(chosen.Colors);
        }
        ApplyFont(shown, chosen);
        if (chosen.Pictures != shown.Pictures)
        {
            sessions.SetPictures(chosen.Pictures);
        }
        if (chosen.LeftOptionAsAlt != shown.LeftOptionAsAlt)
        {
            sessions.SetLeftOptionAsAlt(chosen.LeftOptionAsAlt);
        }
        if (chosen.PreviewIcon != shown.PreviewIcon)
        {
            view.SetPreviewIcon(chosen.PreviewIcon);
            saver.Save(settings => settings with { PreviewIcon = chosen.PreviewIcon });
        }
        if (chosen.RecentHosts != shown.RecentHosts)
        {
            hosts.SetKeepsRecent(chosen.RecentHosts);
        }
        if (chosen.Tunnel != shown.Tunnel)
        {
            saver.Save(settings =>
                settings with
                {
                    Tunnel = settings.Tunnel.Changed(shown.Tunnel, chosen.Tunnel),
                }
            );
        }
        if (chosen.DebugLogFile != shown.DebugLogFile)
        {
            help.SwitchDebugLog(chosen.DebugLogFile);
        }
        return null;
    }

    private void ApplyFont(Preferences shown, Preferences chosen)
    {
        var font = saver.Latest.Font;
        if (chosen.FontFamily != shown.FontFamily)
        {
            font = font with { Family = chosen.FontFamily };
        }
        if (chosen.FontSize != shown.FontSize)
        {
            // A zoom would hide the new size.
            font = font with { Size = chosen.FontSize, Zoom = 0 };
        }
        sessions.SetFont(font);
    }
}
