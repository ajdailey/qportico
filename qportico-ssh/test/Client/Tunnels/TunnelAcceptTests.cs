using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Tunnels;

/// <summary>What a tunnel does when its address gives no connection.</summary>
public sealed class TunnelAcceptTests : IAsyncDisposable
{
    private readonly TestLog _log = new();
    private readonly TestWorkers _workers;
    private readonly ManualTime _time = new();
    private readonly FailingEntrance _entrance = new();
    private readonly Tunnel _tunnel;
    private readonly TaskCompletionSource _served = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    public TunnelAcceptTests()
    {
        _workers = new TestWorkers(_log);
        _tunnel = Tunnel.Start(
            _entrance,
            _ =>
            {
                _served.TrySetResult();
                return Task.FromResult<Link?>(null);
            },
            1,
            _log,
            _workers.Workers,
            _time,
            CancellationToken.None
        );
    }

    public async ValueTask DisposeAsync()
    {
        await _tunnel.DisposeAsync().AsTask().Bounded();
        await _workers.DisposeAsync();
        _entrance.Dispose();
    }

    /// <summary>Another account could listen at the address once the tunnel has left it.</summary>
    [Theory]
    [InlineData(SocketError.TooManyOpenSockets)]
    [InlineData(SocketError.NoBufferSpaceAvailable)]
    [InlineData(SocketError.NetworkDown)]
    public async Task A_shortage_keeps_the_address_and_the_pause_grows(SocketError error)
    {
        // Past the last one that is logged.
        for (var i = 0; i < BoundedLog.MostLines + 20; i++)
        {
            _entrance.Fail(error);
            var pause = TimeSpan.FromMilliseconds(100 * Math.Pow(2, Math.Min(i, 10)));
            pause = pause < Tunnel.LongestPause ? pause : Tunnel.LongestPause;
            await _time.DueIn(pause).Bounded();
            Assert.False(_tunnel.Stopped.IsCancellationRequested || _entrance.IsDisposed);
            _time.Advance(pause);
        }
        var lines = _log.Warnings.ToList();
        Assert.Equal(BoundedLog.MostLines, lines.Count);
        Assert.Contains("not logged", lines[^1], StringComparison.Ordinal);

        _entrance.Connect();

        await _served.Task.Bounded();
        _entrance.Fail(error);
        await _time.DueIn(TimeSpan.FromMilliseconds(100)).Bounded();
    }

    [Theory]
    [InlineData(SocketError.NotSocket)]
    [InlineData(SocketError.InvalidArgument)]
    public async Task A_broken_socket_stops_the_tunnel(SocketError error)
    {
        _entrance.Fail(error);

        await _tunnel.Stopped.WaitAsync();
        await _tunnel.DisposeAsync().AsTask().Bounded();
        Assert.True(_entrance.IsDisposed);
        Assert.Contains($"{error}", Assert.Single(_log.Warnings));
    }

    private sealed class FailingEntrance : IEntrance
    {
        private readonly Channel<Link?> _coming = Channel.CreateUnbounded<Link?>();
        private volatile int _error;

        internal volatile bool IsDisposed;

        public IReadOnlyList<EndPoint> Listening { get; } = [new IPEndPoint(IPAddress.Loopback, 1)];

        internal void Fail(SocketError error)
        {
            _error = (int)error;
            Assert.True(_coming.Writer.TryWrite(null));
        }

#pragma warning disable CA2000 // The tunnel disposes it.
        internal void Connect() => Assert.True(_coming.Writer.TryWrite(new FakeLink()));
#pragma warning restore CA2000

        public async Task<Link> AcceptAsync(CancellationToken cancel) =>
            await _coming.Reader.ReadAsync(cancel) ?? throw new SocketException(_error);

        public void Dispose() => IsDisposed = true;
    }
}
