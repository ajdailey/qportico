using System.Security.Cryptography;
using Org.BouncyCastle.Pqc.Crypto.NtruPrime;
using QPortico.Ssh.Client.Crypto;
using Curve25519 = QPortico.Ssh.Client.Crypto.Curve25519;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>Our key pairs as parts that can be written down and restored.</summary>
internal static class RecordedKeys
{
    /// <summary>Makes the parts of a new pair, in hexadecimal digits.</summary>
    internal static string[] Create(string name) =>
        [.. Parts(name).Select(part => Convert.ToHexStringLower(part))];

    internal static KeyAgreement Restore(string name, string[] digits)
    {
        var parts = digits.Select(Convert.FromHexString).ToArray();
#pragma warning disable CA2000 // The agreement owns its parts.
        return name switch
        {
            "mlkem768x25519-sha256" => new HybridKem(
                new MlKem768(parts[0]),
                new X25519Key(parts[1]),
                HashAlgorithmName.SHA256
            ),
            "sntrup761x25519-sha512" or "sntrup761x25519-sha512@openssh.com" => new HybridKem(
                new Sntrup761(parts[0], parts[1]),
                new X25519Key(parts[2]),
                HashAlgorithmName.SHA512
            ),
            "curve25519-sha256" or "curve25519-sha256@libssh.org" => new Curve25519(
                new X25519Key(parts[0])
            ),
            "diffie-hellman-group14-sha256" => ModpDh.Group14(new(1, parts[0])),
            "diffie-hellman-group14-sha1" => ModpDh.Group14Sha1(new(1, parts[0])),
            "diffie-hellman-group1-sha1" => ModpDh.Group1(new(1, parts[0])),
            "diffie-hellman-group16-sha512" => ModpDh.Group16(new(1, parts[0])),
            _ => new NistEcdh(
                Curve(name),
                ECDiffieHellman.Create(
                    new ECParameters
                    {
                        Curve = Curve(name).Curve,
                        D = parts[0],
                        Q = new ECPoint { X = parts[1], Y = parts[2] },
                    }
                )
            ),
        };
#pragma warning restore CA2000
    }

    private static byte[][] Parts(string name)
    {
        var random = RandomNumberGenerator.GetBytes(32);
        if (name.StartsWith("mlkem", StringComparison.Ordinal))
        {
            return [RandomNumberGenerator.GetBytes(64), random];
        }
        if (name.StartsWith("sntrup", StringComparison.Ordinal))
        {
            var generator = new SNtruPrimeKeyPairGenerator();
            generator.Init(
                new SNtruPrimeKeyGenerationParameters(
                    KeyAgreement.Random,
                    SNtruPrimeParameters.sntrup761
                )
            );
            var pair = generator.GenerateKeyPair();
            return
            [
                ((SNtruPrimePublicKeyParameters)pair.Public).GetEncoded(),
                ((SNtruPrimePrivateKeyParameters)pair.Private).GetEncoded(),
                random,
            ];
        }
        if (name.StartsWith("ecdh", StringComparison.Ordinal))
        {
            using var key = ECDiffieHellman.Create(Curve(name).Curve);
            var parameters = key.ExportParameters(includePrivateParameters: true);
            return [parameters.D!, parameters.Q.X!, parameters.Q.Y!];
        }
        return [random];
    }

    private static NistCurve Curve(string name) =>
        name switch
        {
            "ecdh-sha2-nistp256" => NistCurve.P256,
            "ecdh-sha2-nistp384" => NistCurve.P384,
            _ => NistCurve.P521,
        };
}
