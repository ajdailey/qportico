using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Parameters;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>A key file, and what must not be left of it.</summary>
/// <param name="Format">One of <see cref="KeyMemoryFiles.Formats"/>.</param>
/// <param name="Text">The file.</param>
/// <param name="Numbers">The private numbers.</param>
/// <param name="CipherKey">What the passphrase gives for the cipher; empty for a plain file.</param>
/// <param name="MacKey">The same for the MAC, in PuTTY's format.</param>
/// <param name="Document">An RSA key as the system gets it.</param>
/// <param name="PrivatePart">An RSA key as a file of PuTTY has it, before the encryption.</param>
/// <param name="FirstHash">The first hash of Argon2, which opens an encrypted file of PuTTY without the passphrase.</param>
internal sealed record KeyMemoryFile(
    string Format,
    string Text,
    (string Name, byte[] Number)[] Numbers,
    byte[] CipherKey,
    byte[] MacKey,
    byte[]? Document = null,
    byte[]? PrivatePart = null,
    byte[]? FirstHash = null
)
{
    private const int _bytesOfLine = 48;

    /// <summary>
    /// The line of the text with the middle of the first private number. In an encrypted file, which shows none, a line
    /// of its data.
    /// </summary>
    internal string SecretLine
    {
        get
        {
            var start = Text.IndexOf("Private-Lines:", StringComparison.Ordinal);
            string[] lines =
            [
                .. Text[Math.Max(start, 0)..]
                    .Split(
                        '\n',
                        StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries
                    )
                    .Where(line =>
                        !line.StartsWith('-') && !line.Contains(':', StringComparison.Ordinal)
                    ),
            ];
            var number = Numbers[0].Number.AsSpan().TrimStart((byte)0);
            var at = Convert.FromBase64String(string.Concat(lines)).AsSpan().IndexOf(number);
            Assert.True(at >= 0 || PemFiles.IsEncrypted(Format));
            return at < 0 ? lines[0] : lines[(at + (number.Length / 2)) / _bytesOfLine];
        }
    }
}

/// <summary>New keys in every format, with the numbers of their private half.</summary>
internal static class KeyMemoryFiles
{
    /// <summary>Long enough for a collection in the middle of the derivation.</summary>
    private const int _iterations = 400_000;

    /// <summary>Where nothing collects.</summary>
    private const int _fewIterations = 100;

    /// <summary>The same for bcrypt-pbkdf, in rounds.</summary>
    private const int _rounds = 8;

    /// <summary>The same for Argon2.</summary>
    internal const int ArgonPasses = 400;

    /// <summary>The formats for <c>rsa</c>, <c>ecdsa</c> or <c>ed25519</c>.</summary>
    /// <param name="type">The type.</param>
    /// <param name="isPem">Whether to return the PEM formats, or those of OpenSSH and PuTTY.</param>
    internal static string[] Formats(string type, bool isPem) =>
        !isPem ? ["openssh", "openssh aes", "openssh chacha", "ppk", "ppk aes"]
        // BouncyCastle writes no Ed25519 key in the others.
        : type == "ed25519" ? ["pkcs8", "pkcs8 pkcs12"]
        :
        [
            "pkcs8",
            "pkcs8 pkcs12",
            "pkcs8 aes",
            "legacy",
            "legacy AES-256-CBC",
            "legacy DES-EDE3-CBC",
            "legacy DES-CBC",
        ];

    /// <summary>Makes a key and its file.</summary>
    /// <param name="type">The type.</param>
    /// <param name="format">One of <see cref="Formats"/>.</param>
    /// <param name="passphrase">For a format that encrypts.</param>
    /// <param name="isLong">Whether the derivation is long enough to collect in the middle of it.</param>
    internal static KeyMemoryFile Create(
        string type,
        string format,
        string passphrase,
        bool isLong = true
    )
    {
        var iterations = isLong ? _iterations : _fewIterations;
        switch (type)
        {
            case "rsa":
                using (var rsa = MakeRsa())
                {
                    var numbers = rsa.ExportParameters(includePrivateParameters: true);
                    var blob = KeyBlobs.Rsa(numbers.Exponent!, numbers.Modulus!);
                    var part = PrivatePart(numbers);
                    if (format == "ppk aes")
                    {
                        // The padding of a real file.
                        part =
                        [
                            .. part,
                            .. RandomNumberGenerator.GetBytes((16 - (part.Length % 16)) % 16),
                        ];
                    }
                    return Make(
                        format,
                        IsPem(format)
                            ? Pem(
                                PemFiles.Write(
                                    rsa,
                                    rsa.ExportRSAPrivateKeyPem(),
                                    format,
                                    passphrase,
                                    iterations
                                ),
                                format,
                                passphrase
                            )
                            : Write(
                                format,
                                passphrase,
                                "ssh-rsa",
                                blob,
                                OpenSshFields(numbers),
                                part,
                                isLong
                            ),
                        [
                            ("d", numbers.D!),
                            ("p", numbers.P!),
                            ("q", numbers.Q!),
                            ("dp", numbers.DP!),
                            ("dq", numbers.DQ!),
                            ("inverse of q", numbers.InverseQ!),
                        ],
                        rsa.ExportPkcs8PrivateKey(),
                        format.StartsWith("ppk", StringComparison.Ordinal) ? part : null
                    );
                }
            case "ecdsa":
                using (var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256))
                {
                    var numbers = ec.ExportParameters(includePrivateParameters: true);
                    var point = NistCurve.Encode(numbers.Q);
                    return Make(
                        format,
                        IsPem(format)
                            ? Pem(
                                PemFiles.Write(
                                    ec,
                                    ec.ExportECPrivateKeyPem(),
                                    format,
                                    passphrase,
                                    iterations
                                ),
                                format,
                                passphrase
                            )
                            : Write(
                                format,
                                passphrase,
                                "ecdsa-sha2-nistp256",
                                KeyBlobs.Ecdsa("nistp256", point),
                                [
                                    .. Wired.Strings("nistp256"u8.ToArray(), point),
                                    .. Wired.Number(numbers.D),
                                ],
                                Wired.Number(numbers.D),
                                isLong
                            ),
                        [("number", numbers.D!)]
                    );
                }
            default:
                var seed = RandomNumberGenerator.GetBytes(32);
                var key = new Ed25519PrivateKeyParameters(seed);
                var shown = key.GeneratePublicKey().GetEncoded();
                return Make(
                    format,
                    IsPem(format)
                        ? Pem(
                            PemFiles.WriteEd25519(key, format, passphrase, iterations),
                            format,
                            passphrase
                        )
                        : Write(
                            format,
                            passphrase,
                            "ssh-ed25519",
                            KeyBlobs.Ed25519(shown),
                            Wired.Strings(shown, [.. seed, .. shown]),
                            Wired.Strings(seed),
                            isLong
                        ),
                    [("seed", seed)]
                );
        }
    }

    /// <summary>An RSA key whose copies the search can tell from its other forms by their place.</summary>
    private static RSA MakeRsa()
    {
        while (true)
        {
            var rsa = RSA.Create(2_048);
            var numbers = rsa.ExportParameters(includePrivateParameters: true);
            if (MemorySearch.IsTold(rsa.ExportPkcs8PrivateKey(), OtherForms(numbers)))
            {
                return rsa;
            }
            rsa.Dispose();
        }
    }

    /// <summary>
    /// What a block with private numbers can hold but the key in PKCS #8: each number as .NET has it, with zeros up to
    /// its full length, and the private parts of a file of PuTTY and of OpenSSH.
    /// </summary>
    internal static byte[][] OtherForms(RSAParameters numbers) =>
        [
            numbers.D!,
            numbers.P!,
            numbers.Q!,
            numbers.DP!,
            numbers.DQ!,
            numbers.InverseQ!,
            PrivatePart(numbers),
            // The check numbers are in front.
            [.. new byte[8], .. Wired.Strings("ssh-rsa"u8.ToArray()), .. OpenSshFields(numbers)],
        ];

    /// <summary>The numbers in the order of OpenSSH's format.</summary>
    private static byte[] OpenSshFields(RSAParameters numbers) =>
        [
            .. Wired.Number(numbers.Modulus),
            .. Wired.Number(numbers.Exponent),
            .. Wired.Number(numbers.D),
            .. Wired.Number(numbers.InverseQ),
            .. Wired.Number(numbers.P),
            .. Wired.Number(numbers.Q),
        ];

    /// <summary>The numbers in the order of PuTTY's format.</summary>
    private static byte[] PrivatePart(RSAParameters numbers) =>
        [
            .. Wired.Number(numbers.D),
            .. Wired.Number(numbers.P),
            .. Wired.Number(numbers.Q),
            .. Wired.Number(numbers.InverseQ),
        ];

    private static KeyMemoryFile Make(
        string format,
        (string Text, byte[] CipherKey, byte[] MacKey, byte[]? FirstHash) file,
        (string Name, byte[] Number)[] numbers,
        byte[]? document = null,
        byte[]? privatePart = null
    ) =>
        new(
            format,
            file.Text,
            numbers,
            file.CipherKey,
            file.MacKey,
            document,
            privatePart,
            file.FirstHash
        );

    private static (string Text, byte[] CipherKey, byte[] MacKey, byte[]? FirstHash) Pem(
        string text,
        string format,
        string passphrase
    ) => (text, PemFiles.IsEncrypted(format) ? DerivedKeys.Of(text, passphrase) : [], [], null);

    private static bool IsPem(string format) =>
        format[0] != 'o' && !format.StartsWith("ppk", StringComparison.Ordinal);

    private static (string Text, byte[] CipherKey, byte[] MacKey, byte[]? FirstHash) Write(
        string format,
        string passphrase,
        string type,
        byte[] publicKey,
        byte[] openSsh,
        byte[] ppk,
        bool isLong
    )
    {
        var isEncrypted = PemFiles.IsEncrypted(format);
        if (!format.StartsWith("ppk", StringComparison.Ordinal))
        {
            var cipher =
                !isEncrypted ? null
                : format.EndsWith("aes", StringComparison.Ordinal) ? "aes256-ctr"
                : "chacha20-poly1305@openssh.com";
            return WriteOpenSsh(type, publicKey, openSsh, cipher, passphrase);
        }
        var file = new PpkFile
        {
            Type = type,
            Public = publicKey,
            Private = ppk,
            Passphrase = isEncrypted ? passphrase : null,
            Memory = CollectionInside.ArgonKilobytes,
            Passes = isLong ? ArgonPasses : 2,
        };
        if (!isEncrypted)
        {
            return (file.Write(), [], [], null);
        }
        var (key, macKey) = file.Keys;
        return (file.Write(), key, macKey, file.FirstHash);
    }

    /// <summary>The format of <c>ssh-keygen</c>.</summary>
    private static (string Text, byte[] CipherKey, byte[] MacKey, byte[]? FirstHash) WriteOpenSsh(
        string type,
        byte[] shown,
        byte[] fields,
        string? cipher,
        string passphrase
    )
    {
        byte[] data =
        [
            .. new byte[8],
            .. Wired.Strings(Encoding.ASCII.GetBytes(type)),
            .. fields,
            .. Wired.Strings("mock comment"u8.ToArray()),
        ];
        var block = cipher == "aes256-ctr" ? 16 : 8;
        data =
        [
            .. data,
            .. Enumerable
                .Range(1, (block - (data.Length % block)) % block)
                .Select(each => (byte)each),
        ];
        var salt = new byte[16];
        byte[] key = [];
        byte[] tag = [];
        if (cipher is not null)
        {
            using var material = BcryptPbkdf.Derive(
                Encoding.UTF8.GetBytes(passphrase),
                salt,
                _rounds,
                cipher == "aes256-ctr" ? 48 : 64,
                CancellationToken.None
            );
            key = material.Span[..32].ToArray();
            if (cipher == "aes256-ctr")
            {
                // Counter mode is its own inverse.
                KeyFileCipher.Find(cipher).Decrypt(material.Span, data, default);
            }
            else
            {
                tag = Seal(key, data);
            }
        }
        byte[] one = [0, 0, 0, 1];
        var text = PemEncoding.WriteString(
            OpenSshKey.Label,
            [
                .. "openssh-key-v1\0"u8,
                .. cipher is null
                    ? Wired.Strings("none"u8.ToArray(), "none"u8.ToArray(), [])
                    : Wired.Strings(
                        Encoding.ASCII.GetBytes(cipher),
                        "bcrypt"u8.ToArray(),
                        [.. Wired.Strings(salt), 0, 0, 0, _rounds]
                    ),
                .. one,
                .. Wired.Strings(shown, data),
                .. tag,
            ]
        );
        return (text, key, [], null);
    }

    /// <summary>Encrypts in place with ChaCha20, number 0, and returns the tag.</summary>
    private static byte[] Seal(byte[] key, byte[] data)
    {
        var stream = new ChaChaEngine(20);
        stream.Init(true, new ParametersWithIV(new KeyParameter(key), new byte[8]));
        var block = new byte[64];
        stream.ProcessBytes(block, block);
        stream.ProcessBytes(data, data);
        var mac = new Poly1305();
        mac.Init(new KeyParameter(block[..32]));
        mac.BlockUpdate(data, 0, data.Length);
        var tag = new byte[16];
        mac.DoFinal(tag, 0);
        return tag;
    }
}
