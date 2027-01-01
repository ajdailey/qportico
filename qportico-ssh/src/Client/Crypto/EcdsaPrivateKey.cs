using System.Security.Cryptography;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>An ECDSA key on a NIST curve (RFC 5656). The system holds one copy until the key is disposed.</summary>
internal sealed class EcdsaPrivateKey : PrivateKey
{
    private readonly NistCurve _curve;
    private readonly Secret _number;

    /// <summary>Handed to the system once: each time leaves copies behind.</summary>
    private readonly ECDsa _system;

    private EcdsaPrivateKey(NistCurve curve, Secret number, ECDsa system, PublicKey publicKey)
        : base(publicKey) => (_curve, _number, _system) = (curve, number, system);

    /// <summary>Makes a key; the public point is computed.</summary>
    /// <param name="curve">The curve.</param>
    /// <param name="value">The private number, high byte first. Zeros in front do not matter.</param>
    /// <exception cref="InvalidDataException">The number is none of the curve's.</exception>
    internal static EcdsaPrivateKey Create(NistCurve curve, ReadOnlySpan<byte> value)
    {
        value = value.TrimStart((byte)0);
        if (value.Length > curve.FieldSize)
        {
            throw NotOfCurve();
        }
#pragma warning disable CA2000 // The key owns it, or the catch below disposes it.
        var number = new Secret(curve.FieldSize);
#pragma warning restore CA2000
        ECDsa? system = null;
        try
        {
            value.CopyTo(number.Span[^value.Length..]);
            if (!SecretNumber.IsWithin(number.Span, curve.Order))
            {
                throw NotOfCurve();
            }
#pragma warning disable CA2000 // As for the number.
            system = Open(curve, number);
#pragma warning restore CA2000
            var point = system.ExportParameters(includePrivateParameters: false).Q;
            var blob = new WireWriter(new byte[WireLimits.PublicKey]);
            blob.Text(PublicKey.EcdsaType(curve));
            blob.Text(curve.Name);
            blob.String(NistCurve.Encode(point));
            return new EcdsaPrivateKey(curve, number, system, PublicKey.Parse(blob.Written));
        }
        catch
        {
            system?.Dispose();
            number.Dispose();
            throw;
        }
    }

    /// <summary>Hands the key to the system once more; the caller disposes the result.</summary>
    internal ECDsa Open() => Open(_curve, _number);

    public override void Dispose()
    {
        _system.Dispose();
        _number.Dispose();
    }

    protected override byte[] SignValue(string algorithm, ReadOnlySpan<byte> data)
    {
        if (algorithm != PublicKey.Type)
        {
            throw Unknown(algorithm);
        }
        var both = _system.SignData(
            data,
            _curve.Hash,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation
        );
        var writer = new WireWriter(new byte[both.Length + 16]);
        writer.Number(both.AsSpan(0, _curve.FieldSize));
        writer.Number(both.AsSpan(_curve.FieldSize));
        return writer.Written.ToArray();
    }

    private static InvalidDataException NotOfCurve() =>
        new("Its private number is not one of its curve.");

    /// <summary>Without the point: the systems then compute it, and none has to compare it.</summary>
    private static ECDsa Open(NistCurve curve, Secret number) =>
        ECDsa.Create(new ECParameters { Curve = curve.Curve, D = number.Array });
}
