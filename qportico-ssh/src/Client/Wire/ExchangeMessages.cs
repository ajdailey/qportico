namespace QPortico.Ssh.Client.Wire;

/// <summary>The algorithms one side offers (RFC 4253 Sec 7.1).</summary>
internal sealed record KeyExchangeInit
{
    internal const int CookieLength = 16;

    /// <summary>Random bytes; they enter the exchange hash with the rest of the payload.</summary>
    internal required ReadOnlyMemory<byte> Cookie { get; init; }

    internal required IReadOnlyList<string> KeyExchanges { get; init; }

    internal required IReadOnlyList<string> HostKeys { get; init; }

    internal required IReadOnlyList<string> CiphersToHost { get; init; }

    internal required IReadOnlyList<string> CiphersToClient { get; init; }

    internal required IReadOnlyList<string> MacsToHost { get; init; }

    internal required IReadOnlyList<string> MacsToClient { get; init; }

    internal required IReadOnlyList<string> CompressionToHost { get; init; }

    internal required IReadOnlyList<string> CompressionToClient { get; init; }

    /// <summary>Whether a guessed first packet of the key exchange follows.</summary>
    internal bool FirstPacketFollows { get; init; }

    internal static KeyExchangeInit Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.KeyExchangeInit);
        var cookie = reader.ReadBytes(CookieLength).ToArray();
        var lists = new string[8][];
        for (var i = 0; i < lists.Length; i++)
        {
            lists[i] = reader.ReadNameList();
        }
        // The two lists of languages have no use, but the same bounds.
        reader.ReadNameList();
        reader.ReadNameList();
        var follows = reader.ReadBoolean();
        reader.ReadUInt32(); // Reserved.
        reader.End();
        return new KeyExchangeInit
        {
            Cookie = cookie,
            KeyExchanges = lists[0],
            HostKeys = lists[1],
            CiphersToHost = lists[2],
            CiphersToClient = lists[3],
            MacsToHost = lists[4],
            MacsToClient = lists[5],
            CompressionToHost = lists[6],
            CompressionToClient = lists[7],
            FirstPacketFollows = follows,
        };
    }

    internal void Write(ref WireWriter writer)
    {
        writer.Byte(MessageType.KeyExchangeInit);
        writer.Bytes(Cookie.Span);
        writer.NameList(KeyExchanges);
        writer.NameList(HostKeys);
        writer.NameList(CiphersToHost);
        writer.NameList(CiphersToClient);
        writer.NameList(MacsToHost);
        writer.NameList(MacsToClient);
        writer.NameList(CompressionToHost);
        writer.NameList(CompressionToClient);
        writer.NameList([]);
        writer.NameList([]);
        writer.Boolean(FirstPacketFollows);
        writer.UInt32(0);
    }
}

/// <summary>
/// The host's half of the key exchange. Message 31 has the same three fields in RFC 4253 Sec 8,
/// RFC 5656 Sec 4, RFC 8731, RFC 9941 and RFC 10042; only the meaning of the value differs, and
/// its key agreement checks it.
/// </summary>
/// <param name="HostKey">The host's public key.</param>
/// <param name="PublicValue">The host's public value, as sent: for a number with its zero byte.</param>
/// <param name="Signature">The signature over the exchange hash.</param>
internal sealed record ExchangeReply(
    ReadOnlyMemory<byte> HostKey,
    ReadOnlyMemory<byte> PublicValue,
    ReadOnlyMemory<byte> Signature
)
{
    internal static ExchangeReply Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.ExchangeReply);
        var message = new ExchangeReply(
            reader.ReadString(WireLimits.Certificate).ToArray(),
            reader.ReadString(WireLimits.Number).ToArray(),
            reader.ReadString(WireLimits.Signature).ToArray()
        );
        reader.End();
        return message;
    }

    /// <summary>Writes our half: one public value, for every key exchange.</summary>
    internal static void WriteInit(ref WireWriter writer, ReadOnlySpan<byte> publicValue)
    {
        writer.Byte(MessageType.ExchangeInit);
        writer.String(publicValue);
    }
}
