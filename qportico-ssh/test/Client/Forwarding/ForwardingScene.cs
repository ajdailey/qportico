using System.Buffers.Binary;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Channels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Forwarding;

/// <summary>A connection that forwards agents the test plays, and the host's part.</summary>
internal sealed class ForwardingScene : IAsyncDisposable
{
    internal const string Request = "auth-agent-req@openssh.com";

    private ForwardingScene(ChannelScene channels, Questions questions) =>
        (Channels, Questions) = (channels, questions);

    internal ChannelScene Channels { get; }

    internal Questions Questions { get; }

    /// <summary>Connects. No program runs yet.</summary>
    /// <param name="agents">The user's agents.</param>
    /// <param name="setting">Which keys the host may see; null for all.</param>
    /// <param name="time">The clock.</param>
    internal static async Task<ForwardingScene> CreateAsync(
        IReadOnlyList<IAgentEndpoint> agents,
        SshAgentForwarding? setting = null,
        TimeProvider? time = null
    )
    {
        var questions = new Questions { Allow = (_, _) => Task.FromResult(true) };
#pragma warning disable CA2000 // The scene owns it.
        return new ForwardingScene(
            await ChannelScene.CreateAsync(
                ChannelScene.Target with
                {
                    AgentForwarding = setting ?? new SshAgentForwarding(),
                },
                time,
                agent: new AgentAccess(questions) { FindAgents = () => agents }
            ),
            questions
        );
#pragma warning restore CA2000
    }

    /// <summary>The same with a program that may use the agent.</summary>
    internal static async Task<ForwardingScene> StartAsync(params IAgentEndpoint[] agents)
    {
        var scene = await CreateAsync(agents);
        await scene.RunAsync();
        return scene;
    }

    /// <summary>Starts a program, for which the host takes the agent, or does not.</summary>
    internal async Task<ISshCommand> RunAsync(bool agrees = true)
    {
        var starting = Channels.Connection.StartCommandAsync("run", CancellationToken.None);
        var number = await Channels.AcceptAsync();
        Assert.Equal(Request, await Channels.ReadRequestAsync(number));
        await Channels.SendAsync(
            agrees ? MessageType.ChannelSuccess : MessageType.ChannelFailure,
            number
        );
        await Channels.AcceptProgramAsync(number);
        return await starting.Bounded();
    }

    /// <summary>A program on the host connects to the agent.</summary>
    internal Task ConnectAsync(uint sender, uint window = 1 << 20) =>
        Channels.SendAsync(
            (ref writer) =>
                new ChannelOpen
                {
                    Type = ForwardedAgent.ChannelType,
                    Sender = sender,
                    Window = window,
                    MaximumPacket = 1 << 15,
                }.Write(ref writer)
        );

    /// <returns>Our number of the channel. The host's is <see cref="ChannelScene.Offset"/> more.</returns>
    internal async Task<uint> OpenAsync(uint number, uint window = 1 << 20)
    {
        await ConnectAsync(number + ChannelScene.Offset, window);
        Assert.Equal(
            number,
            await HostTunnel.ReadConfirmationAsync(Channels, number + ChannelScene.Offset)
        );
        return number;
    }

    internal Task SendAsync(uint number, byte[] message) =>
        Channels.SendDataAsync(number, AgentMessages.Framed(message));

    /// <summary>Sends a request and reads the answer.</summary>
    internal async Task<byte[]> AskAsync(uint number, byte[] message)
    {
        await SendAsync(number, message);
        return await ReadAsync(number);
    }

    /// <summary>Reads one answer without its length.</summary>
    internal async Task<byte[]> ReadAsync(uint number)
    {
        var all = new List<byte>();
        while (
            all.Count < sizeof(uint)
            || all.Count - sizeof(uint) < BinaryPrimitives.ReadUInt32BigEndian(all.ToArray())
        )
        {
            all.AddRange(await Channels.ReadDataAsync(number));
        }
        Assert.Equal(all.Count - sizeof(uint), BinaryPrimitives.ReadInt32BigEndian(all.ToArray()));
        return [.. all.Skip(sizeof(uint))];
    }

    public ValueTask DisposeAsync() => Channels.DisposeAsync();
}
