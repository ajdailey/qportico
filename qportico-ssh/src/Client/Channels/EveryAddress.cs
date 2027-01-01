using System.Net;
using QPortico.Core.Ssh;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// Translates <see cref="SshListen.Every"/> for the host. RFC 4254 Sec 7.1 has the empty name for the addresses of every
/// family, and <c>0.0.0.0</c> for those of IPv4 alone.
/// </summary>
internal static class EveryAddress
{
    /// <summary>The address as the host is asked for it.</summary>
    internal static string Asked(string host) => host == SshListen.Every ? "" : host;

    /// <summary>The address as <see cref="ISshTunnel.Listening"/> has it.</summary>
    /// <param name="asked">What <see cref="Asked"/> returned.</param>
    /// <param name="port">The port.</param>
    internal static DnsEndPoint Shown(string asked, int port) =>
        new(asked.Length == 0 ? SshListen.Every : asked, port);
}
