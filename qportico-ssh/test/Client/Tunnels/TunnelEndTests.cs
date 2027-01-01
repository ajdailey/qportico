using System.Net;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Tunnels;

public sealed class TunnelEndTests
{
    /// <summary>The connection, the program and the owner can all stop it at once.</summary>
    [Fact]
    public async Task Its_cancellation_source_is_freed_however_it_stops()
    {
        var log = new TestLog();
        await using var workers = new TestWorkers(log);
        for (var round = 0; round < 200; round++)
        {
#pragma warning disable CA2000 // The using disposes it; the tunnel only keeps its token.
            using var closed = new CancellationTokenSource();
#pragma warning restore CA2000
            await using var tunnel = Tunnel.Start(
#pragma warning disable CA2000 // The tunnel disposes it.
                new QuietEntrance(),
#pragma warning restore CA2000
                _ => throw new InvalidOperationException("Nothing connects."),
                1,
                log,
                workers.Workers,
                TimeProvider.System,
                closed.Token
            );

            await Task.WhenAll(
                    closed.CancelAsync(),
                    Task.Run(() => tunnel.DisposeAsync().AsTask(), CancellationToken.None),
                    Task.Run(() => tunnel.DisposeAsync().AsTask(), CancellationToken.None)
                )
                .Bounded();

            Assert.True(tunnel.Stopped.IsCancellationRequested);
            Assert.Throws<ObjectDisposedException>(() => tunnel.Stopped.WaitHandle);
            await tunnel.DisposeAsync().AsTask().Bounded();
        }
    }

    /// <summary>
    /// The end of the SSH connection fails the dial before the tunnel has stopped. The program must not take that for
    /// an empty answer.
    /// </summary>
    [Fact]
    public async Task A_dial_that_fails_with_the_connection_aborts_the_program()
    {
        var log = new TestLog();
        await using var workers = new TestWorkers(log);
        using var closed = new CancellationTokenSource();
        using var near = new FakeLink();
        var dialing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lost = new TaskCompletionSource<Link?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        await using var tunnel = Tunnel.Start(
#pragma warning disable CA2000 // The tunnel disposes it.
            new QuietEntrance(near),
#pragma warning restore CA2000
            _ =>
            {
                dialing.SetResult();
                return lost.Task;
            },
            1,
            log,
            workers.Workers,
            TimeProvider.System,
            closed.Token
        );
        await dialing.Task.Bounded();
        // The last callback runs first, so the tunnel learns of the end only after this one.
        await using var first = closed.Token.Register(() =>
        {
            lost.SetException(new SshException(SshFailure.ConnectionLost, "mock"));
            Assert.True(SpinWait.SpinUntil(() => near.Disposed.IsCompleted, TestSettings.Bound));
        });

        await Task.Run(closed.Cancel, CancellationToken.None).Bounded();

        Assert.True(near.WasAborted);
    }

    /// <param name="only">The only connection; null for none.</param>
    private sealed class QuietEntrance(Link? only = null) : IEntrance
    {
        private Link? _next = only;

        public IReadOnlyList<EndPoint> Listening { get; } = [new IPEndPoint(IPAddress.Loopback, 1)];

        public async Task<Link> AcceptAsync(CancellationToken cancel)
        {
            if (Interlocked.Exchange(ref _next, null) is { } link)
            {
                return link;
            }
            await Task.Delay(Timeout.Infinite, cancel);
            throw new InvalidOperationException("Not reached.");
        }

        public void Dispose() { }
    }
}
