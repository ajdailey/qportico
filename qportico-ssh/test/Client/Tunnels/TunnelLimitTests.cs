using System.Collections.Concurrent;
using System.Net;
using System.Threading.Channels;
using QPortico.Core.Concurrency;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Tunnels;

public sealed class TunnelLimitTests : IAsyncDisposable
{
    private const int _most = 16;

    private readonly TestLog _log = new();
    private readonly ManualTime _time = new();
    private readonly Workers _workers;
    private readonly Entrance _entrance = new();
    private readonly ConcurrentQueue<Caller> _served = [];
    private readonly Tunnel _tunnel;

    public TunnelLimitTests()
    {
        _workers = new Workers(_log);
        _tunnel = Tunnel.Start(
            _entrance,
            async place =>
            {
                var caller = ((CallerLink)place.Near).Caller;
                _served.Enqueue(caller);
                await caller.Left.Task.WaitAsync(place.Ended);
                return null;
            },
            _most,
            _log,
            _workers,
            _time,
            CancellationToken.None
        );
    }

    public async ValueTask DisposeAsync()
    {
        await _tunnel.DisposeAsync().AsTask().Bounded();
        Assert.Empty(await _workers.CloseAsync(TestSettings.Bound));
        _workers.Dispose();
        _entrance.Dispose();
    }

    [Fact]
    public async Task Past_the_limit_a_connection_is_closed_until_others_leave()
    {
        var first = await FillAsync(_most);
        Assert.Empty(_log.Warnings);

        // Three, as only the first may give a warning.
        for (var i = 0; i < 3; i++)
        {
            await Call().Closed.Task.Bounded();
        }

        Assert.Contains("has 16 open connections", Assert.Single(_log.Warnings));
        Assert.Equal(_most, _served.Count);
        Assert.All(first, caller => Assert.False(caller.Closed.Task.IsCompleted));

        await LeaveAsync(first[0]);
        var next = Call();
        await Wait.Until(() => _served.Contains(next));
        await Call().Closed.Task.Bounded();
        Assert.Single(_log.Warnings);
    }

    [Fact]
    public async Task A_second_warning_comes_once_half_of_the_places_were_free()
    {
        var first = await FillAsync(_most);
        await Call().Closed.Task.Bounded();
        foreach (var caller in first.Take(_most / 2))
        {
            await LeaveAsync(caller);
        }

        await FillAsync(_most / 2);
        _time.Advance(Tunnel.WarningPause);
        await Call().Closed.Task.Bounded();

        Assert.Equal(2, _log.Warnings.Count);
    }

    /// <summary>
    /// Whoever reaches the tunnel could fill the log, or use up a number of warnings so that a later one is missing.
    /// </summary>
    [Fact]
    public async Task Warnings_have_a_pause_and_no_end()
    {
        const int pauses = 110;
        for (var i = 0; i < 2 * pauses; i++)
        {
            var all = await FillAsync(_most);
            await Call().Closed.Task.Bounded();
            foreach (var caller in all)
            {
                await LeaveAsync(caller);
            }
            _time.Advance(Tunnel.WarningPause / 2);
        }

        Assert.Equal(pauses, _log.Warnings.Count);
    }

    /// <summary>The one it has dropped was the first of a full tunnel.</summary>
    [Fact]
    public async Task A_dropped_warning_comes_when_the_pause_is_over()
    {
        for (var i = 0; i < 2; i++)
        {
            var all = await FillAsync(_most);
            await Call().Closed.Task.Bounded();
            Assert.Single(_log.Warnings);
            if (i == 0)
            {
                foreach (var caller in all)
                {
                    await LeaveAsync(caller);
                }
            }
        }

        _time.Advance(Tunnel.WarningPause);
        await Call().Closed.Task.Bounded();
        await Call().Closed.Task.Bounded();

        Assert.Equal(2, _log.Warnings.Count);
    }

    private Caller Call()
    {
        var caller = new Caller();
#pragma warning disable CA2000 // The tunnel disposes it; the tests check that.
        _entrance.Add(new CallerLink(caller));
#pragma warning restore CA2000
        return caller;
    }

    private async Task<List<Caller>> FillAsync(int count)
    {
        var callers = Enumerable.Range(0, count).Select(_ => Call()).ToList();
        await Wait.Until(() => callers.All(_served.Contains));
        return callers;
    }

    /// <summary>
    /// Ends a connection. Its place is free a moment after it closed, so this waits for the count.
    /// </summary>
    private async Task LeaveAsync(Caller caller)
    {
        var open = _tunnel.Open;
        caller.Left.SetResult();
        await caller.Closed.Task.Bounded();
        await Wait.Until(() => _tunnel.Open < open);
    }

    private sealed class Entrance : IEntrance
    {
        private readonly Channel<Link> _waiting = Channel.CreateUnbounded<Link>();

        public IReadOnlyList<EndPoint> Listening { get; } = [new IPEndPoint(IPAddress.Loopback, 1)];

        internal void Add(Link link) => Assert.True(_waiting.Writer.TryWrite(link));

        public async Task<Link> AcceptAsync(CancellationToken cancel) =>
            await _waiting.Reader.ReadAsync(cancel);

        public void Dispose() { }
    }

    private sealed class Caller
    {
        internal TaskCompletionSource Left { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource Closed { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class CallerLink(Caller caller) : Link(Stream.Null)
    {
        internal Caller Caller => caller;

        internal override void EndWriting() { }

        public override void Dispose()
        {
            base.Dispose();
            caller.Closed.TrySetResult();
        }
    }
}
