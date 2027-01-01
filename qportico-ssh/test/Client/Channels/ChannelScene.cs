using System.Net;
using QPortico.Core.Concurrency;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>
/// A <see cref="Connection"/> to a <see cref="ScriptedHost"/>, and the host's part of its channels. The
/// host's number of a channel is ours plus <see cref="Offset"/>, so a mix-up shows.
/// </summary>
internal sealed class ChannelScene : IAsyncDisposable
{
    internal const uint Offset = 1_000;

    private readonly OpenLink _open;
    private readonly TestWorkers _workers;

    private ChannelScene(
        OpenLink open,
        SshTarget target,
        TimeProvider time,
        TestLog log,
        Func<DnsEndPoint, CancellationToken, Task<Link>>? connect,
        AgentAccess? agent
    )
    {
        (_open, Log) = (open, log);
        _workers = new TestWorkers(log);
        var protection = new SshProtection(
            "mock",
            "mock",
            new SshHostKey("mock", 22, "mock", "mock")
        );
#pragma warning disable CA2000 // The connection owns it.
        var login = new OpenLogin(open.Link, protection) { Exchange = open.Exchange };
#pragma warning restore CA2000
        Connection = Connection.Start(login, target, log, _workers.Workers, time, connect, agent);
    }

    internal static SshTarget Target { get; } =
        new("mock", "someone") { KnownHosts = [], KeepAlive = TimeSpan.Zero };

    internal Connection Connection { get; }

    internal Workers Workers => _workers.Workers;

    internal TestLog Log { get; }

    internal ScriptedHost Host => _open.Host;

    /// <summary>Connects.</summary>
    /// <param name="target">Without keep-alive when the test says nothing.</param>
    /// <param name="time">The clock of every part.</param>
    /// <param name="policy">When new keys are due.</param>
    /// <param name="cipher">The cipher in both directions.</param>
    /// <param name="room">See <see cref="DuplexStream.Create"/>.</param>
    /// <param name="wrap">Puts a stream of the test around the client's end.</param>
    /// <param name="connect">Reaches the target of a remote tunnel.</param>
    /// <param name="agent">What agent forwarding needs.</param>
    internal static async Task<ChannelScene> CreateAsync(
        SshTarget? target = null,
        TimeProvider? time = null,
        RekeyPolicy? policy = null,
        string cipher = OpenLink.Older,
        int room = int.MaxValue,
        Func<Stream, Stream>? wrap = null,
        Func<DnsEndPoint, CancellationToken, Task<Link>>? connect = null,
        AgentAccess? agent = null
    )
    {
        var log = new TestLog();
#pragma warning disable CA2000 // The scene owns it.
        var open = await OpenLink.CreateAsync(
            time,
            policy,
            cipher: cipher,
            room: room,
            log: log,
            wrap: wrap
        );
#pragma warning restore CA2000
        return new ChannelScene(
            open,
            target ?? Target,
            time ?? TimeProvider.System,
            log,
            connect,
            agent
        );
    }

    /// <summary>Starts a command, which the host accepts.</summary>
    /// <param name="window">The input the host takes.</param>
    /// <param name="most">The most input in one packet.</param>
    internal async Task<(ISshCommand Command, uint Number)> StartAsync(
        uint window = 1 << 20,
        uint most = 1 << 15
    )
    {
        var starting = Connection.StartCommandAsync("run", CancellationToken.None);
        var number = await AcceptAsync(window, most);
        await AcceptProgramAsync(number);
        return (await starting.Bounded(), number);
    }

    /// <summary>The host reads the request for a channel and opens it.</summary>
    /// <returns>Our number of it.</returns>
    internal async Task<uint> AcceptAsync(uint window = 1 << 20, uint most = 1 << 15)
    {
        var number = await ReadOpenAsync();
        await ConfirmAsync(number, window, most);
        return number;
    }

    internal async Task<uint> ReadOpenAsync() =>
        ChannelOpen.Parse(await Host.ReadAsync(MessageType.ChannelOpen)).Sender;

    internal Task ConfirmAsync(uint number, uint window = 1 << 20, uint most = 1 << 15) =>
        SendAsync(
            (ref writer) =>
                new ChannelOpenConfirmation(number, number + Offset, window, most).Write(ref writer)
        );

    /// <summary>The host agrees to the program.</summary>
    internal async Task AcceptProgramAsync(uint number)
    {
        Assert.Equal("exec", await ReadRequestAsync(number));
        await SendAsync(MessageType.ChannelSuccess, number);
    }

    /// <summary>The host reads a request about a channel.</summary>
    /// <returns>Its name.</returns>
    internal async Task<string> ReadRequestAsync(uint number)
    {
        var request = ChannelRequest.Parse(await Host.ReadAsync(MessageType.ChannelRequest));
        Assert.Equal(number + Offset, request.Recipient);
        return request.Type;
    }

    /// <summary>The host reads a message with nothing but a channel's number.</summary>
    internal async Task ReadAsync(byte type, uint number) =>
        Assert.Equal(number + Offset, ChannelSignal.Parse(await Host.ReadAsync(type), type));

    internal async Task<uint> ReadGrantAsync(uint number)
    {
        var grant = WindowAdjust.Parse(await Host.ReadAsync(MessageType.WindowAdjust));
        Assert.Equal(number + Offset, grant.Recipient);
        return grant.Bytes;
    }

    internal async Task<byte[]> ReadDataAsync(uint number)
    {
        var data = ChannelData.Parse(await Host.ReadAsync(MessageType.ChannelData));
        Assert.Equal(number + Offset, data.Recipient);
        return data.Data.ToArray();
    }

    internal Task SendAsync(Writing message) => Host.SendAsync(Wired.Bytes(message));

    internal Task SendAsync(byte type, uint number) =>
        SendAsync((ref writer) => ChannelSignal.Write(ref writer, type, number));

    internal Task SendDataAsync(uint number, byte[] data, uint? kind = null) =>
        SendAsync(
            (ref writer) =>
            {
                writer.Byte(
                    kind is null ? MessageType.ChannelData : MessageType.ChannelExtendedData
                );
                writer.UInt32(number);
                if (kind is { } value)
                {
                    writer.UInt32(value);
                }
                writer.String(data);
            }
        );

    internal Task GrantAsync(uint number, uint bytes) =>
        SendAsync((ref writer) => new WindowAdjust(number, bytes).Write(ref writer));

    internal Task RequestAsync(uint number, string type, byte[] data, bool wantReply = false) =>
        SendAsync(
            (ref writer) =>
                new ChannelRequest
                {
                    Recipient = number,
                    Type = type,
                    WantReply = wantReply,
                    Data = data,
                }.Write(ref writer)
        );

    /// <summary>Waits for an operation that the end of the connection fails.</summary>
    internal static async Task<SshException> LostAsync(Task waiting, SshFailure failure)
    {
        var e = await Assert.ThrowsAsync<SshException>(() => waiting.Bounded());
        Assert.True(e.Failure == failure, e.ToString());
        return e;
    }

    public async ValueTask DisposeAsync()
    {
        // The clock can stand still, so the host's end ends the wait for DISCONNECT.
        Host.HangUp();
        await Connection.DisposeAsync().AsTask().Bounded();
        await _workers.DisposeAsync();
        await _open.DisposeAsync();
    }
}
