using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>A host that is gone, or takes nothing, ends the connection; any other keeps it.</summary>
public sealed class KeepAliveTests
{
    private static readonly TimeSpan _interval = TimeSpan.FromSeconds(10);
    private static readonly SshTarget _target = ChannelScene.Target with { KeepAlive = _interval };

    [Fact]
    public async Task A_silent_host_is_asked_three_times()
    {
        var time = new ManualTime();
        await using var scene = await ChannelScene.CreateAsync(_target, time);
        for (var round = 0; round < KeepAlive.MostMissed; round++)
        {
            await PassAsync(time);
            await ReadQuestionAsync(scene);
        }
        await time.DueIn(_interval).Bounded();
        Assert.False(scene.Connection.Closed.IsCancellationRequested);

        time.Advance(_interval);

        await scene.Connection.Closed.WaitAsync();
        await ChannelScene.LostAsync(
            scene.Connection.StartCommandAsync("run", CancellationToken.None),
            SshFailure.ConnectionLost
        );
        Assert.Empty(await scene.Host.ReadToEndAsync());
    }

    /// <summary>A refusal is an answer: RFC 4254 lets the host agree to nothing.</summary>
    [Theory]
    [InlineData(MessageType.RequestSuccess)]
    [InlineData(MessageType.RequestFailure)]
    public async Task A_host_that_answers_keeps_the_connection(byte answer)
    {
        var time = new ManualTime();
        await using var scene = await ChannelScene.CreateAsync(_target, time);
        for (var round = 0; round < 10; round++)
        {
            await PassAsync(time);
            await ReadQuestionAsync(scene);
            await scene.Host.SendAsync([answer]);
            await SettleAsync(scene);
            // This look finds the answer, so the next one asks.
            await PassAsync(time);
        }
        Assert.False(scene.Connection.Closed.IsCancellationRequested);
    }

    /// <summary>A host that sends is not asked at all.</summary>
    [Fact]
    public async Task Any_packet_counts_as_an_answer()
    {
        var time = new ManualTime();
        await using var scene = await ChannelScene.CreateAsync(_target, time);
        for (var round = 0; round < 10; round++)
        {
            await time.DueIn(_interval).Bounded();
            await SettleAsync(scene);
            time.Advance(_interval);
        }
        await time.DueIn(_interval).Bounded();
        await scene.StartAsync();
    }

    /// <summary>A download that leaves us nothing to send: no write is under way, so none is stuck.</summary>
    [Fact]
    public async Task A_host_that_only_sends_keeps_the_connection()
    {
        var time = new ManualTime();
        await using var scene = await ChannelScene.CreateAsync(_target, time);
        var (command, number) = await scene.StartAsync();
        // A flow that starts later would find silence in its first look and ask the host.
        await time.DueIn(_interval).Bounded();
        for (var round = 0; round < 10; round++)
        {
            await scene.SendDataAsync(number, [1]);
            await command.ReadAsync(new byte[1], CancellationToken.None).AsTask().Bounded();
            await PassAsync(time);
        }
        await time.DueIn(_interval).Bounded();
        Assert.False(scene.Connection.Closed.IsCancellationRequested);
        await SettleAsync(scene);
    }

    /// <summary>
    /// It ignores the questions and sends other things. They must not pile up, and a late answer is still
    /// one to a question.
    /// </summary>
    [Fact]
    public async Task Unanswered_questions_do_not_pile_up()
    {
        var time = new ManualTime();
        await using var scene = await ChannelScene.CreateAsync(_target, time);
        for (var round = 0; round < 10; round++)
        {
            await PassAsync(time);
            if (round < GlobalRequests.MostKeepAlives)
            {
                await ReadQuestionAsync(scene);
            }
            await SettleAsync(scene);
            await PassAsync(time);
        }

        for (var i = 0; i < GlobalRequests.MostKeepAlives; i++)
        {
            await scene.Host.SendAsync([MessageType.RequestFailure]);
        }
        await SettleAsync(scene);
        await scene.Host.SendAsync([MessageType.RequestFailure]);
        await scene.Connection.Closed.WaitAsync();
    }

    /// <summary>
    /// The host sends all the time and reads nothing. The send flow waits in a write and holds the turn of
    /// the link, so nothing that needs the turn could notice.
    /// </summary>
    [Fact]
    public async Task A_host_that_sends_and_never_reads_ends_the_connection()
    {
        var time = new ManualTime();
        LingeringStream? stream = null;
        await using var scene = await ChannelScene.CreateAsync(_target, time, room: 1, wrap: near =>
            stream = new LingeringStream(near)
        );
        var (command, number) = await scene.StartAsync();
        // A flow that starts later would count the waiting write in its first look.
        await time.DueIn(_interval).Bounded();
        var waiting = stream!.NextWaitingWrite();
        var writing = command.WriteAsync(new byte[1 << 20], CancellationToken.None).AsTask();
        await waiting.Bounded();

        var rounds = 0;
        while (!scene.Connection.Closed.IsCancellationRequested)
        {
            Assert.InRange(rounds++, 0, KeepAlive.MostMissed + 2);
            await Task.WhenAny(time.DueIn(_interval), scene.Connection.Closed.WaitAsync())
                .Bounded();
            try
            {
                await scene.SendDataAsync(number, [1]);
                await command.ReadAsync(new byte[1], CancellationToken.None).AsTask().Bounded();
            }
            catch (IOException)
            {
                // The end came while the host was sending.
                break;
            }
            time.Advance(_interval);
        }

        var e = await ChannelScene.LostAsync(writing, SshFailure.ConnectionLost);
        Assert.Contains("reading", e.Message, StringComparison.Ordinal);
        // The first look finds the write, the next ones find it again. The loop can start once more
        // before the end shows.
        Assert.InRange(rounds, KeepAlive.MostMissed + 2, KeepAlive.MostMissed + 3);
    }

    /// <summary>A host that reads slowly takes a packet between two looks.</summary>
    [Fact]
    public async Task A_host_that_reads_slowly_keeps_the_connection()
    {
        var time = new ManualTime();
        await using var scene = await ChannelScene.CreateAsync(_target, time, room: 1);
        var (command, number) = await scene.StartAsync(most: 100);
        // A flow that starts later would find silence in its first look and ask the host.
        await time.DueIn(_interval).Bounded();
        var writing = command.WriteAsync(new byte[1_500], CancellationToken.None).AsTask();
        for (var round = 0; round < 12; round++)
        {
            await scene.ReadDataAsync(number);
            await scene.SendDataAsync(number, [1]);
            await command.ReadAsync(new byte[1], CancellationToken.None).AsTask().Bounded();
            await PassAsync(time);
        }
        await time.DueIn(_interval).Bounded();
        Assert.False(scene.Connection.Closed.IsCancellationRequested);
        for (var round = 12; round < 15; round++)
        {
            await scene.ReadDataAsync(number);
        }
        await writing.Bounded();
    }

    [Fact]
    public async Task Zero_sends_none()
    {
        var time = new ManualTime();
        await using var scene = await ChannelScene.CreateAsync(time: time);

        time.Advance(TimeSpan.FromMinutes(50));

        // The first message of the client is this one.
        await scene.StartAsync();
    }

    /// <summary>Lets one interval pass. The look has ended then: a late one would count what follows as well.</summary>
    private static async Task PassAsync(ManualTime time)
    {
        await time.DueIn(_interval).Bounded();
        time.Advance(_interval);
        await time.DueIn(_interval).Bounded();
    }

    private static async Task ReadQuestionAsync(ChannelScene scene)
    {
        var question = await scene.Host.ReadAsync(MessageType.GlobalRequest);
        var (name, wantReply) = Parse(question);
        Assert.Equal(("keepalive@openssh.com", true), (name, wantReply));

        static (string, bool) Parse(byte[] message)
        {
            var request = GlobalRequest.Parse(message);
            return (request.Name, request.WantReply);
        }
    }

    /// <summary>The host sends something, and the client has taken it when it answers.</summary>
    private static async Task SettleAsync(ChannelScene scene)
    {
        await scene.SendAsync(
            (ref writer) => new GlobalRequest { Name = "mock", WantReply = true }.Write(ref writer)
        );
        await scene.Host.ReadAsync(MessageType.RequestFailure);
    }
}
