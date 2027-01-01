using System.Numerics;
using System.Security.Cryptography;
using Org.BouncyCastle.Math.EC.Rfc8032;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// A public key of a host, a file, an agent or a signer: Ed25519, ECDSA on a NIST curve, or RSA.
/// One that exists has passed every check. A key has exactly one encoding here, so two keys are
/// equal when their <see cref="Blob"/>s are.
/// </summary>
internal sealed class PublicKey
{
    internal const string Ed25519Type = "ssh-ed25519";
    internal const string RsaType = "ssh-rsa";

    /// <summary>The least size of an RSA key without an exception for its host.</summary>
    internal const int LeastRsaBits = 2_048;

    /// <summary>The least size of the RSA key of a host for which weak algorithms are allowed.</summary>
    internal const int LeastWeakRsaBits = 1_024;

    private const int _mostRsaBits = 16_384;
    private const int _mostExponentBytes = 8;

    private PublicKey(string type, int bits, ReadOnlySpan<byte> blob)
    {
        Type = type;
        Bits = bits;
        Blob = blob.ToArray();
    }

    /// <summary>The SSH name of the key type.</summary>
    internal string Type { get; }

    internal int Bits { get; }

    /// <summary>Whether it is an RSA key that only the setting for weak algorithms allows.</summary>
    internal bool IsShort => IsRsa && Bits < LeastRsaBits;

    /// <summary>The key as it was sent.</summary>
    internal ReadOnlyMemory<byte> Blob { get; }

    /// <summary>The fingerprint in the form <c>SHA256:...</c>.</summary>
    internal string Fingerprint => FingerprintOf(Blob.Span);

    /// <summary>The key as a known-hosts file and a <c>.pub</c> file hold it: type and Base64.</summary>
    internal string Line => $"{Type} {Convert.ToBase64String(Blob.Span)}";

    /// <summary>The 32 bytes of an Ed25519 key; null for the other types.</summary>
    internal byte[]? Ed25519Point { get; private init; }

    internal NistCurve? Curve { get; private init; }

    /// <summary>The point on <see cref="Curve"/>.</summary>
    internal ECParameters Ecdsa { get; private init; }

    /// <summary>The numbers of an RSA key; null for the other types.</summary>
    internal RSAParameters? Rsa { get; private init; }

    internal bool IsRsa => Rsa is not null;

    /// <summary>The SSH name of the key type on a curve.</summary>
    internal static string EcdsaType(NistCurve curve) => "ecdsa-sha2-" + curve.Name;

    /// <summary>The fingerprint of any key, also of a type we do not use.</summary>
    internal static string FingerprintOf(ReadOnlySpan<byte> blob) =>
        "SHA256:" + Convert.ToBase64String(SHA256.HashData(blob)).TrimEnd('=');

    /// <summary>
    /// Whether a key of a type has all its values: one cut between two of them shows only by their number. True
    /// for a type we do not know.
    /// </summary>
    internal static bool IsWhole(string type, int values) =>
        type switch
        {
            RsaType => values == 2,
            Ed25519Type => values == 1,
            "ssh-dss" => values == 4,
            "ecdsa-sha2-nistp256" or "ecdsa-sha2-nistp384" or "ecdsa-sha2-nistp521" => values == 2,
            _ => true,
        };

    /// <summary>Whether <see cref="Parse"/> knows a type.</summary>
    internal static bool IsUsedType(string type) =>
        type
            is RsaType
                or Ed25519Type
                or "ecdsa-sha2-nistp256"
                or "ecdsa-sha2-nistp384"
                or "ecdsa-sha2-nistp521";

    /// <summary>Whether <see cref="Parse"/> accepts a key.</summary>
    internal static bool IsUsable(ReadOnlySpan<byte> blob, int leastRsaBits)
    {
        try
        {
            Parse(blob, leastRsaBits);
            return true;
        }
        catch (ProtocolException)
        {
            // The answer; the caller has a key of another program, not of a host.
            return false;
        }
    }

    /// <summary>
    /// Returns the encoding of a key that <see cref="Parse"/> accepts. The numbers of an RSA key count by their
    /// value, with or without zeros in front; other keys have one encoding. It checks nothing.
    /// </summary>
    /// <exception cref="ProtocolException">An RSA key does not have two whole numbers.</exception>
    internal static byte[] Canonical(ReadOnlySpan<byte> blob)
    {
        var reader = new WireReader(blob);
        if (reader.ReadName() != RsaType)
        {
            return blob.ToArray();
        }
        var exponent = reader.ReadString();
        var modulus = reader.ReadString();
        reader.End();
        // Each number loses its zeros in front, and can get one.
        var buffer = new byte[blob.Length + 2];
        var writer = new WireWriter(buffer);
        writer.Text(RsaType);
        writer.Number(exponent);
        writer.Number(modulus);
        return buffer[..writer.Length];
    }

    /// <summary>Reads and checks a key.</summary>
    /// <param name="blob">The SSH encoding.</param>
    /// <param name="leastRsaBits">The least size of an RSA key.</param>
    /// <exception cref="ShortKeyException">An RSA key is shorter than that.</exception>
    /// <exception cref="ProtocolException">
    /// The type is not one we use, or the key is damaged or too long.
    /// </exception>
    internal static PublicKey Parse(ReadOnlySpan<byte> blob, int leastRsaBits = LeastRsaBits)
    {
        if (blob.Length > WireLimits.PublicKey)
        {
            throw new ProtocolException($"A public key has {blob.Length} bytes.");
        }
        var reader = new WireReader(blob);
        var type = reader.ReadName();
        var key = type switch
        {
            Ed25519Type => ReadEd25519(ref reader, blob),
            RsaType => ReadRsa(ref reader, blob, leastRsaBits),
            _ => ReadEcdsa(ref reader, blob, type),
        };
        reader.End();
        return key;
    }

    private static PublicKey ReadEd25519(ref WireReader reader, ReadOnlySpan<byte> blob)
    {
        var point = reader.ReadString();
        // The full check also refuses points of a low order, for which a signature can be made
        // that fits any data, and points no private key leads to.
        if (point.Length != Ed25519.PublicKeySize || !Ed25519.ValidatePublicKeyFull(point))
        {
            throw new ProtocolException("An Ed25519 key is not a valid point.");
        }
        return new PublicKey(Ed25519Type, 256, blob) { Ed25519Point = point.ToArray() };
    }

    private static PublicKey ReadEcdsa(ref WireReader reader, ReadOnlySpan<byte> blob, string type)
    {
        var curve = type switch
        {
            "ecdsa-sha2-nistp256" => NistCurve.P256,
            "ecdsa-sha2-nistp384" => NistCurve.P384,
            "ecdsa-sha2-nistp521" => NistCurve.P521,
            _ => throw new UnknownKeyTypeException(type),
        };
        if (reader.ReadName() != curve.Name)
        {
            throw new ProtocolException($"A key of the type {type} names another curve.");
        }
        var point = curve.Decode(reader.ReadString());
        return new PublicKey(type, curve.Bits, blob) { Curve = curve, Ecdsa = point };
    }

    private static PublicKey ReadRsa(ref WireReader reader, ReadOnlySpan<byte> blob, int leastBits)
    {
        var exponent = reader.ReadNumber();
        var modulus = reader.ReadNumber();
        var bits = modulus.IsEmpty
            ? 0
            : (8 * modulus.Length) - BitOperations.LeadingZeroCount((uint)modulus[0]) + 24;
        if (bits > _mostRsaBits)
        {
            throw new ProtocolException($"An RSA key has {bits} bits.");
        }
        // An even number has no use as either; a long exponent only makes the check slow.
        if (
            modulus.IsEmpty
            || exponent.IsEmpty
            || exponent.Length > _mostExponentBytes
            || exponent is [1]
            || (exponent[^1] & modulus[^1] & 1) == 0
        )
        {
            throw new ProtocolException("The numbers of an RSA key are not valid.");
        }
        if (bits < leastBits)
        {
            throw new ShortKeyException(bits);
        }
        return new PublicKey(RsaType, bits, blob)
        {
            Rsa = new RSAParameters { Exponent = exponent.ToArray(), Modulus = modulus.ToArray() },
        };
    }
}
