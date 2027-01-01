using System.Net;
using System.Net.Sockets;

namespace QPortico.Ssh.Client.Tunnels;

/// <summary>
/// One side of a tunneled connection. Its stream fails with an <see cref="IOException"/>, a
/// <see cref="SocketException"/> or an <see cref="ObjectDisposedException"/> only.
/// </summary>
internal abstract class Link(Stream stream) : IDisposable
{
    internal Stream Stream => stream;

    /// <summary>The program that connected; null when this side was not accepted on this computer.</summary>
    internal IPEndPoint? Origin { get; init; }

    /// <summary>
    /// Tells the side that asked for the connection that the other side is reached. Until then, disposing the link
    /// refuses the connection where the protocol can say so.
    /// </summary>
    internal virtual void Accept() { }

    /// <summary>
    /// Waits for what the far side does first, and takes nothing from the stream, which nobody reads meanwhile. A
    /// link that cannot tell waits for the cancel.
    /// </summary>
    /// <exception cref="OperationCanceledException">Nothing has come yet.</exception>
    internal virtual async Task<FirstSign> FirstSignAsync(CancellationToken cancel)
    {
        await Task.Delay(Timeout.Infinite, cancel).ConfigureAwait(false);
        return FirstSign.Data;
    }

    /// <summary>Closes it because the tunnel is full.</summary>
    internal virtual void RefuseAsFull() => Dispose();

    /// <summary>Tells the far side that no more data comes.</summary>
    internal abstract void EndWriting();

    /// <summary>Closes it so that the far side sees a failure, where the protocol has one.</summary>
    internal virtual void Abort() => Dispose();

    public virtual void Dispose() => stream.Dispose();
}

/// <summary>A connection on this computer.</summary>
#pragma warning disable CA2000 // The link disposes its stream.
internal sealed class SocketLink(Socket socket) : Link(new NetworkStream(socket, ownsSocket: true))
#pragma warning restore CA2000
{
    /// <summary>Connects from this computer.</summary>
    /// <exception cref="SocketException">It cannot be reached.</exception>
    internal static async Task<Link> ConnectAsync(DnsEndPoint target, CancellationToken cancel)
    {
#pragma warning disable CA2000 // The returned link owns it.
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
#pragma warning restore CA2000
        try
        {
            await socket.ConnectAsync(target, cancel).ConfigureAwait(false);
            return new SocketLink(socket);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal override async Task<FirstSign> FirstSignAsync(CancellationToken cancel)
    {
        try
        {
            var count = await socket
                .ReceiveAsync(new byte[1], SocketFlags.Peek, cancel)
                .ConfigureAwait(false);
            return count == 0 ? FirstSign.End : FirstSign.Data;
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // Whatever the reason: the caller only has to know that nobody waits any more.
            return FirstSign.Gone;
        }
    }

    /// <summary>An end in order would look like an empty answer.</summary>
    internal override void RefuseAsFull() => Abort();

    internal override void EndWriting() => socket.Shutdown(SocketShutdown.Send);

    internal override void Abort()
    {
        try
        {
            // Resets the connection instead of ending it in order.
            socket.LingerState = new LingerOption(true, 0);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // Closed already.
        }
        // Before the stream, which would shut the socket down: the far side would then see an end in order.
        socket.Dispose();
        Dispose();
    }
}
