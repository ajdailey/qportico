using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// The receive flow: hands each message of the host to the part it is for. It never waits for a reader or
/// for the send flow, because all channels and the key exchanges depend on it.
/// </summary>
internal sealed class ReceiveLoop(
    MessageLink link,
    ChannelTable channels,
    GlobalRequests requests,
    ChannelOpeners openers,
    SendLoop sender
)
{
    /// <summary>The messages of a type we do not know that a host can send.</summary>
    internal const int MostUnknown = 1_024;

    private int _unknown;

    /// <summary>Receives until the connection ends, which is always an exception.</summary>
    internal async Task RunAsync()
    {
        while (true)
        {
            // Without a token: the end of the link ends the read.
            var payload = await link.ReadAsync(CancellationToken.None).ConfigureAwait(false);
            Take(payload.Span);
        }
    }

    private void Take(ReadOnlySpan<byte> payload)
    {
        var type = payload[0];
        switch (type)
        {
            case MessageType.ChannelData or MessageType.ChannelExtendedData:
                var data = ChannelData.Parse(payload);
                channels.Find(data.Recipient).Receive(data);
                break;
            case MessageType.WindowAdjust:
                var grant = WindowAdjust.Parse(payload);
                channels.Find(grant.Recipient).Grant(grant.Bytes);
                break;
            case MessageType.ChannelEof:
                Find(payload, type).EndOutput();
                break;
            case MessageType.ChannelClose:
                Find(payload, type).CloseByHost();
                break;
            case MessageType.ChannelRequest:
                var request = ChannelRequest.Parse(payload);
                channels.Find(request.Recipient).Take(request);
                break;
            case MessageType.ChannelSuccess or MessageType.ChannelFailure:
                Find(payload, type).Answer(type == MessageType.ChannelSuccess);
                break;
            case MessageType.ChannelOpenConfirmation:
                var confirmation = ChannelOpenConfirmation.Parse(payload);
                channels.Find(confirmation.Recipient).Confirm(confirmation);
                break;
            case MessageType.ChannelOpenFailure:
                var refusal = ChannelOpenFailure.Parse(payload);
                channels.Find(refusal.Recipient).Refuse(refusal);
                break;
            case MessageType.ChannelOpen:
                openers.Take(ChannelOpen.Parse(payload));
                break;
            case MessageType.GlobalRequest:
                requests.Take(GlobalRequest.Parse(payload));
                break;
            case MessageType.RequestSuccess or MessageType.RequestFailure:
                requests.Answer(payload);
                break;
            default:
                RefuseUnknown();
                break;
        }
    }

    private Channel Find(ReadOnlySpan<byte> payload, byte type) =>
        channels.Find(ChannelSignal.Parse(payload, type));

    /// <summary>The link lets a type through that no document we follow has (RFC 4253 Sec 11.4).</summary>
    private void RefuseUnknown()
    {
        if (++_unknown > MostUnknown)
        {
            throw new ProtocolException("The host sends too many messages of unknown types.");
        }
        sender.Answer(
            new Outgoing { Type = MessageType.Unimplemented, Recipient = link.LastSequence }
        );
    }
}
