namespace QPortico.Ssh.Client.Wire;

/// <summary>A request about the whole connection (RFC 4254 Sec 4).</summary>
internal readonly ref struct GlobalRequest
{
    internal required string Name { get; init; }

    internal required bool WantReply { get; init; }

    /// <summary>What follows; its form depends on the name.</summary>
    internal ReadOnlySpan<byte> Data { get; init; }

    internal static GlobalRequest Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.GlobalRequest);
        return new GlobalRequest
        {
            Name = reader.ReadName(),
            WantReply = reader.ReadBoolean(),
            Data = reader.ReadRest(),
        };
    }

    internal void Write(ref WireWriter writer)
    {
        writer.Byte(MessageType.GlobalRequest);
        writer.Text(Name);
        writer.Boolean(WantReply);
        writer.Bytes(Data);
    }
}

/// <summary>An open channel asked for by either side (RFC 4254 Sec 5.1).</summary>
internal readonly ref struct ChannelOpen
{
    internal required string Type { get; init; }

    /// <summary>The number the side that asks gives the channel.</summary>
    internal required uint Sender { get; init; }

    internal required uint Window { get; init; }

    internal required uint MaximumPacket { get; init; }

    /// <summary>What follows; its form depends on the type.</summary>
    internal ReadOnlySpan<byte> Data { get; init; }

    internal static ChannelOpen Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.ChannelOpen);
        return new ChannelOpen
        {
            Type = reader.ReadName(),
            Sender = reader.ReadUInt32(),
            Window = reader.ReadUInt32(),
            MaximumPacket = reader.ReadUInt32(),
            Data = reader.ReadRest(),
        };
    }

    internal void Write(ref WireWriter writer)
    {
        writer.Byte(MessageType.ChannelOpen);
        writer.Text(Type);
        writer.UInt32(Sender);
        writer.UInt32(Window);
        writer.UInt32(MaximumPacket);
        writer.Bytes(Data);
    }
}

/// <summary>The other side opened the channel.</summary>
/// <param name="Recipient">The number of the side that asked.</param>
/// <param name="Sender">The number of the side that answers.</param>
/// <param name="Window">How much data it takes at first.</param>
/// <param name="MaximumPacket">The most data in one message.</param>
internal readonly record struct ChannelOpenConfirmation(
    uint Recipient,
    uint Sender,
    uint Window,
    uint MaximumPacket
)
{
    /// <summary>Reads the message. Data of the channel type can follow; ours have none.</summary>
    internal static ChannelOpenConfirmation Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.ChannelOpenConfirmation);
        return new ChannelOpenConfirmation(
            reader.ReadUInt32(),
            reader.ReadUInt32(),
            reader.ReadUInt32(),
            reader.ReadUInt32()
        );
    }

    internal void Write(ref WireWriter writer)
    {
        writer.Byte(MessageType.ChannelOpenConfirmation);
        writer.UInt32(Recipient);
        writer.UInt32(Sender);
        writer.UInt32(Window);
        writer.UInt32(MaximumPacket);
    }
}

/// <summary>The other side did not open the channel.</summary>
internal sealed record ChannelOpenFailure(uint Recipient, uint Reason, string Description)
{
    internal const uint Prohibited = 1;
    internal const uint ConnectFailed = 2;
    internal const uint UnknownType = 3;
    internal const uint ResourceShortage = 4;

    internal static ChannelOpenFailure Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.ChannelOpenFailure);
        var message = new ChannelOpenFailure(
            reader.ReadUInt32(),
            reader.ReadUInt32(),
            reader.ReadText()
        );
        reader.SkipLanguage();
        reader.End();
        return message;
    }

    internal void Write(ref WireWriter writer)
    {
        writer.Byte(MessageType.ChannelOpenFailure);
        writer.UInt32(Recipient);
        writer.UInt32(Reason);
        writer.Text(Description);
        writer.Text("");
    }
}

/// <summary>The other side takes more data (RFC 4254 Sec 5.2).</summary>
internal readonly record struct WindowAdjust(uint Recipient, uint Bytes)
{
    internal static WindowAdjust Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.WindowAdjust);
        var message = new WindowAdjust(reader.ReadUInt32(), reader.ReadUInt32());
        reader.End();
        return message;
    }

    internal void Write(ref WireWriter writer)
    {
        writer.Byte(MessageType.WindowAdjust);
        writer.UInt32(Recipient);
        writer.UInt32(Bytes);
    }
}

/// <summary>Data of a channel. It points into the message; copy it before the next one.</summary>
internal readonly ref struct ChannelData
{
    /// <summary>The kind of <see cref="Kind"/> that is error output.</summary>
    internal const uint ErrorOutput = 1;

    internal required uint Recipient { get; init; }

    /// <summary>The kind of extended data; null for plain data.</summary>
    internal uint? Kind { get; init; }

    internal required ReadOnlySpan<byte> Data { get; init; }

    /// <summary>Reads plain or extended data.</summary>
    internal static ChannelData Parse(ReadOnlySpan<byte> payload)
    {
        var extended = payload is [MessageType.ChannelExtendedData, ..];
        var reader = Payload.Open(
            payload,
            extended ? MessageType.ChannelExtendedData : MessageType.ChannelData
        );
        var message = new ChannelData
        {
            Recipient = reader.ReadUInt32(),
            Kind = extended ? reader.ReadUInt32() : null,
            Data = reader.ReadString(),
        };
        reader.End();
        return message;
    }

    /// <summary>
    /// The bytes of a message that use up a window. Everything else, a data message without data
    /// included, the other side can send for nothing and without end.
    /// </summary>
    internal static int CountIn(ReadOnlySpan<byte> payload) =>
        payload is [MessageType.ChannelData or MessageType.ChannelExtendedData, ..]
            ? Parse(payload).Data.Length
            : 0;

    /// <summary>Writes plain data, the only kind a client sends.</summary>
    internal void Write(ref WireWriter writer)
    {
        writer.Byte(MessageType.ChannelData);
        writer.UInt32(Recipient);
        writer.String(Data);
    }
}

/// <summary>The four messages that have only a channel number: 96, 97, 99 and 100.</summary>
internal static class ChannelSignal
{
    internal static uint Parse(ReadOnlySpan<byte> payload, byte type)
    {
        var reader = Payload.Open(payload, type);
        var recipient = reader.ReadUInt32();
        reader.End();
        return recipient;
    }

    internal static void Write(ref WireWriter writer, byte type, uint recipient)
    {
        writer.Byte(type);
        writer.UInt32(recipient);
    }
}
