using System.Net;
using System.Net.Sockets;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

public sealed class DialerTests
{
    private static readonly TimeSpan _left = TimeSpan.FromSeconds(30);

    private static readonly IPAddress[] _three =
    [
        IPAddress.Parse("192.0.2.1"),
        IPAddress.Parse("2001:db8::2"),
        IPAddress.Parse("192.0.2.3"),
    ];

    private readonly ManualTime _time = new();
    private readonly List<string> _tried = [];

    [Fact]
    public async Task It_connects_to_a_listening_port()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var dialer = new Dialer(new TestLog(), TimeProvider.System);

        var dialed = await dialer
            .DialAsync("127.0.0.1", port, TestSettings.Bound, CancellationToken.None)
            .Bounded();

        await using var stream = dialed.Stream;
        using var accepted = await listener.AcceptSocketAsync(
            TestContext.Current.CancellationToken
        );
        Assert.Equal($"127.0.0.1:{port}", dialed.Route);
        Assert.Equal(new IPEndPoint(IPAddress.Loopback, port), dialed.Peer);
        await stream.WriteAsync((byte[])[7], TestContext.Current.CancellationToken);
        var received = new byte[1];
        await accepted
            .ReceiveAsync(received, TestContext.Current.CancellationToken)
            .AsTask()
            .Bounded();
        Assert.Equal(7, received[0]);
    }

    [Fact]
    public async Task The_addresses_are_tried_in_order_until_one_answers()
    {
        var dialer = Create(_three, (peer, _) =>
            peer.Address.Equals(_three[1])
                ? Task.FromResult(Stream.Null)
                : throw new SocketException((int)SocketError.ConnectionRefused)
        );

        var dialed = await dialer.DialAsync("mock", 2222, _left, CancellationToken.None);

        Assert.Equal(["192.0.2.1:2222", "[2001:db8::2]:2222"], _tried);
        Assert.Equal("[2001:db8::2]:2222", dialed.Route);
    }

    /// <summary>Each silent address gets its share of what is left, and the last one the rest.</summary>
    [Fact]
    public async Task A_silent_address_does_not_use_up_the_time_of_the_others()
    {
        using var started = new SemaphoreSlim(0);
        using var cancel = new CancellationTokenSource();
        var dialer = Create(_three, async (_, token) =>
        {
            started.Release();
            await Task.Delay(Timeout.Infinite, token);
            return Stream.Null;
        });
        var dialing = dialer.DialAsync("mock", 22, _left, cancel.Token);

        await WaitAsync();
        _time.Advance(TimeSpan.FromSeconds(9.9));
        Assert.Single(_tried);
        _time.Advance(TimeSpan.FromSeconds(0.1));
        await WaitAsync();
        _time.Advance(TimeSpan.FromSeconds(9.9));
        Assert.Equal(2, _tried.Count);
        _time.Advance(TimeSpan.FromSeconds(0.1));
        await WaitAsync();
        // Only the caller's token ends the last one, so it knows that the time is up.
        _time.Advance(TimeSpan.FromHours(1));
        Assert.False(dialing.IsCompleted);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dialing.Bounded());
        Assert.Equal(3, _tried.Count);

        async Task WaitAsync() =>
            Assert.True(
                await started.WaitAsync(TestSettings.Bound, TestContext.Current.CancellationToken)
            );
    }

    [Fact]
    public async Task A_cancel_tries_no_other_address()
    {
        using var cancel = new CancellationTokenSource();
        var dialer = Create(_three, async (_, _) =>
        {
            await cancel.CancelAsync();
            // Some systems report the end of a canceled connect this way.
            throw new SocketException((int)SocketError.OperationAborted);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            dialer.DialAsync("mock", 22, _left, cancel.Token)
        );

        Assert.Single(_tried);
    }

    [Fact]
    public async Task No_answer_anywhere_is_unreachable_with_the_last_reason()
    {
        var dialer = Create(_three, (_, _) =>
            throw new SocketException((int)SocketError.ConnectionRefused)
        );

        var failure = await Assert.ThrowsAsync<SshException>(() =>
            dialer.DialAsync("mock", 22, _left, CancellationToken.None)
        );

        Assert.Equal(SshFailure.Unreachable, failure.Failure);
        Assert.IsType<SocketException>(failure.InnerException);
        Assert.Equal(3, _tried.Count);
    }

    /// <summary>The system resolves an empty name to the addresses of this computer.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("mock")]
    public async Task A_name_without_an_address_is_unreachable(string name)
    {
        var dialer = Create([], (_, _) => throw new InvalidOperationException("connected"));

        var failure = await Assert.ThrowsAsync<SshException>(() =>
            dialer.DialAsync(name, 22, _left, CancellationToken.None)
        );

        Assert.Equal(SshFailure.Unreachable, failure.Failure);
    }

    [Theory]
    [InlineData(null, "192.0.2.1:22,[2001:db8::2]:22,192.0.2.3:22")]
    [InlineData(AddressFamily.InterNetwork, "192.0.2.1:22,192.0.2.3:22")]
    [InlineData(AddressFamily.InterNetworkV6, "[2001:db8::2]:22")]
    public async Task Only_addresses_of_the_wanted_kind_are_tried(
        AddressFamily? family,
        string expected
    )
    {
        var dialer = Create(
            _three,
            (_, _) => throw new SocketException((int)SocketError.ConnectionRefused),
            family
        );

        await Assert.ThrowsAsync<SshException>(() =>
            dialer.DialAsync("mock", 22, _left, CancellationToken.None)
        );

        Assert.Equal(expected.Split(','), _tried);
    }

    /// <summary>An address in place of a name counts too, and the log says what was missing.</summary>
    [Fact]
    public async Task A_host_with_only_the_other_kind_of_address_is_unreachable()
    {
        var dialer = new Dialer(new TestLog(), _time)
        {
            Family = AddressFamily.InterNetworkV6,
            Connect = (_, _) => throw new InvalidOperationException("connected"),
        };

        var failure = await Assert.ThrowsAsync<SshException>(() =>
            dialer.DialAsync("127.0.0.1", 22, _left, CancellationToken.None)
        );

        Assert.Equal(SshFailure.Unreachable, failure.Failure);
        Assert.Contains("InterNetworkV6", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_name_the_system_cannot_resolve_is_unreachable()
    {
        foreach (
            var reason in new Exception[]
            {
                new SocketException((int)SocketError.HostNotFound),
                new ArgumentOutOfRangeException(),
            }
        )
        {
            var dialer = new Dialer(new TestLog(), _time) { Resolve = (_, _) => throw reason };

            var failure = await Assert.ThrowsAsync<SshException>(() =>
                dialer.DialAsync("mock", 22, _left, CancellationToken.None)
            );

            Assert.Equal(SshFailure.Unreachable, failure.Failure);
        }
    }

    private Dialer Create(
        IPAddress[] addresses,
        Func<IPEndPoint, CancellationToken, Task<Stream>> connect,
        AddressFamily? family = null
    ) =>
        new(new TestLog(), _time)
        {
            Family = family,
            Resolve = (name, _) =>
                name.Trim().Length > 0
                    ? Task.FromResult(addresses)
                    : throw new InvalidOperationException("resolved"),
            Connect = (peer, token) =>
            {
                _tried.Add(peer.ToString());
                return connect(peer, token);
            },
        };
}
