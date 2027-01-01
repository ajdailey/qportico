using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using QPortico.Core.Concurrency;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>Workers that are awaited at the end of a test, also of a failed one.</summary>
internal sealed class TestWorkers(ILogger log) : IAsyncDisposable
{
    internal Workers Workers { get; } = new(log);

    /// <summary>Waits until every task has ended by itself: closing the workers cancels what is left.</summary>
    internal Task IdleAsync() =>
        Wait.Until(
            () => Task.FromResult(Names().Length == 0),
            () => "the end of " + string.Join(", ", Names())
        );

    public async ValueTask DisposeAsync()
    {
        var left = await Workers.CloseAsync(TestSettings.Bound);
        Workers.Dispose();
        Assert.Empty(left);
    }

    private string[] Names()
    {
        lock (LockOf(Workers))
        {
            return [.. RunningOf(Workers).Values.Select(each => each.Name)];
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lock")]
    private static extern ref Lock LockOf(Workers workers);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_running")]
    private static extern ref Dictionary<long, (string Name, Task Task)> RunningOf(Workers workers);
}
