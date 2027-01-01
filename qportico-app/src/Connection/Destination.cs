using System.Globalization;
using System.Net;
using QPortico.Core.Ssh;
using QPortico.Core.Util;

namespace QPortico.App.Connection;

/// <summary>A host, and the user and port to use there. As typed, or as <see cref="TargetBuilder"/> found them.</summary>
/// <param name="Host">The host name or address; an IPv6 address without brackets.</param>
/// <param name="User">The user name; null when nobody typed one.</param>
/// <param name="Port">The port; null when nobody typed one.</param>
public sealed record Destination(string Host, string? User, int? Port = null)
{
    /// <summary>
    /// Reads <c>[user@]host[:port]</c>. As with the ssh command, the last <c>@</c> ends the user
    /// name. An IPv6 address needs brackets when a port follows.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The destination, or null when the text is not one.</returns>
    public static Destination? Parse(string text)
    {
        var at = text.LastIndexOf('@');
        var user = at < 0 ? null : text[..at];
        var host = text[(at + 1)..];
        int? port = null;
        var bracket = host.StartsWith('[') ? host.IndexOf(']', StringComparison.Ordinal) : -1;
        var colon = host.LastIndexOf(':');
        // More than one colon without brackets is an IPv6 address.
        if (
            colon > bracket
            && (bracket > 0 || host.IndexOf(':', StringComparison.Ordinal) == colon)
        )
        {
            port = ParsePort(host[(colon + 1)..]);
            if (port is null)
            {
                return null;
            }
            host = host[..colon];
        }
        if (host.StartsWith('['))
        {
            if (!host.EndsWith(']') || !HostName.IsIPv6(host[1..^1]))
            {
                return null;
            }
            host = host[1..^1];
        }
        return IsHost(host) && (user is null || IsUser(user))
            ? new Destination(host, user, port)
            : null;
    }

    /// <summary>Names a target, such as a jump host.</summary>
    public static Destination Of(SshTarget target) => new(target.Host, target.User, target.Port);

    /// <summary>Returns the port a text names, or null.</summary>
    /// <param name="text">The text.</param>
    public static int? ParsePort(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
        && IsPort(port)
            ? port
            : null;

    /// <summary>Reports whether a number is a port.</summary>
    public static bool IsPort(int number) => number is > 0 and <= IPEndPoint.MaxPort;

    /// <inheritdoc cref="HostName.IsUser"/>
    public static bool IsUser(string user) => HostName.IsUser(user);

    /// <inheritdoc cref="HostName.IsHost"/>
    public static bool IsHost(string host) => HostName.IsHost(host);

    /// <summary>
    /// Names the destination as <see cref="Parse"/> reads it, without the default port. Titles and questions show it,
    /// and a configuration file can have named the user, so it is cleaned.
    /// </summary>
    public override string ToString() => (User is null ? "" : Clean(User) + "@") + Address;

    /// <summary>
    /// The same without the user, for the log: in <c>name:password@host</c> the user name holds a password.
    /// </summary>
    public string Address
    {
        get
        {
            var isUsual = Port is null or SshTarget.DefaultPort;
            var host =
                isUsual ? Host
                : Host.Contains(':', StringComparison.Ordinal) ? $"[{Host}]"
                : Host;
            var port = isUsual ? "" : string.Create(CultureInfo.InvariantCulture, $":{Port}");
            return Clean(host) + port;
        }
    }

    private static string Clean(string text) =>
        HostText.Clean(text, new(HostTextLength.Name, Replacement: '_'));
}
