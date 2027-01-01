using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>
/// New keys on an open connection, with a host that keeps the rules. The host derives its keys with
/// the identifier of the first exchange, so nothing it reads or sends would open with another.
/// </summary>
public sealed class NewKeysTests
{
    public static TheoryData<string, bool> Ciphers =>
        new()
        {
            { "aes256-gcm@openssh.com", true },
            { "chacha20-poly1305@openssh.com", true },
            { OpenLink.Older, true },
            { OpenLink.Older, false },
        };

    [Theory]
    [MemberData(nameof(Ciphers))]
    public async Task The_host_asks_and_both_directions_go_on(string cipher, bool strict)
    {
        await using var open = await OpenLink.CreateAsync(strict: strict, cipher: cipher);
        var cookies = new HashSet<string> { open.Host.ClientCookie };
        for (var round = 0; round < 3; round++)
        {
            var reading = open.ReadAsync();
            // As OpenSSH does, the host names the strict exchange in its first KEXINIT only.
            open.Host.Init = open.Host.Init with { KeyExchanges = [open.Host.KeyExchange] };

            await open.Host.RenewAsync();

            Assert.True(cookies.Add(open.Host.ClientCookie), "A cookie came twice.");
            await open.Host.SendAsync(OpenLink.Data(round));
            Assert.Equal(round, await reading.Bounded());
            await open.SendAsync(round).Bounded();
            Assert.Equal(round, await open.HostReadAsync());
        }
    }

    /// <summary>Before the login has ended there is one flow, which waits for an answer.</summary>
    [Fact]
    public async Task The_host_can_ask_during_the_login()
    {
        using var host = OpenLink.CreateHost();
        await using var attempt = new Attempt(host.Near);
        var playing = PlayAsync();

        await attempt.ExchangeAsync().Beside(playing);

        var asking = attempt.RequestServiceAsync();

        await Extensions.Together(playing, asking);
        Assert.Equal("ssh-userauth", await asking);

        async Task PlayAsync()
        {
            await host.StartAsync();
            await host.ReplyAsync();
            await host.NewKeysAsync();
            await host.SendInitAsync();
            // The client's request was under way.
            await host.ReadAsync(MessageType.ServiceRequest);
            await host.ReadInitAsync();
            await host.ReplyAsync();
            await host.NewKeysAsync();
            await host.SendAcceptAsync();
        }
    }

    /// <summary>A limit is reached by the message before; the next one waits for new keys.</summary>
    [Theory]
    [InlineData("sent bytes")]
    [InlineData("sent packets")]
    [InlineData("received bytes")]
    [InlineData("received packets")]
    [InlineData("time")]
    public async Task We_ask_when_a_limit_is_reached(string limit)
    {
        var time = new ManualTime();
        var policy = new RekeyPolicy(time)
        {
            MostBytes = limit.EndsWith("bytes", StringComparison.Ordinal) ? 2_000 : long.MaxValue,
            // The login has used one in each direction.
            MostPackets = limit.EndsWith("packets", StringComparison.Ordinal) ? 3 : uint.MaxValue,
        };
        await using var open = await OpenLink.CreateAsync(time, policy);
        for (var round = 0; round < 2; round++)
        {
            await UseAsync(most: false);
            await open.SendAsync(1).Bounded();
            Assert.Equal(1, await open.HostReadAsync());
            await UseAsync(most: true);

            var reading = open.ReadAsync();
            var sending = open.SendAsync(2);
            await open.Host.AnswerAsync();
            await sending.Bounded();
            Assert.Equal(2, await open.HostReadAsync());
            await open.Host.SendAsync(OpenLink.Data(3));
            Assert.Equal(3, await reading.Bounded());
            // The next round has one packet less behind it.
            await open.SendAsync(4).Bounded();
            Assert.Equal(4, await open.HostReadAsync());
            if (limit == "sent packets")
            {
                break;
            }
        }

        async Task UseAsync(bool most)
        {
            switch (limit)
            {
                case "sent bytes" when most:
                    await open.SendAsync(0, 2_000).Bounded();
                    Assert.Equal(0, await open.HostReadAsync());
                    break;
                case "sent packets" when most:
                    await open.SendAsync(0).Bounded();
                    Assert.Equal(0, await open.HostReadAsync());
                    break;
                case "received bytes" when most:
                    await open.Host.SendAsync(OpenLink.Data(0, 2_000));
                    Assert.Equal(0, await open.ReadAsync().Bounded());
                    break;
                case "received packets":
                    await open.Host.SendAsync(OpenLink.Data(0));
                    Assert.Equal(0, await open.ReadAsync().Bounded());
                    break;
                case "time":
                    time.Advance(most ? TimeSpan.FromTicks(1) : HourLess());
                    break;
            }
        }

        static TimeSpan HourLess() => TimeSpan.FromHours(1) - TimeSpan.FromTicks(1);
    }

    /// <summary>The values of the design.</summary>
    [Fact]
    public void The_limits_are_those_of_the_documents()
    {
        var policy = new RekeyPolicy(TimeProvider.System);

        Assert.Equal(1_073_741_824, policy.MostBytes);
        Assert.Equal(2_147_483_648, policy.MostPackets);
        Assert.Equal(TimeSpan.FromHours(1), policy.MostTime);
    }

    /// <summary>The same flow would wait for the exchange that only it can receive.</summary>
    [Fact]
    public async Task We_do_not_ask_before_the_login_has_ended()
    {
        using var host = OpenLink.CreateHost();
        await using var attempt = new Attempt(host.Near)
        {
            Policy = new RekeyPolicy(TimeProvider.System) { MostPackets = 1 },
        };
        var playing = PlayAsync();
        await attempt.ExchangeAsync().Beside(playing);

        await attempt.RequestServiceAsync().Beside(playing);
        await attempt.RequestServiceAsync().Beside(playing);

        await playing.Bounded();

        async Task PlayAsync()
        {
            await host.PlayAsync();
            await host.AcceptAsync();
        }
    }

    /// <summary>
    /// After our <c>KEXINIT</c> the host's messages under way still arrive, and none of ours goes out
    /// before our <c>NEWKEYS</c>.
    /// </summary>
    [Fact]
    public async Task What_is_under_way_arrives_and_ours_is_held()
    {
        await using var open = await OpenLink.CreateAsync(policy: AfterPackets(1));
        var reading = ReadAllAsync();
        var sending = open.SendAsync(7);
        await open.Host.ReadInitAsync();

        for (var i = 0; i < 3; i++)
        {
            await open.Host.SendAsync(OpenLink.Data(i));
        }
        var arrived = await reading.Bounded();
        Assert.Equal([0, 1, 2], arrived);
        var last = open.ReadAsync();
        await open.Host.SendInitAsync();
        // Each of these takes the client's next message and no other.
        await open.Host.ReplyAsync();
        await open.Host.NewKeysAsync();

        Assert.Equal(7, await open.HostReadAsync());
        await sending.Bounded();
        await open.Host.SendAsync(OpenLink.Data(3));
        Assert.Equal(3, await last.Bounded());

        async Task<int[]> ReadAllAsync() =>
            [await open.ReadAsync(), await open.ReadAsync(), await open.ReadAsync()];
    }

    [Fact]
    public async Task A_message_canceled_while_it_is_held_is_never_sent()
    {
        await using var open = await OpenLink.CreateAsync(policy: AfterPackets(2));
        await open.SendAsync(1).Bounded();
        Assert.Equal(1, await open.HostReadAsync());
        var reading = open.ReadAsync();
        using var cancel = new CancellationTokenSource();
        var held = open.SendWithAsync(2, cancel.Token);
        await open.Host.ReadInitAsync();

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => held.Bounded());
        var next = open.SendAsync(3);
        await open.Host.SendInitAsync();
        await open.Host.ReplyAsync();
        await open.Host.NewKeysAsync();
        Assert.Equal(3, await open.HostReadAsync());
        await next.Bounded();
        await open.Host.SendAsync(OpenLink.Data(4));
        Assert.Equal(4, await reading.Bounded());
    }

    /// <summary>
    /// The host's <c>KEXINIT</c> arrives while ours waits for the host to take it: each is the answer
    /// to the other.
    /// </summary>
    [Fact]
    public async Task Both_sides_ask_at_once()
    {
        await using var open = await OpenLink.CreateAsync(policy: AfterPackets(2), room: 1);
        await open.SendAsync(1).Bounded();
        var reading = open.ReadAsync();
        var sending = open.SendAsync(2);

        await open.Host.SendInitAsync();
        Assert.Equal(1, await open.HostReadAsync());
        await open.Host.ReadInitAsync();
        await open.Host.ReplyAsync();
        await open.Host.NewKeysAsync();

        Assert.Equal(2, await open.HostReadAsync());
        await sending.Bounded();
        await open.Host.SendAsync(OpenLink.Data(3));
        Assert.Equal(3, await reading.Bounded());
    }

    /// <summary>The host asks while the send flow is in the middle of a message.</summary>
    [Fact]
    public async Task The_answer_follows_the_message_that_goes_out()
    {
        var time = new ManualTime();
        await using var open = await OpenLink.CreateAsync(time, room: 1);
        await open.SendAsync(1).Bounded();
        var reading = open.ReadAsync();
        var sending = open.SendAsync(2);
        Assert.False(sending.IsCompleted);

        await open.Host.SendInitAsync();
        // The receive flow has taken it and waits for the send flow.
        await time.TimerMade.Bounded();

        Assert.Equal(1, await open.HostReadAsync());
        Assert.Equal(2, await open.HostReadAsync());
        await sending.Bounded();
        await open.Host.ReadInitAsync();
        await open.Host.ReplyAsync();
        await open.Host.NewKeysAsync();
        await open.Host.SendAsync(OpenLink.Data(3));
        Assert.Equal(3, await reading.Bounded());
    }

    /// <summary>
    /// A host with one flow sends a lot right after its <c>NEWKEYS</c> and takes nothing meanwhile.
    /// Our messages fill the other direction, and we must go on receiving all the same.
    /// </summary>
    [Fact]
    public async Task Both_directions_can_be_full_after_the_new_keys()
    {
        const int many = 20;
        await using var open = await OpenLink.CreateAsync(room: 1);
        var reading = ReadManyAsync();
        await open.Host.SendInitAsync();
        await open.Host.ReadInitAsync();
        await open.Host.ReplyAsync();
        var sending = SendManyAsync();
        await open.Host.SendNewKeysAsync();

        for (var i = 0; i < many; i++)
        {
            await open.Host.SendAsync(OpenLink.Data(i));
        }

        await reading.Bounded();
        await open.Host.ReadNewKeysAsync();
        for (var i = 0; i < many; i++)
        {
            Assert.Equal(i, await open.HostReadAsync());
        }
        await sending.Bounded();

        async Task ReadManyAsync()
        {
            for (var i = 0; i < many; i++)
            {
                Assert.Equal(i, await open.ReadAsync());
            }
        }

        async Task SendManyAsync()
        {
            for (var i = 0; i < many; i++)
            {
                await open.SendAsync(i);
            }
        }
    }

    /// <summary>
    /// A message comes in the middle of the end of an exchange, when the limits still are those of the
    /// old keys: the client reads the clock just then.
    /// </summary>
    [Fact]
    public async Task The_end_of_an_exchange_does_not_make_new_keys_due_again()
    {
        var time = new ManualTime();
        await using var open = await OpenLink.CreateAsync(time);
        time.Advance(TimeSpan.FromHours(1) - TimeSpan.FromTicks(1));
        var reading = open.ReadAsync();
        await open.Host.SendInitAsync();
        await open.Host.ReadInitAsync();
        await open.Host.ReplyAsync();
        await open.Host.ReadNewKeysAsync();
        time.Advance(TimeSpan.FromTicks(1));
        // The host can have the message before the call returns.
        var sending = new TaskCompletionSource<Task>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        time.NextRead = () => sending.SetResult(open.SendAsync(1));

        await open.Host.SendNewKeysAsync();

        Assert.Equal(1, await open.HostReadAsync());
        await (await sending.Task.Bounded()).Bounded();
        await open.Host.SendAsync(OpenLink.Data(2));
        Assert.Equal(2, await reading.Bounded());
    }

    [Fact]
    public async Task A_later_exchange_has_a_new_pair_and_clears_it()
    {
        var made = new List<Secret>();
        using var host = OpenLink.CreateHost();
        await using var attempt = new Attempt(host.Near)
        {
            CreateAgreement = name =>
            {
                Secret.Made = made.Add;
                try
                {
                    return KeyAgreement.Create(name);
                }
                finally
                {
                    Secret.Made = null;
                }
            },
        };
        var playing = PlayAsync();
        await attempt.ExchangeAsync().Beside(playing);

        await Extensions.Together(playing, attempt.RequestServiceAsync());

        Assert.Equal(2, made.Count);
        Assert.All(made, secret => Assert.Throws<ObjectDisposedException>(() => secret.Array));

        async Task PlayAsync()
        {
            await host.StartAsync();
            await host.ReplyAsync();
            await host.NewKeysAsync();
            await host.SendInitAsync();
            // The client's request was under way.
            await host.ReadAsync(MessageType.ServiceRequest);
            await host.ReadInitAsync();
            await host.ReplyAsync();
            await host.NewKeysAsync();
            await host.SendAcceptAsync();
        }
    }

    private static RekeyPolicy AfterPackets(uint packets) =>
        new(TimeProvider.System) { MostPackets = packets };
}
