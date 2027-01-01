using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Microsoft.DevTunnels.Ssh;
using Microsoft.DevTunnels.Ssh.Events;
using Microsoft.DevTunnels.Ssh.Messages;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>
/// The host's side of tunnels. The server library's own service accepts a connection before it knows
/// whether the target answers, and ends both directions together; a real host does neither.
/// </summary>
/// <param name="session">The client.</param>
/// <param name="behavior">What the host allows, and the names it knows.</param>
/// <param name="targets">Learns where the client wants to go.</param>
internal sealed class HostTunnels(
    SshServerSession session,
    HostBehavior behavior,
    ConcurrentQueue<string> targets
) : IAsyncDisposable
{
    /// <summary>
    /// Set on a refused channel: the server library would close it after the refusal, for a channel
    /// that does not exist, and a client ends the connection for that.
    /// </summary>
    private static readonly FieldInfo _remoteClosed = typeof(SshChannel).GetField(
        "remoteClosed",
        BindingFlags.Instance | BindingFlags.NonPublic
    )!;

    private readonly ConcurrentDictionary<uint, TcpListener> _listeners = [];
    private readonly ConcurrentBag<Task> _running = [];
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Starts or stops listening for the client.</summary>
    internal void OnRequest(object? sender, SshRequestEventArgs<SessionRequestMessage> e)
    {
        if (
            behavior.RefuseListening
            || e.RequestType is not ("tcpip-forward" or "cancel-tcpip-forward")
        )
        {
            return;
        }
        var request = e.Request.ConvertTo<PortForwardRequestMessage>();
        if (e.RequestType != "tcpip-forward")
        {
            Assert.True(_listeners.TryRemove(request.Port, out var stopped));
            stopped.Dispose();
            e.IsAuthorized = true;
            return;
        }
        var address = request.AddressToBind!;
        var listener = new TcpListener(IPAddress.Parse(address), (int)request.Port);
        listener.Start();
        var port = (uint)((IPEndPoint)listener.LocalEndpoint).Port;
        _listeners[port] = listener;
        e.ResponseTask = Task.FromResult<SshMessage>(new PortForwardSuccessMessage { Port = port });
        e.ResponseContinuation = _ =>
        {
#pragma warning disable CA2025 // Closing the listener is what ends the loop.
            _running.Add(AcceptAsync(listener, address, port));
#pragma warning restore CA2025
            return Task.CompletedTask;
        };
    }

    /// <summary>Connects to where the client asks.</summary>
    internal async Task<ChannelMessage> ConnectAsync(SshChannelOpeningEventArgs e)
    {
        var request = e.Request.ConvertTo<PortForwardChannelOpenMessage>();
        var client = new TcpClient();
        try
        {
            targets.Enqueue($"{request.Host}:{request.Port}");
            if (behavior.Names.TryGetValue(request.Host, out var port))
            {
                await client.ConnectAsync(IPAddress.Loopback, port);
            }
            else
            {
                await client.ConnectAsync(request.Host, (int)request.Port);
            }
        }
        catch (SocketException refused)
        {
            client.Dispose();
            _remoteClosed.SetValue(e.Channel, true);
            return new ChannelOpenFailureMessage
            {
                ReasonCode = SshChannelOpenFailureReason.ConnectFailed,
                Description = refused.Message,
            };
        }
#pragma warning disable CA2025 // RelayAsync disposes both.
        _running.Add(RelayAsync(client, new SshStream(e.Channel)));
#pragma warning restore CA2025
        return new ChannelOpenConfirmationMessage();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var listener in _listeners.Values)
        {
            listener.Stop();
        }
        await _stop.CancelAsync();
        await Task.WhenAll(_running).Bounded();
        _stop.Dispose();
    }

    private async Task AcceptAsync(TcpListener listener, string address, uint port)
    {
        while (await ClientListener.NextAsync(listener) is { } client)
        {
            var open = new PortForwardChannelOpenMessage
            {
                ChannelType = "forwarded-tcpip",
                Host = address,
                Port = port,
                OriginatorIPAddress = "127.0.0.1",
                OriginatorPort = (uint)((IPEndPoint)client.Client.RemoteEndPoint!).Port,
            };
            try
            {
                var channel = await session.OpenChannelAsync(open, null, CancellationToken.None);
#pragma warning disable CA2025 // RelayAsync disposes both.
                _running.Add(RelayAsync(client, new SshStream(channel)));
#pragma warning restore CA2025
            }
            catch (Exception e) when (e is SshChannelException or ObjectDisposedException)
            {
                client.Dispose();
            }
        }
    }

    private async Task RelayAsync(TcpClient client, SshStream channel)
    {
        // The library lets a write wait for the window of a channel that is closed. Data to read can still be
        // there then.
#pragma warning disable CA2000 // The library can still raise the event when this method ends.
        var closed = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
#pragma warning restore CA2000
        channel.Channel.Closed += OnClosed;
        // A disposed client gives neither.
        var socket = client.Client;
        var stream = client.GetStream();
        using (client)
        await using (channel)
        {
            await Task.WhenAll(
                CopyAsync(
                    stream,
                    channel,
                    () => channel.Channel.SendAsync(default, default),
                    closed.Token
                ),
                CopyAsync(channel, stream, () => ShutdownAsync(socket), _stop.Token)
            );
        }
        channel.Channel.Closed -= OnClosed;

        void OnClosed(object? sender, SshChannelClosedEventArgs e) => closed.Cancel();

        async Task CopyAsync(Stream from, Stream to, Func<Task> end, CancellationToken stop)
        {
            try
            {
                await from.CopyToAsync(to, stop);
                await end();
            }
            catch (Exception e)
                when (e
                        is IOException
                            or SocketException
                            or ObjectDisposedException
                            or InvalidOperationException
                            or SshChannelException
                            or SshConnectionException
                            or OperationCanceledException
                    // The library sends with a cipher that the end of its session has freed.
                    || (e is NullReferenceException && session.IsClosed)
                )
            {
                client.Dispose();
                await channel.DisposeAsync();
            }
        }
    }

    private static Task ShutdownAsync(Socket socket)
    {
        socket.Shutdown(SocketShutdown.Send);
        return Task.CompletedTask;
    }
}
