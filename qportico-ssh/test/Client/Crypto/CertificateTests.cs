using System.Text;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Login;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>What counts as a certificate, whoever signed it.</summary>
public sealed class CertificateTests : IDisposable
{
    /// <summary>The example of draft-ietf-sshm-cert-03, whose type has no vendor in its name.</summary>
    private const string _example = """
        0000001865636473612d736861322d6e697374703235362d63657274000000207ee0cb878240788b
        087e0a23f505182898e1510fb3a2fcf6408630f625b1aa19000000086e6973747032353600000041
        04a57c7c0829b7ee3473138352b8afc1673c714529de5f0fa6994f086f588f96c9ad70d30b20a4e9
        3558ffd3f85dddfa313d294b2b9f2862dd2b58313688065c52ab54a98ceb1f0ad200000001000000
        136a6f7365662e6b406578616d706c652e6f72670000001e000000076a6f7365662e6b0000000f45
        58414d504c455c6a6f7365662e6b000000004d4a29720000000082e90790000000200000000d666f
        7263652d636f6d6d616e640000000b000000076578656375746500000082000000157065726d6974
        2d5831312d666f7277617264696e6700000000000000177065726d69742d6167656e742d666f7277
        617264696e6700000000000000167065726d69742d706f72742d666f7277617264696e6700000000
        0000000a7065726d69742d707479000000000000000e7065726d69742d757365722d726300000000
        00000000000000330000000b7373682d6564323535313900000020d5258df8cb1bda81d79a2f6b4d
        1304d4970add67eb04b9d5de47d9cc0cd5ff50000000530000000b7373682d656432353531390000
        0040586429cc18fd8b1d19f3210ec11e43a9bde190e605058733d333e806538181b4d8476efa3889
        670630ea8117f2e525c46e6e23785e271c2576533af5ca9f0b050a
        """;

    private readonly TestKey _key = TestKey.Ecdsa();
    private readonly TestKey _authority = TestKey.Ecdsa();

    private MockCertificate Mock => new(_key, _authority);

    public void Dispose()
    {
        _key.Dispose();
        _authority.Dispose();
    }

    [Fact]
    public void The_example_of_the_draft_is_read()
    {
        // The dump ends with a line feed, which is no part of the certificate.
        var example = Vectors.Bytes(_example)[..^1];
        const string name = "ecdsa-sha2-nistp256-cert";
        var rest = example.AsSpan(4 + name.Length);

        var certificate = Certificate.Parse([
            .. Wired.Strings(Encoding.ASCII.GetBytes(name + "-v01@openssh.com")),
            .. rest,
        ]);

        Assert.Equal("ecdsa-sha2-nistp256", certificate.KeyType);
        Assert.Equal(certificate.KeyBlob, certificate.Key!.Blob);
        Assert.Equal(12345678901234567890, certificate.Serial);
        Assert.Equal(CertificateRole.User, certificate.Role);
        Assert.Equal("josef.k@example.org", certificate.Identifier);
        Assert.Equal(
            ["josef.k", @"EXAMPLE\josef.k"],
            certificate.Principals.Select(each => Encoding.UTF8.GetString(each.Span))
        );
        Assert.True(certificate.IsValidAt(new(2011, 2, 3, 4, 5, 6, TimeSpan.Zero)));
        Assert.False(certificate.IsValidAt(new(2011, 2, 3, 4, 5, 5, TimeSpan.Zero)));
        Assert.Equal(new(2039, 8, 7, 6, 5, 4, TimeSpan.Zero), certificate.ValidUntil);
        Assert.Equal(["force-command"], certificate.CriticalOptions);
        Assert.Equal("ssh-ed25519", certificate.AuthorityType);

        // The signature is over the draft's own name.
        var signed = example.AsSpan(0, example.Length - certificate.Signature.Length - 4);
        Assert.True(certificate.Signed.Span.EndsWith(signed[(4 + name.Length)..]));
        Signatures.Verify(
            PublicKey.Parse(certificate.Authority.Span),
            "ssh-ed25519",
            signed,
            certificate.Signature.Span
        );
        // Without the vendor's part the name is another one, which we do not offer.
        Assert.Throws<UnknownKeyTypeException>(() => Certificate.Parse(example));
    }

    [Fact]
    public void A_certificate_is_read_whole()
    {
        var certificate = Mock.Parse();

        Assert.Equal(_key.Blob, certificate.KeyBlob.ToArray());
        Assert.Equal(_authority.Blob, certificate.Authority.ToArray());
        Assert.Equal((CertificateRole.Host, 7u), (certificate.Role, certificate.Serial));
        Assert.Null(certificate.ValidUntil);
        Assert.Empty(certificate.CriticalOptions);
        Assert.Equal("serial 7, valid until no end, name \"mock id\"", certificate.ToString());
    }

    public static TheoryData<string> Damages =>
        new(
            "short nonce",
            "authority is a certificate",
            "authority is a certificate without a vendor",
            "authority too long",
            "signature too long",
            "options unsorted",
            "option twice",
            "extensions unsorted",
            "extension twice",
            "257 names",
            "name too long",
            "65 options",
            "65 extensions",
            "too long",
            "trailing byte",
            "point off the curve",
            "plain key",
            "other type"
        );

    /// <summary>The authority signs each, so nothing but the form is wrong.</summary>
    [Theory]
    [MemberData(nameof(Damages))]
    public void What_breaks_the_form_is_refused(string what)
    {
        var mock = Mock;
        var blob = what switch
        {
            "short nonce" => (mock with { Nonce = new byte[15] }).Build(),
            "authority is a certificate" => (mock with { AuthorityKey = mock.Build() }).Build(),
            "authority is a certificate without a vendor" => (
                mock with
                {
                    AuthorityKey = Wired.Strings("ssh-ed25519-cert"u8.ToArray(), new byte[32]),
                }
            ).Build(),
            "authority too long" => (
                mock with
                {
                    AuthorityKey = [.. _authority.Blob, .. new byte[4_096]],
                }
            ).Build(),
            "signature too long" => (
                mock with
                {
                    ChangeSignature = signature => [.. signature, .. new byte[4_096]],
                }
            ).Build(),
            "options unsorted" => (mock with { Options = ["b", "", "a", ""] }).Build(),
            "option twice" => (mock with { Options = ["a", "", "a", ""] }).Build(),
            "extensions unsorted" => (mock with { Extensions = ["b", "", "a", ""] }).Build(),
            "extension twice" => (mock with { Extensions = ["a", "", "a", ""] }).Build(),
            "257 names" => (mock with { Principals = Names(257, 1) }).Build(),
            "name too long" => (mock with { Principals = Names(1, 1_025) }).Build(),
            "65 options" => (mock with { Options = Options(65) }).Build(),
            "65 extensions" => (mock with { Extensions = Options(65) }).Build(),
            "too long" => (mock with { Id = new byte[32_768] }).Build(),
            "trailing byte" => [.. mock.Build(), 0],
            "point off the curve" => (
                mock with
                {
                    // Always another byte: a fixed one is right for one key in 256.
                    Key = [.. _key.Blob[..^1], (byte)(_key.Blob[^1] ^ 1)],
                }
            ).Build(),
            "plain key" => _key.Blob,
            _ => (mock with { Type = "ssh-dss-cert-v01@openssh.com" }).Build(),
        };

        Assert.ThrowsAny<ProtocolException>(() => Certificate.Parse(blob));
    }

    [Fact]
    public void Each_bound_itself_is_allowed()
    {
        var certificate = (
            Mock with
            {
                Nonce = new byte[16],
                Principals = [.. Names(255, 1), .. Names(1, 1_024)],
                Options = Options(64),
                Extensions = Options(64),
                Id = [.. Enumerable.Repeat((byte)'x', 5_000)],
            }
        ).Parse();

        Assert.Equal(256, certificate.Principals.Count);
        Assert.Equal(64, certificate.CriticalOptions.Count);
        Assert.Equal(1_024, certificate.Identifier.Length);
        Assert.EndsWith(" and 251 more", certificate.ShownPrincipals, StringComparison.Ordinal);
        Assert.True(certificate.ToString().Length < 200);
        Assert.True(certificate.ShownPrincipals.Length < 600);
    }

    /// <summary>Whatever is cut off, no part of it counts.</summary>
    [Fact]
    public void Every_shorter_form_is_damaged()
    {
        var blob = (Mock with { Options = ["a", "1"], Extensions = ["b", ""] }).Build();

        for (var length = 0; length < blob.Length; length++)
        {
            Assert.ThrowsAny<ProtocolException>(() => Certificate.Parse(blob.AsSpan(0, length)));
        }
    }

    [Fact]
    public void Text_from_a_certificate_is_cleaned()
    {
        var certificate = (
            Mock with
            {
                Id = "a\nb\u001B[2J\u202Ec\td"u8.ToArray(),
                Principals = ["x\ny"u8.ToArray()],
                Options = ["o\np", ""],
            }
        ).Parse();

        string[] shown =
        [
            certificate.Identifier,
            certificate.ToString(),
            certificate.ShownPrincipals,
            certificate.ShownOptions,
        ];
        Assert.All(shown, text =>
            Assert.DoesNotContain(text, each => char.IsControl(each) || each == '\u202E')
        );
        Assert.Equal("a\uFFFDb\uFFFD[2J\uFFFDc\uFFFDd", certificate.Identifier);
    }

    [Theory]
    [InlineData(0, ulong.MaxValue, 0, true)]
    [InlineData(0, 0, 0, false)]
    [InlineData(1_000, 2_000, 999, false)]
    [InlineData(1_000, 2_000, 1_000, true)]
    [InlineData(1_000, 2_000, 1_999, true)]
    [InlineData(1_000, 2_000, 2_000, false)]
    [InlineData(2_000, 1_000, 1_500, false)]
    [InlineData(1_000, 1_000, 1_000, false)]
    [InlineData(ulong.MaxValue, ulong.MaxValue, 1_000, false)]
    [InlineData(0, ulong.MaxValue - 1, 1_000, true)]
    [InlineData(1UL << 63, ulong.MaxValue, 1_000, false)]
    [InlineData(0, 1UL << 63, 1_000, true)]
    [InlineData(0, 1_000, -5, true)]
    [InlineData(1, 1_000, -5, false)]
    public void Validity_includes_its_start_and_not_its_end(
        ulong after,
        ulong before,
        long now,
        bool expected
    )
    {
        var certificate = (Mock with { After = after, Before = before }).Parse();

        Assert.Equal(expected, certificate.IsValidAt(DateTimeOffset.FromUnixTimeSeconds(now)));
        Assert.Equal(before == ulong.MaxValue, certificate.ValidUntil is null);
    }

    [Theory]
    [InlineData("ssh-ed25519", "ssh-ed25519-cert-v01@openssh.com")]
    [InlineData("rsa-sha2-512", "rsa-sha2-512-cert-v01@openssh.com")]
    [InlineData("sk-ssh-ed25519@openssh.com", "sk-ssh-ed25519-cert-v01@openssh.com")]
    [InlineData(
        "sk-ecdsa-sha2-nistp256@openssh.com",
        "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com"
    )]
    public void A_name_has_one_form_with_a_certificate(string plain, string name)
    {
        Assert.Equal(name, Certificate.NameFor(plain));
        Assert.Equal(plain, Certificate.PlainName(name));
        Assert.Equal(plain, Certificate.PlainName(plain));
        Assert.True(Certificate.IsName(name));
        Assert.False(Certificate.IsName(plain));
    }

    /// <summary>A key on a token is passed on; we cannot verify with it.</summary>
    [Theory]
    [InlineData("sk-ssh-ed25519@openssh.com", 2)]
    [InlineData("sk-ecdsa-sha2-nistp256@openssh.com", 3)]
    public void A_key_on_a_token_can_be_certified(string type, int values)
    {
        var blob = Wired.Strings([
            Encoding.ASCII.GetBytes(type),
            .. Enumerable.Repeat("value"u8.ToArray(), values),
        ]);

        var certificate = (Mock with { Key = blob }).Parse();

        Assert.Null(certificate.Key);
        Assert.Equal(type, certificate.KeyType);
        Assert.Equal(blob, certificate.KeyBlob.ToArray());
    }

    [Theory]
    [InlineData(1_024, false)]
    [InlineData(2_048, true)]
    public void A_short_key_needs_the_setting(int bits, bool isLong)
    {
        var blob = (
            Mock with
            {
                Key = KeyBlobs.Rsa([1, 0, 1], PublicKeyTests.Modulus(bits)),
            }
        ).Build();

        if (!isLong)
        {
            Assert.Throws<ShortKeyException>(() => Certificate.Parse(blob));
        }
        Assert.Equal(bits, Certificate.Parse(blob, PublicKey.LeastWeakRsaBits).Key!.Bits);
    }

    private static byte[][] Names(int count, int length) =>
        [.. Enumerable.Repeat(Enumerable.Repeat((byte)'n', length).ToArray(), count)];

    private static string[] Options(int count) =>
        [.. Enumerable.Range(0, count).SelectMany(i => new[] { $"option{i:d3}", "1" })];
}
