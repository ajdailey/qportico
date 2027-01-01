using System.Net;
using System.Net.Sockets;
using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Tunnels;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>Opens tunnels of each kind and uses them: local, remote and proxy, the last with each SOCKS version.</summary>
internal static class TunnelClient
{
    internal static readonly DnsEndPoint AnyPort = new("127.0.0.1", 0);

    /// <summary>For a client that sends no request.</summary>
    private static readonly DnsEndPoint _any = new("any", 1);

    internal static Task<ISshTunnel> OpenAsync(
        ISshConnection connection,
        string kind,
        DnsEndPoint target
    ) =>
        kind switch
        {
            "local" => connection.OpenLocalTunnelAsync(AnyPort, target, CancellationToken.None),
            "proxy" or "proxy4" or "proxy4a" => connection.OpenProxyTunnelAsync(
                AnyPort,
                CancellationToken.None
            ),
            _ => connection.OpenRemoteTunnelAsync(
                new DnsEndPoint("127.0.0.1", 0),
                target,
                CancellationToken.None
            ),
        };

    /// <summary>Connects through a tunnel, for a proxy with the target's name.</summary>
    internal static async Task<TcpClient> DialAsync(
        ISshTunnel tunnel,
        string kind,
        DnsEndPoint target,
        bool refused = false
    )
    {
        var client = await AskAsync(tunnel, kind, target);
        if (kind.StartsWith("proxy", StringComparison.Ordinal))
        {
            // The length of the answer, and the place and value of its result.
            var (length, place, result) =
                kind == "proxy" ? (12, 3, refused ? 5 : 0) : (8, 1, refused ? 91 : 90);
            var answer = new byte[length];
            await client
                .GetStream()
                .ReadExactlyAsync(answer, CancellationToken.None)
                .AsTask()
                .Bounded();
            Assert.Equal(result, answer[place]);
        }
        return client;
    }

    /// <summary>Connects to a tunnel and sends the request of a proxy, without waiting for the answer.</summary>
    internal static async Task<TcpClient> AskAsync(
        ISshTunnel tunnel,
        string kind,
        DnsEndPoint target
    )
    {
        var client = await ReachAsync(tunnel);
        if (!kind.StartsWith("proxy", StringComparison.Ordinal))
        {
            return client;
        }
        try
        {
            var stream = client.GetStream();
            var name = Encoding.ASCII.GetBytes(target.Host);
            byte[] port = [(byte)(target.Port >> 8), (byte)target.Port];
            byte[] request = kind switch
            {
                "proxy4" => [4, 1, .. port, .. IPAddress.Parse(target.Host).GetAddressBytes(), 0],
                "proxy4a" => [4, 1, .. port, 0, 0, 0, 1, .. "me"u8, 0, .. name, 0],
                _ => [5, 1, 0, 5, 1, 0, 3, (byte)name.Length, .. name, .. port],
            };
            await stream.WriteAsync(request, CancellationToken.None);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The same for a tunnel that may be full. Its reset can come before the client has seen that it is connected.
    /// </summary>
    /// <returns>Null when the tunnel has refused the client already.</returns>
    internal static async Task<TcpClient?> TryAskAsync(
        ISshTunnel tunnel,
        string kind,
        DnsEndPoint target
    )
    {
        try
        {
            return await AskAsync(tunnel, kind, target);
        }
        catch (Exception e)
            when ((e as SocketException ?? e.InnerException as SocketException)?.SocketErrorCode
                    is SocketError.ConnectionReset
                        or SocketError.Shutdown
            )
        {
            // Refused, which the caller expects and learns from the result.
            return null;
        }
    }

    /// <summary>Connects through a tunnel that refuses this. A proxy must say so, a local tunnel resets.</summary>
    internal static async Task RefusedAsync(ISshTunnel tunnel, string kind, DnsEndPoint target)
    {
        if (kind == "local")
        {
            using var reset = await TryAskAsync(tunnel, kind, target);
            await (reset is null ? Task.CompletedTask : EndedAsync(reset));
            return;
        }
        using var client = await DialAsync(tunnel, kind, target, refused: true);
        await EndedAsync(client);
    }

    /// <summary>The port of a tunnel, the same at each of its addresses.</summary>
    internal static int PortOf(ISshTunnel tunnel) =>
        Assert.Single(
            tunnel
                .Listening.Select(each =>
                    each is IPEndPoint local ? local.Port : ((DnsEndPoint)each).Port
                )
                .Distinct()
        );

    internal static Task<TcpClient> ReachAsync(ISshTunnel tunnel) =>
        ReachAsync(tunnel, IPAddress.Loopback);

    /// <summary>Connects to a tunnel at one address.</summary>
    internal static async Task<TcpClient> ReachAsync(ISshTunnel tunnel, IPAddress address)
    {
        var client = new TcpClient(address.AddressFamily);
        try
        {
            await client.ConnectAsync(address, PortOf(tunnel));
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>A program and the tunnel's side of its connection, without a tunnel.</summary>
    internal static async Task<(TcpClient Client, SocketLink Near)> PairAsync()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, CancellationToken.None);
            return (
                client,
                new SocketLink(await listener.AcceptSocketAsync(CancellationToken.None))
            );
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>Sends a text, ends the output and reads the rest.</summary>
    internal static async Task<string> TalkAsync(TcpClient client)
    {
        var stream = client.GetStream();
        await stream.WriteAsync("text"u8.ToArray(), CancellationToken.None);
        client.Client.Shutdown(SocketShutdown.Send);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(CancellationToken.None).Bounded();
    }

    /// <summary>Waits for the end of a read, which must be a reset and not an end in order.</summary>
    internal static async Task ResetAsync(Task<int> reading)
    {
        var e = await Assert.ThrowsAsync<IOException>(() => reading.Bounded());
        Assert.Equal(
            SocketError.ConnectionReset,
            Assert.IsType<SocketException>(e.InnerException).SocketErrorCode
        );
    }

    /// <summary>
    /// Connects to a full tunnel until it takes a client. The clock moves on after a refusal, once the tunnel has
    /// noticed what makes a connection give way. Before that it could run until new keys are due.
    /// </summary>
    /// <param name="tunnel">The tunnel.</param>
    /// <param name="time">Its clock.</param>
    /// <param name="read">Reads what the other side gets once a client is taken.</param>
    internal static async Task ReplaceAsync(ISshTunnel tunnel, ManualTime time, Func<Task> read)
    {
        var taken = read();
        while (!taken.IsCompleted)
        {
            using var next = await TryAskAsync(tunnel, "local", _any);
            await Task.WhenAny(taken, next is null ? Task.CompletedTask : EndedAsync(next))
                .Bounded();
            await Wait.Until(() =>
                taken.IsCompleted
                || ((Tunnel)tunnel).Places.Any(each => each.SilentSince is not null)
            );
            if (!taken.IsCompleted)
            {
                time.Advance(Tunnel.LeastSilence);
            }
        }
        await taken;
    }

    /// <summary>Lets the time pass after which half-closed connections give way.</summary>
    /// <param name="tunnel">The tunnel.</param>
    /// <param name="time">Its clock.</param>
    /// <param name="count">The connections that are half closed, or are about to be.</param>
    internal static async Task FallSilentAsync(ISshTunnel tunnel, ManualTime time, int count = 1)
    {
        await Wait.Until(() => ((Tunnel)tunnel).Places.Count(each => each.IsHalfClosed) >= count);
        time.Advance(Tunnel.LeastSilence);
    }

    /// <summary>Waits until a tunnel has closed a client. A proxy can have answered before.</summary>
    internal static async Task ClosedAsync(TcpClient client)
    {
        try
        {
            await client.GetStream().CopyToAsync(Stream.Null, CancellationToken.None).Bounded();
        }
        catch (IOException)
        {
            // A reset.
        }
    }

    /// <summary>Waits until the other side has closed, in order or not.</summary>
    internal static Task EndedAsync(TcpClient client) => EndedAsync(client.GetStream());

    /// <summary>The same for a client that has ended its data, which gives no stream any more.</summary>
    internal static async Task EndedAsync(NetworkStream stream)
    {
        try
        {
            Assert.Equal(
                0,
                await stream.ReadAsync(new byte[1], CancellationToken.None).AsTask().Bounded()
            );
        }
        catch (IOException)
        {
            // A reset.
        }
    }
}
