using System.Security.Cryptography;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Utilities;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>Makes private keys as text in the older PEM formats.</summary>
internal static class PemFiles
{
    /// <summary>Outside ASCII, where programs differ in how they encode it.</summary>
    internal const string Passphrase = "mock-p\u00E4ss\u20ACphrase";

    /// <summary>The formats that hold an RSA or ECDSA key.</summary>
    internal static readonly string[] Formats =
    [
        "legacy",
        "legacy AES-128-CBC",
        "legacy AES-256-CBC",
        "legacy DES-EDE3-CBC",
        "pkcs8",
        "pkcs8 aes",
        "pkcs8 pkcs12",
    ];

    /// <summary>Returns a key's text, and its public half in the SSH encoding. EC keys are fixed.</summary>
    /// <param name="type"><c>rsa</c>, <c>ed25519</c> or a curve such as <c>nistP256</c>.</param>
    /// <param name="format">One of <see cref="Formats"/>; encrypted when it names a cipher.</param>
    internal static (string Text, byte[] PublicKey) Create(string type, string format)
    {
        if (type == "ed25519")
        {
            var key = new Ed25519PrivateKeyParameters(new SecureRandom());
            return (
                WriteEd25519(key, format),
                OpenSshPublicKeyUtilities.EncodePublicKey(key.GeneratePublicKey())
            );
        }
        if (type == "rsa")
        {
            using var rsa = RSA.Create(2048);
            return (
                Write(rsa, rsa.ExportRSAPrivateKeyPem(), format),
                OpenSshPublicKeyUtilities.EncodePublicKey(
                    DotNetUtilities.GetRsaPublicKey(rsa.ExportParameters(false))
                )
            );
        }
        // A fixed number with a zero in front, so that no test depends on a new key.
        var parameters = EcFiles.Key(type, EcFiles.Number(type, zeros: 1));
        using var ec = ECDsa.Create(parameters);
        var point = parameters.Q;
        var name = type.ToLowerInvariant();
        return (
            Write(ec, ec.ExportECPrivateKeyPem(), format),
            SshBlob.Join(
                System.Text.Encoding.ASCII.GetBytes("ecdsa-sha2-" + name),
                System.Text.Encoding.ASCII.GetBytes(name),
                [4, .. point.X!, .. point.Y!]
            )
        );
    }

    internal static bool IsEncrypted(string format) => format.Contains(' ');

    /// <summary>Returns the text of an RSA or ECDSA key.</summary>
    /// <param name="key">The key.</param>
    /// <param name="legacy">Its text in the format of PKCS #1 or SEC 1.</param>
    /// <param name="format">One of <see cref="Formats"/>.</param>
    /// <param name="passphrase">For a format that encrypts.</param>
    /// <param name="iterations">Of the derivation in PKCS #8.</param>
    internal static string Write(
        AsymmetricAlgorithm key,
        string legacy,
        string format,
        string passphrase = Passphrase,
        int iterations = 2
    ) =>
        format switch
        {
            "legacy" => legacy,
            "pkcs8" => key.ExportPkcs8PrivateKeyPem(),
            "pkcs8 aes" => key.ExportEncryptedPkcs8PrivateKeyPem(
                // A span of bytes, as .NET refuses other characters than ASCII in some formats.
                System.Text.Encoding.UTF8.GetBytes(passphrase),
                new PbeParameters(
                    PbeEncryptionAlgorithm.Aes256Cbc,
                    HashAlgorithmName.SHA256,
                    iterations
                )
            ),
            "pkcs8 pkcs12" => key.ExportEncryptedPkcs8PrivateKeyPem(
                passphrase,
                new PbeParameters(
                    PbeEncryptionAlgorithm.TripleDes3KeyPkcs12,
                    HashAlgorithmName.SHA1,
                    iterations
                )
            ),
            _ => WriteLegacy(legacy, format["legacy ".Length..], passphrase),
        };

    private static string WriteLegacy(string plain, string cipher, string passphrase)
    {
        using var source = new StringReader(plain);
        using var reader = new PemReader(source);
        using var text = new StringWriter();
        using (var writer = new PemWriter(text))
        {
            writer.WriteObject(
                ((AsymmetricCipherKeyPair)reader.ReadObject()).Private,
                cipher,
                [.. System.Text.Encoding.UTF8.GetBytes(passphrase).Select(each => (char)each)],
                new SecureRandom()
            );
        }
        return text.ToString();
    }

    /// <summary>
    /// Encrypts PKCS #8 data with <see cref="Passphrase"/>, also data that is no valid key.
    /// </summary>
    internal static byte[] Encrypt(byte[] data)
    {
        var type = PkcsObjectIdentifiers.PbeWithShaAnd3KeyTripleDesCbc;
        var parameters = PbeUtilities.GenerateAlgorithmParameters(
            type,
            [1, 2, 3, 4, 5, 6, 7, 8],
            2
        );
        var cipher = (IBufferedCipher)PbeUtilities.CreateEngine(type);
        cipher.Init(
            true,
            PbeUtilities.GenerateCipherParameters(type, Passphrase.ToCharArray(), parameters)
        );
        return new EncryptedPrivateKeyInfo(
            new AlgorithmIdentifier(type, parameters),
            cipher.DoFinal(data)
        ).GetEncoded();
    }

    internal static string WriteEd25519(
        Ed25519PrivateKeyParameters key,
        string format,
        string passphrase = Passphrase,
        int iterations = 2
    ) =>
        format == "pkcs8"
            ? PemEncoding.WriteString(
                "PRIVATE KEY",
                PrivateKeyInfoFactory.CreatePrivateKeyInfo(key).GetEncoded()
            )
            : PemEncoding.WriteString(
                "ENCRYPTED PRIVATE KEY",
                EncryptedPrivateKeyInfoFactory
                    .CreateEncryptedPrivateKeyInfo(
                        PkcsObjectIdentifiers.PbeWithShaAnd3KeyTripleDesCbc,
                        passphrase.ToCharArray(),
                        [1, 2, 3, 4, 5, 6, 7, 8],
                        iterations,
                        key
                    )
                    .GetEncoded()
            );
}
