using System.Security.Cryptography;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>The key exchanges <c>ecdh-sha2-nistp*</c> (RFC 5656 Sec 4).</summary>
internal sealed class NistEcdh : KeyAgreement
{
    private readonly NistCurve _curve;
    private readonly ECDiffieHellman _key;

    internal NistEcdh(NistCurve curve)
        : this(curve, ECDiffieHellman.Create(curve.Curve)) { }

    /// <summary>Uses a given key pair, for known answers, and takes it over.</summary>
    internal NistEcdh(NistCurve curve, ECDiffieHellman key)
        : base(curve.Hash)
    {
        _curve = curve;
        _key = key;
        PublicValue = NistCurve.Encode(key.ExportParameters(includePrivateParameters: false).Q);
    }

    internal override ReadOnlyMemory<byte> PublicValue { get; }

    internal override Secret Agree(ReadOnlySpan<byte> hostValue)
    {
        var point = _curve.Decode(hostValue);
        try
        {
            using var host = ECDiffieHellman.Create(point);
            using var hostKey = host.PublicKey;
            using var shared = Secret.Take(_key.DeriveRawSecretAgreement(hostKey));
            return EncodeNumber(shared.Span);
        }
        catch (CryptographicException e)
        {
            throw new ProtocolException($"The system cannot use a point on {_curve.Name}.", e);
        }
    }

    public override void Dispose() => _key.Dispose();
}
