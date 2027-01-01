using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>Derives the cipher key of an encrypted PEM file with the libraries, not with our code.</summary>
internal static class DerivedKeys
{
    /// <summary>Returns the key of the cipher.</summary>
    internal static byte[] Of(string file, string passphrase)
    {
        var data = Convert.FromBase64String(Body(file));
        if (file.Contains("DEK-Info: ", StringComparison.Ordinal))
        {
            return Legacy(file, passphrase);
        }
        var info = EncryptedPrivateKeyInfo.GetInstance(data);
        var algorithm = info.EncryptionAlgorithm;
        if (!algorithm.Algorithm.Equals(PkcsObjectIdentifiers.IdPbeS2))
        {
            var both = PbeUtilities.GenerateCipherParameters(
                algorithm.Algorithm,
                passphrase.ToCharArray(),
                algorithm.Parameters
            );
            return ((KeyParameter)((ParametersWithIV)both).Parameters).GetKey();
        }
        var modern = PbeS2Parameters.GetInstance(algorithm.Parameters);
        var derivation = Pbkdf2Params.GetInstance(modern.KeyDerivationFunc.Parameters);
        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(passphrase),
            derivation.GetSalt(),
            derivation.IterationCountObject.IntValueExact,
            HashAlgorithmName.SHA256,
            32
        );
    }

    /// <summary>Two runs of MD5, the second with the first in front.</summary>
    private static byte[] Legacy(string file, string passphrase)
    {
        var line = file.Split('\n')
            .Single(each => each.StartsWith("DEK-Info", StringComparison.Ordinal));
        byte[] typed =
        [
            .. Encoding.UTF8.GetBytes(passphrase),
            .. Convert.FromHexString(line.Trim().Split(',')[1])[..8],
        ];
#pragma warning disable CA5351 // The file format prescribes it.
        var size =
            line.Contains("AES-256", StringComparison.Ordinal) ? 32
            : line.Contains("EDE3", StringComparison.Ordinal) ? 24
            : 8;
        var first = MD5.HashData(typed);
        return ((byte[])[.. first, .. MD5.HashData([.. first, .. typed])])[..size];
#pragma warning restore CA5351
    }

    private static string Body(string file) =>
        string.Concat(
            file.Split('\n')
                .Select(line => line.Trim())
                .Where(line =>
                    !line.Contains(':', StringComparison.Ordinal) && !line.StartsWith('-')
                )
        );
}
