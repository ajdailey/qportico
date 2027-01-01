using System.Net;
using QPortico.Core.Terminal;

namespace QPortico.Core.Ssh;

/// <summary>Opens SSH connections.</summary>
public interface ISshConnector
{
    /// <summary>
    /// Connects and logs in. A host key that differs from the known one of its type, or that is
    /// revoked, ends the attempt without a question.
    /// </summary>
    /// <param name="target">The host and how to log in.</param>
    /// <param name="questions">Answers what only the user can.</param>
    /// <param name="cancel">Ends the attempt.</param>
    /// <exception cref="SshException">The connection or login failed.</exception>
    /// <exception cref="OperationCanceledException">The attempt was canceled.</exception>
    Task<ISshConnection> ConnectAsync(
        SshTarget target,
        ISshQuestions questions,
        CancellationToken cancel
    );
}

/// <summary>
/// One login on a host. It carries any number of shells, commands and tunnels at a time, and closing
/// one leaves the others open. Callable from any thread. Disposing it ends all of them.
/// </summary>
public interface ISshConnection : IAsyncDisposable
{
    /// <summary>What protects the connection.</summary>
    SshProtection Protection { get; }

    /// <summary>Canceled once the connection has ended, for whatever reason.</summary>
    CancellationToken Closed { get; }

    /// <summary>
    /// Starts the user's shell, or <see cref="SshTarget.StartCommand"/> in its place, in a terminal.
    /// </summary>
    /// <param name="terminalType">The value of <c>TERM</c>.</param>
    /// <param name="size">The size of the screen.</param>
    /// <param name="cancel">Ends the attempt.</param>
    /// <exception cref="SshException">The host refused it or the connection was lost.</exception>
    Task<ITerminalChannel> OpenShellAsync(
        string terminalType,
        TerminalSize size,
        CancellationToken cancel
    );

    /// <summary>Starts the user's shell in a terminal whose size in pixels is known.</summary>
    /// <param name="terminalType">The value of <c>TERM</c>.</param>
    /// <param name="size">The size of the screen in cells.</param>
    /// <param name="cell">The size of a cell, as in <see cref="ITerminalChannel.Resize(TerminalSize, CellPixels)"/>.</param>
    /// <param name="cancel">Ends the attempt.</param>
    /// <exception cref="SshException">The host refused it or the connection was lost.</exception>
    Task<ITerminalChannel> OpenShellAsync(
        string terminalType,
        TerminalSize size,
        CellPixels cell,
        CancellationToken cancel
    );

    /// <summary>Starts a command without a terminal.</summary>
    /// <param name="command">The command line, as the remote shell reads it.</param>
    /// <param name="cancel">Ends the attempt.</param>
    /// <exception cref="SshException">The host refused it or the connection was lost.</exception>
    Task<ISshCommand> StartCommandAsync(string command, CancellationToken cancel);

    /// <summary>
    /// Forwards connections made to this computer to an address the host reaches. The tunnel listens at every address
    /// its host stands for, or does not open. On a computer without IPv6, <see cref="SshListen.Local"/> and
    /// <see cref="SshListen.Every"/> stand for the IPv4 address alone.
    /// </summary>
    /// <param name="listen">
    /// A host of <see cref="SshListen"/>, an address, or a name that has only addresses of this computer; port 0 picks
    /// a free one, the same for all addresses.
    /// </param>
    /// <param name="target">The address, as the host resolves it.</param>
    /// <param name="cancel">Ends the attempt.</param>
    /// <exception cref="SshException">An address cannot be used or the connection was lost.</exception>
    Task<ISshTunnel> OpenLocalTunnelAsync(
        DnsEndPoint listen,
        DnsEndPoint target,
        CancellationToken cancel
    );

    /// <summary>Forwards connections made to the host to an address this computer reaches.</summary>
    /// <param name="listen">
    /// A host of <see cref="SshListen"/>, or an address or name as the host understands it; port 0 lets the host pick one.
    /// </param>
    /// <param name="target">The address, as this computer resolves it.</param>
    /// <param name="cancel">Ends the attempt.</param>
    /// <exception cref="SshException">The host refused it or the connection was lost.</exception>
    Task<ISshTunnel> OpenRemoteTunnelAsync(
        DnsEndPoint listen,
        DnsEndPoint target,
        CancellationToken cancel
    );

    /// <summary>Serves a SOCKS proxy on this computer whose connections the host makes.</summary>
    /// <param name="listen">As for <see cref="OpenLocalTunnelAsync"/>.</param>
    /// <param name="cancel">Ends the attempt.</param>
    /// <exception cref="SshException">An address cannot be used or the connection was lost.</exception>
    Task<ISshTunnel> OpenProxyTunnelAsync(DnsEndPoint listen, CancellationToken cancel);
}

/// <summary>A command running on the host. Disposing it closes its channel.</summary>
public interface ISshCommand : IAsyncDisposable
{
    /// <summary>Reads its output or error text as it arrives.</summary>
    /// <param name="buffer">Receives the bytes.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <returns>The number of bytes, 0 once both have ended, and whether it is error text.</returns>
    /// <exception cref="IOException">The connection was lost.</exception>
    ValueTask<(int Count, bool IsError)> ReadAsync(Memory<byte> buffer, CancellationToken cancel);

    /// <summary>Sends input.</summary>
    /// <param name="data">The bytes.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <exception cref="IOException">The command has ended or the connection was lost.</exception>
    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancel);

    /// <summary>Ends the input.</summary>
    void CloseInput();

    /// <summary>Waits for the command to stop; read its output to the end first.</summary>
    /// <param name="cancel">Ends the wait.</param>
    /// <returns>How it stopped, or null when the host does not say.</returns>
    /// <exception cref="IOException">The connection was lost first.</exception>
    Task<ProgramExit?> WaitForExitAsync(CancellationToken cancel);
}

/// <summary>A tunnel. Disposing it stops it and closes its connections.</summary>
public interface ISshTunnel : IAsyncDisposable
{
    /// <summary>
    /// Where it accepts connections, with the port in use: each <see cref="IPEndPoint"/> on this computer, or the one
    /// <see cref="DnsEndPoint"/> that the host was asked for.
    /// </summary>
    IReadOnlyList<EndPoint> Listening { get; }

    /// <summary>Canceled once the tunnel has stopped, for whatever reason.</summary>
    CancellationToken Stopped { get; }
}
