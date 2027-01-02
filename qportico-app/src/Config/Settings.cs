using QPortico.App.Theme;

namespace QPortico.App.Config;

/// <summary>The saved settings.</summary>
/// <param name="Theme"><c>ui.theme</c>: the light or dark mode.</param>
/// <param name="DebugLogFile"><c>log.file</c>: write the debug log file.</param>
/// <param name="Colors"><c>view.colors</c>: the color scheme's id, or to follow the mode.</param>
/// <param name="Font">The terminal's font.</param>
public sealed record Settings(
    ThemeMode Theme = ThemeMode.System,
    bool DebugLogFile = false,
    string Colors = ColorSchemes.FollowTheme,
    FontSettings Font = default
)
{
    /// <summary>The limits of a tunnel.</summary>
    public TunnelSettings Tunnel { get; init; } = new();

    /// <summary><c>view.pictures</c>: show the pictures that programs send.</summary>
    public bool Pictures { get; init; } = true;

    /// <summary><c>keys.option.alt</c>: the left Option key works as Alt in terminals, on macOS.</summary>
    public bool LeftOptionAsAlt { get; init; }

    /// <summary>
    /// <c>taskbar.icon-only</c>: the previews of the taskbar show the icon in place of the window, on Windows.
    /// </summary>
    public bool PreviewIcon { get; init; }

    /// <summary>The panel with the hosts.</summary>
    public HostPanelSettings Hosts { get; init; } = new();

    /// <summary><c>config.seen</c>: the notes about the computer's SSH configuration that were shown.</summary>
    public SeenHashes Seen { get; init; }

    /// <summary>
    /// <c>config.allowed</c>: the lines of the SSH configuration without which the user connects anyway.
    /// </summary>
    public RouteHashes AllowedRoutes { get; init; }

    /// <summary><c>commands.allowed</c>: the <c>ProxyCommand</c> lines that start without a question.</summary>
    public CommandHashes AllowedCommands { get; init; }
}
