namespace QPortico.Ssh.Client.Wire;

/// <summary>Helpers for the messages: each <c>Parse</c> takes a whole payload, type included.</summary>
internal static class Payload
{
    /// <summary>Starts reading a payload of a known type.</summary>
    internal static WireReader Open(ReadOnlySpan<byte> payload, byte type)
    {
        var reader = new WireReader(payload);
        var found = reader.ReadByte();
        return found == type
            ? reader
            : throw new ProtocolException($"Message {found} arrived where {type} was expected.");
    }

    /// <summary>Checks a message that has only its type.</summary>
    internal static void Empty(ReadOnlySpan<byte> payload, byte type) => Open(payload, type).End();
}

/// <summary>The end of the connection (RFC 4253 Sec 11.1).</summary>
internal sealed record Disconnect(uint Reason, string Description)
{
    internal const uint ProtocolError = 2;
    internal const uint KeyExchangeFailed = 3;
    internal const uint HostKeyNotVerifiable = 9;
    internal const uint ByApplication = 11;

    /// <summary>
    /// Reads the host's message. The text and the language can be missing: the connection ends
    /// either way, and the reason is worth more than the error.
    /// </summary>
    internal static Disconnect Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.Disconnect);
        var reason = reader.ReadUInt32();
        var description = reader.Remaining == 0 ? "" : reader.ReadText();
        if (reader.Remaining > 0)
        {
            reader.SkipLanguage();
        }
        reader.End();
        return new Disconnect(reason, description);
    }

    internal void Write(ref WireWriter writer)
    {
        writer.Byte(MessageType.Disconnect);
        writer.UInt32(Reason);
        writer.Text(Description);
        writer.Text("");
    }
}

/// <summary>The other side does not know a message (RFC 4253 Sec 11.4).</summary>
/// <param name="Sequence">The sequence number of the packet it was in.</param>
internal readonly record struct Unimplemented(uint Sequence)
{
    internal static Unimplemented Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.Unimplemented);
        var message = new Unimplemented(reader.ReadUInt32());
        reader.End();
        return message;
    }

    internal void Write(ref WireWriter writer)
    {
        writer.Byte(MessageType.Unimplemented);
        writer.UInt32(Sequence);
    }
}

/// <summary>A note for our log (RFC 4253 Sec 11.3).</summary>
internal sealed record DebugNote(string Text)
{
    internal static DebugNote Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.Debug);
        reader.ReadBoolean(); // Whether to show it; we only log it.
        var text = reader.ReadText();
        reader.SkipLanguage();
        reader.End();
        return new DebugNote(text);
    }
}

/// <summary>Filler with no meaning (RFC 4253 Sec 11.2).</summary>
internal static class Ignore
{
    internal static void Check(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.Ignore);
        reader.ReadString();
        reader.End();
    }
}

/// <summary>A service we ask for, and the host's agreement (RFC 4253 Sec 10).</summary>
internal static class Service
{
    internal const string Login = "ssh-userauth";
    internal const string Connection = "ssh-connection";

    internal static void WriteRequest(ref WireWriter writer, string name)
    {
        writer.Byte(MessageType.ServiceRequest);
        writer.Text(name);
    }

    /// <summary>Reads the name of the service the host accepts.</summary>
    internal static string ParseAccept(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.ServiceAccept);
        var name = reader.ReadName();
        reader.End();
        return name;
    }
}

/// <summary>What the host says it supports (RFC 8308). Unknown extensions are skipped.</summary>
/// <param name="SignatureAlgorithms">
/// The signature algorithms it takes for a login; null when it does not say.
/// </param>
/// <param name="HostBoundLogin">Whether it takes the host-bound login method.</param>
internal sealed record ExtensionInfo(
    IReadOnlyList<string>? SignatureAlgorithms,
    bool HostBoundLogin
)
{
    internal static ExtensionInfo Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.ExtensionInfo);
        string[]? algorithms = null;
        var hostBound = false;
        for (var left = reader.ReadUInt32(); left > 0; left--)
        {
            // Compared as bytes: a name we do not know can hold anything.
            var name = reader.ReadString();
            var value = reader.ReadString();
            if (name.SequenceEqual("server-sig-algs"u8))
            {
                algorithms = WireReader.NameList(value);
            }
            else if (name.SequenceEqual("publickey-hostbound@openssh.com"u8))
            {
                hostBound = value.SequenceEqual("0"u8);
            }
        }
        reader.End();
        return new ExtensionInfo(algorithms, hostBound);
    }
}
