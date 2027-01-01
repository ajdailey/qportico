using QPortico.Core.Concurrency;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>Whatever ends a connection ends every wait and every task, in an order that is safe.</summary>
public sealed class ConnectionEndTests
{
    private static readonly TimeSpan _interval = TimeSpan.FromSeconds(10);

    private static readonly Dictionary<
        string,
        (SshFailure Failure, Func<ChannelScene, ManualTime, Task> End)
    > _reasons = new()
    {
        ["hang-up"] = (SshFailure.ConnectionLost, (scene, _) => Done(scene.Host.HangUp)),
        ["DISCONNECT"] = (SshFailure.ConnectionLost, (scene, _) =>
            scene.SendAsync((ref writer) => new Disconnect(11, "bye").Write(ref writer))
        ),
        ["breach"] = (SshFailure.Other, (scene, _) => scene.SendDataAsync(77, [1])),
        ["damaged packet"] = (SshFailure.Other, (scene, _) =>
            scene.Host.SendRawAsync(new byte[1 << 17])
        ),
        ["keep-alive"] = (SshFailure.ConnectionLost, async (_, time) =>
        {
            // The first look still finds what the host sent.
            for (var i = 0; i <= KeepAlive.MostMissed + 1; i++)
            {
                await time.DueIn(_interval).Bounded();
                time.Advance(_interval);
            }
        }),
        ["new keys that never come"] = (SshFailure.Other, async (scene, time) =>
        {
            await scene.Host.SendInitAsync();
            await time.DueIn(ExchangeDeadline.Limit).Bounded();
            time.Advance(ExchangeDeadline.Limit);
        }),
        ["dispose"] = (SshFailure.ConnectionLost, (scene, _) =>
            scene.Connection.DisposeAsync().AsTask()
        ),
        ["end of the program"] = (SshFailure.ConnectionLost, async (scene, _) =>
            Assert.Empty(await scene.Workers.CloseAsync(TestSettings.Bound))
        ),
    };

    public static TheoryData<string> Reasons => [.. _reasons.Keys];

    /// <summary>A read, a write, an exit, an open and a request wait. Each gets its own exception.</summary>
    [Theory]
    [MemberData(nameof(Reasons))]
    public async Task Every_wait_ends_with_its_own_exception(string reason)
    {
        var (failure, end) = _reasons[reason];
        var time = new ManualTime();
        await using var scene = await ChannelScene.CreateAsync(
            ChannelScene.Target with
            {
                KeepAlive = _interval,
            },
            time
        );
        // A flow that starts later would find silence in its first look, and end the connection one look earlier.
        await time.DueIn(_interval).Bounded();
        var connection = scene.Connection;
        var (command, _) = await scene.StartAsync(window: 0);
        var request = connection.StartCommandAsync("run", CancellationToken.None);
        await scene.ReadRequestAsync(await scene.AcceptAsync());
        var open = connection.StartCommandAsync("run", CancellationToken.None);
        await scene.ReadOpenAsync();
        Task[] waits =
        [
            command.ReadAsync(new byte[1], CancellationToken.None).AsTask(),
            command.WriteAsync(new byte[1], CancellationToken.None).AsTask(),
            command.WriteAsync(new byte[1], CancellationToken.None).AsTask(),
            command.WaitForExitAsync(CancellationToken.None),
            command.WaitForExitAsync(CancellationToken.None),
            request,
            open,
        ];

        await end(scene, time).Bounded();

        var failures = new HashSet<SshException>(ReferenceEqualityComparer.Instance);
        foreach (var wait in waits)
        {
            Assert.True(
                failures.Add(await ChannelScene.LostAsync(wait, failure)),
                "It came twice."
            );
        }
        await connection.Closed.WaitAsync();
        Assert.True(
            failures.Add(
                await ChannelScene.LostAsync(
                    connection.StartCommandAsync("run", CancellationToken.None),
                    failure
                )
            )
        );
        await command.DisposeAsync();
        await connection.DisposeAsync().AsTask().Bounded();
    }

    [Fact]
    public async Task Text_of_a_DISCONNECT_is_cleaned_in_the_log()
    {
        await using var scene = await ChannelScene.CreateAsync();

        await scene.SendAsync(
            (ref writer) =>
                new Disconnect(2, "a\r\nINFO b\e[2J" + new string('x', 9_000)).Write(ref writer)
        );
        await scene.Connection.Closed.WaitAsync();

        var line = Assert.Single(scene.Log.Lines, line =>
            line.Contains("has ended", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(line, char.IsControl);
        Assert.InRange(line.Length, 100, 2_000);
    }

    [Fact]
    public async Task Disposing_says_goodbye_last()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (_, number) = await scene.StartAsync();

        await scene.Connection.DisposeAsync().AsTask().Bounded();

        var goodbye = Disconnect.Parse(await scene.Host.ReadAsync(MessageType.Disconnect));
        Assert.Equal((Disconnect.ByApplication, ""), (goodbye.Reason, goodbye.Description));
        Assert.Empty(await scene.Host.ReadToEndAsync());
        Assert.Equal(0u, number);
    }

    /// <summary>
    /// Answers that wait for the host to read are left out. The keep-alive stops at once, which must not
    /// close the stream under the goodbye.
    /// </summary>
    [Fact]
    public async Task The_goodbye_passes_waiting_answers()
    {
        var target = ChannelScene.Target with { KeepAlive = TimeSpan.FromSeconds(30) };
        await using var scene = await ChannelScene.CreateAsync(target, new ManualTime(), room: 1);
        var (command, number) = await scene.StartAsync();
        for (var i = 0; i < 50; i++)
        {
            await scene.SendAsync(
                (ref writer) =>
                    new GlobalRequest { Name = "mock", WantReply = true }.Write(ref writer)
            );
        }
        await scene.SendDataAsync(number, [1]);
        // It came after the requests, so their answers wait by now.
        await command.ReadAsync(new byte[1], CancellationToken.None).AsTask().Bounded();

        var closing = scene.Connection.DisposeAsync().AsTask();

        var answers = 0;
        while (await scene.Host.ReadAnyAsync() is not [MessageType.Disconnect, ..])
        {
            answers++;
        }
        Assert.InRange(answers, 0, 5);
        await closing.Bounded();
    }

    /// <summary>
    /// The send flow is in a write that ends only with the stream. Callers fail at once, and the stream is
    /// closed when the second for the goodbye is over.
    /// </summary>
    [Fact]
    public async Task A_host_that_reads_nothing_holds_up_the_end_for_a_second()
    {
        var time = new ManualTime();
        LingeringStream? stream = null;
        await using var scene = await ChannelScene.CreateAsync(time: time, room: 1, wrap: near =>
            stream = new LingeringStream(near)
        );
        var (command, _) = await scene.StartAsync();
        var waits = stream!.NextWaitingWrite();
        var writing = command.WriteAsync(new byte[1 << 20], CancellationToken.None).AsTask();
        await waits.Bounded();
        var closing = false;
        scene.Host.Near.Closing = () => Volatile.Write(ref closing, true);

        var first = scene.Connection.DisposeAsync().AsTask();
        await ChannelScene.LostAsync(writing, SshFailure.ConnectionLost);
        await time.DueIn(Connection.GoodbyeLimit).Bounded();
        Assert.False(Volatile.Read(ref closing));
        Assert.False(first.IsCompleted);

        time.Advance(Connection.GoodbyeLimit);

        await first.Bounded();
        Assert.True(Volatile.Read(ref closing));
        await scene.Connection.DisposeAsync().AsTask().Bounded();
    }

    /// <summary>The same at the end of the program, within the time it has and with the real clock.</summary>
    [Fact]
    public async Task A_host_that_reads_nothing_does_not_hold_up_the_program()
    {
        await using var scene = await ChannelScene.CreateAsync(room: 1);
        var (command, number) = await scene.StartAsync();
        var writing = command.WriteAsync(new byte[1 << 20], CancellationToken.None).AsTask();
        await scene.ReadDataAsync(number);

        Assert.Empty(await scene.Workers.CloseAsync(Workers.CloseBound));

        await ChannelScene.LostAsync(writing, SshFailure.ConnectionLost);
    }

    /// <summary>
    /// A flow is still in the stream when everything else has ended. The keys and buffers stay until it
    /// comes back: the end waits, also for a second caller.
    /// </summary>
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task The_login_is_disposed_after_both_flows(bool reads, bool writes, bool hangUp)
    {
        var time = new ManualTime();
        LingeringStream? stream = null;
        await using var scene = await ChannelScene.CreateAsync(time: time, room: 1, wrap: near =>
            stream = new LingeringStream(near)
        );
        var (command, _) = await scene.StartAsync();
        var waiting = stream!.NextWaitingWrite();
        var writing = command.WriteAsync(new byte[1 << 20], CancellationToken.None).AsTask();
        // The host reads nothing from here on, so this write stays in the stream.
        await waiting.Bounded();
        stream.Lingers = (reads, writes);

        if (hangUp)
        {
            scene.Host.HangUp();
        }
        var first = scene.Connection.DisposeAsync().AsTask();
        if (!hangUp)
        {
            await time.DueIn(Connection.GoodbyeLimit).Bounded();
            time.Advance(Connection.GoodbyeLimit);
        }
        await stream.AllLinger.Bounded();
        var second = scene.Connection.DisposeAsync().AsTask();
        await Assert.ThrowsAsync<SshException>(() => writing.Bounded());
        Assert.False(first.IsCompleted || second.IsCompleted);

        stream.Release();

        await Task.WhenAll(first, second).Bounded();
        Assert.False(stream.WasCleared);
    }

    /// <summary>A callback of the application that never returns, and one that throws.</summary>
    [Fact]
    public async Task Callbacks_do_not_hold_up_the_end()
    {
        await using var scene = await ChannelScene.CreateAsync();
        using var release = new ManualResetEventSlim();
        await using var throwing = scene.Connection.Closed.Register(() =>
            throw new InvalidOperationException("mock")
        );
        var stuck = scene.Connection.Closed.Register(() => release.Wait(TestSettings.Bound));

        await scene.Connection.DisposeAsync().AsTask().Bounded();

        release.Set();
        await stuck.DisposeAsync();
    }

    [Fact]
    public async Task A_connection_that_starts_as_the_program_ends_is_closed()
    {
        await using var open = await OpenLink.CreateAsync();
        var log = new TestLog();
        await using var workers = new TestWorkers(log);
        await workers.Workers.CloseAsync(TestSettings.Bound);
        var protection = new SshProtection(
            "mock",
            "mock",
            new SshHostKey("mock", 22, "mock", "mock")
        );

#pragma warning disable CA2000 // The connection owns it.
        var login = new OpenLogin(open.Link, protection);
#pragma warning restore CA2000
        var connection = Connection.Start(
            login,
            ChannelScene.Target,
            log,
            workers.Workers,
            TimeProvider.System
        );

        await connection.Closed.WaitAsync();
        await connection.DisposeAsync().AsTask().Bounded();
        Assert.Empty(await open.Host.ReadToEndAsync());
    }

    private static Task Done(Action action)
    {
        action();
        return Task.CompletedTask;
    }
}
