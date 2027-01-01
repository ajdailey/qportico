using System.Net;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>The messages of a host that listens for the client.</summary>
internal static class HostTunnel
{
    internal const string Address = "mock.address";

    /// <summary>The data the host takes at first on its connection.</summary>
    internal const int Window = 1 << 20;

    internal static async Task<ISshTunnel> OpenAsync(
        ChannelScene scene,
        int port = 4_000,
        string address = Address
    )
    {
        var opening = AskAsync(scene, port, address);
        await ReadListenAsync(scene, "tcpip-forward", port, wantReply: true, address);
        await scene.Host.SendAsync([MessageType.RequestSuccess]);
        return await opening.Bounded();
    }

    internal static Task<ISshTunnel> AskAsync(
        ChannelScene scene,
        int port,
        string address = Address,
        CancellationToken? cancel = null
    ) =>
        scene.Connection.OpenRemoteTunnelAsync(
            new DnsEndPoint(address, port),
            FakeTarget.Address,
            cancel ?? CancellationToken.None
        );

    internal static async Task ReadListenAsync(
        ChannelScene scene,
        string name,
        int port,
        bool wantReply,
        string address = Address
    ) =>
        CheckListen(
            await scene.Host.ReadAsync(MessageType.GlobalRequest),
            name,
            port,
            wantReply,
            address
        );

    internal static void CheckListen(
        byte[] message,
        string name,
        int port,
        bool wantReply,
        string address = Address
    )
    {
        var request = GlobalRequest.Parse(message);
        Assert.Equal((name, wantReply), (request.Name, request.WantReply));
        Assert.Equal(
            Wired.Bytes(
                (ref writer) => ForwardedConnection.WriteAddress(ref writer, address, port)
            ),
            request.Data
        );
    }

    internal static Task AgreeAsync(ChannelScene scene, uint port) =>
        scene.SendAsync(
            (ref writer) =>
            {
                writer.Byte(MessageType.RequestSuccess);
                writer.UInt32(port);
            }
        );

    /// <summary>The host has a connection.</summary>
    internal static Task ConnectAsync(
        ChannelScene scene,
        uint sender,
        string address = Address,
        int port = 4_000,
        uint most = 1 << 15,
        bool damaged = false
    )
    {
        var data = Wired.Bytes(
            (ref writer) => new ForwardedConnection(address, port, "origin", 1).Write(ref writer)
        );
        return scene.SendAsync(
            (ref writer) =>
                new ChannelOpen
                {
                    Type = "forwarded-tcpip",
                    Sender = sender,
                    Window = Window,
                    MaximumPacket = most,
                    Data = damaged ? data.AsSpan(1) : data,
                }.Write(ref writer)
        );
    }

    /// <returns>Our number of the channel.</returns>
    internal static async Task<uint> ReadConfirmationAsync(ChannelScene scene, uint sender)
    {
        var message = ChannelOpenConfirmation.Parse(
            await scene.Host.ReadAsync(MessageType.ChannelOpenConfirmation)
        );
        Assert.Equal(sender, message.Recipient);
        return message.Sender;
    }

    /// <returns>The host's number of the channel.</returns>
    internal static async Task<uint> ReadRefusalAsync(ChannelScene scene, uint reason)
    {
        var message = ChannelOpenFailure.Parse(
            await scene.Host.ReadAsync(MessageType.ChannelOpenFailure)
        );
        Assert.Equal((reason, ""), (message.Reason, message.Description));
        return message.Recipient;
    }

    internal static async Task ReadSignalAsync(ChannelScene scene, byte type, uint recipient) =>
        Assert.Equal(recipient, ChannelSignal.Parse(await scene.Host.ReadAsync(type), type));
}
