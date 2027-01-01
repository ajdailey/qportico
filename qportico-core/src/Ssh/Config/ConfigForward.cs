namespace QPortico.Core.Ssh.Config;

/// <summary>The direction of a tunnel.</summary>
public enum ConfigForwardKind
{
    /// <summary><c>LocalForward</c>: listens here, connects from the host.</summary>
    Local,

    /// <summary><c>RemoteForward</c>: listens on the host, connects from here.</summary>
    Remote,

    /// <summary><c>DynamicForward</c>: a SOCKS proxy that listens here.</summary>
    Dynamic,
}

/// <summary>A tunnel.</summary>
/// <param name="Kind">Its direction.</param>
/// <param name="Bind">
/// Where it listens: an address, a name or <see cref="SshListen.Every"/>; null for this computer or the host alone.
/// </param>
/// <param name="Port">The port it listens at; 0 lets the host choose, for a remote one only.</param>
/// <param name="Host">The host it connects to; null for a SOCKS proxy.</param>
/// <param name="HostPort">The port there; 0 for a SOCKS proxy.</param>
public sealed record ConfigForward(
    ConfigForwardKind Kind,
    string? Bind,
    int Port,
    string? Host,
    int HostPort
)
{
    /// <summary>Reads the words of a line.</summary>
    /// <param name="kind">Its direction.</param>
    /// <param name="words">One for a SOCKS proxy, otherwise two.</param>
    /// <returns>Null when they are not a tunnel.</returns>
    internal static ConfigForward? Parse(ConfigForwardKind kind, IReadOnlyList<string> words)
    {
        var isDynamic = kind == ConfigForwardKind.Dynamic;
        if (
            words.Count != (isDynamic ? 1 : 2)
            || Split(words[0]) is not (var bind, var port)
            || (port == 0 && kind != ConfigForwardKind.Remote)
            || !(bind is null or "" or SshListen.Every || HostName.IsHost(bind))
        )
        {
            return null;
        }
        bind = bind == "" ? SshListen.Every : bind;
        if (isDynamic)
        {
            return new ConfigForward(kind, bind, port, null, 0);
        }
        return Split(words[1]) is ({ } host, > 0 and var hostPort) && HostName.IsHost(host)
            ? new ConfigForward(kind, bind, port, host, hostPort)
            : null;
    }

    /// <summary>
    /// Whether the words mean something the program does not have: a socket in the file system, or a SOCKS
    /// proxy on the host.
    /// </summary>
    internal static bool IsOther(ConfigForwardKind kind, IReadOnlyList<string> words) =>
        words.Count is 1 or 2
        && (
            words.Any(word => word.Contains('/', StringComparison.Ordinal))
            || (kind == ConfigForwardKind.Remote && words is [var only] && Split(only) is not null)
        );

    /// <summary>Splits <c>[address:]port</c>. An IPv6 address needs brackets.</summary>
    private static (string? Address, int Port)? Split(string text)
    {
        string? address = null;
        if (text.LastIndexOf(':') is var colon and >= 0)
        {
            (address, text) = (text[..colon], text[(colon + 1)..]);
            if (address.StartsWith('[') && address.EndsWith(']'))
            {
                address = address[1..^1];
                if (!HostName.IsIPv6(address))
                {
                    return null;
                }
            }
            else if (address.Contains(':', StringComparison.Ordinal))
            {
                return null;
            }
        }
        return ConfigNumbers.Port(text, least: 0) is { } port ? (address, port) : null;
    }
}
