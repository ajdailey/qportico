using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>Builds public keys and signatures in the SSH encoding.</summary>
internal static class KeyBlobs
{
    internal static byte[] Ed25519(byte[] point) => Wired.Strings("ssh-ed25519"u8.ToArray(), point);

    internal static byte[] Ecdsa(string curve, byte[] point) =>
        Wired.Strings(
            Encoding.ASCII.GetBytes("ecdsa-sha2-" + curve),
            Encoding.ASCII.GetBytes(curve),
            point
        );

    internal static byte[] Rsa(byte[] exponent, byte[] modulus) =>
        [
            .. Wired.Strings("ssh-rsa"u8.ToArray()),
            .. Wired.Number(exponent),
            .. Wired.Number(modulus),
        ];

    /// <summary>Signs with BouncyCastle, because a system can refuse to sign with SHA-1.</summary>
    internal static byte[] SignRsa(RSA rsa, HashAlgorithmName hash, ReadOnlySpan<byte> data)
    {
        var signer = new RsaDigestSigner(DigestUtilities.GetDigest(hash.Name));
        signer.Init(true, DotNetUtilities.GetRsaKeyPair(rsa).Private);
        signer.BlockUpdate(data);
        return signer.GenerateSignature();
    }

    /// <summary>Verifies with BouncyCastle, which takes a key of any size.</summary>
    internal static bool IsSignedRsa(
        byte[] exponent,
        byte[] modulus,
        string hash,
        ReadOnlySpan<byte> data,
        byte[] value
    )
    {
        var signer = new RsaDigestSigner(DigestUtilities.GetDigest(hash));
        signer.Init(false, new RsaKeyParameters(false, new(1, modulus), new(1, exponent)));
        signer.BlockUpdate(data);
        return signer.VerifySignature(value);
    }

    internal static byte[] Signature(string algorithm, byte[] value) =>
        Wired.Strings(Encoding.ASCII.GetBytes(algorithm), value);
}
