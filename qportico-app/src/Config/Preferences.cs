namespace QPortico.App.Config;

/// <summary>The settings that the Preferences dialog changes.</summary>
/// <param name="Theme">The light or dark mode.</param>
/// <param name="Colors">The color scheme's id, or to follow the mode.</param>
/// <param name="FontFamily">The terminal's font; null for the platform's.</param>
/// <param name="FontSize">Its set size in points, without the zoom; 0 for the platform's.</param>
/// <param name="Pictures">Show the pictures that programs send.</param>
/// <param name="LeftOptionAsAlt">The left Option key works as Alt in terminals, on macOS.</param>
/// <param name="PreviewIcon">The previews of the taskbar show the icon alone, on Windows.</param>
/// <param name="RecentHosts">Remember the hosts of the last logins.</param>
/// <param name="Tunnel">The limits of a tunnel.</param>
/// <param name="DebugLogFile">Write the debug log file.</param>
public sealed record Preferences(
    ThemeMode Theme,
    string Colors,
    string? FontFamily,
    int FontSize,
    bool Pictures,
    bool LeftOptionAsAlt,
    bool PreviewIcon,
    bool RecentHosts,
    TunnelSettings Tunnel,
    bool DebugLogFile
)
{
    /// <summary>Takes the preferences out of the settings.</summary>
    /// <param name="settings">The settings.</param>
    public static Preferences Of(Settings settings) =>
        new(
            settings.Theme,
            settings.Colors,
            settings.Font.Family,
            settings.Font.Size,
            settings.Pictures,
            settings.LeftOptionAsAlt,
            settings.PreviewIcon,
            settings.Hosts.KeepsRecent,
            settings.Tunnel,
            settings.DebugLogFile
        );
}
