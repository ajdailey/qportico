using System.Security.Cryptography;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Crypto;

public sealed class KeyDerivationTests
{
    /// <summary>
    /// The answers of NIST's validation program. With SHA-1 the encryption key is longer than one
    /// hash, so those check the extension.
    /// </summary>
    [Fact]
    public void Keys_are_the_published_ones()
    {
        var extended = 0;
        foreach (var test in Vectors.Load("acvp_ssh_kdf"))
        {
            using var shared = new Secret(test.Hex("k"));
            var hash = test.Text("hash") switch
            {
                "SHA-1" => HashAlgorithmName.SHA1,
                "SHA2-256" => HashAlgorithmName.SHA256,
                "SHA2-384" => HashAlgorithmName.SHA384,
                _ => HashAlgorithmName.SHA512,
            };
            var keys = new KeyDerivation(hash, shared, test.Hex("h"), test.Hex("sessionId"));

            Check(KeyUse.InitialVector, true, "initialIvClient");
            Check(KeyUse.InitialVector, false, "initialIvServer");
            Check(KeyUse.Encryption, true, "encryptionKeyClient");
            Check(KeyUse.Encryption, false, "encryptionKeyServer");
            Check(KeyUse.Integrity, true, "integrityKeyClient");
            Check(KeyUse.Integrity, false, "integrityKeyServer");

            void Check(KeyUse use, bool toHost, string field)
            {
                var expected = test.Hex(field);
                using var key = keys.Derive(use, toHost, expected.Length);
                Assert.Equal(expected, key.Array);
                extended += expected.Length > test.Hex("h").Length ? 1 : 0;
            }
        }
        Assert.True(extended > 0);
    }

    /// <summary>Three blocks: the third hashes both earlier ones (RFC 4253 Sec 7.2).</summary>
    [Fact]
    public void A_long_key_hashes_all_that_came_before()
    {
        using var shared = new Secret([0, 0, 0, 1, 7]);
        byte[] h = [1, 2, 3];
        byte[] id = [4, 5, 6];
        var one = SHA256.HashData([.. shared.Span, .. h, (byte)'D', .. id]);
        var two = SHA256.HashData([.. shared.Span, .. h, .. one]);
        var three = SHA256.HashData([.. shared.Span, .. h, .. one, .. two]);

        var keys = new KeyDerivation(HashAlgorithmName.SHA256, shared, h, id);
        using var key = keys.Derive(KeyUse.Encryption, toHost: false, 90);

        Assert.Equal([.. one, .. two, .. three[..26]], key.Array);
    }

    [Fact]
    public void The_exchange_hash_covers_every_field_in_order()
    {
        using var shared = new Secret([0, 0, 0, 1, 9]);
        byte[][] fields =
        [
            [1],
            [2, 2],
            [3],
            [4],
            [5, 5, 5],
            [],
            [7],
        ];

        var hash = KeyDerivation.ExchangeHash(
            HashAlgorithmName.SHA256,
            new ExchangeRecord
            {
                ClientVersion = fields[0],
                HostVersion = fields[1],
                ClientInit = fields[2],
                HostInit = fields[3],
                HostKey = fields[4],
                ClientValue = fields[5],
                HostValue = fields[6],
            },
            shared
        );

        Assert.Equal(SHA256.HashData([.. Wired.Strings(fields), .. shared.Span]), hash);
    }
}
