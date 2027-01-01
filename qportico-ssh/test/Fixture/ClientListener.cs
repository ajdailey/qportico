using System.Net.Sockets;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>Accepts the clients of a server of the tests.</summary>
internal static class ClientListener
{
    /// <summary>
    /// The next client, or null when the listener has stopped. On Windows a client that resets at once fails the accept
    /// that waits for it. That is no reason to stop: later clients would connect, and nobody would answer them.
    /// </summary>
    /// <param name="listener">The listener.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <exception cref="OperationCanceledException">Canceled.</exception>
    internal static async Task<TcpClient?> NextAsync(
        TcpListener listener,
        CancellationToken cancel = default
    )
    {
        while (true)
        {
            try
            {
                return await listener.AcceptTcpClientAsync(cancel);
            }
            catch (SocketException e)
                when (e.SocketErrorCode
                        is SocketError.ConnectionReset
                            or SocketError.ConnectionAborted
                )
            {
                // This client has gone. A stopped listener gives another error at the next accept.
            }
            catch (Exception e) when (e is SocketException or InvalidOperationException)
            {
                // Stopped, during an accept or between two.
                return null;
            }
        }
    }
}
