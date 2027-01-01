using System.Security.Cryptography;
using System.Text.Json;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Nist;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>Files by <c>openssl</c>, and the bounds of the work an encrypted PEM file asks for.</summary>
public sealed class OpensslFileTests : IDisposable
{
    private static readonly IReadOnlyList<JsonElement> _files = Vectors.Load("pem_files");

    private readonly TemporaryFolder _folder = new();

    public static TheoryData<int> Files => new(Enumerable.Range(0, _files.Count));

    public void Dispose() => _folder.Dispose();

    [Theory]
    [MemberData(nameof(Files))]
    public async Task Each_encryption_is_read(int index)
    {
        var file = _files[index];
        using var text = await KeyFiles.ReadTextAsync(_folder, file.Text("file"));
        var locked = KeyReader.Read(text).Locked!;
        Assert.Null(locked.PublicKey);

        using (var key = KeyFiles.Unlock(locked, file.Text("passphrase")))
        {
            Assert.Equal(file.Hex("point"), key.PublicKey.Blob[^65..]);
            Assert.True(KeyFiles.Signs(key));
        }

        using var watch = new SecretWatch();
        Assert.Throws<WrongPassphraseException>(() => KeyFiles.Unlock(locked, "wrong"));
        Assert.False(watch.HoldsAnything);
    }

    /// <summary>Where a system does not take the size, the user reads which sizes work everywhere.</summary>
    [Theory]
    [InlineData(1_032)]
    [InlineData(2_040)]
    [InlineData(2_047)]
    [InlineData(2_050)]
    [InlineData(3_000)]
    public async Task An_RSA_key_of_an_unusual_size_signs_or_says_why_not(int bits)
    {
        var file = Vectors
            .Load("rsa_keys")
            .Single(each => each.GetProperty("bits").GetInt32() == bits);
        using var text = await KeyFiles.ReadTextAsync(_folder, file.Text("file"));

        PrivateKey? key = null;
        var e = Record.Exception(() => key = KeyReader.Read(text).Open);
        using var _ = key;

        if (bits < 2_048)
        {
            Assert.IsType<NotSupportedException>(e);
            Assert.Equal("Its RSA key is too short; the least is 2048 bits.", e.Message);
        }
        else if (e is not null && OperatingSystem.IsWindows())
        {
            Assert.IsType<NotSupportedException>(e);
            Assert.StartsWith("This system does not take an RSA key of this size.", e.Message);
        }
        else
        {
            Assert.Null(e);
            Assert.Equal(bits, key!.PublicKey.Bits);
            Assert.True(KeyFiles.Signs(key));
        }
    }

    [Theory]
    [InlineData("5000000", 5_000_000, null)]
    [InlineData("5000001", 5_000_000, typeof(TooMuchWorkException))]
    [InlineData("1000000", 1_000_000, null)]
    [InlineData("1000001", 1_000_000, typeof(TooMuchWorkException))]
    [InlineData("99999999999999999999999999", 5_000_000, typeof(TooMuchWorkException))]
    [InlineData("99999999999999999999999999", 1_000_000, typeof(TooMuchWorkException))]
    [InlineData("0", 5_000_000, typeof(InvalidDataException))]
    [InlineData("0", 1_000_000, typeof(InvalidDataException))]
    [InlineData("-1", 5_000_000, typeof(InvalidDataException))]
    [InlineData("-1", 1_000_000, typeof(InvalidDataException))]
    public async Task Iterations_out_of_range_end_before_the_question(
        string count,
        int limit,
        Type? failure
    )
    {
        var number = new DerInteger(new Org.BouncyCastle.Math.BigInteger(count));
        AlgorithmIdentifier[] algorithms =
            limit == DerivationLimits.Iterations
                ? [Modern(iterations: number)]
                :
                [
                    Older(PkcsObjectIdentifiers.PbeWithShaAnd3KeyTripleDesCbc, number),
                    Older(PkcsObjectIdentifiers.PbeWithSha1AndDesCbc, number),
                ];

        foreach (var algorithm in algorithms)
        {
            var e = await TryAsync(algorithm);
            Assert.IsType(failure ?? typeof(object), e ?? new object());
            if (e is TooMuchWorkException && count.Length < 10)
            {
                Assert.Equal(
                    $"It asks for {count} iterations, and the limit is {limit}.",
                    e.Message
                );
            }
        }
    }

    /// <summary>A file cut in the middle. After the question it would look like a wrong passphrase.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(47, false)]
    [InlineData(40, true)]
    [InlineData(48, true)]
    public async Task Data_without_whole_blocks_ends_before_the_question(int length, bool isOlder)
    {
        var two = DerInteger.ValueOf(2);
        var older = Older(PkcsObjectIdentifiers.PbeWithShaAnd3KeyTripleDesCbc, two);
        var des = Older(PkcsObjectIdentifiers.PbeWithSha1AndDesCbc, two);

        Assert.Equal(isOlder, await TryAsync(older, length) is null);
        Assert.Equal(isOlder, await TryAsync(des, length) is null);
        Assert.Equal(length == 48, await TryAsync(Modern(), length) is null);
        if (length != 48)
        {
            Assert.IsType<InvalidDataException>(await TryAsync(Modern(), length));
        }
    }

    /// <summary>What only shows after the question would look like a wrong passphrase.</summary>
    [Fact]
    public async Task Damaged_or_unknown_encryption_ends_before_the_question()
    {
        Assert.Null(await TryAsync(Modern()));
        Assert.Null(await TryAsync(Modern(keySize: 32)));
        foreach (
            var damaged in new[]
            {
                Modern(salt: 7),
                Modern(salt: 65),
                Modern(keySize: 16),
                Modern(keySize: int.MaxValue),
                Modern(vector: 15),
            }
        )
        {
            Assert.IsType<InvalidDataException>(await TryAsync(damaged));
        }
        foreach (
            var unknown in new[]
            {
                Modern(derivation: MiscScrypt),
                Modern(function: PkcsObjectIdentifiers.MD5),
                Modern(cipher: NistObjectIdentifiers.IdAes256Gcm),
                new AlgorithmIdentifier(PkcsObjectIdentifiers.RsaEncryption),
            }
        )
        {
            Assert.IsType<NotSupportedException>(await TryAsync(unknown));
        }
    }

    [Theory]
    [InlineData("RC2-CBC,0011223344556677", typeof(NotSupportedException))]
    [InlineData("AES-128-CBC", typeof(NotSupportedException))]
    [InlineData("AES-128-CBC,0011", typeof(InvalidDataException))]
    [InlineData("AES-128-CBC,zz112233445566778899AABBCCDDEEFF", typeof(InvalidDataException))]
    public async Task A_damaged_or_unknown_DEK_Info_line_ends_before_the_question(
        string line,
        Type failure
    )
    {
        using var text = await KeyFiles.ReadTextAsync(
            _folder,
            $"""
            -----BEGIN RSA PRIVATE KEY-----
            Proc-Type: 4,ENCRYPTED
            DEK-Info: {line}

            AAAAAAAAAAAAAAAAAAAAAA==
            -----END RSA PRIVATE KEY-----
            """
        );

        Assert.IsType(failure, Record.Exception(() => KeyReader.Read(text)));
    }

    /// <summary>A parser that calls itself for each level would end the process here.</summary>
    [Theory]
    [InlineData("ENCRYPTED PRIVATE KEY")]
    [InlineData("PRIVATE KEY")]
    [InlineData("EC PRIVATE KEY")]
    public async Task Data_nested_90_000_levels_deep_is_damage(string label)
    {
        // A sequence without a length, in a sequence without a length, and so on.
        var data = Enumerable.Repeat((byte[])[0x30, 0x80], 90_000).SelectMany(each => each);
        using var text = await KeyFiles.ReadTextAsync(
            _folder,
            PemEncoding.WriteString(label, data.ToArray())
        );

        Assert.Throws<InvalidDataException>(() => KeyReader.Read(text));
    }

    /// <summary>
    /// The cancel ends the derivation. Only the iterations look at the token, so without them the end would be
    /// a wrong passphrase.
    /// </summary>
    [Fact]
    public async Task A_cancel_reaches_the_derivation()
    {
        var most = DerInteger.ValueOf(DerivationLimits.OlderIterations);
        foreach (
            var algorithm in new[]
            {
                Modern(iterations: DerInteger.ValueOf(DerivationLimits.Iterations)),
                Older(PkcsObjectIdentifiers.PbeWithShaAnd3KeyTripleDesCbc, most),
                Older(PkcsObjectIdentifiers.PbeWithSha1AndDesCbc, most),
            }
        )
        {
            using var text = await WriteAsync(algorithm, 48);
            var locked = KeyReader.Read(text).Locked!;
            using var watch = new SecretWatch();
            using var passphrase = new Secret([1]);

            Assert.ThrowsAny<OperationCanceledException>(() =>
                locked.Unlock(passphrase, null, new CancellationToken(canceled: true))
            );

            passphrase.Dispose();
            Assert.False(watch.HoldsAnything);
        }
    }

    private static DerObjectIdentifier MiscScrypt { get; } = new("1.3.6.1.4.1.11591.4.11");

    private static AlgorithmIdentifier Modern(
        DerInteger? iterations = null,
        int salt = 8,
        int? keySize = null,
        int vector = 16,
        DerObjectIdentifier? derivation = null,
        DerObjectIdentifier? function = null,
        DerObjectIdentifier? cipher = null
    )
    {
        var values = new Asn1EncodableVector(
            new DerOctetString(new byte[salt]),
            iterations ?? DerInteger.ValueOf(2)
        );
        if (keySize is { } size)
        {
            values.Add(DerInteger.ValueOf(size));
        }
        values.Add(
            new AlgorithmIdentifier(
                function ?? PkcsObjectIdentifiers.IdHmacWithSha256,
                DerNull.Instance
            )
        );
        return new AlgorithmIdentifier(
            PkcsObjectIdentifiers.IdPbeS2,
            new DerSequence(
                new DerSequence(
                    derivation ?? PkcsObjectIdentifiers.IdPbkdf2,
                    new DerSequence(values)
                ),
                new DerSequence(
                    cipher ?? NistObjectIdentifiers.IdAes256Cbc,
                    new DerOctetString(new byte[vector])
                )
            )
        );
    }

    private static AlgorithmIdentifier Older(DerObjectIdentifier type, DerInteger iterations) =>
        new(type, new DerSequence(new DerOctetString(new byte[8]), iterations));

    private Task<KeyText> WriteAsync(AlgorithmIdentifier algorithm, int length) =>
        KeyFiles.ReadTextAsync(
            _folder,
            PemEncoding.WriteString(
                "ENCRYPTED PRIVATE KEY",
                new EncryptedPrivateKeyInfo(algorithm, new byte[length]).GetEncoded()
            )
        );

    private async Task<Exception?> TryAsync(AlgorithmIdentifier algorithm, int length = 48)
    {
        using var text = await WriteAsync(algorithm, length);
        return Record.Exception(() => KeyReader.Read(text));
    }
}
