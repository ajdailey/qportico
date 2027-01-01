using System.Net;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Ssh.Config;

/// <summary>
/// The host somebody wants to connect to, and what the files can ask about this computer. Everything
/// comes with it, so that the same query and files always give the same settings.
/// </summary>
/// <param name="Host">The host as typed or saved.</param>
/// <param name="Home">The user's home folder, a full path.</param>
/// <param name="LocalUser">The user's name on this computer.</param>
public sealed record ConfigQuery(string Host, string Home, string LocalUser)
{
    /// <summary>The user name on the host, when the command line or the saved host has one.</summary>
    public string? User { get; init; }

    /// <summary>The port, when the command line or the saved host has one.</summary>
    public int? Port { get; init; }

    /// <summary>The user's file; its includes start in the same folder.</summary>
    public required string UserFile { get; init; }

    /// <summary>The computer's file, read after the user's; null for none.</summary>
    public string? SystemFile { get; init; }

    /// <summary>The name of this computer.</summary>
    public string MachineName { get; init; } = "";

    /// <summary>The user's number, where the system has one.</summary>
    public uint? UserNumber { get; init; }

    /// <summary>The environment. It can hold secrets, and the text form leaves it out.</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } =
        new Dictionary<string, string>();

    /// <summary>
    /// Returns the addresses of this computer. Called only for a <c>Match localnetwork</c>; a failure ends the reading.
    /// </summary>
    public Func<IReadOnlyList<IPAddress>> Addresses { get; init; } = () => [];

    /// <summary>Learns the names of users, and the paths that get the one of the host; null where nothing is logged.</summary>
    public UserNameMask? LogMask { get; init; }

    /// <summary>Tells which texts are names of files.</summary>
    public OsTraits Os { get; init; } = OsTraits.Current;

    /// <summary>Returns the host.</summary>
    public override string ToString() => Host;
}

/// <summary>Has the text of configuration files. A test gives its own.</summary>
public interface IConfigFiles
{
    /// <summary>Reads a file.</summary>
    /// <param name="path">The full path.</param>
    /// <param name="cancel">Ends the reading.</param>
    /// <returns>The text; null when there is no such file, or a folder.</returns>
    /// <exception cref="ConfigException">It cannot be read, or others may write it.</exception>
    Task<string?> ReadAsync(string path, CancellationToken cancel);

    /// <summary>Finds the files a pattern names, in the order of their names.</summary>
    /// <param name="pattern">A full path that <see cref="IncludePattern"/> can read.</param>
    /// <param name="cancel">Ends the search.</param>
    /// <returns>
    /// Full paths. One without a wildcard comes back as it is, also when there is no such file.
    /// </returns>
    /// <exception cref="ConfigException">The pattern is not supported, or there is too much to look at.</exception>
    IReadOnlyList<string> Find(string pattern, CancellationToken cancel);
}
