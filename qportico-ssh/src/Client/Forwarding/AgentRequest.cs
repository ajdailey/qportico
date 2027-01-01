using System.Text;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Forwarding;

/// <summary>
/// A request of the host to the user's agent (RFC 9987): a list of the keys, a signature, or the name of the next
/// host.
/// </summary>
/// <param name="Key">The key to sign with; null for the others.</param>
/// <param name="Data">What to sign. A part of the message, not a copy.</param>
/// <param name="Flags">How to sign with an RSA key.</param>
internal sealed record AgentRequest(
    ReadOnlyMemory<byte>? Key,
    ReadOnlyMemory<byte> Data,
    uint Flags
)
{
    /// <summary>The longest one: a login with a certificate names it twice.</summary>
    internal const int Longest = (2 * WireLimits.Certificate) + 8_192;

    /// <summary>The extension that names a host.</summary>
    internal const string BindName = "session-bind@openssh.com";

    internal const uint Sha256 = 2;
    internal const uint Sha512 = 4;

    private const byte _listKeys = 11;
    private const byte _sign = 13;
    private const byte _extension = 27;

    /// <summary>The next host; null for the others.</summary>
    internal HostBinding? Binding { get; private init; }

    /// <summary>The names and sizes only: the data is the user's.</summary>
    public override string ToString() =>
        Binding is not null ? "bind"
        : Key is null ? "list"
        : $"sign {Data.Length} bytes";

    /// <summary>Whether a message names the next host or is meant to, damaged ones included.</summary>
    internal static bool IsBind(ReadOnlySpan<byte> message)
    {
        if (message.IsEmpty || message[0] != _extension)
        {
            return false;
        }
        // Behind the type and the length, whatever that says.
        var name = message[Math.Min(message.Length, 1 + sizeof(uint))..];
        var shared = Math.Min(name.Length, BindName.Length);
        return Encoding.ASCII.GetBytes(BindName).AsSpan(0, shared).SequenceEqual(name[..shared]);
    }

    /// <summary>Reads a message without its length.</summary>
    /// <returns>The request; null for one that is not passed on, or is damaged.</returns>
    internal static AgentRequest? Parse(ReadOnlyMemory<byte> message)
    {
        try
        {
            var reader = new WireReader(message.Span);
            switch (reader.ReadByte())
            {
                case _listKeys:
                    reader.End();
                    return new AgentRequest(null, default, 0);
                case _sign:
                    var key = reader.ReadString(WireLimits.Certificate);
                    var data = reader.ReadString(Longest);
                    var flags = reader.ReadUInt32();
                    reader.End();
                    // Behind the type and two lengths.
                    var start = 1 + sizeof(uint) + key.Length + sizeof(uint);
                    return flags is 0 or Sha256 or Sha512
                        ? new AgentRequest(
                            message.Slice(1 + sizeof(uint), key.Length),
                            message.Slice(start, data.Length),
                            flags
                        )
                        : null;
                case _extension when reader.ReadName() == BindName:
                    return new AgentRequest(null, default, 0) { Binding = ReadBinding(ref reader) };
                default:
                    return null;
            }
        }
        catch (ProtocolException)
        {
            // The host gets the same refusal as for a request that is not passed on.
            return null;
        }
    }

    /// <summary>Copies the parts, because they stay for the whole channel.</summary>
    private static HostBinding ReadBinding(ref WireReader reader)
    {
        var host = reader.ReadString(WireLimits.Certificate).ToArray();
        var session = reader.ReadString(SignedData.LongestSession).ToArray();
        var signature = reader.ReadString(WireLimits.Signature).ToArray();
        var isForwarded = reader.ReadBoolean();
        reader.End();
        return session.Length < SignedData.ShortestSession
            ? throw new ProtocolException($"A session has an identifier of {session.Length} bytes.")
            : new HostBinding(host, session, signature, isForwarded);
    }
}
