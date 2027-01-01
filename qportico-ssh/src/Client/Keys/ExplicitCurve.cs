using System.Formats.Asn1;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Sec;
using Org.BouncyCastle.Asn1.X9;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// Finds the curve of a key. The <c>ssh-keygen</c> of macOS can write the numbers of the curve in place of its
/// name.
/// </summary>
/// <remarks>
/// Every number must be that of P-256, P-384 or P-521. A key with one other number, such as another
/// base point, belongs to another curve. The numbers are compared as bytes; nothing is computed
/// with them. They are read without a copy, because a damaged file can have private bytes in their place.
/// </remarks>
internal static class ExplicitCurve
{
    private const string _primeField = "1.2.840.10045.1.1";

    private static readonly (string Id, X9ECParameters Numbers)[] _curves =
    [
        .. (
            (DerObjectIdentifier[])
                [
                    SecObjectIdentifiers.SecP256r1,
                    SecObjectIdentifiers.SecP384r1,
                    SecObjectIdentifiers.SecP521r1,
                ]
        ).Select(id => (id.Id, SecNamedCurves.GetByOid(id))),
    ];

    /// <summary>Reads the name of a curve, or its numbers.</summary>
    /// <exception cref="NotSupportedException">SSH does not use the curve.</exception>
    /// <exception cref="AsnContentException">The data is damaged.</exception>
    internal static NistCurve Read(AsnReader reader) =>
        NistCurve.Find(
            reader.PeekTag() == Asn1Tag.ObjectIdentifier
                ? reader.ReadObjectIdentifier()
                : Find(reader.ReadEncodedValue())
        );

    /// <summary>Returns the identifier of the curve with these numbers.</summary>
    /// <param name="data">The numbers as an <c>ECParameters</c> structure of SEC 1.</param>
    /// <exception cref="NotSupportedException">SSH does not use the curve.</exception>
    /// <exception cref="AsnContentException">The data is damaged.</exception>
    internal static string Find(ReadOnlyMemory<byte> data)
    {
        foreach (var (id, numbers) in _curves)
        {
            if (Matches(PemKey.Sequence(data), numbers))
            {
                return id;
            }
        }
        throw new NotSupportedException("Its elliptic curve is not a NIST curve of SSH.");
    }

    private static bool Matches(AsnReader all, X9ECParameters expected)
    {
        var isVersion1 = all.ReadInteger().IsOne;
        var field = all.ReadSequence();
        var isPrime = field.ReadObjectIdentifier() == _primeField;
        var curve = expected.Curve;
        var same =
            isVersion1
            && isPrime
            && IsNumber(field.ReadIntegerBytes(), curve.Field.Characteristic.ToByteArrayUnsigned());
        field.ThrowIfNotEmpty();
        var equation = all.ReadSequence();
        same &=
            IsNumber(PemKey.Octets(equation), curve.A.GetEncoded())
            & IsNumber(PemKey.Octets(equation), curve.B.GetEncoded());
        if (equation.HasData)
        {
            // Where the numbers come from. It is optional and has no effect on the curve.
            var seed = PemKey.Bits(equation, out var unused);
            same &= unused == 0 && seed.Span.SequenceEqual(expected.GetSeed());
        }
        equation.ThrowIfNotEmpty();
        var generator = PemKey.Octets(all).Span;
        same &=
            generator.SequenceEqual(expected.G.GetEncoded(compressed: false))
            || generator.SequenceEqual(expected.G.GetEncoded(compressed: true));
        same &= IsNumber(all.ReadIntegerBytes(), expected.N.ToByteArrayUnsigned());
        if (all.HasData)
        {
            // Optional too, and it follows from the others.
            same &= IsNumber(all.ReadIntegerBytes(), expected.H.ToByteArrayUnsigned());
        }
        all.ThrowIfNotEmpty();
        return same;
    }

    /// <summary>Compares two numbers without the zeros they start with, which some programs drop.</summary>
    private static bool IsNumber(ReadOnlyMemory<byte> number, byte[] expected) =>
        number.Span.TrimStart((byte)0).SequenceEqual(expected.AsSpan().TrimStart((byte)0));
}
