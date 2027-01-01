using System.Formats.Asn1;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// Reads the PEM formats other than OpenSSH's: PKCS #1, SEC 1 and PKCS #8. <see cref="LegacyPemKey"/> and
/// <see cref="Pkcs8Key"/> are their encrypted forms.
/// </summary>
internal static class PemKey
{
    internal const string Rsa = "RSA PRIVATE KEY";
    internal const string Ec = "EC PRIVATE KEY";

    private const string _pkcs8 = "PRIVATE KEY";
    private const string _encryptedPkcs8 = "ENCRYPTED PRIVATE KEY";
    private const string _damaged = "Its data is damaged.";

    private static readonly Asn1Tag _attributes = new(TagClass.ContextSpecific, 0);
    private static readonly Asn1Tag _publicPart = new(TagClass.ContextSpecific, 1);

    /// <summary>Reads a file; see <see cref="KeyReader.Read"/>.</summary>
    internal static KeyContent Read(KeyText text)
    {
        switch (text.Label)
        {
            case Rsa or Ec when text.HasLegacyCipher:
                return new(null, LegacyPemKey.Read(text));
            case _encryptedPkcs8:
                return new(null, Pkcs8Key.Read(text));
            case Rsa or Ec or _pkcs8:
                break;
            default:
                throw new NotSupportedException($"\"{text.Label}\" is not supported.");
        }
        using var data = text.Decode();
#pragma warning disable CA2000 // Whoever reads the file owns the key.
        var key =
            text.Label == _pkcs8
                ? ReadPkcs8(data.Array, KeyType(data.Array))
                : ReadOld(text.Label, data.Array);
#pragma warning restore CA2000
        return new(key, null);
    }

    /// <summary>Reads a key in the encoding of PKCS #1 or SEC 1.</summary>
    /// <exception cref="AsnContentException">The data is not such a key.</exception>
    internal static PrivateKey ReadOld(string label, ReadOnlyMemory<byte> data) =>
        label == Rsa ? ReadRsa(data) : EcKey.Read(data, outer: null);

    /// <summary>Returns the type of a key in the PKCS #8 encoding.</summary>
    /// <exception cref="AsnContentException">The data is not a key.</exception>
    internal static string KeyType(ReadOnlyMemory<byte> data)
    {
        var key = Sequence(data);
        key.ReadInteger();
        return key.ReadSequence().ReadObjectIdentifier();
    }

    /// <summary>Reads a key in the encoding of PKCS #8, and compares the public key where the file has one.</summary>
    /// <exception cref="AsnContentException">The data is not such a key.</exception>
    /// <exception cref="InvalidDataException">The public key belongs to another private key.</exception>
    internal static PrivateKey ReadPkcs8(ReadOnlyMemory<byte> data, string type)
    {
        var shown = PublicPart(data);
        var key = ReadPrivatePart(data, type);
        try
        {
            return shown is not { } written || IsPublicPart(written, key.PublicKey)
                ? key
                : throw new InvalidDataException(_damaged);
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Returns the public key that version 2 of the format can have (RFC 5958), or null. Only optional attributes can
    /// stand before it.
    /// </summary>
    private static ReadOnlyMemory<byte>? PublicPart(ReadOnlyMemory<byte> data)
    {
        var key = Sequence(data);
        key.ReadInteger();
        key.ReadSequence();
        Octets(key);
        if (key.HasData && key.PeekTag().HasSameClassAndValue(_attributes))
        {
            key.ReadEncodedValue();
        }
        // Not a conditional expression: its null would become empty bits.
        ReadOnlyMemory<byte>? shown = null;
        if (key.HasData)
        {
            shown = Bits(key, out _, _publicPart);
        }
        key.ThrowIfNotEmpty();
        return shown;
    }

    /// <summary>Compares the public key in the encoding of its algorithm: RSA's numbers, or the point.</summary>
    private static bool IsPublicPart(ReadOnlyMemory<byte> shown, PublicKey key)
    {
        if (key.Rsa is not { } numbers)
        {
            return key.Ed25519Point is { } point
                ? shown.Span.SequenceEqual(point)
                : NistCurve.IsPoint(shown.Span, key.Ecdsa.Q);
        }
        var sequence = Sequence(shown);
        var isSame =
            sequence.ReadIntegerBytes().Span.TrimStart((byte)0).SequenceEqual(numbers.Modulus)
            & sequence.ReadIntegerBytes().Span.TrimStart((byte)0).SequenceEqual(numbers.Exponent);
        sequence.ThrowIfNotEmpty();
        return isSame;
    }

    private static PrivateKey ReadPrivatePart(ReadOnlyMemory<byte> data, string type)
    {
        switch (type)
        {
            case "1.2.840.113549.1.1.1":
                return ReadRsa(Inner(data));
            case "1.2.840.10045.2.1":
                return EcKey.ReadPkcs8(data);
            case "1.3.101.112":
                // The 32 bytes are a string inside the string (RFC 8410 Sec 7).
                var reader = new AsnReader(Inner(data), AsnEncodingRules.BER);
                var seed = Octets(reader);
                reader.ThrowIfNotEmpty();
                return Ed25519PrivateKey.Create(seed.Span);
            default:
                throw new NotSupportedException("Its key type is not supported.");
        }
    }

    /// <summary>Reads PKCS #1. The numbers point into the data, so there is no other copy.</summary>
    private static RsaPrivateKey ReadRsa(ReadOnlyMemory<byte> data)
    {
        var key = Sequence(data);
        if (!key.ReadInteger().IsZero)
        {
            throw new NotSupportedException("Its RSA key has more than two factors.");
        }
        var numbers = new ReadOnlyMemory<byte>[8];
        for (var i = 0; i < numbers.Length; i++)
        {
            numbers[i] = key.ReadIntegerBytes();
        }
        key.ThrowIfNotEmpty();
        // The two between the factors and the inverse follow from the others.
        return RsaPrivateKey.Create(
            numbers[0].Span,
            numbers[1].Span,
            numbers[2].Span,
            numbers[3].Span,
            numbers[4].Span,
            numbers[7].Span
        );
    }

    private static ReadOnlyMemory<byte> Inner(ReadOnlyMemory<byte> data)
    {
        var key = Sequence(data);
        key.ReadInteger();
        key.ReadSequence();
        return Octets(key);
    }

    /// <summary>Reads a string that is in one part, without a copy.</summary>
    internal static ReadOnlyMemory<byte> Octets(AsnReader reader) =>
        reader.TryReadPrimitiveOctetString(out var value)
            ? value
            : throw new AsnContentException("A value is in parts.");

    /// <summary>Reads bits that are in one part, without a copy: a damaged file can have private bytes there.</summary>
    internal static ReadOnlyMemory<byte> Bits(
        AsnReader reader,
        out int unused,
        Asn1Tag? tag = null
    ) =>
        reader.TryReadPrimitiveBitString(out unused, out var value, tag)
            ? value
            : throw new AsnContentException("A value is in parts.");

    /// <summary>Reads data that is one sequence and nothing else.</summary>
    internal static AsnReader Sequence(ReadOnlyMemory<byte> data)
    {
        var reader = new AsnReader(data, AsnEncodingRules.BER);
        var sequence = reader.ReadSequence();
        reader.ThrowIfNotEmpty();
        return sequence;
    }
}
