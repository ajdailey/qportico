using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Math.EC.Rfc8032;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>Verifies signatures. A method that returns has verified; everything else throws.</summary>
internal static class Signatures
{
    private const int _mostSha1Bits = 4_096;
    private const string _rsaSha256 = "rsa-sha2-256";
    private const string _rsaSha512 = "rsa-sha2-512";
    private const string _rsaSha1 = "ssh-rsa";

    /// <summary>Whether an algorithm is RSA with SHA-1.</summary>
    internal static bool IsSha1(string algorithm) => algorithm == _rsaSha1;

    /// <summary>Verifies a signature in its SSH encoding.</summary>
    /// <param name="key">The key it is to be made with.</param>
    /// <param name="algorithm">
    /// The negotiated or requested algorithm. The signature must name exactly this one, and the
    /// key must be of its type.
    /// </param>
    /// <param name="data">What is signed.</param>
    /// <param name="signature">The algorithm's name and the signature.</param>
    /// <param name="allowSha1">
    /// Whether RSA with SHA-1 counts. Only for a host for which weak algorithms are allowed, and never
    /// for a certificate authority.
    /// </param>
    /// <exception cref="ProtocolException">It is wrong, damaged or of another algorithm.</exception>
    internal static void Verify(
        PublicKey key,
        string algorithm,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> signature,
        bool allowSha1 = false
    )
    {
        if (signature.Length > WireLimits.Signature)
        {
            throw new ProtocolException($"A signature has {signature.Length} bytes.");
        }
        var reader = new WireReader(signature);
        var named = reader.ReadName();
        if (named != algorithm)
        {
            throw new ProtocolException($"A signature is {named} instead of {algorithm}.");
        }
        var value = reader.ReadString();
        reader.End();
        if (algorithm == _rsaSha1 && !allowSha1)
        {
            throw new ProtocolException("A signature over SHA-1 is not allowed.");
        }
        if (!IsValid(key, algorithm, data, value))
        {
            throw new ProtocolException($"A signature by {algorithm} is wrong.");
        }
    }

    private static bool IsValid(
        PublicKey key,
        string algorithm,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> value
    )
    {
        if (key.Rsa is { } rsa)
        {
            return algorithm switch
            {
                _rsaSha256 => VerifyRsa(rsa, HashAlgorithmName.SHA256, data, value),
                _rsaSha512 => VerifyRsa(rsa, HashAlgorithmName.SHA512, data, value),
                _rsaSha1 => VerifyRsa(rsa, HashAlgorithmName.SHA1, data, value),
                _ => throw OtherType(key, algorithm),
            };
        }
        if (algorithm != key.Type)
        {
            throw OtherType(key, algorithm);
        }
        return key.Curve is { } curve
            ? VerifyEcdsa(key.Ecdsa, curve, data, value)
            : VerifyEd25519(key.Ed25519Point, data, value);
    }

    private static ProtocolException OtherType(PublicKey key, string algorithm) =>
        new($"A key of the type {key.Type} cannot sign with {algorithm}.");

    private static bool VerifyEd25519(
        ReadOnlySpan<byte> point,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> value
    ) => value.Length == Ed25519.SignatureSize && Ed25519.Verify(value, point, data);

    /// <summary>Verifies the two numbers r and s (RFC 5656 Sec 3.1.2).</summary>
    private static bool VerifyEcdsa(
        ECParameters key,
        NistCurve curve,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> value
    )
    {
        var reader = new WireReader(value);
        var r = reader.ReadNumber();
        var s = reader.ReadNumber();
        reader.End();
        var size = curve.FieldSize;
        if (r.Length > size || s.Length > size)
        {
            return false;
        }
        Span<byte> both = stackalloc byte[2 * size];
        Secret.Clear(both);
        r.CopyTo(both[(size - r.Length)..]);
        s.CopyTo(both[(2 * size - s.Length)..]);
        try
        {
            using var ecdsa = ECDsa.Create(key);
            return ecdsa.VerifyData(
                data,
                both,
                curve.Hash,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation
            );
        }
        catch (CryptographicException e)
        {
            throw new ProtocolException("The system cannot verify an ECDSA signature.", e);
        }
    }

    /// <summary>Compares two public numbers of one length, the high byte first.</summary>
    private static bool IsBelow(ReadOnlySpan<byte> number, ReadOnlySpan<byte> limit)
    {
        var first = number.CommonPrefixLength(limit);
        return first < limit.Length && number[first] < limit[first];
    }

    private static bool VerifyRsa(
        RSAParameters key,
        HashAlgorithmName hash,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> value
    )
    {
        var size = key.Modulus!.Length;
        if (value.Length > size)
        {
            return false;
        }
        // Some programs drop the zero bytes in front.
        Span<byte> padded = stackalloc byte[size];
        Secret.Clear(padded);
        value.CopyTo(padded[(size - value.Length)..]);
        // RFC 8017 Sec 5.2.2. The system on macOS takes such a second form of a signature.
        if (!IsBelow(padded, key.Modulus))
        {
            throw new ProtocolException("An RSA signature is not below the modulus.");
        }
        if (hash == HashAlgorithmName.SHA1)
        {
            return VerifyRsaSha1(key, data, padded);
        }
        try
        {
            using var rsa = RSA.Create(key);
            return rsa.VerifyData(data, padded, hash, RSASignaturePadding.Pkcs1);
        }
        catch (CryptographicException e)
        {
            throw new ProtocolException("The system cannot verify an RSA signature.", e);
        }
    }

    /// <summary>With BouncyCastle: the settings of a system can refuse SHA-1 in signatures.</summary>
    private static bool VerifyRsaSha1(
        RSAParameters key,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> value
    )
    {
        // BouncyCastle looks for factors of the modulus, which takes 20 seconds at 16,384 bits.
        if (key.Modulus!.Length * 8 > _mostSha1Bits)
        {
            throw new ProtocolException("The RSA key is too long for a signature over SHA-1.");
        }
        var signer = new RsaDigestSigner(new Sha1Digest());
        try
        {
            signer.Init(
                forSigning: false,
                new RsaKeyParameters(
                    isPrivate: false,
                    new BigInteger(1, key.Modulus),
                    new BigInteger(1, key.Exponent)
                )
            );
        }
        catch (ArgumentException e)
        {
            throw new ProtocolException("The modulus of an RSA key has a small factor.", e);
        }
        signer.BlockUpdate(data);
        return signer.VerifySignature(value.ToArray());
    }
}
