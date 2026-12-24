using Microsoft.Extensions.Logging.Abstractions;
using QPortico.Core.Concurrency;

namespace QPortico.Launcher.Tests;

public sealed class ShutdownHookTests : IDisposable
{
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(30);

    private readonly Workers _workers = new(NullLogger.Instance);
    private readonly TaskCompletionSource<int> _exit = new();
    private int _quits;

    public void Dispose() => _workers.Dispose();

    [Fact]
    public async Task A_window_that_closes_ends_the_wait_without_a_forced_exit()
    {
        using var hook = Create(_wait);

        hook.Request("SIGTERM");
        hook.Request("SIGTERM");
        Assert.Empty(await _workers.CloseAsync(_wait));

        Assert.Equal(1, _quits);
        Assert.False(_exit.Task.IsCompleted);
    }

    [Fact]
    public async Task A_window_that_stays_open_is_ended_after_the_bound()
    {
        using var hook = Create(TimeSpan.Zero);

        hook.Request("SIGTERM");

        Assert.Equal(
            ShutdownHook.ForcedStatus,
            await _exit.Task.WaitAsync(_wait, TestContext.Current.CancellationToken)
        );
        Assert.Empty(await _workers.CloseAsync(_wait));
    }

    private ShutdownHook Create(TimeSpan bound) =>
        new(_workers, () => _quits++, _exit.SetResult, NullLogger.Instance, bound);
}
