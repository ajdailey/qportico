using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>
/// A jump host that fails, or that wants to do harm. It carries every byte between the client and the destination, so
/// only the destination's own key and codes tell what comes from there.
/// </summary>
public sealed class JumpFailureTests : IDisposable
{
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan _most = TimeSpan.FromSeconds(14);
    private static readonly TimeSpan _long = TimeSpan.FromMinutes(10);

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_failed_login_names_the_jump_host()
    {
        await using var scene = Scene();
        await scene.Way.StartAsync(LoginScene.Password);

        var e = await scene.Way.FailAsync(SshFailure.LoginRefused);

        Assert.Equal("mock.example", e.JumpHost?.Host);
        Assert.StartsWith(
            "The jump host someone@mock.example:22: ",
            e.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task A_jump_host_can_refuse_to_connect()
    {
        await using var scene = Scene();
        await scene.LogInAsync();
        var number = (await scene.ReadOpenAsync()).Sender;

        await scene.SendAsync(
            (ref writer) =>
                new ChannelOpenFailure(
                    number,
                    ChannelOpenFailure.Prohibited,
                    "mock\e[2J\nline"
                ).Write(ref writer)
        );

        var e = await FailAsync(scene, SshFailure.RequestRefused, isJumpHost: true);
        Assert.DoesNotContain('\e', e.Message);
        Assert.DoesNotContain('\n', e.Message);
        Assert.Equal([MessageType.Disconnect], await scene.Jump.ReadToEndAsync());
    }

    /// <summary>The jump host answers as the destination, with its own key.</summary>
    [Fact]
    public async Task Only_the_key_of_the_destination_vouches_for_it()
    {
        using var real = new ScriptedHost();
        var file = _folder.File("known_hosts");
        await File.WriteAllTextAsync(
            file,
            $"[{JumpScene.Name}]:{JumpScene.Port} {PublicKey.Parse(real.OwnKey).Line}\n",
            CancellationToken.None
        );
        await using var scene = Scene(change: target => target with { KnownHosts = [file] });
        await scene.ReachAsync();
        await scene.Destination.StartAsync();
        await scene.Destination.ReplyAsync();

        await FailAsync(scene, SshFailure.HostKeyChanged, isJumpHost: false);
    }

    [Theory]
    [InlineData("confirms twice")]
    [InlineData("refuses after it confirmed")]
    [InlineData("sends too much")]
    [InlineData("hangs up")]
    public async Task A_jump_host_that_breaks_the_protocol_is_named(string what)
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<SshTrust>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        await using var scene = Scene(
            new Questions
            {
                Trust = (_, cancel) =>
                {
                    asked.TrySetResult();
                    return new(release.Task.WaitAsync(cancel));
                },
                Jumps = new() { [22] = Trusting() },
            }
        );
        var number = await scene.ReachAsync();
        await scene.Destination.StartAsync();
        await scene.Destination.ReplyAsync();
        await asked.Task.Bounded();

        switch (what)
        {
            case "confirms twice":
                await scene.ConfirmAsync(number);
                break;
            case "refuses after it confirmed":
                await scene.SendAsync(
                    (ref writer) => new ChannelOpenFailure(number, 2, "mock").Write(ref writer)
                );
                break;
            case "sends too much":
                // Nobody reads while the user is asked.
                var data = new byte[1 << 15];
                try
                {
                    for (var i = 0; i < 80; i++)
                    {
                        await scene.SendDataAsync(number, data);
                    }
                }
                catch (IOException)
                {
                    // The client has hung up.
                }
                break;
            default:
                scene.Jump.HangUp();
                break;
        }
        // The answer comes too late.
        await scene.Way.Workers.IdleAsync();
        release.SetResult(SshTrust.Once);

        await FailAsync(
            scene,
            what == "hangs up" ? SshFailure.ConnectionLost : SshFailure.Other,
            isJumpHost: true
        );
    }

    /// <summary>A jump host that goes after the destination has refused a password is not a refused login.</summary>
    [Fact]
    public async Task A_lost_jump_host_is_no_refused_login()
    {
        await using var scene = Scene(
            new Questions { Trust = OnceAsync, Passwords = ["mock", "mock"] },
            new SshPasswordCredential()
        );
        await scene.Way.StartAsync();
        await scene.Jump.SendAsync([MessageType.LoginSuccess]);
        var number = (await scene.ReadOpenAsync()).Sender;
        await scene.ConfirmAsync(number);
        scene.Relay(number);
        await scene.Destination.PlayAsync();
        await scene.Destination.ReadAsync(MessageType.LoginRequest);
        await RefuseAsync(scene.Destination);
        await scene.Destination.ReadAsync(MessageType.LoginRequest);
        await RefuseAsync(scene.Destination);
        await scene.Destination.ReadAsync(MessageType.LoginRequest);

        scene.Jump.HangUp();

        await FailAsync(scene, SshFailure.ConnectionLost, isJumpHost: true);
    }

    /// <summary>
    /// The session ends with an error in every case. An end like that of a program would hide that its output is cut.
    /// </summary>
    [Theory]
    [InlineData("jump host hangs up", true)]
    [InlineData("jump host says goodbye", true)]
    [InlineData("channel ends", false)]
    [InlineData("channel closes", false)]
    [InlineData("byte changed", false)]
    public async Task A_broken_connection_never_looks_like_an_end_in_order(
        string what,
        bool isJumpHost
    )
    {
        await using var scene = Scene();
        var (connection, number) = await scene.ConnectAsync();
        var starting = connection.StartCommandAsync("mock", CancellationToken.None);
        var open = ChannelOpen
            .Parse(await scene.Destination.ReadAsync(MessageType.ChannelOpen))
            .Sender;
        await scene.Destination.SendAsync(
            Wired.Bytes(
                (ref writer) =>
                    new ChannelOpenConfirmation(open, 0, 1 << 20, 1 << 15).Write(ref writer)
            )
        );
        await scene.Destination.ReadAsync(MessageType.ChannelRequest);
        await scene.Destination.SendAsync(
            Wired.Bytes(
                (ref writer) => ChannelSignal.Write(ref writer, MessageType.ChannelSuccess, open)
            )
        );
        await using var command = await starting.Bounded();
        var reading = command.ReadAsync(new byte[10], CancellationToken.None).AsTask();

        switch (what)
        {
            case "jump host hangs up":
                scene.Jump.HangUp();
                break;
            case "jump host says goodbye":
                await scene.SendAsync(
                    (ref writer) =>
                    {
                        writer.Byte(MessageType.Disconnect);
                        writer.UInt32(11);
                        writer.Text("mock");
                        writer.Text("");
                    }
                );
                break;
            case "channel ends":
                await scene.SendAsync(MessageType.ChannelEof, number);
                break;
            case "channel closes":
                await scene.SendAsync(MessageType.ChannelClose, number);
                break;
            default:
                scene.Change = data =>
                {
                    data[^1] ^= 1;
                    return data;
                };
                // A damaged packet is refused only after as many bytes as the longest one has.
                try
                {
                    for (var i = 0; i < 4; i++)
                    {
                        await scene.Destination.SendAsync(
                            Wired.Bytes(
                                (ref writer) =>
                                    new ChannelData
                                    {
                                        Recipient = open,
                                        Data = new byte[30_000],
                                    }.Write(ref writer)
                            )
                        );
                    }
                }
                catch (IOException)
                {
                    // The client had enough of them and has closed. Its reason is looked at below.
                }
                break;
        }

        var e = await Assert.ThrowsAsync<SshException>(() => reading.Bounded());
        Assert.Equal(isJumpHost ? "mock.example" : null, e.JumpHost?.Host);
        Assert.Equal(
            what == "byte changed" ? SshFailure.Other : SshFailure.ConnectionLost,
            e.Failure
        );
        // The connection to the jump host goes with the one it carried.
        await scene.Way.Workers.IdleAsync();
    }

    /// <summary>Fourteen of fifteen seconds pass on each host, and ten minutes in each question.</summary>
    [Fact]
    public async Task Each_host_has_its_own_time()
    {
        var time = new ManualTime();
        var questions = new Questions
        {
            Trust = (_, _) =>
            {
                time.Advance(_long);
                return ValueTask.FromResult(SshTrust.Once);
            },
        };
        await using var scene = Scene(questions, time: time);
        await scene.Way.StartAsync();
        time.Advance(_most);
        await scene.Jump.SendAsync([MessageType.LoginSuccess]);
        var number = (await scene.ReadOpenAsync()).Sender;
        time.Advance(_most);
        await scene.ConfirmAsync(number);
        scene.Relay(number);
        await scene.Destination.PlayAsync();
        await scene.Destination.ReadAsync(MessageType.LoginRequest);
        await scene.Destination.SendAsync([MessageType.LoginSuccess]);

        await scene.Way.Login.Bounded();
    }

    [Fact]
    public async Task The_time_of_the_jump_host_can_run_out()
    {
        var time = new ManualTime();
        await using var scene = Scene(time: time);
        await scene.Way.StartAsync();

        time.Advance(_limit);

        var e = await FailAsync(scene, SshFailure.TimedOut, isJumpHost: true);
        Assert.Equal(_limit, e.Limit);
    }

    /// <summary>The login on the jump host is over, so the time is that of the destination.</summary>
    [Fact]
    public async Task A_jump_host_that_does_not_answer_uses_up_the_time_of_the_destination()
    {
        var time = new ManualTime();
        await using var scene = Scene(time: time);
        await scene.LogInAsync();
        await scene.ReadOpenAsync();

        time.Advance(_limit);

        var e = await FailAsync(scene, SshFailure.TimedOut, isJumpHost: false);
        Assert.Contains("someone@mock.example:22", e.Message, StringComparison.Ordinal);
        Assert.Equal(_limit, e.Limit);
    }

    /// <summary>
    /// The jump host takes nothing any more while the connection ends. Each step has a second. When it reads again,
    /// the channel is closed before the goodbye.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_jump_host_that_takes_nothing_holds_up_the_end_by_a_bounded_time(
        bool readsAgain
    )
    {
        var step = TimeSpan.FromSeconds(1);
        var time = new ManualTime();
        await using var scene = Scene(time: time, jump: new ScriptedHost(room: 1));
        var (connection, _) = await scene.ConnectAsync();
        var gate = scene.StopReading();
        try
        {
            var before = scene.Jump.Near.Writes;
            // The host takes the first one, the stream has room for the second.
            var starting = Enumerable
                .Range(0, 3)
                .Select(_ => connection.StartCommandAsync("mock", CancellationToken.None))
                .ToList();
            await Wait.Until(() => scene.Jump.Near.Writes == before + starting.Count);

            var ending = connection.DisposeAsync().AsTask();
            // The goodbye to the destination.
            await time.DueIn(step).Bounded();
            time.Advance(step);
            // The end of the channel.
            await time.DueIn(step).Bounded();
            if (readsAgain)
            {
                gate.SetResult();
            }
            else
            {
                time.Advance(step);
                // The goodbye to the jump host.
                await time.DueIn(step).Bounded();
                time.Advance(step);
            }

            await ending.Bounded();
            foreach (var each in starting)
            {
                await Assert.ThrowsAsync<SshException>(() => each.Bounded());
            }
            if (readsAgain)
            {
                await Wait.Until(() => scene.Seen.Contains(MessageType.Disconnect));
                Assert.Equal(
                    [MessageType.ChannelClose, MessageType.Disconnect],
                    scene.Seen.Where(each => each != MessageType.ChannelData)
                );
            }
        }
        finally
        {
            gate.TrySetResult();
        }
    }

    private static async Task<SshException> FailAsync(
        JumpScene scene,
        SshFailure failure,
        bool isJumpHost
    )
    {
        var e = await Assert.ThrowsAsync<SshException>(() => scene.Way.Login.Bounded());
        Assert.True(e.Failure == failure, e.ToString());
        Assert.Equal(isJumpHost ? "mock.example" : null, e.JumpHost?.Host);
        await scene.Way.Workers.IdleAsync();
        return e;
    }

    private static Questions Trusting() => new() { Trust = OnceAsync };

    private static ValueTask<SshTrust> OnceAsync(SshHostKey key, CancellationToken cancel) =>
        ValueTask.FromResult(SshTrust.Once);

    private static Task RefuseAsync(ScriptedHost host) =>
        host.SendAsync([
            MessageType.LoginFailure,
            .. Wired.Strings(Encoding.ASCII.GetBytes(LoginScene.Password)),
            0,
        ]);

    private static JumpScene Scene(
        Questions? questions = null,
        SshCredential? behind = null,
        Func<SshTarget, SshTarget>? change = null,
        TimeProvider? time = null,
        ScriptedHost? jump = null
    ) =>
        new()
        {
            Way = new LoginScene
            {
                Host = jump ?? new ScriptedHost(),
                Questions = questions ?? Trusting(),
                Time = time ?? TimeProvider.System,
                Timeout = time is null ? TestSettings.Bound : _limit,
                Change = each =>
                {
                    var target = JumpScene.Behind(each, behind is null ? [] : [behind]);
                    return change is null ? target : change(target);
                },
            },
        };
}
