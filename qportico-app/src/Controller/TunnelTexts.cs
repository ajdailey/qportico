using System.Net;
using QPortico.App.Connection;
using QPortico.App.I18n;
using QPortico.App.Session;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Util;

namespace QPortico.App.Controller;

/// <summary>What the user reads about the tunnels of the configuration file.</summary>
internal static class TunnelTexts
{
    /// <summary>The most tunnels one list names.</summary>
    internal const int Most = 8;

    /// <summary>Returns the texts, the warnings first.</summary>
    /// <param name="tunnels">The tunnels so far.</param>
    /// <param name="isConnected">Whether they are still open; only the failures stay after the end.</param>
    internal static IReadOnlyList<(string Text, bool IsWarning)> All(
        IReadOnlyList<TunnelResult> tunnels,
        bool isConnected
    )
    {
        var open = tunnels
            .Where(each => isConnected && each.Listening is not null)
            .ToLookup(each => each.IsForOthers);
        (UiText Text, TunnelResult[] Tunnels, bool IsWarning)[] groups =
        [
            (UiText.SessionTunnelsForOthers, [.. open[true]], true),
            (UiText.SessionTunnelsFailed, [.. tunnels.Where(each => each.Listening is null)], true),
            (UiText.SessionTunnels, [.. open[false]], false),
        ];
        return
        [
            .. groups
                .Where(group => group.Tunnels.Length > 0)
                .Select(group =>
                    (Messages.Format(group.Text, Lines(group.Tunnels)), group.IsWarning)
                ),
        ];
    }

    private static string Lines(TunnelResult[] tunnels)
    {
        var lines = tunnels.Take(Most).Select(Line);
        return string.Join(
            '\n',
            tunnels.Length > Most
                ? lines.Append(Messages.Format(UiText.ListMore, tunnels.Length - Most))
                : lines
        );
    }

    private static string Line(TunnelResult tunnel)
    {
        var forward = tunnel.Forward;
        var listening = Clean(
            tunnel.Listening is { } addresses
                ? Listening(addresses)
                : Address(forward.Bind ?? SshListen.Local, forward.Port)
        );
        return forward.Kind == ConfigForwardKind.Dynamic
            ? Messages.Format(UiText.TunnelDynamic, listening)
            : Messages.Format(
                forward.Kind == ConfigForwardKind.Local ? UiText.TunnelLocal : UiText.TunnelRemote,
                listening,
                Clean(Address(forward.Host!, forward.HostPort))
            );
    }

    /// <summary>
    /// Names the addresses, with the port in use. Two that belong together read as in the configuration file. A tunnel
    /// without its IPv6 address shows the IPv4 address.
    /// </summary>
    private static string Listening(IReadOnlyList<EndPoint> addresses)
    {
        return addresses switch
        {
            [IPEndPoint { Port: var port }, IPEndPoint]
                when Has(IPAddress.Any, IPAddress.IPv6Any) => Address(SshListen.Every, port),
            [IPEndPoint { Port: var port }, IPEndPoint]
                when Has(IPAddress.Loopback, IPAddress.IPv6Loopback) => Address(
                SshListen.Local,
                port
            ),
            _ => string.Join(", ", addresses.Select(Text)),
        };

        bool Has(params IPAddress[] both) =>
            both.All(one => addresses.Any(each => ((IPEndPoint)each).Address.Equals(one)));
    }

    /// <summary>The text of a <see cref="DnsEndPoint"/> also has its family.</summary>
    private static string Text(EndPoint listening) =>
        listening is DnsEndPoint { Host: var host, Port: var port }
            ? Address(host, port)
            : $"{listening}";

    private static string Address(string host, int port) =>
        host.Contains(':', StringComparison.Ordinal) ? $"[{host}]:{port}" : $"{host}:{port}";

    private static string Clean(string text) => HostText.Clean(text, new(HostTextLength.Name));
}
