using Org.BouncyCastle.Math.EC.Rfc8032;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// An Ed25519 key (RFC 8709). BouncyCastle computes with it; the values it derives for each signature
/// cannot be cleared.
/// </summary>
internal sealed class Ed25519PrivateKey : PrivateKey
{
    internal const int SeedSize = 32;

    private readonly Secret _seed;

    private Ed25519PrivateKey(Secret seed, PublicKey publicKey)
        : base(publicKey) => _seed = seed;

    /// <summary>The 32 bytes, until the key is disposed.</summary>
    internal ReadOnlySpan<byte> Seed => _seed.Span;

    /// <summary>Makes a key of the 32 bytes that RFC 8032 calls the private key.</summary>
    /// <exception cref="InvalidDataException">The length is another one.</exception>
    internal static Ed25519PrivateKey Create(ReadOnlySpan<byte> value)
    {
        if (value.Length != SeedSize)
        {
            throw new InvalidDataException("A private Ed25519 key has another length.");
        }
        var seed = new Secret(value);
        try
        {
            var point = new byte[Ed25519.PublicKeySize];
            Ed25519.GeneratePublicKey(seed.Array, 0, point, 0);
            var blob = new WireWriter(new byte[WireLimits.PublicKey]);
            blob.Text(PublicKey.Ed25519Type);
            blob.String(point);
            return new Ed25519PrivateKey(seed, PublicKey.Parse(blob.Written));
        }
        catch
        {
            seed.Dispose();
            throw;
        }
    }

    public override void Dispose() => _seed.Dispose();

    protected override byte[] SignValue(string algorithm, ReadOnlySpan<byte> data)
    {
        if (algorithm != PublicKey.Type)
        {
            throw Unknown(algorithm);
        }
        var signature = new byte[Ed25519.SignatureSize];
        var message = data.ToArray();
        Ed25519.Sign(
            _seed.Array,
            0,
            PublicKey.Ed25519Point,
            0,
            message,
            0,
            message.Length,
            signature,
            0
        );
        return signature;
    }
}
