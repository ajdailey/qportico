using QPortico.Core.Terminal;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Forwarding;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Agent;
using QPortico.Ssh.Tests.Client.Channels;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Login;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Forwarding;

/// <summary>When a host may open a channel to the agent, and how much it may ask.</summary>
public sealed class ForwardedAgentChannelTests : IDisposable
{
    private readonly TestKey _key = TestKey.Ecdsa();

    public void Dispose() => _key.Dispose();

    [Fact]
    public async Task Without_a_program_that_asked_a_channel_is_refused()
    {
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.CreateAsync([agent]);
        await RefusedAsync(scene, ChannelOpenFailure.Prohibited);

        // The host has not taken the agent, so it has no reason to open a channel.
        var refused = await scene.RunAsync(agrees: false);
        await RefusedAsync(scene, ChannelOpenFailure.Prohibited);
        await refused.DisposeAsync();
        await HostTunnel.ReadSignalAsync(scene.Channels, MessageType.ChannelClose, 1_000);

        var first = await scene.RunAsync();
        var second = await scene.RunAsync();
        await first.DisposeAsync();
        await HostTunnel.ReadSignalAsync(scene.Channels, MessageType.ChannelClose, 1_001);
        var number = await scene.OpenAsync(3);
        await second.DisposeAsync();
        await HostTunnel.ReadSignalAsync(scene.Channels, MessageType.ChannelClose, 1_002);
        await RefusedAsync(scene, ChannelOpenFailure.Prohibited);
        // One that was open has no more use.
        Assert.Equal(AgentMessages.Refusal, await scene.AskAsync(number, AgentMessages.List));
        Assert.Equal(0, agent.Connections);
    }

    /// <summary>OpenSSH's server agrees once and lets every later program use the agent.</summary>
    [Fact]
    public async Task After_one_yes_a_refusal_for_a_later_program_does_not_count()
    {
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.CreateAsync([agent]);
        var first = await scene.RunAsync();
        var second = await scene.RunAsync(agrees: false);
        await first.DisposeAsync();
        await HostTunnel.ReadSignalAsync(scene.Channels, MessageType.ChannelClose, 1_000);

        var number = await scene.OpenAsync(2);
        Assert.Single(AgentMessages.Keys(await scene.AskAsync(number, AgentMessages.List)));

        await second.DisposeAsync();
    }

    /// <summary>The host can be faster than our own note that the request is out.</summary>
    [Fact]
    public async Task A_channel_before_the_answer_to_the_request_is_taken()
    {
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.CreateAsync([agent]);
        var starting = scene.Channels.Connection.StartCommandAsync("run", CancellationToken.None);
        var program = await scene.Channels.AcceptAsync();
        Assert.Equal(ForwardingScene.Request, await scene.Channels.ReadRequestAsync(program));

        var number = await scene.OpenAsync(1);
        Assert.Single(AgentMessages.Keys(await scene.AskAsync(number, AgentMessages.List)));

        await scene.Channels.SendAsync(MessageType.ChannelSuccess, program);
        await scene.Channels.AcceptProgramAsync(program);
        await using var command = await starting.Bounded();
    }

    [Fact]
    public async Task A_shell_asks_for_it_too_and_first()
    {
        await using var scene = await ForwardingScene.CreateAsync([]);
        var starting = scene.Channels.Connection.OpenShellAsync(
            "mock",
            new TerminalSize(80, 24),
            CancellationToken.None
        );
        var number = await scene.Channels.AcceptAsync();
        foreach (var name in (string[])[ForwardingScene.Request, "pty-req", "shell"])
        {
            Assert.Equal(name, await scene.Channels.ReadRequestAsync(number));
            await scene.Channels.SendAsync(MessageType.ChannelSuccess, number);
        }
        await using var shell = await starting.Bounded();
    }

    [Fact]
    public async Task More_programs_than_the_bound_are_refused()
    {
        await using var scene = await ForwardingScene.StartAsync();
        for (var i = 1u; i <= ForwardedAgent.MostChannels; i++)
        {
            await scene.OpenAsync(i);
        }

        await RefusedAsync(scene, ChannelOpenFailure.ResourceShortage);

        await scene.Channels.SendAsync(MessageType.ChannelClose, 1);
        await HostTunnel.ReadSignalAsync(scene.Channels, MessageType.ChannelClose, 1_001);
        // The place is free once the channel's own task has ended, which the host does not see.
        await scene.ConnectAsync(9);
        while ((await scene.Channels.Host.ReadAnyAsync())[0] != MessageType.ChannelOpenConfirmation)
        {
            await scene.ConnectAsync(9);
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(AgentRequest.Longest, true)]
    [InlineData(AgentRequest.Longest + 1, false)]
    public async Task A_request_has_a_bound(int length, bool isTaken)
    {
        await using var scene = await ForwardingScene.StartAsync();
        var number = await scene.OpenAsync(1);
        var message = new byte[length];

        var framed = AgentMessages.Framed(message);
        // The window is smaller than the longest request, so the rest follows the host's new window.
        await scene.Channels.SendDataAsync(number, framed[..Math.Min(framed.Length, 30_000)]);

        if (!isTaken)
        {
            await HostTunnel.ReadSignalAsync(scene.Channels, MessageType.ChannelClose, 1_001);
            // It comes after the channel has closed.
            await Wait.Until(() => scene.Channels.Log.Warnings.Count == 1);
            return;
        }
        await scene.Channels.SendDataAsync(number, framed[30_000..60_000]);
        await scene.Channels.ReadGrantAsync(number);
        await scene.Channels.SendDataAsync(number, framed[60_000..]);
        byte[] next;
        do
        {
            next = await scene.Channels.Host.ReadAnyAsync();
        } while (next[0] == MessageType.WindowAdjust);
        Assert.Equal(
            AgentMessages.Framed(AgentMessages.Refusal),
            ChannelData.Parse(next).Data.ToArray()
        );
    }

    [Fact]
    public async Task Requests_have_a_bound_and_come_back()
    {
        var time = new ManualTime();
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.CreateAsync([agent], time: time);
        await scene.RunAsync();
        var number = await scene.OpenAsync(1);
        for (var i = 0; i < ForwardedAgent.MostRequests; i++)
        {
            Assert.Single(AgentMessages.Keys(await scene.AskAsync(number, AgentMessages.List)));
        }

        Assert.Equal(AgentMessages.Refusal, await scene.AskAsync(number, AgentMessages.List));
        Assert.Equal(ForwardedAgent.MostRequests, agent.Connections);
        time.Advance(ForwardedAgent.RequestPause);
        Assert.Single(AgentMessages.Keys(await scene.AskAsync(number, AgentMessages.List)));
    }

    /// <summary>
    /// Root on a host behind could otherwise cut every program of the first host off, whose bind ends the use of
    /// its channel when no request is left.
    /// </summary>
    [Fact]
    public async Task A_host_behind_leaves_requests_for_the_first_one()
    {
        var time = new ManualTime();
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.CreateAsync([agent], time: time);
        await scene.RunAsync();
        var behind = await scene.OpenAsync(1);
        await scene.AskAsync(behind, AgentMessages.Bind(_key, isForwarded: true));
        const int share = ForwardedAgent.MostRequests / 2;
        for (var i = 1; i < share; i++)
        {
            Assert.Single(AgentMessages.Keys(await scene.AskAsync(behind, AgentMessages.List)));
        }

        Assert.Equal(AgentMessages.Refusal, await scene.AskAsync(behind, AgentMessages.List));
        // Nor over a new channel, on which its first message is the bind.
        Assert.Equal(
            AgentMessages.Refusal,
            await scene.AskAsync(
                await scene.OpenAsync(2),
                AgentMessages.Bind(_key, isForwarded: true)
            )
        );
        var own = await scene.OpenAsync(3);
        Assert.Equal([6], await scene.AskAsync(own, AgentMessages.Bind(_key)));
        for (var i = 1; i < share; i++)
        {
            Assert.Single(AgentMessages.Keys(await scene.AskAsync(own, AgentMessages.List)));
        }
        Assert.Equal(AgentMessages.Refusal, await scene.AskAsync(own, AgentMessages.List));
    }

    [Fact]
    public async Task The_lines_in_the_log_have_a_bound()
    {
        await using var scene = await ForwardingScene.StartAsync(new MissingAgent());
        var number = await scene.OpenAsync(1);

        for (var i = 0; i < 2; i++)
        {
            for (var each = 0; each < ForwardedAgent.MostRequests / 2; each++)
            {
                await scene.AskAsync(number, AgentMessages.List);
            }
        }
        Assert.Equal(ForwardedAgent.MostRequests, scene.Channels.Log.Warnings.Count);
        Assert.Contains("not logged", scene.Channels.Log.Warnings.Last(), StringComparison.Ordinal);
        for (var i = 2u; i < 5; i++)
        {
            await scene.OpenAsync(i);
            await scene.Channels.SendDataAsync(i, new byte[4]);
            await HostTunnel.ReadSignalAsync(scene.Channels, MessageType.ChannelClose, i + 1_000);
        }
        Assert.Equal(ForwardedAgent.MostRequests, scene.Channels.Log.Warnings.Count);
    }

    /// <summary>OpenSSH's programs refuse a longer answer, so the keys that do not fit are left out.</summary>
    [Fact]
    public async Task A_list_has_a_bound()
    {
        // 30 KB each; ten do not fit.
        var names = Enumerable.Repeat(new byte[1_000], 30).ToArray();
        var certificates = Enumerable
            .Range(0, 10)
            .Select(serial =>
                (
                    new MockCertificate(_key, _key)
                    {
                        Role = (uint)CertificateRole.User,
                        Serial = (ulong)serial,
                        Principals = names,
                    }.Build(),
                    _key
                )
            )
            .ToArray();
        await using var first = new ScriptedAgent(certificates[..5]);
        await using var second = new ScriptedAgent(certificates[5..]);
        await using var scene = await ForwardingScene.StartAsync(first, second);

        var answer = await scene.AskAsync(await scene.OpenAsync(1), AgentMessages.List);

        Assert.InRange(
            answer.Length,
            AgentFilter.LongestAnswer - 32 * 1024,
            AgentFilter.LongestAnswer
        );
        Assert.Equal(
            certificates[..8].Select(each => each.Item1),
            AgentMessages.Keys(answer).Select(key => key.Blob)
        );
    }

    private static async Task RefusedAsync(ForwardingScene scene, uint reason)
    {
        await scene.ConnectAsync(9);
        Assert.Equal(9u, await HostTunnel.ReadRefusalAsync(scene.Channels, reason));
    }
}
