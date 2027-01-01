using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math.EC.Rfc8032;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>
/// Our code leaves no more arrays with a secret than the libraries do alone. <see cref="KeyMemoryTests"/> looks at a
/// process after its last collections, which free most arrays that were let go of, and cannot tell ours from those of
/// BouncyCastle. Runs alone, because it holds the garbage collector back.
/// </summary>
[CollectionDefinition(nameof(LibraryCopyTests), DisableParallelization = true)]
[Collection(nameof(LibraryCopyTests))]
public sealed class LibraryCopyTests : IDisposable
{
    private const string _onlyLinux = "Only Linux shows a program its memory.";

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_packet_leaves_what_the_MAC_of_the_library_leaves()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), _onlyLinux);
        using var key = new Secret(64);
        RandomNumberGenerator.Fill(key.Span);
        using var macKey = new Secret(32);
        var stream = new ChaChaStream();
        using (var half = new Secret(key.Span[..32]))
        {
            stream.Start(half, 1);
            stream.ProcessBytes(macKey.Span, macKey.Span);
            stream.ClearAll();
        }
        using var sender = new ChaChaCipher(key.Span);
        using var receiver = new ChaChaCipher(key.Span);
        var buffer = new byte[PacketCipher.BufferSize];
        using var copies = new ManagedCopies(
            macKey.Array,
            key.Span[..32].ToArray(),
            key.Span[32..].ToArray()
        );

        new Poly1305().Init(new KeyParameter(macKey.Span));
        var library = copies.CountNew();
        var length = sender.Seal(1, buffer, 4);
        var sealing = copies.CountNew();
        receiver.Receive(1, buffer.AsSpan(0, length), out _);
        var opening = copies.CountNew();

        Assert.Equal([1, 0, 0], library);
        Assert.Equal([1, 0, 0], sealing);
        Assert.Equal([1, 0, 0], opening);
    }

    public static TheoryData<string, string> Cases()
    {
        var cases = new TheoryData<string, string>();
        foreach (var type in (string[])["rsa", "ecdsa", "ed25519"])
        {
            foreach (var isPem in (bool[])[false, true])
            {
                foreach (var format in KeyMemoryFiles.Formats(type, isPem))
                {
                    cases.Add(type, format);
                }
            }
        }
        return cases;
    }

    /// <summary>From the text of the file to a signature, in every format, encrypted and plain.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_key_leaves_what_the_libraries_leave(string type, string format)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), _onlyLinux);
        var word = "mock-" + RandomNumberGenerator.GetHexString(20);
        var file = KeyMemoryFiles.Create(type, format, word, isLong: false);
        var path = _folder.File("key");
        KeyFiles.Write(path, file.Text);
        using var passphrase = new Secret(Encoding.UTF8.GetBytes(word));
        var secrets = Secrets(file, word);
        using var copies = new ManagedCopies([.. secrets.Select(each => each.Bytes)]);

        using (var text = await KeyFiles.ReadTextAsync(path))
        {
            var (open, locked) = KeyReader.Read(text);
            using var key = open ?? locked!.Unlock(passphrase, null, CancellationToken.None);
            KeyFiles.Signs(key);
        }
        var ours = copies.CountNew();
        UseLibraries(format, file);
        var library = copies.CountNew();

        // The search finds what is there: BouncyCastle's DES copies the key twice.
        var known = format == "legacy DES-CBC" ? "cipher key: 2" : "";
        Assert.Equal(known, Show(secrets, library));
        Assert.Equal(known, Show(secrets, ours));
    }

    /// <summary>Does what our code has the libraries do, from buffers that are pinned and cleared.</summary>
    private static void UseLibraries(string format, KeyMemoryFile file)
    {
        if (format == "legacy DES-CBC")
        {
            using var cipherKey = new Secret(file.CipherKey);
            new CbcBlockCipher(new DesEngine()).Init(
                false,
                new ParametersWithIV(new KeyParameter(cipherKey.Array), new byte[8])
            );
        }
        var data = "mock data"u8.ToArray();
        using var number = new Secret(file.Document ?? file.Numbers[0].Number);
        if (file.Document is not null)
        {
            using var rsa = RSA.Create();
            rsa.ImportPkcs8PrivateKey(number.Span, out _);
            rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        else if (file.Numbers[0].Name == "seed")
        {
            var signature = new byte[Ed25519.SignatureSize];
            Ed25519.Sign(number.Array, 0, data, 0, data.Length, signature, 0);
        }
        else
        {
            using var ec = ECDsa.Create(
                new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = number.Array }
            );
            ec.SignData(data, HashAlgorithmName.SHA256);
        }
    }

    private static string Show(List<(string Name, byte[] Bytes)> secrets, int[] counts) =>
        string.Join(
            ", ",
            secrets
                .Zip(counts, (secret, count) => (secret.Name, Count: count))
                .Where(each => each.Count > 0)
                .Select(each => $"{each.Name}: {each.Count}")
        );

    private static List<(string Name, byte[] Bytes)> Secrets(KeyMemoryFile file, string word)
    {
        var secrets = new List<(string, byte[])>
        {
            ("passphrase", Encoding.UTF8.GetBytes(word)),
            ("passphrase in UTF-16", Encoding.Unicode.GetBytes(word)),
            // As PKCS #12 takes it.
            ("passphrase, high byte first", Encoding.BigEndianUnicode.GetBytes(word)),
        };
        foreach (var (name, number) in file.Numbers)
        {
            // A copy can lack the zeros in front.
            var significant = number.AsSpan().TrimStart((byte)0).ToArray();
            secrets.Add((name, significant));
            secrets.Add(($"{name}, low byte first", [.. significant.Reverse()]));
            secrets.Add(
                ($"{name}, in words", [.. number.Chunk(4).SelectMany(each => each.Reverse())])
            );
            if (name == "seed")
            {
                // RFC 8032 Sec 5.1.5: it signs as the seed does. Its first and last byte are changed.
                var hash = SHA512.HashData(number);
                secrets.Add(("exponent", hash[1..31]));
                secrets.Add(("second half of the hash", hash[32..]));
            }
        }
        if (file.CipherKey.Length > 0)
        {
            secrets.Add(("cipher key", file.CipherKey));
        }
        else
        {
            var line = file.SecretLine;
            secrets.Add(("text", Encoding.ASCII.GetBytes(line)));
            secrets.Add(("text in UTF-16", Encoding.Unicode.GetBytes(line)));
        }
        if (file.MacKey.Length > 0)
        {
            secrets.Add(("MAC key", file.MacKey));
        }
        if (file.FirstHash is not null)
        {
            secrets.Add(("first hash", file.FirstHash));
        }
        return secrets;
    }
}
