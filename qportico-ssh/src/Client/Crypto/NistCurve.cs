using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.EC;
using Org.BouncyCastle.Math;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>A NIST curve of RFC 5656, with the hash that goes with its size.</summary>
internal sealed record NistCurve(string Name, int Bits, ECCurve Curve, HashAlgorithmName Hash)
{
    private const byte _uncompressed = 4;
    private const byte _compressed = 2;
    private const byte _hybrid = 6;

    internal static NistCurve P256 { get; } =
        new("nistp256", 256, ECCurve.NamedCurves.nistP256, HashAlgorithmName.SHA256);

    internal static NistCurve P384 { get; } =
        new("nistp384", 384, ECCurve.NamedCurves.nistP384, HashAlgorithmName.SHA384);

    internal static NistCurve P521 { get; } =
        new("nistp521", 521, ECCurve.NamedCurves.nistP521, HashAlgorithmName.SHA512);

    /// <summary>Finds a curve by its object identifier.</summary>
    /// <exception cref="NotSupportedException">SSH does not use it.</exception>
    internal static NistCurve Find(string? id) =>
        Array.Find([P256, P384, P521], curve => curve.Curve.Oid.Value == id)
        ?? throw new NotSupportedException("Its elliptic curve is not a NIST curve of SSH.");

    /// <summary>The number of points, in <see cref="FieldSize"/> bytes.</summary>
    internal byte[] Order { get; } =
        CustomNamedCurves.GetByName($"P-{Bits}").N.ToByteArrayUnsigned();

    /// <summary>The bytes of one coordinate.</summary>
    internal int FieldSize => (Bits + 7) / 8;

    /// <summary>Encodes a point as SEC 1 Sec 2.3.3 does without compression.</summary>
    internal static byte[] Encode(ECPoint point) => [_uncompressed, .. point.X!, .. point.Y!];

    /// <summary>
    /// Whether a file writes this point: without compression, with it (SEC 1 Sec 2.3.3), or in the hybrid form of
    /// X9.62, which OpenSSL also writes. The compressed form has only the lowest bit of y, the hybrid one that bit
    /// and all of y.
    /// </summary>
    internal static bool IsPoint(ReadOnlySpan<byte> written, ECPoint point)
    {
        var low = point.Y![^1] & 1;
        return CryptographicOperations.FixedTimeEquals(written, Encode(point))
            || CryptographicOperations.FixedTimeEquals(
                written,
                [(byte)(_compressed | low), .. point.X!]
            )
            || CryptographicOperations.FixedTimeEquals(
                written,
                [(byte)(_hybrid | low), .. point.X!, .. point.Y]
            );
    }

    /// <summary>
    /// Splits an uncompressed point and checks that it is on the curve. Every point of a host comes
    /// through here, so no import decides about one: the systems refuse a wrong point with different
    /// exceptions, and on Windows with the one for a curve the system lacks.
    /// </summary>
    /// <remarks>
    /// The curves have the cofactor 1, so a point on them has the right order (SEC 1 Sec 3.2.2.1).
    /// </remarks>
    /// <exception cref="ProtocolException">
    /// The length or the form is another one, or the point is not on the curve.
    /// </exception>
    internal ECParameters Decode(ReadOnlySpan<byte> point)
    {
        if (point.Length != 1 + (2 * FieldSize) || point[0] != _uncompressed)
        {
            throw new ProtocolException($"A point is not an uncompressed one of {Name}.");
        }
        var x = point.Slice(1, FieldSize);
        var y = point[(1 + FieldSize)..];
        try
        {
            CustomNamedCurves
                .GetByName($"P-{Bits}")
                .Curve.ValidatePoint(new BigInteger(1, x), new BigInteger(1, y));
        }
        catch (ArgumentException e)
        {
            throw new ProtocolException($"A point is not on {Name}.", e);
        }
        return new ECParameters
        {
            Curve = Curve,
            Q = new ECPoint { X = x.ToArray(), Y = y.ToArray() },
        };
    }
}
