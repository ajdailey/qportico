using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>A host that breaks a rule of the channels loses the connection.</summary>
public sealed class ChannelRuleTests
{
    private const int _window = SessionChannel.CommandWindow;

    private static readonly Dictionary<string, Func<ChannelScene, uint, Task>> _breaches = new()
    {
        ["data over the window"] = async (scene, number) =>
        {
            for (var sent = 0; sent < _window; sent += Channel.MostData)
            {
                await scene.SendDataAsync(number, new byte[Channel.MostData]);
            }
            await scene.SendDataAsync(number, [1]);
        },
        ["error text over the window"] = async (scene, number) =>
        {
            for (var sent = 0; sent < _window; sent += Channel.MostData)
            {
                await scene.SendDataAsync(number, new byte[Channel.MostData], kind: 1);
            }
            await scene.SendDataAsync(number, [1]);
        },
        ["grant over 2^32 - 1"] = (scene, number) =>
            scene.GrantAsync(number, uint.MaxValue - (1 << 20) + 1),
        ["data for an unknown number"] = (scene, _) => scene.SendDataAsync(7, [1]),
        ["close of an unknown number"] = (scene, _) => scene.SendAsync(MessageType.ChannelClose, 7),
        ["data after CLOSE"] = async (scene, number) =>
        {
            await scene.SendAsync(MessageType.ChannelClose, number);
            await scene.SendDataAsync(number, [1]);
        },
        ["a second CLOSE"] = async (scene, number) =>
        {
            await scene.SendAsync(MessageType.ChannelClose, number);
            await scene.SendAsync(MessageType.ChannelClose, number);
        },
        ["a second confirmation"] = (scene, number) => scene.ConfirmAsync(number),
        ["a refusal after the confirmation"] = (scene, number) =>
            scene.SendAsync(
                (ref writer) => new ChannelOpenFailure(number, 2, "mock").Write(ref writer)
            ),
        ["confirmation of an unknown number"] = (scene, _) => scene.ConfirmAsync(7),
        ["success nobody asked for"] = (scene, number) =>
            scene.SendAsync(MessageType.ChannelSuccess, number),
        ["failure nobody asked for"] = (scene, number) =>
            scene.SendAsync(MessageType.ChannelFailure, number),
        ["answer to no global request"] = (scene, _) =>
            scene.Host.SendAsync([MessageType.RequestSuccess]),
        ["refusal of no global request"] = (scene, _) =>
            scene.Host.SendAsync([MessageType.RequestFailure]),
        ["an exit status that is cut"] = (scene, number) =>
            scene.RequestAsync(number, "exit-status", [0, 0]),
        ["a channel message that is cut"] = (scene, _) =>
            scene.Host.SendAsync([MessageType.ChannelData, 0, 0]),
    };

    public static TheoryData<string> Breaches => [.. _breaches.Keys];

    /// <summary>Everything ends with the reason, and the host gets nothing more.</summary>
    [Theory]
    [MemberData(nameof(Breaches))]
    public async Task A_breach_ends_the_connection(string breach)
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync();
        var stopping = command.WaitForExitAsync(CancellationToken.None);
        var closes = breach.Contains("CLOSE", StringComparison.Ordinal);

        await _breaches[breach](scene, number);

        await scene.Connection.Closed.WaitAsync();
        if (closes)
        {
            // The host had closed the channel, so the program's end was known.
            Assert.Null(await stopping.Bounded());
        }
        else
        {
            await ChannelScene.LostAsync(stopping, SshFailure.Other);
        }
        var next = scene.Connection.StartCommandAsync("next", CancellationToken.None);
        await ChannelScene.LostAsync(next, SshFailure.Other);
        var sent = await scene.Host.ReadToEndAsync();
        Assert.All(sent, type => Assert.True(closes && type == MessageType.ChannelClose));
        Assert.Single(scene.Log.Lines, line =>
            line.StartsWith("The connection to mock port 22 has ended: ", StringComparison.Ordinal)
        );
    }

    /// <summary>The largest window the host may name, and the first byte over it.</summary>
    [Fact]
    public async Task A_window_reaches_2_32_minus_1()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync();

        await scene.GrantAsync(number, uint.MaxValue - (1 << 20));
        await command.WriteAsync(new byte[10], CancellationToken.None).AsTask().Bounded();
        Assert.Equal(10, (await scene.ReadDataAsync(number)).Length);
        await scene.GrantAsync(number, 10);
        await scene.SendDataAsync(number, [1]);
        Assert.Equal((1, false), await command.ReadAsync(new byte[9], CancellationToken.None));

        await scene.GrantAsync(number, 1);
        await scene.Connection.Closed.WaitAsync();
    }

    [Fact]
    public async Task A_confirmation_without_room_for_data_ends_the_connection()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var starting = scene.Connection.StartCommandAsync("run", CancellationToken.None);

        await scene.AcceptAsync(most: 0);

        await ChannelScene.LostAsync(starting, SshFailure.Other);
        Assert.Empty(await scene.Host.ReadToEndAsync());
    }

    /// <summary>The first report counts, and the end is known once the host has closed the channel.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_first_of_two_exit_messages_counts(bool status)
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync();
        byte[] signal = [.. Wired.Strings("TERM"u8.ToArray()), 0, .. new byte[8]];
        (string, byte[])[] reports = [("exit-status", [0, 0, 0, 3]), ("exit-signal", signal)];

        foreach (var (type, data) in status ? reports : reports.Reverse())
        {
            await scene.RequestAsync(number, type, data);
        }
        await scene.SendAsync(MessageType.ChannelClose, number);

        var exit = await command.WaitForExitAsync(CancellationToken.None).Bounded();
        Assert.Equal(status ? new(3) : new Core.Terminal.ProgramExit(143, "TERM"), exit);
    }

    /// <summary>Host text is cleaned before anyone sees it.</summary>
    [Fact]
    public async Task An_unknown_signal_is_cleaned()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync();

        await scene.RequestAsync(
            number,
            "exit-signal",
            [.. Wired.Strings("A\e[1mB"u8.ToArray()), 0, .. new byte[8]]
        );
        await scene.SendAsync(MessageType.ChannelClose, number);

        var exit = await command.WaitForExitAsync(CancellationToken.None).Bounded();
        Assert.Equal(255, exit!.Status);
        Assert.DoesNotContain(exit.Signal!, char.IsControl);
        Assert.StartsWith("A", exit.Signal, StringComparison.Ordinal);
    }

    /// <summary>The channel takes the text of a refusal into its exception, cleaned and cut.</summary>
    [Fact]
    public async Task A_refused_channel_says_why_and_leaves_the_connection_open()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var starting = scene.Connection.StartCommandAsync("run", CancellationToken.None);
        var number = await scene.ReadOpenAsync();
        var text = "no\r\n\e]0;x\a" + new string('x', 5_000);

        await scene.SendAsync(
            (ref writer) => new ChannelOpenFailure(number, 1, text).Write(ref writer)
        );

        var e = await ChannelScene.LostAsync(starting, SshFailure.RequestRefused);
        Assert.DoesNotContain(e.Message, char.IsControl);
        Assert.InRange(e.Message.Length, 100, WireLimits.Text + 100);
        await scene.StartAsync();
    }

    /// <summary>A host opens a channel for something nobody has turned on.</summary>
    [Theory]
    [InlineData("x11")]
    [InlineData("auth-agent@openssh.com")]
    [InlineData("session")]
    [InlineData("mock")]
    public async Task A_channel_of_the_host_is_refused(string type)
    {
        await using var scene = await ChannelScene.CreateAsync();

        await scene.SendAsync(
            (ref writer) =>
                new ChannelOpen
                {
                    Type = type,
                    Sender = 9,
                    Window = 1,
                    MaximumPacket = 1,
                }.Write(ref writer)
        );

        var refusal = ChannelOpenFailure.Parse(
            await scene.Host.ReadAsync(MessageType.ChannelOpenFailure)
        );
        Assert.Equal((9u, ChannelOpenFailure.UnknownType), (refusal.Recipient, refusal.Reason));
        await scene.StartAsync();
    }

    /// <summary>The host's requests are refused, and only those that ask for an answer get one.</summary>
    [Fact]
    public async Task Requests_of_the_host_are_refused()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (_, number) = await scene.StartAsync();

        await scene.RequestAsync(number, "mock", [1, 2]);
        await scene.RequestAsync(number, "mock", [1, 2], wantReply: true);
        await scene.ReadAsync(MessageType.ChannelFailure, number);
        foreach (var wantReply in new[] { false, true })
        {
            await scene.SendAsync(
                (ref writer) =>
                    new GlobalRequest { Name = "mock", WantReply = wantReply }.Write(ref writer)
            );
        }
        await scene.Host.ReadAsync(MessageType.RequestFailure);
        await scene.Host.SendAsync([192, 1]);
        await scene.Host.ReadAsync(MessageType.Unimplemented);
    }
}
