using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Kems;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Pqc.Crypto.NtruPrime;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// The hybrid key exchanges (RFC 9941, RFC 10042): a post-quantum key encapsulation joined with
/// X25519. K is the hash of both secrets, so it holds while either of them does.
/// </summary>
internal sealed class HybridKem : KeyAgreement
{
    private readonly Kem _kem;
    private readonly X25519Key _classical;

    internal HybridKem(Kem kem, HashAlgorithmName hash)
        : this(kem, new X25519Key(), hash) { }

    /// <summary>Uses given keys, for known answers, and takes them over.</summary>
    internal HybridKem(Kem kem, X25519Key classical, HashAlgorithmName hash)
        : base(hash)
    {
        _kem = kem;
        _classical = classical;
        PublicValue = (byte[])[.. kem.PublicKey, .. classical.PublicValue];
    }

    internal override ReadOnlyMemory<byte> PublicValue { get; }

    internal override Secret Agree(ReadOnlySpan<byte> hostValue)
    {
        if (hostValue.Length != _kem.CiphertextLength + X25519Key.Size)
        {
            throw new ProtocolException($"The host's hybrid value has {hostValue.Length} bytes.");
        }
        using var classical = _classical.Agree(hostValue[_kem.CiphertextLength..]);
        using var quantum = _kem.Decapsulate(hostValue[.._kem.CiphertextLength]);
        return Combine(quantum.Span, classical.Span, Hash);
    }

    /// <summary>Joins the two secrets, the post-quantum one first.</summary>
    internal static Secret Combine(
        ReadOnlySpan<byte> quantum,
        ReadOnlySpan<byte> classical,
        HashAlgorithmName hash
    )
    {
        using var both = new Secret(quantum.Length + classical.Length);
        quantum.CopyTo(both.Span);
        classical.CopyTo(both.Span[quantum.Length..]);
        using var joined = Secret.Take(CryptographicOperations.HashData(hash, both.Span));
        return EncodeString(joined.Span);
    }

    public override void Dispose()
    {
        _kem.Dispose();
        _classical.Dispose();
    }
}

/// <summary>
/// A post-quantum key pair of BouncyCastle, which keeps private copies that cannot be cleared;
/// disposing drops them.
/// </summary>
internal abstract class Kem : IDisposable
{
    internal const int SecretLength = 32;

    internal abstract byte[] PublicKey { get; }

    internal abstract int CiphertextLength { get; }

    /// <summary>
    /// Gets the secret out of a ciphertext of the right length. A damaged one gives another secret
    /// and no error, as both schemes define; the host's signature then fails.
    /// </summary>
    internal abstract Secret Decapsulate(ReadOnlySpan<byte> ciphertext);

    public abstract void Dispose();
}

/// <summary>ML-KEM-768 (FIPS 203).</summary>
internal sealed class MlKem768 : Kem
{
    private MLKemPrivateKeyParameters? _key;

    internal MlKem768()
    {
        using var seed = new Secret(64);
        RandomNumberGenerator.Fill(seed.Span);
        _key = MLKemPrivateKeyParameters.FromSeed(MLKemParameters.ml_kem_768, seed.Array);
        PublicKey = _key.GetPublicKeyEncoded();
    }

    /// <summary>Uses a given seed, for known answers.</summary>
    internal MlKem768(byte[] seed)
    {
        _key = MLKemPrivateKeyParameters.FromSeed(MLKemParameters.ml_kem_768, seed);
        PublicKey = _key.GetPublicKeyEncoded();
    }

    internal override byte[] PublicKey { get; }

    internal override int CiphertextLength => 1_088;

    internal override Secret Decapsulate(ReadOnlySpan<byte> ciphertext)
    {
        ObjectDisposedException.ThrowIf(_key is null, this);
        var decapsulator = new MLKemDecapsulator(MLKemParameters.ml_kem_768);
        decapsulator.Init(_key);
        var secret = new Secret(SecretLength);
        try
        {
            decapsulator.Decapsulate(ciphertext, secret.Span);
            return secret;
        }
        catch
        {
            secret.Dispose();
            throw;
        }
    }

    public override void Dispose() => _key = null;
}

/// <summary>Streamlined NTRU Prime with p = 761.</summary>
internal sealed class Sntrup761 : Kem
{
    private SNtruPrimePrivateKeyParameters? _key;

    internal Sntrup761()
    {
        var generator = new SNtruPrimeKeyPairGenerator();
        generator.Init(
            new SNtruPrimeKeyGenerationParameters(
                KeyAgreement.Random,
                SNtruPrimeParameters.sntrup761
            )
        );
        var pair = generator.GenerateKeyPair();
        _key = (SNtruPrimePrivateKeyParameters)pair.Private;
        PublicKey = ((SNtruPrimePublicKeyParameters)pair.Public).GetEncoded();
    }

    /// <summary>Uses a given key pair, for known answers.</summary>
    internal Sntrup761(byte[] publicKey, byte[] privateKey)
    {
        _key = new SNtruPrimePrivateKeyParameters(SNtruPrimeParameters.sntrup761, privateKey);
        PublicKey = publicKey;
    }

    internal override byte[] PublicKey { get; }

    internal override int CiphertextLength => 1_039;

    internal override Secret Decapsulate(ReadOnlySpan<byte> ciphertext)
    {
        ObjectDisposedException.ThrowIf(_key is null, this);
        return Secret.Take(new SNtruPrimeKemExtractor(_key).ExtractSecret(ciphertext.ToArray()));
    }

    public override void Dispose() => _key = null;
}
