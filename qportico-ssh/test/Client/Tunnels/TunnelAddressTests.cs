using System.Net;
using System.Net.Sockets;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Tunnels;

/// <summary>
/// Tunnels at several addresses of this computer, with real sockets. Runs alone, as <see cref="AddressReuseTests"/>
/// says: a closed address must be free at once.
/// </summary>
[Collection(nameof(AddressReuseTests))]
public sealed class TunnelAddressTests : IAsyncDisposable
{
    private static readonly DnsEndPoint _local = new(SshListen.Local, 0);

    private readonly TestLog _log = new();
    private readonly TestWorkers _workers;
    private readonly CancellationTokenSource _closed = new();
    private readonly EchoServer _echo = new();

    public TunnelAddressTests() => _workers = new TestWorkers(_log);

    public async ValueTask DisposeAsync()
    {
        await _workers.DisposeAsync();
        await _echo.DisposeAsync();
        _closed.Dispose();
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public async Task Localhost_is_reached_at_both_addresses(string address)
    {
        IPv6.SkipWhereMissing();
        await using var tunnel = await OpenAsync(Create(), _local);
        var port = TunnelClient.PortOf(tunnel);
        Assert.Equal([$"127.0.0.1:{port}", $"[::1]:{port}"], tunnel.Listening.Select(e => $"{e}"));

        using var client = await TunnelClient.ReachAsync(tunnel, IPAddress.Parse(address));

        Assert.Equal("text" + EchoServer.Goodbye, await TunnelClient.TalkAsync(client));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public async Task Every_address_includes_both_families(string address)
    {
        SkipWhereWindowsAsks();
        IPv6.SkipWhereMissing();
        await using var tunnel = await OpenAsync(Create(), new DnsEndPoint(SshListen.Every, 0));
        var port = TunnelClient.PortOf(tunnel);
        Assert.Equal([$"0.0.0.0:{port}", $"[::]:{port}"], tunnel.Listening.Select(e => $"{e}"));

        using var client = await TunnelClient.ReachAsync(tunnel, IPAddress.Parse(address));

        Assert.Equal("text" + EchoServer.Goodbye, await TunnelClient.TalkAsync(client));
    }

    /// <summary>Another program holds the port at one address, for itself or for every address.</summary>
    [Theory]
    [InlineData("localhost", "127.0.0.1")]
    [InlineData("localhost", "::1")]
    [InlineData("*", "127.0.0.1")]
    [InlineData("*", "::1")]
    public async Task An_address_in_use_fails_the_tunnel_and_frees_the_other(
        string host,
        string used
    )
    {
        if (host == SshListen.Every)
        {
            SkipWhereWindowsAsks();
        }
        IPv6.SkipWhereMissing();
        using var other = await UnusedPort.OpenAsync(port =>
        {
            var listener = new TcpListener(IPAddress.Parse(used), port);
            listener.Start();
            return Task.FromResult(listener);
        });
        var usedPort = ((IPEndPoint)other.LocalEndpoint).Port;
        var tunnels = Create();

        var e = await Assert.ThrowsAsync<SshException>(() =>
            OpenAsync(tunnels, new DnsEndPoint(host, usedPort))
        );

        Assert.Equal(SshFailure.AddressUnavailable, e.Failure);
        other.Stop();
        await using var tunnel = await OpenAsync(tunnels, new DnsEndPoint(host, usedPort));
        Assert.Equal(2, tunnel.Listening.Count);
    }

    [Fact]
    public async Task The_limit_counts_the_connections_at_both_addresses()
    {
        IPv6.SkipWhereMissing();
        await using var tunnel = await OpenAsync(Create(connections: 2), _local);
        using var first = await TunnelClient.ReachAsync(tunnel, IPAddress.Loopback);
        using var second = await TunnelClient.ReachAsync(tunnel, IPAddress.IPv6Loopback);
        await Wait.Until(() => ((Tunnel)tunnel).Open == 2);

        foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            await RefusedAsync(tunnel, address);
        }

        Assert.Equal("text" + EchoServer.Goodbye, await TunnelClient.TalkAsync(first));
        Assert.Equal("text" + EchoServer.Goodbye, await TunnelClient.TalkAsync(second));
    }

    [Fact]
    public async Task Closing_it_frees_both_addresses_and_ends_their_connections()
    {
        IPv6.SkipWhereMissing();
        var tunnels = Create();
        var tunnel = await UnusedPort.OpenAsync(each =>
            OpenAsync(tunnels, new DnsEndPoint(SshListen.Local, each))
        );
        var port = TunnelClient.PortOf(tunnel);
        using var first = await TunnelClient.ReachAsync(tunnel, IPAddress.Loopback);
        using var second = await TunnelClient.ReachAsync(tunnel, IPAddress.IPv6Loopback);

        await tunnel.DisposeAsync().AsTask().Bounded();

        await TunnelClient.EndedAsync(first);
        await TunnelClient.EndedAsync(second);
        foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            using var client = new Socket(SocketType.Stream, ProtocolType.Tcp);
            await Assert.ThrowsAsync<SocketException>(() =>
                client.ConnectAsync(address, port, CancellationToken.None).AsTask().Bounded()
            );
        }
    }

    /// <summary>The name of this computer, as its own system answers it.</summary>
    [Fact]
    public async Task The_addresses_of_this_computer_are_known()
    {
        var own = new LocalEntrances(_log, TimeProvider.System).Own().ToList();

        Assert.Contains(IPAddress.Loopback, own);
        var entrances = new LocalEntrances(_log, TimeProvider.System)
        {
            Resolve = (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback]),
        };
        using var entrance = await entrances.OpenAsync(
            new DnsEndPoint("mock.example", 0),
            CancellationToken.None
        );
        Assert.Single(entrance.Listening);
    }

    [Fact]
    public async Task The_end_of_the_connection_ends_a_look_up()
    {
        var tunnels = new TunnelSet(
            new SshTunnelLimits(),
            _log,
            _workers.Workers,
            TimeProvider.System,
            _closed.Token
        )
        {
            Entrances = new LocalEntrances(_log, TimeProvider.System)
            {
                Resolve = (_, _) => new TaskCompletionSource<IPAddress[]>().Task,
            },
        };
        var opening = OpenAsync(tunnels, new DnsEndPoint("mock.example", 0));

        await _closed.CancelAsync();

        var e = await Assert.ThrowsAsync<SshException>(() => opening.Bounded());
        Assert.Equal(SshFailure.ConnectionLost, e.Failure);
    }

    private static void SkipWhereWindowsAsks() =>
        Assert.SkipWhen(
            OperatingSystem.IsWindows()
                && Environment.GetEnvironmentVariable("QPORTICO_TEST_ALL_ADDRESSES") != "1",
            "Windows would ask to add a firewall rule. Set QPORTICO_TEST_ALL_ADDRESSES=1 to run it."
        );

    /// <summary>A full tunnel resets a client, some before they have seen that they are connected.</summary>
    private static async Task RefusedAsync(ISshTunnel tunnel, IPAddress address)
    {
        try
        {
            using var client = await TunnelClient.ReachAsync(tunnel, address);
            await TunnelClient.EndedAsync(client);
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionReset)
        {
            // Refused already.
        }
    }

    private TunnelSet Create(int connections = 16) =>
        new(
            new SshTunnelLimits { Connections = connections },
            _log,
            _workers.Workers,
            TimeProvider.System,
            _closed.Token
        );

    private Task<ISshTunnel> OpenAsync(TunnelSet tunnels, DnsEndPoint listen) =>
        tunnels.OpenLocalAsync(
            listen,
            _echo.Address,
            (_, _, _, cancel) => SocketLink.ConnectAsync(_echo.Address, cancel),
            CancellationToken.None
        );
}
