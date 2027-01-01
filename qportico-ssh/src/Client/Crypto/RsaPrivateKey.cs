using System.Security.Cryptography;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Math;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// An RSA key with two factors (RFC 8332). The system holds one copy until the key is disposed.
/// </summary>
internal sealed class RsaPrivateKey : PrivateKey
{
    private readonly byte[] _modulus;
    private readonly byte[] _exponent;
    private readonly Secret _d;

    /// <summary>P, Q, DP, DQ and the inverse of Q, each of half the length.</summary>
    private readonly Secret[] _parts;

    /// <summary>Handed to the system once: each time leaves copies behind.</summary>
    private readonly RSA _system;

    private RsaPrivateKey(Secret d, Secret[] parts, PublicKey publicKey)
        : base(publicKey)
    {
        (_modulus, _exponent) = (publicKey.Rsa!.Value.Modulus!, publicKey.Rsa.Value.Exponent!);
        (_d, _parts) = (d, parts);
        _system = Open();
    }

    /// <summary>
    /// Makes a key and checks its numbers, so a refusal of the system can only mean the key's size. The
    /// numbers have their high byte first, and zeros in front do not matter.
    /// </summary>
    /// <param name="modulus">The product of the factors.</param>
    /// <param name="exponent">The public exponent.</param>
    /// <param name="d">The private exponent.</param>
    /// <param name="p">A factor.</param>
    /// <param name="q">The other factor.</param>
    /// <param name="inverseQ">The inverse of <paramref name="q"/> modulo <paramref name="p"/>.</param>
    /// <exception cref="ProtocolException">The public numbers are not usable.</exception>
    /// <exception cref="InvalidDataException">The numbers do not fit together.</exception>
    /// <exception cref="NotSupportedException">The system does not take a key of this size.</exception>
    internal static RsaPrivateKey Create(
        ReadOnlySpan<byte> modulus,
        ReadOnlySpan<byte> exponent,
        ReadOnlySpan<byte> d,
        ReadOnlySpan<byte> p,
        ReadOnlySpan<byte> q,
        ReadOnlySpan<byte> inverseQ
    )
    {
        var blob = new WireWriter(new byte[WireLimits.PublicKey]);
        blob.Text(PublicKey.RsaType);
        blob.Number(exponent);
        blob.Number(modulus);
        var publicKey = PublicKey.Parse(blob.Written);
        var size = publicKey.Rsa!.Value.Modulus!.Length;
        var half = (size + 1) / 2;
        var secrets = new List<Secret>();
        try
        {
            RequireEqualFactors(modulus, p, q, half);
            var wholeD = Take(d, size);
            var wholeP = Take(p, half);
            var wholeQ = Take(q, half);
            var remainderP = Add(new Secret(half));
            var remainderQ = Add(new Secret(half));
            var wholeInverse = Take(inverseQ, half);
            if (!IsProduct(publicKey.Rsa.Value.Modulus, wholeP.Span, wholeQ.Span))
            {
                throw Damaged();
            }
            ReduceExponent(wholeD, wholeP, publicKey.Rsa.Value.Exponent, remainderP);
            ReduceExponent(wholeD, wholeQ, publicKey.Rsa.Value.Exponent, remainderQ);
            RequireInverse(wholeInverse.Span, wholeQ.Span, wholeP.Span);
            return new RsaPrivateKey(
                wholeD,
                [wholeP, wholeQ, remainderP, remainderQ, wholeInverse],
                publicKey
            );
        }
        catch
        {
            secrets.ForEach(secret => secret.Dispose());
            throw;
        }

        Secret Add(Secret secret)
        {
            secrets.Add(secret);
            return secret;
        }

        Secret Take(ReadOnlySpan<byte> value, int length)
        {
            value = value.TrimStart((byte)0);
            if (value.Length > length)
            {
                throw Damaged();
            }
            var secret = Add(new Secret(length));
            value.CopyTo(secret.Span[^value.Length..]);
            return secret;
        }
    }

    /// <summary>Hands the key to the system once more; the caller disposes the result.</summary>
    /// <exception cref="NotSupportedException">The system does not take a key of this size.</exception>
    internal RSA Open()
    {
        var system = RSA.Create();
        try
        {
            using var encoded = RsaEncoding.Write(_modulus, _exponent, _d, _parts, out var start);
            system.ImportPkcs8PrivateKey(encoded.Span[start..], out _);
            return system;
        }
        catch (CryptographicException e)
        {
            system.Dispose();
            throw Refused(e);
        }
        catch
        {
            system.Dispose();
            throw;
        }
    }

    /// <summary>What the user gets for a size the system does not take.</summary>
    internal static NotSupportedException Refused(Exception cause) =>
        new(
            "This system does not take an RSA key of this size. Keys of 2048, 3072 and 4096 bits work"
                + " everywhere.",
            cause
        );

    public override void Dispose()
    {
        _system.Dispose();
        _d.Dispose();
        foreach (var part in _parts)
        {
            part.Dispose();
        }
    }

    protected override byte[] SignValue(string algorithm, ReadOnlySpan<byte> data)
    {
        var hash = algorithm switch
        {
            "rsa-sha2-256" => HashAlgorithmName.SHA256,
            "rsa-sha2-512" => HashAlgorithmName.SHA512,
            PublicKey.RsaType => HashAlgorithmName.SHA1,
            _ => throw Unknown(algorithm),
        };
        return hash == HashAlgorithmName.SHA1
            ? SignSha1(data)
            : _system.SignData(data, hash, RSASignaturePadding.Pkcs1);
    }

    /// <summary>Signs over SHA-1. The settings of a system can refuse that, and then BouncyCastle does it.</summary>
    private byte[] SignSha1(ReadOnlySpan<byte> data)
    {
        try
        {
            var hash = HashAlgorithmName.SHA1;
            var signature = _system.SignData(data, hash, RSASignaturePadding.Pkcs1);
            if (_system.VerifyData(data, signature, hash, RSASignaturePadding.Pkcs1))
            {
                return signature;
            }
        }
        catch (CryptographicException)
        {
            // The way below needs no permission of the system.
        }
        return SignSha1WithLibrary(data);
    }

    /// <summary>
    /// Signs over SHA-1 with BouncyCastle, which verifies what it made. Its copies of the numbers cannot be cleared.
    /// </summary>
    /// <exception cref="CryptographicException">It failed.</exception>
    internal byte[] SignSha1WithLibrary(ReadOnlySpan<byte> data)
    {
        try
        {
            return GenerateSha1(data);
        }
        catch (Exception e)
            when (e
                    is CryptoException
                        or ArgumentException
                        or ArithmeticException
                        or InvalidOperationException
                        and not ObjectDisposedException
            )
        {
            // Without the cause, which has seen the private numbers.
            throw new CryptographicException("The system cannot sign over SHA-1.");
        }
    }

    private byte[] GenerateSha1(ReadOnlySpan<byte> data)
    {
        var signer = new RsaDigestSigner(new Sha1Digest());
        signer.Init(
            forSigning: true,
            new RsaPrivateCrtKeyParameters(
                Number(_modulus),
                Number(_exponent),
                Number(_d.Array),
                Number(_parts[0].Array),
                Number(_parts[1].Array),
                Number(_parts[2].Array),
                Number(_parts[3].Array),
                Number(_parts[4].Array)
            )
        );
        signer.BlockUpdate(data);
        return signer.GenerateSignature();

        static BigInteger Number(byte[] value) => new(1, value);
    }

    /// <summary>Refuses a key whose factors differ in length. It is whole, but the systems do not take it.</summary>
    private static void RequireEqualFactors(
        ReadOnlySpan<byte> modulus,
        ReadOnlySpan<byte> p,
        ReadOnlySpan<byte> q,
        int half
    )
    {
        modulus = modulus.TrimStart((byte)0);
        p = p.TrimStart((byte)0);
        q = q.TrimStart((byte)0);
        if (Math.Max(p.Length, q.Length) <= half || p.Length + q.Length > modulus.Length + 1)
        {
            return;
        }
        // The modulus and 1 are no factors.
        if (
            p.Length + q.Length >= modulus.Length
            && Math.Min(p.Length, q.Length) > 1
            && IsProduct(modulus, p, q)
        )
        {
            throw new NotSupportedException(
                "The two factors of its RSA key differ in length, which no system takes. Make a new key."
            );
        }
    }

    private static bool IsProduct(
        ReadOnlySpan<byte> modulus,
        ReadOnlySpan<byte> p,
        ReadOnlySpan<byte> q
    )
    {
        using var product = new Secret(p.Length + q.Length);
        SecretNumber.Multiply(p, q, product.Span);
        return CryptographicOperations.FixedTimeEquals(product.Span[^modulus.Length..], modulus)
            && product.Span[..^modulus.Length].IndexOfAnyExcept((byte)0) < 0;
    }

    /// <summary>
    /// Computes the private exponent for one factor, and checks that it undoes the public one there.
    /// </summary>
    private static void ReduceExponent(
        Secret d,
        Secret factor,
        ReadOnlySpan<byte> exponent,
        Secret result
    )
    {
        // The modulus is odd, so each factor is, and this subtracts 1.
        using var less = new Secret(factor.Span);
        less.Span[^1] ^= 1;
        if (less.Span.IndexOfAnyExcept((byte)0) < 0)
        {
            throw Damaged();
        }
        SecretNumber.Remainder(d.Span, less.Span, result.Span);
        RequireInverse(result.Span, exponent, less.Span);
    }

    private static void RequireInverse(
        ReadOnlySpan<byte> value,
        ReadOnlySpan<byte> other,
        ReadOnlySpan<byte> modulus
    )
    {
        using var product = new Secret(value.Length + other.Length);
        using var rest = new Secret(modulus.Length);
        SecretNumber.Multiply(value, other, product.Span);
        SecretNumber.Remainder(product.Span, modulus, rest.Span);
        if (!SecretNumber.IsOne(rest.Span))
        {
            throw Damaged();
        }
    }

    private static InvalidDataException Damaged() =>
        new("The numbers of an RSA key do not fit together.");
}
