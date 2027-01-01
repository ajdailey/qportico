using System.Net.Sockets;

namespace QPortico.Core.Ssh.Config;

/// <summary>
/// What <c>~/.ssh/config</c> and the computer's file say about one host. A setting they do not state is null
/// or, for a list, empty. Paths are full ones and not checked further: use <c>ConfiguredPath</c> before
/// opening one.
/// </summary>
/// <param name="Host">The host to connect to: <c>Hostname</c>, or the typed one.</param>
public sealed record HostConfig(string Host)
{
    /// <summary>The user name on the host.</summary>
    public string? User { get; init; }

    /// <summary>The line of <see cref="User"/>.</summary>
    public ConfigSource? UserSource { get; init; }

    /// <summary>The port.</summary>
    public int? Port { get; init; }

    /// <summary>The line of <see cref="Port"/>.</summary>
    public ConfigSource? PortSource { get; init; }

    /// <summary>The only kind of address to use.</summary>
    public AddressFamily? AddressFamily { get; init; }

    /// <summary>The longest time to connect.</summary>
    public TimeSpan? ConnectTimeout { get; init; }

    /// <summary>The pause between checks that a silent host is still there; zero sends none.</summary>
    public TimeSpan? KeepAlive { get; init; }

    /// <summary>The line of <see cref="KeepAlive"/>.</summary>
    public ConfigSource? KeepAliveSource { get; init; }

    /// <summary>The name for the key check, instead of the host's.</summary>
    public string? HostKeyAlias { get; init; }

    /// <summary>The user's known-hosts files; an empty list means none at all.</summary>
    public ConfigValue<IReadOnlyList<string>>? UserKnownHosts { get; init; }

    /// <summary>The computer's known-hosts files; an empty list means none at all.</summary>
    public ConfigValue<IReadOnlyList<string>>? GlobalKnownHosts { get; init; }

    /// <summary>Whether to refuse a host whose key is not known, without a question.</summary>
    public bool? KnownHostsOnly { get; init; }

    /// <summary>The file with revoked host keys.</summary>
    public ConfigValue<string>? RevokedHostKeys { get; init; }

    /// <summary>Whether to hide the names in new known-hosts lines.</summary>
    public bool? HashKnownHosts { get; init; }

    /// <summary>
    /// The key files in their order; null when no line names one, an empty list when <c>none</c> is all.
    /// </summary>
    public IReadOnlyList<ConfigValue<string>>? IdentityFiles { get; init; }

    /// <summary>The certificates for them.</summary>
    public IReadOnlyList<ConfigValue<string>> CertificateFiles { get; init; } = [];

    /// <summary>Whether the agent offers only the keys of <see cref="IdentityFiles"/>.</summary>
    public bool? IdentitiesOnly { get; init; }

    /// <summary>The socket or pipe of the agent; an empty text for no agent.</summary>
    public ConfigValue<string>? IdentityAgent { get; init; }

    /// <summary>The names of the ways to log in, in their order.</summary>
    public IReadOnlyList<string>? PreferredAuthentications { get; init; }

    /// <summary>Whether to log in with a key.</summary>
    public bool? KeyLogin { get; init; }

    /// <summary>Whether to log in with a password.</summary>
    public bool? PasswordLogin { get; init; }

    /// <summary>Whether to log in with the host's own questions.</summary>
    public bool? InteractiveLogin { get; init; }

    /// <summary>
    /// Whether the files decide how to reach the host. With neither <see cref="Jumps"/> nor
    /// <see cref="ProxyCommand"/> it is reached directly.
    /// </summary>
    public bool StatesRoute { get; init; }

    /// <summary>The jump hosts in their order, each as <c>[user@]host[:port]</c> or an SSH address.</summary>
    public ConfigValue<IReadOnlyList<string>>? Jumps { get; init; }

    /// <summary>
    /// The command that makes the connection, as written, with its tokens. It can hold a password.
    /// </summary>
    public ConfigValue<string>? ProxyCommand { get; init; }

    /// <summary>The tunnels to open.</summary>
    public IReadOnlyList<ConfigValue<ConfigForward>> Forwards { get; init; } = [];

    /// <summary>The command to run in place of the shell. It can hold a secret.</summary>
    public ConfigValue<string>? RemoteCommand { get; init; }

    /// <summary>The variables for the programs on the host.</summary>
    public IReadOnlyList<SshVariable> Variables { get; init; } = [];

    /// <summary>Set when the file says not to connect: its text, which can be from someone else.</summary>
    public ConfigValue<string>? Refusal { get; init; }

    /// <summary>The first lines without an effect, in their order.</summary>
    public IReadOnlyList<ConfigNote> Notes { get; init; } = [];

    /// <summary>How many more there are.</summary>
    public int MoreNotes { get; init; }

    /// <summary>How many of those have <see cref="ConfigNote.MayChangeRoute"/>.</summary>
    public int MoreRouteNotes { get; init; }

    /// <summary>Stands for the names and the content of all files that were read.</summary>
    public string Stamp { get; init; } = "";

    /// <summary>
    /// Reads the files for a host. It looks up no name, starts no program and opens nothing but the files.
    /// </summary>
    /// <param name="query">The host and this computer.</param>
    /// <param name="files">Has the files. Call it on a worker when they are on a drive.</param>
    /// <param name="cancel">Ends the reading.</param>
    /// <exception cref="ConfigException">A file cannot be used, so nothing may connect.</exception>
    public static async Task<HostConfig> ReadAsync(
        ConfigQuery query,
        IConfigFiles files,
        CancellationToken cancel
    )
    {
        var reader = new ConfigReader(query, files);
        await reader.ReadAsync(cancel).ConfigureAwait(false);
        return new ConfigValues(query, reader).Build();
    }

    /// <summary>Returns the host.</summary>
    public override string ToString() => Host;
}
