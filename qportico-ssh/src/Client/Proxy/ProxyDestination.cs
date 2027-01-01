using System.Globalization;
using System.Net;
using System.Net.Sockets;
using QPortico.Core.Ssh;

namespace QPortico.Ssh.Client.Proxy;

/// <summary>
/// The host as a proxy is told about it. No name is looked up here: the query would tell the local network
/// where the user goes.
/// </summary>
internal sealed class ProxyDestination
{
    /// <summary>The longest name that fits SOCKS 5, and longer than DNS allows.</summary>
    internal const int LongestName = 255;

    private ProxyDestination(string name, IPAddress? address, int port)
    {
        Name = name;
        Address = address;
        Port = port;
    }

    /// <summary>The name or address in ASCII: letters, digits, <c>-</c>, <c>_</c>, <c>.</c> and <c>:</c>.</summary>
    internal string Name { get; }

    /// <summary>The address, when the user typed one.</summary>
    internal IPAddress? Address { get; }

    internal int Port { get; }

    /// <summary>Whether <see cref="Name"/> is an address of IPv6.</summary>
    internal bool IsVersion6 => Address?.AddressFamily == AddressFamily.InterNetworkV6;

    /// <summary>Name and port as HTTP writes them.</summary>
    internal string Authority => IsVersion6 ? $"[{Name}]:{Port}" : $"{Name}:{Port}";

    /// <summary>Checks a host and port.</summary>
    /// <exception cref="SshException">No proxy can connect to it.</exception>
    internal static ProxyDestination Of(string host, int port)
    {
        if (port is < 1 or > ushort.MaxValue)
        {
            throw Unusable("The port is not between 1 and 65535.");
        }
        // The system also reads "1" and "[::1]:22" as addresses, so an address counts in its usual form only.
        if (host.Contains(':'))
        {
            // The zone behind a percent sign has a meaning on this computer only.
            return !host.AsSpan().ContainsAny('[', '%') && IPAddress.TryParse(host, out var six)
                ? new(six.ToString(), six, port)
                : throw Unusable("The host is not an address a proxy can take.");
        }
        if (IPAddress.TryParse(host, out var four) && four.ToString() == host)
        {
            return new(host, four, port);
        }
        var name = ToAscii(host);
        return name.Length is > 0 and <= LongestName && name.All(IsAllowed)
            ? new(name, null, port)
            : throw Unusable("The host is not a name a proxy can take.");
    }

    private static string ToAscii(string host)
    {
        if (host.All(char.IsAscii))
        {
            return host;
        }
        try
        {
            return new IdnMapping().GetAscii(host);
        }
        catch (ArgumentException e)
        {
            throw Unusable("The host name has no form in ASCII.", e);
        }
    }

    private static bool IsAllowed(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.';

    private static SshException Unusable(string why, Exception? cause = null) =>
        new(SshFailure.Unreachable, why, cause);
}
