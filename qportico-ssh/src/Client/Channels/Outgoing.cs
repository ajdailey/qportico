using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// One message of the send flow. A value, so that a packet of data costs no allocation. The meaning of
/// the numbers depends on the type.
/// </summary>
internal readonly struct Outgoing
{
    internal required byte Type { get; init; }

    /// <summary>The host's number of the channel, or the sequence number it is told.</summary>
    internal uint Recipient { get; init; }

    internal uint First { get; init; }

    internal uint Second { get; init; }

    internal OwnRequest? Request { get; init; }

    /// <summary>Whose data it carries: <see cref="Second"/> bytes from <see cref="First"/> on.</summary>
    internal Channel? Source { get; init; }

    /// <param name="number">Our number of the channel.</param>
    /// <param name="window">The data the host can send at first.</param>
    /// <param name="type">What to open; null for a session.</param>
    internal static Outgoing Open(uint number, int window, OwnRequest? type) =>
        new()
        {
            Type = MessageType.ChannelOpen,
            First = number,
            Second = (uint)window,
            Request = type,
        };

    /// <summary>Agrees to a channel the host has asked for.</summary>
    internal static Outgoing Confirm(uint recipient, uint number, int window) =>
        new()
        {
            Type = MessageType.ChannelOpenConfirmation,
            Recipient = recipient,
            First = number,
            Second = (uint)window,
        };

    /// <summary>Refuses a channel the host has asked for.</summary>
    internal static Outgoing Refuse(uint recipient, uint reason) =>
        new()
        {
            Type = MessageType.ChannelOpenFailure,
            Recipient = recipient,
            First = reason,
        };

    internal static Outgoing Data(Channel source, uint recipient, (int Start, int Count) part) =>
        new()
        {
            Type = MessageType.ChannelData,
            Recipient = recipient,
            First = (uint)part.Start,
            Second = (uint)part.Count,
            Source = source,
        };

    internal static Outgoing Grant(uint recipient, int bytes) =>
        new()
        {
            Type = MessageType.WindowAdjust,
            Recipient = recipient,
            First = (uint)bytes,
        };

    /// <summary>A message with nothing but its type and the channel.</summary>
    internal static Outgoing Signal(uint recipient, byte type) =>
        new() { Type = type, Recipient = recipient };

    internal static Outgoing Ask(uint recipient, OwnRequest request) =>
        new()
        {
            Type = MessageType.ChannelRequest,
            Recipient = recipient,
            Request = request,
        };

    /// <summary>Whether the host made us send it, so that it counts as an answer.</summary>
    internal bool IsAnswer =>
        Type
            is MessageType.Unimplemented
                or MessageType.RequestFailure
                or MessageType.ChannelOpenConfirmation
                or MessageType.ChannelOpenFailure
                or MessageType.ChannelFailure;

    internal static void Write(ref WireWriter writer, Outgoing message)
    {
        switch (message.Type)
        {
            case MessageType.Disconnect:
                new Disconnect(Disconnect.ByApplication, "").Write(ref writer);
                break;
            case MessageType.Unimplemented:
                new Unimplemented(message.Recipient).Write(ref writer);
                break;
            case MessageType.GlobalRequest:
                new GlobalRequest
                {
                    Name = message.Request!.Type,
                    WantReply = message.Request.Answer is not null,
                    Data = message.Request.Data.Span,
                }.Write(ref writer);
                break;
            case MessageType.RequestFailure:
                writer.Byte(message.Type);
                break;
            case MessageType.ChannelOpen:
                new ChannelOpen
                {
                    Type = message.Request?.Type ?? "session",
                    Sender = message.First,
                    Window = message.Second,
                    MaximumPacket = Channel.MostData,
                    Data = message.Request is { } type ? type.Data.Span : default,
                }.Write(ref writer);
                break;
            case MessageType.ChannelOpenConfirmation:
                new ChannelOpenConfirmation(
                    message.Recipient,
                    message.First,
                    message.Second,
                    Channel.MostData
                ).Write(ref writer);
                break;
            case MessageType.ChannelOpenFailure:
                new ChannelOpenFailure(message.Recipient, message.First, "").Write(ref writer);
                break;
            case MessageType.WindowAdjust:
                new WindowAdjust(message.Recipient, message.First).Write(ref writer);
                break;
            case MessageType.ChannelData:
                new ChannelData
                {
                    Recipient = message.Recipient,
                    Data = message.Source!.Part((int)message.First, (int)message.Second),
                }.Write(ref writer);
                break;
            case MessageType.ChannelRequest:
                new ChannelRequest
                {
                    Recipient = message.Recipient,
                    Type = message.Request!.Type,
                    WantReply = message.Request.Answer is not null,
                    Data = message.Request.Data.Span,
                }.Write(ref writer);
                break;
            default:
                ChannelSignal.Write(ref writer, message.Type, message.Recipient);
                break;
        }
    }
}
