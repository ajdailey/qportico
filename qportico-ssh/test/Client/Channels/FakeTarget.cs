using System.Collections.Concurrent;
using System.Net;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Client.Tunnels;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>Where the tunnel connects to on this computer.</summary>
internal sealed class FakeTarget : IAsyncDisposable
{
    internal static readonly DnsEndPoint Address = new("target", 5);

    private readonly ConcurrentQueue<TaskCompletionSource<Link>> _attempts = [];
    private readonly ConcurrentQueue<FakeLink> _links = [];
    private readonly SemaphoreSlim _made = new(0);

    /// <summary>Whether the test decides about each attempt.</summary>
    internal bool Waits { get; init; }

    internal int Count => _attempts.Count;

    /// <summary>The connections <see cref="NextAsync"/> has not returned.</summary>
    internal IReadOnlyCollection<FakeLink> Links => _links;

    internal Task<ChannelScene> CreateAsync(SshTarget? target = null, TimeProvider? time = null) =>
        ChannelScene.CreateAsync(target, time, connect: ConnectAsync);

    internal async Task<List<TaskCompletionSource<Link>>> AttemptsAsync(int count)
    {
        await Wait.Until(() => _attempts.Count >= count);
        return [.. _attempts];
    }

    internal void Reach(TaskCompletionSource<Link> attempt)
    {
#pragma warning disable CA2000 // The tunnel disposes it.
        var link = new FakeLink();
#pragma warning restore CA2000
        _links.Enqueue(link);
        attempt.SetResult(link);
        _made.Release();
    }

    /// <summary>The next connection.</summary>
    internal async Task<FakeLink> NextAsync()
    {
        Assert.True(await _made.WaitAsync(TestSettings.Bound));
        Assert.True(_links.TryDequeue(out var link));
        return link;
    }

    public ValueTask DisposeAsync()
    {
        _made.Dispose();
        return ValueTask.CompletedTask;
    }

    private Task<Link> ConnectAsync(DnsEndPoint target, CancellationToken cancel)
    {
        Assert.Equal(Address, target);
        var attempt = new TaskCompletionSource<Link>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        _attempts.Enqueue(attempt);
        if (!Waits)
        {
            Reach(attempt);
        }
        return attempt.Task.WaitAsync(cancel);
    }
}
