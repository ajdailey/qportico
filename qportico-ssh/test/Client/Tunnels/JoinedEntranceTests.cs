using System.Net;
using System.Net.Sockets;
using QPortico.Ssh.Client.Tunnels;

namespace QPortico.Ssh.Tests.Client.Tunnels;

public sealed class JoinedEntranceTests : IDisposable
{
    private readonly FakeEntrance _first = new(new IPEndPoint(IPAddress.Loopback, 7));
    private readonly FakeEntrance _second = new(new IPEndPoint(IPAddress.IPv6Loopback, 7));
    private readonly JoinedEntrance _joined;

    public JoinedEntranceTests() => _joined = new JoinedEntrance([_first, _second]);

    public void Dispose() => _joined.Dispose();

    [Fact]
    public void It_listens_at_the_addresses_of_all_parts() =>
        Assert.Equal(["127.0.0.1:7", "[::1]:7"], _joined.Listening.Select(each => $"{each}"));

    /// <summary>A program that connects to one address without a pause must not shut the other.</summary>
    [Fact]
    public async Task A_busy_part_does_not_hold_up_the_other()
    {
        var busy = Enumerable.Range(0, 5).Select(_ => _first.Connect()).ToList();
        using var other = _second.Connect();
        var taken = new List<Link>();

        for (var i = 0; i < 2; i++)
        {
            taken.Add(await _joined.AcceptAsync(CancellationToken.None).Bounded());
        }

        Assert.Contains(other, taken);
        Assert.Contains(busy[0], taken);
        taken.ForEach(each => each.Dispose());
    }

    [Fact]
    public async Task A_canceled_call_loses_no_connection()
    {
        using var cancel = new CancellationTokenSource();
        var accepting = _joined.AcceptAsync(cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => accepting.Bounded());

        using var link = _second.Connect();

        Assert.Same(link, await _joined.AcceptAsync(CancellationToken.None).Bounded());
    }

    /// <summary>The program at the other end would wait for an answer.</summary>
    [Fact]
    public async Task Disposing_closes_a_connection_that_nobody_has_taken()
    {
        using var cancel = new CancellationTokenSource();
        var accepting = _joined.AcceptAsync(cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => accepting.Bounded());
        using var link = _first.Connect();

        _joined.Dispose();

        await link.Disposed.Bounded();
        Assert.True(_first.IsDisposed && _second.IsDisposed);
    }

    /// <summary>The tunnel must learn of it, and the other address goes on.</summary>
    [Fact]
    public async Task A_failure_of_one_part_is_reported_once()
    {
        using var broken = new BrokenEntrance();
        using var failing = new JoinedEntrance([broken, _second]);
        using var link = _second.Connect();

        var e = await Assert.ThrowsAsync<SocketException>(() =>
            failing.AcceptAsync(CancellationToken.None).Bounded()
        );

        Assert.Equal(SocketError.TooManyOpenSockets, e.SocketErrorCode);
        Assert.Same(link, await failing.AcceptAsync(CancellationToken.None).Bounded());
    }

    private sealed class BrokenEntrance : IEntrance
    {
        public IReadOnlyList<EndPoint> Listening { get; } = [new IPEndPoint(IPAddress.Loopback, 7)];

        public Task<Link> AcceptAsync(CancellationToken cancel) =>
            Task.FromException<Link>(new SocketException((int)SocketError.TooManyOpenSockets));

        public void Dispose() { }
    }
}
