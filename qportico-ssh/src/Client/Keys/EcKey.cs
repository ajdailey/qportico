using System.Formats.Asn1;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// Reads an EC private key as SEC 1 has it (RFC 5915), alone or inside PKCS #8. The numbers point into the data,
/// so there is no other copy, and no system decides what a damaged key is.
/// </summary>
internal static class EcKey
{
    private static readonly Asn1Tag _parameters = new(TagClass.ContextSpecific, 0);
    private static readonly Asn1Tag _publicPart = new(TagClass.ContextSpecific, 1);

    /// <summary>Reads the parameters of PKCS #8, which name the curve, and the key.</summary>
    /// <param name="data">The whole file.</param>
    /// <exception cref="NotSupportedException">SSH does not use the curve.</exception>
    /// <exception cref="AsnContentException">The data is not such a key.</exception>
    /// <exception cref="InvalidDataException">The numbers do not fit together.</exception>
    internal static PrivateKey ReadPkcs8(ReadOnlyMemory<byte> data)
    {
        var key = PemKey.Sequence(data);
        key.ReadInteger();
        var algorithm = key.ReadSequence();
        algorithm.ReadObjectIdentifier();
        var curve = ExplicitCurve.Read(algorithm);
        algorithm.ThrowIfNotEmpty();
        // The caller has read the rest.
        return Read(PemKey.Octets(key), curve);
    }

    /// <summary>Reads a key.</summary>
    /// <param name="data">The key.</param>
    /// <param name="outer">The curve PKCS #8 names outside the key; null for a key alone.</param>
    /// <exception cref="NotSupportedException">SSH does not use the curve.</exception>
    /// <exception cref="AsnContentException">The data is not such a key.</exception>
    /// <exception cref="InvalidDataException">The numbers do not fit together.</exception>
    internal static PrivateKey Read(ReadOnlyMemory<byte> data, NistCurve? outer)
    {
        var key = PemKey.Sequence(data);
        if (!key.ReadInteger().IsOne)
        {
            throw Damaged();
        }
        var number = PemKey.Octets(key);
        var curve = outer;
        if (key.HasData && key.PeekTag().HasSameClassAndValue(_parameters))
        {
            var named = key.ReadSequence(_parameters);
            curve = ExplicitCurve.Read(named);
            named.ThrowIfNotEmpty();
        }
        ReadOnlyMemory<byte>? point = null;
        if (key.HasData)
        {
            var part = key.ReadSequence(_publicPart);
            point = PemKey.Bits(part, out _);
            part.ThrowIfNotEmpty();
        }
        key.ThrowIfNotEmpty();
        if (curve is null || (outer is not null && curve != outer))
        {
            throw Damaged();
        }
        var made = EcdsaPrivateKey.Create(curve, number.Span);
        if (point is not { } written || NistCurve.IsPoint(written.Span, made.PublicKey.Ecdsa.Q))
        {
            return made;
        }
        made.Dispose();
        throw Damaged();
    }

    private static InvalidDataException Damaged() => new("Its data is damaged.");
}
