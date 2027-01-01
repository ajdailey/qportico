using System.Buffers;
using System.Buffers.Text;
using System.Text;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.HostKeys;

/// <summary>
/// A key in a known-hosts file. It can be of a type we do not use, such as DSA: a host known by it is
/// still no new host.
/// </summary>
internal sealed class KnownKey
{
    private readonly byte[] _blob;

    private KnownKey(string type, byte[] blob)
    {
        Type = type;
        _blob = blob;
    }

    /// <summary>The SSH name of its type.</summary>
    internal string Type { get; }

    /// <summary>
    /// Whether we use the type, or know that we never do: DSA, and keys on a security token. A revocation of any
    /// other type is without effect, and can be a typing error.
    /// </summary>
    internal bool IsOfKnownType =>
        Type is "ssh-dss" or "sk-ssh-ed25519@openssh.com" or "sk-ecdsa-sha2-nistp256@openssh.com"
        || PublicKey.IsUsedType(Type);

    internal string Fingerprint => PublicKey.FingerprintOf(_blob);

    /// <summary>Reads the two fields of a key.</summary>
    /// <returns>
    /// Null when it is damaged: not Base64, of another type inside, or not made of whole values, as
    /// after a write that was cut.
    /// </returns>
    internal static KnownKey? Read(ReadOnlySpan<byte> type, ReadOnlySpan<byte> base64)
    {
        if (base64.Length > Base64.GetMaxEncodedToUtf8Length(WireLimits.PublicKey))
        {
            return null;
        }
        var blob = new byte[Base64.GetMaxDecodedFromUtf8Length(base64.Length)];
        if (
            Base64.DecodeFromUtf8(base64, blob, out _, out var length) != OperationStatus.Done
            || length > WireLimits.PublicKey
        )
        {
            return null;
        }
        blob = blob[..length];
        try
        {
            var reader = new WireReader(blob);
            var name = reader.ReadName();
            if (!type.SequenceEqual(Encoding.ASCII.GetBytes(name)))
            {
                return null;
            }
            var values = 0;
            do
            {
                reader.ReadString();
                values++;
            } while (reader.Remaining > 0);
            return PublicKey.IsWhole(name, values)
                ? new KnownKey(name, PublicKey.Canonical(blob))
                : null;
        }
        catch (ProtocolException)
        {
            // Damaged; the caller decides what that means for its line.
            return null;
        }
    }

    /// <summary>
    /// Reads a key that must never be accepted. Damage in it would hide the key it means, so one of a type we
    /// use passes every check, except that for the least size of an RSA key.
    /// </summary>
    /// <returns>Null when it is damaged, or a certificate, which is no key.</returns>
    internal static KnownKey? ReadRevoked(ReadOnlySpan<byte> type, ReadOnlySpan<byte> base64)
    {
        if (Read(type, base64) is not { } key || Certificate.IsName(key.Type))
        {
            return null;
        }
        try
        {
            PublicKey.Parse(key._blob, leastRsaBits: 0);
            return key;
        }
        catch (UnknownKeyTypeException)
        {
            // No host or authority of this type is ever accepted.
            return key;
        }
        catch (ProtocolException)
        {
            // Damaged; the line then counts against every key.
            return null;
        }
    }

    /// <summary>Whether it is the key a host shows, which has only one encoding.</summary>
    internal bool Is(PublicKey key) => Is(key.Blob);

    /// <inheritdoc cref="Is(PublicKey)"/>
    internal bool Is(ReadOnlyMemory<byte> blob) => blob.Span.SequenceEqual(_blob);

    /// <summary>Whether a host could use it with us.</summary>
    internal bool IsUsable(int leastRsaBits) => PublicKey.IsUsable(_blob, leastRsaBits);
}
