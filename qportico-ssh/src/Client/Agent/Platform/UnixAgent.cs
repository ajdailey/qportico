using System.Net.Sockets;
using QPortico.Core.Util.Os;

namespace QPortico.Ssh.Client.Agent.Platform;

/// <summary>
/// An agent on a Unix socket. Another account can have put one at the path, and it would learn the user's
/// keys and hosts, so the account at the other end is checked before anything is sent.
/// </summary>
/// <param name="path">The socket.</param>
/// <param name="os">Tells who is at the other end.</param>
internal sealed class UnixAgent(string path, OsTraits os) : IAgentEndpoint
{
    public string Name => path;

    public async Task<Stream> OpenAsync(CancellationToken cancel)
    {
#pragma warning disable CA2000 // The stream owns it, or the catch below disposes it.
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
#pragma warning restore CA2000
        try
        {
            await socket
                .ConnectAsync(new UnixDomainSocketEndPoint(path), cancel)
                .ConfigureAwait(false);
            if (!os.IsOwnPeer(socket))
            {
                throw new IOException($"The socket {path} belongs to another account.");
            }
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch (Exception e)
        {
            socket.Dispose();
            // A path can be too long for the system, which is an argument's fault to .NET.
            if (e is SocketException or ArgumentException)
            {
                throw new IOException(e.Message, e);
            }
            throw;
        }
    }
}
