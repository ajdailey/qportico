using Microsoft.Extensions.Logging;
using QPortico.Core.IO;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Util;
using QPortico.Core.Util.Os;

namespace QPortico.App.Connection;

/// <summary>Checks the paths that the configuration files state, before anything opens them.</summary>
/// <param name="home">The user's home folder.</param>
/// <param name="os">The operating system's values.</param>
/// <param name="log">Gets the lines that are left out.</param>
internal sealed class ConfigPaths(string home, OsTraits os, ILogger log)
{
    private const int _longestShown = 300;

    private readonly string _folder = Path.Combine(home, ".ssh");

    // SafePath.Child would refuse these files when they are links out of the folder, which is common.

    /// <summary>The user's configuration file.</summary>
    internal string UserFile => Path.Combine(_folder, "config");

    /// <summary>The user's known-hosts files, when no file states others.</summary>
    internal IReadOnlyList<string> KnownHosts =>
        [Path.Combine(_folder, "known_hosts"), Path.Combine(_folder, "known_hosts2")];

    /// <summary>The user's key files, when no file states others. They can be missing.</summary>
    internal IReadOnlyList<string> Keys =>
        [
            Path.Combine(_folder, "id_ed25519"),
            Path.Combine(_folder, "id_ecdsa"),
            Path.Combine(_folder, "id_rsa"),
        ];

    /// <summary>Leaves out the paths that cannot be used, as the client leaves out a missing key file.</summary>
    internal List<string> Usable(IReadOnlyList<ConfigValue<string>> paths)
    {
        List<string> usable = [];
        foreach (var path in paths)
        {
            try
            {
                usable.Add(Resolve(path.Value, path.Source));
            }
            catch (ConfigException e)
            {
                log.LogWarning("{Reason}. The line is skipped", e.Message);
            }
        }
        return usable;
    }

    /// <summary>A known-hosts file that cannot be used ends the attempt: it could say that a key is revoked.</summary>
    internal IReadOnlyList<string> All(
        ConfigValue<IReadOnlyList<string>>? stated,
        IReadOnlyList<string> usual
    ) => stated is null ? usual : [.. stated.Value.Select(path => Resolve(path, stated.Source))];

    /// <summary>Resolves the path of a file, which can be missing.</summary>
    /// <exception cref="ConfigException">It names something else.</exception>
    internal string Resolve(string path, ConfigSource source)
    {
        try
        {
            return ConfiguredPath.Resolve(path, _folder, PathKind.FileOrMissing, os);
        }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException)
        {
            throw Damaged(source, "the path cannot be used", e);
        }
    }

    /// <summary>Names a line for the log.</summary>
    internal static string Shown(ConfigSource source) =>
        $"{HostText.Clean(source.Path, new(_longestShown, Replacement: '_'))}, line {source.Line}";

    /// <summary>A line that cannot be used. The reason must not have its value.</summary>
    internal static ConfigException Damaged(
        ConfigSource source,
        string reason,
        Exception? cause = null
    ) => new(ConfigProblem.Damaged, source.Path, source.Line, reason, cause);
}
