using QPortico.Core.Concurrency;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>What the worker and the ring do with a key when the login ends at any moment.</summary>
public sealed class KeyUnlockTests : IDisposable
{
    private readonly TestLog _log = new();
    private readonly KeyRing _ring = new();

    /// <summary>The bytes of the last passphrase; zero once it was cleared.</summary>
    private byte[] _typed = [];

    public void Dispose() => _ring.Dispose();

    [Fact]
    public async Task The_ring_owns_the_key_and_the_passphrase_is_cleared()
    {
        await using var workers = new TestWorkers(_log);
        var locked = new HeldKey();
        locked.Release.SetResult();

        var key = await Run(locked, workers, CancellationToken.None).Bounded();

        var seed = Assert.Single(SecretWatch.Held(key, [])).Array;
        Assert.Contains(seed, each => each != 0);
        await workers.Workers.CloseAsync(TestSettings.Bound);
        Assert.Equal(new byte[3], _typed);
        _ring.Dispose();
        Assert.Equal(new byte[32], seed);
    }

    /// <summary>The worker is in a step that sees no cancel.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancel_ends_the_wait_at_once_and_the_late_key_is_cleared(bool isRingClosed)
    {
        await using var workers = new TestWorkers(_log);
        var locked = new HeldKey();
        var cancel = new CancellationTokenSource();
        var wait = Run(locked, workers, cancel.Token);
        await locked.Started.Task.Bounded();

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.Bounded());
        Assert.False(locked.Release.Task.IsCompleted);
        // The login is over: its token source is gone, and the ring closes before or after the worker.
        cancel.Dispose();
        if (isRingClosed)
        {
            _ring.Dispose();
        }
        locked.Release.SetResult();
        Assert.Empty(await workers.Workers.CloseAsync(TestSettings.Bound));
        _ring.Dispose();

        Assert.True(locked.Token.IsCancellationRequested);
        Assert.Equal(new byte[3], _typed);
        Assert.NotEmpty(locked.Made);
        Assert.All(locked.Made, bytes => Assert.All(bytes, each => Assert.Equal(0, each)));
    }

    /// <summary>
    /// A real file, canceled when Argon2 has all its buffers. The buffer for the derived keys comes last, so without it the
    /// work has not run to its end.
    /// </summary>
    [Fact]
    public async Task A_cancel_ends_Argon2_before_the_passphrase_is_cleared()
    {
        using var folder = new TemporaryFolder();
        using var text = await KeyFiles.ReadTextAsync(
            folder,
            PpkKeyTests.Create("ed25519").Write()
        );
        var locked = KeyReader.Read(text).Locked!;
        await using var workers = new TestWorkers(_log);
        using var cancel = new CancellationTokenSource();
        var isKept = false;
        using var watch = new SecretWatch();
        using var watched = new WatchedMemory
        {
            Made = count =>
            {
                if (count == 4)
                {
                    cancel.Cancel();
                    isKept = _typed.AsSpan().SequenceEqual((byte[])[1, 2, 3]);
                }
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Run(locked, workers, cancel.Token).Bounded()
        );
        Assert.Empty(await workers.Workers.CloseAsync(TestSettings.Bound));

        Assert.True(isKept);
        Assert.Equal(new byte[3], _typed);
        Assert.Equal(4, watched.Count);
        watched.AssertCleared(4);
        Assert.DoesNotContain(watch.Made, bytes => bytes.Length == 80);
        Assert.False(watch.HoldsAnything);
    }

    [Fact]
    public async Task The_end_of_the_program_cancels_the_work()
    {
        await using var workers = new TestWorkers(_log);
        var locked = new HeldKey();
        var wait = Run(locked, workers, CancellationToken.None);
        await locked.Started.Task.Bounded();
        using var canceled = locked.Token.Register(() => locked.Release.TrySetCanceled());

        Assert.Empty(await workers.Workers.CloseAsync(TestSettings.Bound));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.Bounded());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Run(locked, workers, CancellationToken.None)
        );
        Assert.Equal(new byte[3], _typed);
    }

    [Fact]
    public async Task A_failure_reaches_the_caller()
    {
        await using var workers = new TestWorkers(_log);
        var locked = new HeldKey();
        locked.Release.SetException(new WrongPassphraseException());

        await Assert.ThrowsAsync<WrongPassphraseException>(() =>
            Run(locked, workers, CancellationToken.None).Bounded()
        );

        await workers.Workers.CloseAsync(TestSettings.Bound);
        Assert.Equal(new byte[3], _typed);
        // An expected failure is no fault of a worker.
        Assert.Empty(_log.Warnings);
    }

    /// <summary>Threads add and remove keys while the ring closes: no key survives it.</summary>
    [Fact]
    public async Task No_key_survives_the_end_of_the_ring()
    {
        for (var round = 0; round < 50; round++)
        {
            var ring = new KeyRing();
            var keys = Enumerable
                .Range(1, 40)
                .Select(each => Ed25519PrivateKey.Create([.. Enumerable.Repeat((byte)each, 32)]))
                .ToList();
            var bytes = keys.ConvertAll(key => Assert.Single(SecretWatch.Held(key, [])).Array);
            Assert.All(bytes, each => Assert.NotEqual(0, each[0]));

            await Task.WhenAll([
                    .. keys.Select(
                        (key, i) =>
                            Task.Run(
                                () =>
                                {
                                    if (i == 20)
                                    {
                                        ring.Dispose();
                                    }
                                    if (ring.TryAdd(key) && i % 3 == 0)
                                    {
                                        ring.Remove(key);
                                    }
                                },
                                CancellationToken.None
                            )
                    ),
                ])
                .Bounded();

            Assert.All(bytes, each => Assert.Equal(new byte[32], each));
            ring.Dispose();
        }
    }

    private Task<PrivateKey> Run(LockedKey locked, TestWorkers workers, CancellationToken cancel)
    {
#pragma warning disable CA2000 // The call under test clears it, which the tests check.
        var passphrase = new Secret([1, 2, 3]);
#pragma warning restore CA2000
        _typed = passphrase.Array;
        return KeyUnlock.RunAsync(locked, passphrase, workers.Workers, _ring, cancel);
    }

    /// <summary>A key whose unlocking waits for the test.</summary>
    private sealed class HeldKey : LockedKey
    {
        internal TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal CancellationToken Token { get; private set; }

        /// <summary>What the worker made; zero once it was cleared.</summary>
        internal IReadOnlyList<byte[]> Made { get; private set; } = [];

        protected override PrivateKey Open(
            Secret passphrase,
            Workers? workers,
            CancellationToken cancel
        )
        {
            Token = cancel;
            Started.TrySetResult();
            Release
                .Task.WaitAsync(TestSettings.Bound, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            using var watch = new SecretWatch();
            var key = Ed25519PrivateKey.Create([.. Enumerable.Repeat((byte)7, 32)]);
            Made = watch.Made;
            return key;
        }
    }
}
