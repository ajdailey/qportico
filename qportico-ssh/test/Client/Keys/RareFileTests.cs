using System.Formats.Asn1;
using System.Security.Cryptography;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using QPortico.Ssh.Client.Keys;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>Whole key files in forms that few programs write, all by <c>openssl</c>.</summary>
public sealed class RareFileTests : IDisposable
{
    /// <summary><c>openssl pkcs8 -topk8 -v1 PBE-SHA1-3DES -passout pass:</c></summary>
    private const string _emptyPassphrase = """
        -----BEGIN ENCRYPTED PRIVATE KEY-----
        MIGwMBsGCiqGSIb3DQEMAQMwDQQIW1/ZgeuZZ9gCAQMEgZDfBNHIXrN8P6qO9Mkq
        3vgPl8V1wrsF1ufH5KqCOD8vxDS3uiO/f68PkYk/I90IMctHrCbZ5PnygMYstP/V
        zs9pmdUQo9hqVR026KTRE/Uyl2I0WEH77vpR9AcGq/hCkU6JPEA2DdLc0iLISxSL
        sJnh+KTGSpc4InBnDxuonkWParKT6VQ9vaq3JYYaOXy//Zg=
        -----END ENCRYPTED PRIVATE KEY-----
        """;

    /// <summary>
    /// <c>openssl ec -param_enc explicit -conv_form compressed</c>: the base point and the public one have only x.
    /// </summary>
    private const string _compressed = """
        -----BEGIN EC PRIVATE KEY-----
        MIIBKAIBAQQgfeefmSvntCOp8TTTNA0ive2TwM4AtJNXTADVhXQtGL6ggdowgdcC
        AQEwLAYHKoZIzj0BAQIhAP////8AAAABAAAAAAAAAAAAAAAA////////////////
        MFsEIP////8AAAABAAAAAAAAAAAAAAAA///////////////8BCBaxjXYqjqT57Pr
        vVV2mIa8ZR0GsMxTsPY7zjw+J9JgSwMVAMSdNgiG5wSTamZ44ROdJreBn36QBCED
        axfR8uEsQkf4vOblY6RA8ncDfYEt6zOg9KE5RdiYwpYCIQD/////AAAAAP//////
        ////vOb6racXnoTzucrC/GMlUQIBAaEkAyIAAsIywYyam7XZ4ByqPrmjWYpylpcj
        4CT9aeACKBZEwQMB
        -----END EC PRIVATE KEY-----
        """;

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_PKCS12_file_with_an_empty_passphrase_is_read()
    {
        using var text = await KeyFiles.ReadTextAsync(_folder, _emptyPassphrase);

        using var key = KeyFiles.Read(text, "");

        Assert.True(KeyFiles.Signs(key));
        Assert.Throws<WrongPassphraseException>(() => KeyFiles.Read(text, "wrong"));
    }

    /// <summary>The same as for PBKDF2. OpenSSL writes 8 bytes.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(20, true)]
    [InlineData(64, true)]
    [InlineData(65, false)]
    [InlineData(4_000, false)]
    public async Task The_salt_of_an_older_way_has_limits(int size, bool isTaken)
    {
        foreach (
            var way in (DerObjectIdentifier[])
                [
                    PkcsObjectIdentifiers.PbeWithSha1AndDesCbc,
                    PkcsObjectIdentifiers.PbeWithShaAnd3KeyTripleDesCbc,
                ]
        )
        {
            var algorithm = new AlgorithmIdentifier(
                way,
                new DerSequence(new DerOctetString(new byte[size]), DerInteger.ValueOf(2))
            );
            using var text = await KeyFiles.ReadTextAsync(
                _folder,
                PemEncoding.WriteString(
                    "ENCRYPTED PRIVATE KEY",
                    new EncryptedPrivateKeyInfo(algorithm, new byte[48]).GetEncoded()
                )
            );

            var e = Record.Exception(() => KeyReader.Read(text));

            Assert.Equal(isTaken ? null : typeof(InvalidDataException), e?.GetType());
        }
    }

    [Fact]
    public async Task A_curve_with_a_compressed_base_point_is_read()
    {
        using var text = await KeyFiles.ReadTextAsync(_folder, _compressed);

        using var key = KeyFiles.Read(text, "");

        Assert.True(KeyFiles.Signs(key));
    }

    /// <summary>The other point with the same x, and another x.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    public async Task Another_compressed_base_point_is_another_curve(int place)
    {
        var data = Convert.FromBase64String(_compressed[PemEncoding.Find(_compressed).Base64Data]);
        var point = data.AsSpan().IndexOf((byte[])[4, 33, 3, 0x6B]) + 2;
        data[point + place] ^= 1;
        using var text = await KeyFiles.ReadTextAsync(
            _folder,
            PemEncoding.WriteString("EC PRIVATE KEY", data)
        );

        Assert.Throws<NotSupportedException>(() => KeyReader.Read(text));
    }

    /// <summary>Its last field, which SEC 1 makes optional.</summary>
    [Theory]
    [InlineData("nistP256")]
    [InlineData("nistP384")]
    [InlineData("nistP521")]
    public async Task A_curve_without_its_cofactor_is_read(string curve)
    {
        using var whole = await KeyFiles.ReadTextAsync(KeyFiles.Data("explicit", curve + ".sec1"));
        using var expected = KeyFiles.Read(whole, "");
        using var text = await KeyFiles.ReadTextAsync(
            _folder,
            PemEncoding.WriteString("EC PRIVATE KEY", WithoutCofactor(whole))
        );

        using var key = KeyFiles.Read(text, "");

        Assert.Equal(expected.PublicKey.Blob, key.PublicKey.Blob);
        Assert.True(KeyFiles.Signs(key));
    }

    /// <summary>A whole key of 2048 bits, with factors of 1032 and 1016 bits.</summary>
    [Fact]
    public async Task An_RSA_key_with_factors_of_two_lengths_says_why_it_is_refused()
    {
        using var text = await KeyFiles.ReadTextAsync(KeyFiles.Data("unequal-factors.pem"));

        var e = Assert.Throws<NotSupportedException>(() => KeyReader.Read(text));

        Assert.StartsWith("The two factors of its RSA key differ in length", e.Message);
    }

    /// <summary>One changed bit in a factor, and it is no key at all.</summary>
    [Fact]
    public async Task Factors_of_two_lengths_with_another_product_are_damage()
    {
        var whole = await File.ReadAllTextAsync(
            KeyFiles.Data("unequal-factors.pem"),
            CancellationToken.None
        );
        var data = Convert.FromBase64String(whole[PemEncoding.Find(whole).Base64Data]);
        // The longer factor has 129 bytes, and a zero in front.
        var factor = data.AsSpan().IndexOf((byte[])[2, 0x81, 0x82, 0]) + 4;
        Assert.True(factor > 3);
        data[factor + 100] ^= 1;
        using var text = await KeyFiles.ReadTextAsync(
            _folder,
            PemEncoding.WriteString(whole[PemEncoding.Find(whole).Label], data)
        );

        Assert.Throws<InvalidDataException>(() => KeyReader.Read(text));
    }

    private static byte[] WithoutCofactor(KeyText text)
    {
        using var data = text.Decode();
        var key = new AsnReader(data.Span.ToArray(), AsnEncodingRules.DER).ReadSequence();
        var parameters = new Asn1Tag(TagClass.ContextSpecific, 0);
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteEncodedValue(key.ReadEncodedValue().Span);
            writer.WriteEncodedValue(key.ReadEncodedValue().Span);
            using (writer.PushSequence(parameters))
            using (writer.PushSequence())
            {
                var curve = key.ReadSequence(parameters).ReadSequence();
                // The version, the field, the equation, the base point and the order.
                for (var i = 0; i < 5; i++)
                {
                    writer.WriteEncodedValue(curve.ReadEncodedValue().Span);
                }
            }
            writer.WriteEncodedValue(key.ReadEncodedValue().Span);
        }
        return writer.Encode();
    }
}
