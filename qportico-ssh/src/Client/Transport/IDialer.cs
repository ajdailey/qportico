using System.Net;
using QPortico.Core.Ssh;

namespace QPortico.Ssh.Client.Transport;

/// <summary>
/// Makes the connection the client runs over. A proxy, a local program or another host is one more
/// implementation; one that has to ask the user gets the login's timer and questions in its
/// constructor. One login can connect twice, the second time after the first connection was closed.
/// </summary>
internal interface IDialer
{
    /// <summary>Connects.</summary>
    /// <param name="host">The name or address, as the user gave it.</param>
    /// <param name="port">The port.</param>
    /// <param name="left">The time left for the login.</param>
    /// <param name="cancel">Ends the attempt, also when the time is up.</param>
    /// <exception cref="SshException">There is no connection.</exception>
    Task<Dialed> DialAsync(string host, int port, TimeSpan left, CancellationToken cancel);
}

/// <summary>A connection to a host.</summary>
/// <param name="Stream">
/// Carries the bytes; the caller disposes it, which ends the connection and every read and write
/// that waits. A read need not support a cancel.
/// </param>
/// <param name="Route">Where it goes, for the log and the user, such as an address.</param>
/// <param name="Peer">
/// The host's own address; null when something in between makes the connection, so that it is not
/// known.
/// </param>
internal sealed record Dialed(Stream Stream, string Route, IPEndPoint? Peer);
