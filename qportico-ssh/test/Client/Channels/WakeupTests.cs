using QPortico.Ssh.Client.Channels;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>A call that is lost would leave a flow waiting for good.</summary>
public sealed class WakeupTests
{
    [Fact]
    public async Task A_call_between_two_waits_ends_the_second()
    {
        var wakeup = new Wakeup();
        for (var round = 0; round < 3; round++)
        {
            var waiting = wakeup.WaitAsync(CancellationToken.None).AsTask();
            Assert.False(waiting.IsCompleted);
            wakeup.Set();
            await waiting.Bounded();

            wakeup.Set();
            wakeup.Set();
            await wakeup.WaitAsync(CancellationToken.None).AsTask().Bounded();
        }
    }

    [Fact]
    public async Task A_cancel_loses_no_call()
    {
        var wakeup = new Wakeup();
        using var cancel = new CancellationTokenSource();
        var waiting = wakeup.WaitAsync(cancel.Token).AsTask();
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.Bounded());

        wakeup.Set();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            wakeup.WaitAsync(cancel.Token).AsTask().Bounded()
        );

        await wakeup.WaitAsync(CancellationToken.None).AsTask().Bounded();
    }
}
