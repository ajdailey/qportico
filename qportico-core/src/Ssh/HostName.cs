using System.Net;
using System.Net.Sockets;

namespace QPortico.Core.Ssh;

/// <summary>Checks the names of a host and a user that a person typed or wrote into a file.</summary>
public static class HostName
{
    /// <summary>
    /// Reports whether a text can be a host. The name goes into <c>known_hosts</c>, where a space,
    /// a comma or a pattern character has a meaning.
    /// </summary>
    /// <param name="host">The text; an IPv6 address without brackets.</param>
    public static bool IsHost(string host) =>
        IsIPv6(host)
        || (
            host.Length > 0
            && host[0] != '-'
            && host.All(each => char.IsLetterOrDigit(each) || each is '.' or '-' or '_')
        );

    /// <summary>Reports whether a text can be a user name.</summary>
    /// <param name="user">The text.</param>
    public static bool IsUser(string user) => user.Length > 0 && !user.Any(char.IsControl);

    /// <summary>Reports whether a text is an IPv6 address without brackets.</summary>
    /// <param name="host">The text.</param>
    public static bool IsIPv6(string host) =>
        host.Contains(':', StringComparison.Ordinal)
        && !host.Contains('[', StringComparison.Ordinal)
        && IPAddress.TryParse(host, out var address)
        && address.AddressFamily == AddressFamily.InterNetworkV6;
}
