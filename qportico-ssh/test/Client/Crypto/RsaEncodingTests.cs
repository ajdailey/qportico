using System.Security.Cryptography;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Math;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>The PKCS #8 form of an RSA key against that of .NET.</summary>
public sealed class RsaEncodingTests
{
    /// <summary>The high bit of a number, and the zeros it starts with, differ from key to key.</summary>
    [Fact]
    public void A_new_key_is_written_as_the_system_writes_it()
    {
        for (var i = 0; i < 20; i++)
        {
            using var rsa = RSA.Create(1_024);
            Check(
                rsa.ExportParameters(includePrivateParameters: true),
                rsa.ExportPkcs8PrivateKey()
            );
        }
    }

    /// <summary>No real key: every form of a length, a zero, and zeros in front.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(60)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(2_048)]
    public void Each_length_is_written_as_the_library_writes_it(int length)
    {
        foreach (var first in (byte[])[0, 1, 0x7F, 0x80, 0xFF])
        {
            var number = new byte[length];
            number.AsSpan().Fill(first);
            number[0] = length % 2 == 0 ? (byte)0 : first;
            var value = new BigInteger(1, number);
            var expected = new PrivateKeyInfo(
                new AlgorithmIdentifier(PkcsObjectIdentifiers.RsaEncryption, DerNull.Instance),
                new DerSequence(
                    (Asn1Encodable[])
                        [DerInteger.ValueOf(0), .. Enumerable.Repeat(new DerInteger(value), 8)]
                )
            ).GetDerEncoded();
            Check(
                new RSAParameters
                {
                    Modulus = number,
                    Exponent = number,
                    D = number,
                    P = number,
                    Q = number,
                    DP = number,
                    DQ = number,
                    InverseQ = number,
                },
                expected
            );
        }
    }

    private static void Check(RSAParameters numbers, byte[] expected)
    {
        using var d = new Secret(numbers.D);
        using var p = new Secret(numbers.P);
        using var q = new Secret(numbers.Q);
        using var dp = new Secret(numbers.DP);
        using var dq = new Secret(numbers.DQ);
        using var inverse = new Secret(numbers.InverseQ);

        using var written = RsaEncoding.Write(
            numbers.Modulus,
            numbers.Exponent,
            d,
            [p, q, dp, dq, inverse],
            out var start
        );

        Assert.Equal(expected, written.Span[start..]);
    }
}
