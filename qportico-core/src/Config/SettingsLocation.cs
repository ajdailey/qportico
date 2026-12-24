using QPortico.Core.Util.Os;

namespace QPortico.Core.Config;

/// <summary>The folder that holds the settings, and why it was chosen.</summary>
/// <param name="Folder">The absolute folder; it need not exist.</param>
/// <param name="Mode">The rule that chose it.</param>
public sealed record SettingsLocation(string Folder, SettingsMode Mode)
{
    /// <summary>The file in the installation folder that selects portable mode.</summary>
    public const string PortableMarker = "portable.txt";

    /// <summary>
    /// Chooses the folder: the one given on the command line, else the installation folder when it
    /// holds <see cref="PortableMarker"/>, else the user's own.
    /// </summary>
    /// <param name="requested">The <c>--settings</c> value, or null.</param>
    /// <param name="installation">The folder of the running program.</param>
    /// <param name="os">The operating system's folder rules.</param>
    /// <param name="environment">Reads an environment variable; null when unset.</param>
    /// <param name="home">The user's home folder.</param>
    public static SettingsLocation Resolve(
        string? requested,
        string installation,
        OsTraits os,
        Func<string, string?> environment,
        string home
    )
    {
        if (requested is not null)
        {
            return new SettingsLocation(Path.GetFullPath(requested), SettingsMode.Requested);
        }
        if (File.Exists(Path.Combine(installation, PortableMarker)))
        {
            return new SettingsLocation(Path.GetFullPath(installation), SettingsMode.Portable);
        }
        return new SettingsLocation(os.UserSettings(environment, home), SettingsMode.User);
    }
}
