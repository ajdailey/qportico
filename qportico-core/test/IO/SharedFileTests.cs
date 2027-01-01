using QPortico.Core.IO;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.IO;

public sealed class SharedFileTests : IDisposable
{
    private const string _folderName = "QPORTICO_TEST_SHARED_FOLDER";
    private const string _writerName = "QPORTICO_TEST_SHARED_WRITER";
    private const int _changes = 100;

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>Runs only when named, by the test below, twice at the same time.</summary>
    [Fact(Explicit = true)]
    public async Task Adds_its_lines()
    {
        var file = Create(Environment.GetEnvironmentVariable(_folderName)!, OsTraits.Current);
        var name = Environment.GetEnvironmentVariable(_writerName)!;
        for (var line = 0; line < _changes; line++)
        {
            await AddAsync(file, $"{name}{line}");
        }
    }

    [Fact]
    public async Task Every_change_of_two_processes_stays()
    {
        string[] writers = ["a", "b"];

        var ends = await Task.WhenAll(
            writers.Select(writer =>
                ChildTest.RunAsync(
                    typeof(SharedFileTests),
                    nameof(Adds_its_lines),
                    [
                        (_folderName, _folder.Path),
                        (_writerName, writer),
                        .. ChildTest.Temporary(_folder.Path),
                    ]
                )
            )
        );

        Assert.All(ends, end => Assert.True(end.Code == 0, end.Text));
        Assert.Equal(
            writers
                .SelectMany(writer => Enumerable.Range(0, _changes).Select(line => writer + line))
                .Order(StringComparer.Ordinal),
            File.ReadAllLines(SharedPath).Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public async Task A_change_waits_until_the_lock_is_free()
    {
        var file = Create(_folder.Path, OsTraits.Current);
        var inside = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var leave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = file.HoldAsync(
            async held =>
            {
                inside.SetResult();
                await leave.Task;
                held.Write("first");
                return true;
            },
            TestContext.Current.CancellationToken
        );
        await inside.Task.Bounded();
        var refused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = AddAsync(
            Create(_folder.Path, new WatchedTraits(() => refused.TrySetResult())),
            "second"
        );
        await refused.Task.Bounded();
        Assert.False(File.Exists(SharedPath));

        leave.SetResult();
        await Task.WhenAll(first, second).Bounded();

        Assert.Equal(["first", "second"], File.ReadAllLines(SharedPath));
    }

    [Fact]
    public async Task A_lock_that_stays_taken_ends_the_wait_and_changes_nothing()
    {
        File.WriteAllText(SharedPath, "old");
        File.WriteAllText(LockPath, "");
        await using var held = OsTraits.Current.OpenExisting(
            LockPath,
            FileAccess.ReadWrite,
            FileShare.None
        );
        var file = Create(_folder.Path, OsTraits.Current, TimeSpan.Zero);

        await Assert.ThrowsAnyAsync<IOException>(() => AddAsync(file, "new"));

        Assert.Equal("old", File.ReadAllText(SharedPath));
    }

    [Fact]
    public async Task A_canceled_wait_ends()
    {
        File.WriteAllText(LockPath, "");
        await using var held = OsTraits.Current.OpenExisting(
            LockPath,
            FileAccess.ReadWrite,
            FileShare.None
        );
        using var stop = new CancellationTokenSource();
        var file = Create(_folder.Path, new WatchedTraits(stop.Cancel));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            file.HoldAsync(_ => Task.FromResult(true), stop.Token).Bounded()
        );
    }

    /// <summary>A change that fails must not lock the others out.</summary>
    [Fact]
    public async Task A_change_that_throws_frees_the_lock()
    {
        var file = Create(_folder.Path, OsTraits.Current, TimeSpan.Zero);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            file.HoldAsync<bool>(
                _ => throw new InvalidOperationException("mock"),
                TestContext.Current.CancellationToken
            )
        );

        await AddAsync(file, "new");
        Assert.Equal("new\n", File.ReadAllText(SharedPath));
    }

    [Fact]
    public async Task A_file_set_aside_keeps_its_content_and_the_earlier_copies()
    {
        var file = Create(_folder.Path, OsTraits.Current);
        Assert.Null(
            await file.HoldAsync(
                held => Task.FromResult(held.SetAside()),
                TestContext.Current.CancellationToken
            )
        );
        var copies = new List<string>();
        foreach (var text in (string[])["one", "two"])
        {
            File.WriteAllText(SharedPath, text);
            copies.Add(
                (
                    await file.HoldAsync(
                        held => Task.FromResult(held.SetAside()),
                        TestContext.Current.CancellationToken
                    )
                )!
            );
        }

        Assert.Equal(["one", "two"], copies.Select(File.ReadAllText));
        Assert.Null(file.Read());
    }

    [Fact]
    public void A_file_over_the_limit_is_refused()
    {
        File.WriteAllText(SharedPath, new string('x', 1000));
        Assert.Equal(1000, Create(_folder.Path, OsTraits.Current).Read()!.Bytes.Length);

        File.WriteAllText(SharedPath, new string('x', 1001));
        Assert.Throws<InvalidDataException>(() =>
            Create(_folder.Path, OsTraits.Current, longest: 1000).Read()
        );
    }

    /// <summary>What Windows does while an editor or a scanner has the file, on every system.</summary>
    [Fact]
    public async Task A_held_file_is_read_when_it_is_free()
    {
        File.WriteAllText(SharedPath, "old\n");
        var file = Create(_folder.Path, new WatchedTraits(() => { }) { HeldReads = 2 });

        await AddAsync(file, "new");

        Assert.Equal(["old", "new"], File.ReadAllLines(SharedPath));
    }

    private string SharedPath => _folder.File("shared");

    private string LockPath => _folder.File("lock");

    /// <summary>A long patience, as a slow host can pause a process that holds the lock.</summary>
    private static SharedFile Create(
        string folder,
        OsTraits os,
        TimeSpan? patience = null,
        int longest = 100_000
    ) =>
        new(
            Path.Combine(folder, "shared"),
            Path.Combine(folder, "lock"),
            longest,
            os,
            patience ?? TestSettings.Bound
        );

    private static Task<bool> AddAsync(SharedFile file, string line) =>
        file.HoldAsync(
            async held =>
            {
                var old = (await held.ReadAsync())?.ToText() ?? "";
                held.Write(
                    old.Length == 0 || old.EndsWith('\n') ? $"{old}{line}\n" : $"{old}\n{line}\n"
                );
                return true;
            },
            TestContext.Current.CancellationToken
        );

    /// <summary>Tells when a file was found held, and can hold one itself.</summary>
    private sealed class WatchedTraits(Action found) : PassThroughTraits
    {
        internal int HeldReads { get; set; }

        public override bool CanBeHeld(Exception failure)
        {
            var held = base.CanBeHeld(failure);
            if (held)
            {
                found();
            }
            return held;
        }

        public override FileStream OpenExisting(string path, FileAccess access, FileShare share) =>
            HeldReads-- > 0 ? throw Held() : base.OpenExisting(path, access, share);
    }
}
