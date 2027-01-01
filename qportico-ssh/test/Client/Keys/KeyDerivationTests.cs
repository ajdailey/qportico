using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>The derivations of PKCS #5 and PKCS #12 against published values and the libraries.</summary>
public sealed class KeyDerivationTests
{
    private const int _middle = 1_000;

    private static readonly Dictionary<string, Pbkdf2> _functions = new()
    {
        ["SHA1"] = Pbkdf2.Sha1,
        ["SHA224"] = Pbkdf2.Sha224,
        ["SHA256"] = Pbkdf2.Sha256,
        ["SHA384"] = Pbkdf2.Sha384,
        ["SHA512"] = Pbkdf2.Sha512,
    };

    /// <summary>The algorithms of PKCS #5 and PKCS #12, by their numbers.</summary>
    public static TheoryData<string> OlderWays =>
        [
            PkcsObjectIdentifiers.PbeWithMD2AndDesCbc.Id,
            PkcsObjectIdentifiers.PbeWithMD2AndRC2Cbc.Id,
            PkcsObjectIdentifiers.PbeWithMD5AndDesCbc.Id,
            PkcsObjectIdentifiers.PbeWithMD5AndRC2Cbc.Id,
            PkcsObjectIdentifiers.PbeWithSha1AndDesCbc.Id,
            PkcsObjectIdentifiers.PbeWithSha1AndRC2Cbc.Id,
            PkcsObjectIdentifiers.PbeWithShaAnd128BitRC4.Id,
            PkcsObjectIdentifiers.PbeWithShaAnd40BitRC4.Id,
            PkcsObjectIdentifiers.PbeWithShaAnd3KeyTripleDesCbc.Id,
            PkcsObjectIdentifiers.PbeWithShaAnd2KeyTripleDesCbc.Id,
            PkcsObjectIdentifiers.PbeWithShaAnd128BitRC2Cbc.Id,
            PkcsObjectIdentifiers.PbewithShaAnd40BitRC2Cbc.Id,
        ];

    /// <summary>RFC 6070 for SHA-1, RFC 7914 Sec 11 for SHA-256.</summary>
    [Theory]
    [InlineData("SHA1", "password", "salt", 1, "0c60c80f961f0e71f3a9b524af6012062fe037a6")]
    [InlineData("SHA1", "password", "salt", 2, "ea6c014dc72d6f8ccd1ed92ace1d41f0d8de8957")]
    [InlineData("SHA1", "password", "salt", 4_096, "4b007901b765489abead49d926f721d065a429c1")]
    [InlineData(
        "SHA1",
        "passwordPASSWORDpassword",
        "saltSALTsaltSALTsaltSALTsaltSALTsalt",
        4_096,
        "3d2eec4fe41c849b80c8d83662c0e44a8b291a964cf2f07038"
    )]
    [InlineData("SHA1", "pass\0word", "sa\0lt", 4_096, "56fa6aa75548099dcc37d7f03425e0c3")]
    [InlineData(
        "SHA256",
        "passwd",
        "salt",
        1,
        "55ac046e56e3089fec1691c22544b605f94185216dde0465e68b9d57c20dacbc"
            + "49ca9cccf179b645991664b39d77ef317c71b845b1e30bd509112041d3a19783"
    )]
    [InlineData(
        "SHA256",
        "Password",
        "NaCl",
        80_000,
        "4ddcd8f60b98be21830cee5ef22701f9641a4418d04c0414aeff08876b34ab56"
            + "a1d425a1225833549adb841b51c9b3176a272bdebba1d078478f62b397f33c8d"
    )]
    public void PBKDF2_gives_the_published_keys(
        string function,
        string passphrase,
        string salt,
        int iterations,
        string expected
    )
    {
        using var text = new Secret(Encoding.UTF8.GetBytes(passphrase));

        using var key = _functions[function]
            .Derive(
                text,
                Encoding.UTF8.GetBytes(salt),
                iterations,
                expected.Length / 2,
                CancellationToken.None
            );

        Assert.Equal(expected, Convert.ToHexStringLower(key.Span));
    }

    /// <summary>Around the sizes of a block and of a hash; .NET and BouncyCastle derive the expected key.</summary>
    [Theory]
    [InlineData("SHA1")]
    [InlineData("SHA224")]
    [InlineData("SHA256")]
    [InlineData("SHA384")]
    [InlineData("SHA512")]
    public void PBKDF2_is_that_of_the_libraries(string function)
    {
        foreach (var length in (int[])[0, 1, 63, 64, 65, 127, 128, 129, 300])
        {
            foreach (var size in (int[])[1, 20, 28, 32, 33, 64, 65, 129])
            {
                var passphrase = RandomNumberGenerator.GetBytes(length);
                var salt = RandomNumberGenerator.GetBytes(16);
                using var text = new Secret(passphrase);

                using var key = _functions[function]
                    .Derive(text, salt, 3, size, CancellationToken.None);

                Assert.Equal(DeriveWithLibrary(function, passphrase, salt, size), key.Span);
            }
        }
    }

    /// <summary>The values that OpenSSL and BouncyCastle test with; no RFC has any.</summary>
    [Theory]
    [InlineData(
        "smeg",
        "0A58CF64530D823F",
        1,
        1,
        "8AAAE6297B6CB04642AB5B077851284EB7128F1A2A7FBCA3"
    )]
    [InlineData("smeg", "0A58CF64530D823F", 1, 2, "79993DFE048D3B76")]
    [InlineData(
        "smeg",
        "642B99AB44FB4B1F",
        1,
        1,
        "F3A95FEC48D7711E985CFE67908C5AB79FA3D7C5CAA5D966"
    )]
    [InlineData("smeg", "642B99AB44FB4B1F", 1, 2, "C0A38D64A79BEA1D")]
    [InlineData("smeg", "3D83C0E4546AC140", 1, 3, "8D967D88F6CAA9D714800AB3D48051D63F73A312")]
    [InlineData(
        "queeg",
        "05DEC959ACFF72F7",
        1_000,
        1,
        "ED2034E36328830FF09DF1E1A07DD357185DAC0D4F9EB3D4"
    )]
    [InlineData("queeg", "05DEC959ACFF72F7", 1_000, 2, "11DEDAD7758D4860")]
    [InlineData(
        "queeg",
        "1682C0FC5B3F7EC5",
        1_000,
        1,
        "483DD6E919D7DE2E8E648BA8F862F3FBFBDC2BCB2C02957F"
    )]
    [InlineData("queeg", "1682C0FC5B3F7EC5", 1_000, 2, "9D461D1B00355C50")]
    [InlineData("queeg", "263216FCC2FAB31C", 1_000, 3, "5EC4C7A80DF652294C3925B6489A7AB857C83476")]
    public void PKCS12_gives_the_published_keys(
        string passphrase,
        string salt,
        int iterations,
        byte id,
        string expected
    )
    {
        using var typed = new Secret(Encoding.UTF8.GetBytes(passphrase));
        using var text = OlderDerivation.Encode(typed);
        var key = new byte[expected.Length / 2];

        var way = OlderDerivation.Find(PkcsObjectIdentifiers.PbeWithShaAnd3KeyTripleDesCbc)!;
        way.FillPkcs12(
            id,
            text,
            Convert.FromHexString(salt),
            iterations,
            key,
            CancellationToken.None
        );

        Assert.Equal(expected, Convert.ToHexString(key));
    }

    /// <summary>
    /// BouncyCastle encrypts a key in each way, and we read it. The lengths go over a block in UTF-16, with and
    /// without salt that fills one.
    /// </summary>
    [Theory]
    [MemberData(nameof(OlderWays))]
    public async Task Each_older_way_reads_what_the_library_wrote(string number)
    {
        var algorithm = new DerObjectIdentifier(number);
        using var folder = new TemporaryFolder();
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var plain = ec.ExportPkcs8PrivateKey();
        foreach (var length in (int[])[0, 1, 30, 31, 32, 63, 64, 100])
        {
            foreach (var salt in (int[])[8, 64])
            {
                var passphrase = RandomNumberGenerator.GetHexString(length);
                var parameters = PbeUtilities.GenerateAlgorithmParameters(
                    algorithm,
                    RandomNumberGenerator.GetBytes(salt),
                    3
                );
                var cipher = (IBufferedCipher)PbeUtilities.CreateEngine(algorithm);
                cipher.Init(
                    true,
                    PbeUtilities.GenerateCipherParameters(
                        algorithm,
                        passphrase.ToCharArray(),
                        parameters
                    )
                );
                var file = new EncryptedPrivateKeyInfo(
                    new AlgorithmIdentifier(algorithm, parameters),
                    cipher.DoFinal(plain)
                );
                using var text = await KeyFiles.ReadTextAsync(
                    folder,
                    PemEncoding.WriteString("ENCRYPTED PRIVATE KEY", file.GetEncoded())
                );

                using var key = KeyFiles.Read(text, passphrase);

                Assert.Equal(ec.ExportParameters(false).Q.Y, key.PublicKey.Blob[^32..].ToArray());
            }
        }
    }

    [Theory]
    [InlineData("", "0000")]
    [InlineData("a", "00610000")]
    [InlineData("\u00E4\u20AC\U0001F511", "00E420ACD83DDD110000")]
    public void PKCS12_takes_the_passphrase_in_UTF_16(string passphrase, string expected)
    {
        using var typed = new Secret(Encoding.UTF8.GetBytes(passphrase));

        using var text = OlderDerivation.Encode(typed);

        Assert.Equal(expected, Convert.ToHexString(text.Span));
    }

    /// <summary>Counts the hashes: the work ends in the iteration after the cancel, and clears all it has.</summary>
    /// <param name="iterations">With 300 the first block is in the key by then.</param>
    [Theory]
    [InlineData(DerivationLimits.Iterations)]
    [InlineData(300)]
    public void A_cancel_in_the_middle_of_PBKDF2_ends_it_at_once(int iterations)
    {
        using var cancel = new CancellationTokenSource();
        var count = 0;
        var function = new Pbkdf2(64, 32, (data, hash) =>
        {
            Count(ref count, cancel);
            SHA256.HashData(data, hash);
        });
        using var watch = new SecretWatch();
        using var passphrase = new Secret([1]);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            function.Derive(passphrase, new byte[8], iterations, 64, cancel.Token)
        );

        Assert.Equal(_middle, count);
        passphrase.Dispose();
        Assert.False(watch.HoldsAnything);
    }

    [Theory]
    [MemberData(nameof(OlderWays))]
    public void A_cancel_in_the_middle_of_an_older_way_ends_it_at_once(string number) =>
        CancelOlder(number, DerivationLimits.OlderIterations);

    [Fact]
    public void A_cancel_of_an_older_way_clears_the_part_of_the_key_it_has() =>
        CancelOlder(PkcsObjectIdentifiers.PbeWithShaAnd3KeyTripleDesCbc.Id, 800);

    private static void CancelOlder(string number, int iterations)
    {
        using var cancel = new CancellationTokenSource();
        var count = 0;
        var known = OlderDerivation.Find(new DerObjectIdentifier(number))!;
        var way = known with
        {
            Hash = (data, hash) =>
            {
                Count(ref count, cancel);
                known.Hash(data, hash);
            },
        };
        using var watch = new SecretWatch();
        using var passphrase = new Secret([1]);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            way.Derive(passphrase, new byte[8], iterations, hasEnd: true, cancel.Token)
        );

        Assert.Equal(_middle, count);
        passphrase.Dispose();
        Assert.False(watch.HoldsAnything);
    }

    private static void Count(ref int count, CancellationTokenSource cancel)
    {
        if (++count == _middle)
        {
            cancel.Cancel();
        }
    }

    private static byte[] DeriveWithLibrary(
        string function,
        byte[] passphrase,
        byte[] salt,
        int size
    )
    {
        if (function != "SHA224")
        {
            var name = new HashAlgorithmName(function);
            return Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, 3, name, size);
        }
        // .NET has no SHA-224.
        var generator = new Pkcs5S2ParametersGenerator(new Sha224Digest());
        generator.Init(passphrase, salt, 3);
        return ((KeyParameter)generator.GenerateDerivedMacParameters(8 * size)).GetKey();
    }
}
