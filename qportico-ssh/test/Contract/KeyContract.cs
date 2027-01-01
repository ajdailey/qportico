using System.Security.Cryptography;
using System.Text;
using Microsoft.DevTunnels.Ssh;
using Microsoft.DevTunnels.Ssh.Algorithms;
using Microsoft.DevTunnels.Ssh.Keys;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Client.Keys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Contract;

/// <summary>Logins with key files and signers.</summary>
public abstract class KeyContract(Subject subject) : SshContract(subject)
{
    /// <summary>A key made for the tests; <c>mock-passphrase</c> unlocks it.</summary>
    private static readonly string _encrypted = Path.Combine(
        AppContext.BaseDirectory,
        "data",
        "encrypted.key"
    );

    [Theory]
    [InlineData("ecdsa-sha2-nistp256")]
    [InlineData("rsa-sha2-512")]
    public async Task A_plain_key_file_logs_in_without_a_question(string algorithm)
    {
        using var key = Generate(algorithm);
        var path = Folder.File("key");
        KeyPair.ExportPrivateKeyFile(key, path, keyFormat: KeyFormat.OpenSsh);
        await using var host = CreateHost(Accepting(key.GetPublicKeyBytes().ToArray()));
        var questions = new Questions();

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshKeyFileCredential(path)),
            questions,
            CancellationToken.None
        );

        Assert.Empty(questions.Asked);
    }

    [Fact]
    public async Task A_wrong_passphrase_is_asked_again()
    {
        await using var host = CreateHost(Accepting(EncryptedPublicKey()));
        var questions = new Questions { Passphrases = ["wrong", "mock-passphrase"] };

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshKeyFileCredential(_encrypted)),
            questions,
            CancellationToken.None
        );

        Assert.Equal(["passphrase 1 encrypted.key", "passphrase 2 encrypted.key"], questions.Asked);
        CheckCleared(questions, 2);
    }

    [Fact]
    public async Task A_passphrase_is_asked_three_times_at_most()
    {
        await using var host = CreateHost(Accepting(EncryptedPublicKey()));
        var questions = new Questions { Passphrases = ["a", "", "c", "mock-passphrase"] };

        await FailAsync(
            Target(host, new SshKeyFileCredential(_encrypted)),
            questions,
            SshFailure.LoginRefused
        );

        Assert.Equal(3, questions.Asked.Count);
    }

    [Fact]
    public async Task No_passphrase_is_asked_for_a_key_the_host_does_not_accept()
    {
        await using var host = CreateHost();
        var questions = new Questions { Passwords = ["right"] };

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshKeyFileCredential(_encrypted), new SshPasswordCredential()),
            questions,
            CancellationToken.None
        );

        Assert.Equal(["password 1"], questions.Asked);
    }

    [Theory]
    [InlineData("rsa", "legacy")]
    [InlineData("rsa", "pkcs8")]
    [InlineData("nistP256", "legacy")]
    [InlineData("nistP384", "pkcs8")]
    public async Task An_older_plain_key_file_logs_in(string type, string format)
    {
        var (text, publicKey) = PemFiles.Create(type, format);
        File.WriteAllText(Folder.File("key"), text);
        await using var host = CreateHost(Accepting(publicKey));
        var questions = new Questions();

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshKeyFileCredential(Folder.File("key"))),
            questions,
            CancellationToken.None
        );

        Assert.Empty(questions.Asked);
    }

    /// <summary>The first file is this account's own, so the warning is about the second one only.</summary>
    [Fact]
    public async Task A_key_file_others_can_read_logs_in_with_a_warning()
    {
        var (own, shared) = (Folder.File("own"), Folder.File("shared"));
        KeyFiles.Write(own, PemFiles.Create("nistP384", "pkcs8").Text);
        var (text, publicKey) = PemFiles.Create("nistP256", "pkcs8");
        KeyFiles.Write(shared, text);
        SharedFiles.LetOthersRead(shared);
        await using var host = CreateHost(Accepting(publicKey));
        var questions = new Questions();

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshKeyFileCredential(own), new SshKeyFileCredential(shared)),
            questions,
            CancellationToken.None
        );

        Assert.Equal([shared], questions.Readable);
    }

    [Theory]
    [InlineData("rsa", "legacy AES-128-CBC")]
    [InlineData("nistP256", "legacy AES-256-CBC")]
    [InlineData("rsa", "pkcs8 aes")]
    [InlineData("nistP384", "pkcs8 pkcs12")]
    public async Task An_older_encrypted_key_file_logs_in(string type, string format)
    {
        var (text, publicKey) = PemFiles.Create(type, format);
        File.WriteAllText(Folder.File("key"), text);
        await using var host = CreateHost(Accepting(publicKey));
        var questions = new Questions { Passphrases = ["wrong", PemFiles.Passphrase] };

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshKeyFileCredential(Folder.File("key"))),
            questions,
            CancellationToken.None
        );

        Assert.Equal(["passphrase 1 key", "passphrase 2 key"], questions.Asked);
        CheckCleared(questions, 2);
    }

    /// <summary>The file does not show its public key, so the host cannot be asked first.</summary>
    [Fact]
    public async Task An_older_encrypted_key_is_unlocked_before_the_host_is_asked()
    {
        File.WriteAllText(Folder.File("key"), PemFiles.Create("nistP256", "pkcs8 aes").Text);
        await using var host = CreateHost();
        var questions = new Questions
        {
            Passphrases = [PemFiles.Passphrase],
            Passwords = ["right"],
        };

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshKeyFileCredential(Folder.File("key")), new SshPasswordCredential()),
            questions,
            CancellationToken.None
        );

        Assert.Equal(["passphrase 1 key", "password 1"], questions.Asked);
    }

    [Fact]
    public async Task A_missing_or_damaged_key_file_moves_on()
    {
        await using var host = CreateHost();
        var damaged = Folder.File("damaged");
        File.WriteAllText(damaged, "not a key");
        using var held = new FileStream(
            Folder.File("held"),
            FileMode.Create,
            FileAccess.ReadWrite,
            FileShare.None
        );

        await using var connection = await Connector.ConnectAsync(
            Target(
                host,
                new SshKeyFileCredential(Folder.File("missing")),
                new SshKeyFileCredential(Folder.File("missing", "folder")),
                new SshKeyFileCredential(damaged),
                new SshKeyFileCredential(held.Name),
                new SshPasswordCredential()
            ),
            new Questions { Passwords = ["right"] },
            CancellationToken.None
        );

        Assert.Equal(["right"], host.Passwords);
    }

    [Theory]
    [InlineData("rsa-sha2-512")]
    [InlineData("ecdsa-sha2-nistp256")]
    [InlineData("ecdsa-sha2-nistp384")]
    public async Task A_signer_logs_in(string algorithm)
    {
        using var signer = new TestSigner(algorithm);
        await using var host = CreateHost(Accepting(signer.PublicKey.ToArray()));

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshSignerCredential(signer)),
            new Questions(),
            CancellationToken.None
        );

        Assert.Equal([algorithm], signer.Requests);
    }

    [Fact]
    public async Task A_signer_whose_key_the_host_does_not_accept_is_not_used()
    {
        using var signer = new TestSigner("ecdsa-sha2-nistp256");
        await using var host = CreateHost();

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshSignerCredential(signer), new SshPasswordCredential()),
            new Questions { Passwords = ["right"] },
            CancellationToken.None
        );

        Assert.Empty(signer.Requests);
    }

    [Fact]
    public async Task A_signer_that_refuses_or_fails_moves_on()
    {
        using var refuses = new TestSigner("ecdsa-sha2-nistp256") { Result = () => null };
        using var fails = new TestSigner("ecdsa-sha2-nistp256")
        {
            Result = () => throw new IOException("unplugged"),
        };
        using var signs = new TestSigner("ecdsa-sha2-nistp256");
        await using var host = CreateHost(
            Accepting(
                refuses.PublicKey.ToArray(),
                fails.PublicKey.ToArray(),
                signs.PublicKey.ToArray()
            )
        );

        await using var connection = await Connector.ConnectAsync(
            Target(
                host,
                new SshSignerCredential(refuses),
                new SshSignerCredential(fails),
                new SshSignerCredential(signs)
            ),
            new Questions(),
            CancellationToken.None
        );

        Assert.Equal(
            (1, 1, 1),
            (refuses.Requests.Count, fails.Requests.Count, signs.Requests.Count)
        );
    }

    /// <summary>A key that cannot sign, and data that is no key.</summary>
    [Fact]
    public async Task A_signer_with_an_unusable_key_moves_on()
    {
        await using var host = CreateHost();
        var ed25519 = new UnusableSigner(SshBlob.Join("ssh-ed25519"u8.ToArray(), new byte[32]));
        var damaged = new UnusableSigner([0, 0, 1]);

        await using var connection = await Connector.ConnectAsync(
            Target(
                host,
                new SshSignerCredential(ed25519),
                new SshSignerCredential(damaged),
                new SshPasswordCredential()
            ),
            new Questions { Passwords = ["right"] },
            CancellationToken.None
        );

        Assert.Equal(["right"], host.Passwords);
    }

    private static HostBehavior Accepting(params byte[][] keys)
    {
        var behavior = new HostBehavior();
        behavior.Keys.AddRange(keys);
        return behavior;
    }

    private static IKeyPair Generate(string algorithm) =>
        algorithm.StartsWith("rsa", StringComparison.Ordinal)
            ? SshAlgorithms.PublicKey.RsaWithSha512.GenerateKeyPair()
            : SshAlgorithms.PublicKey.ECDsaSha2Nistp256.GenerateKeyPair();

    /// <summary>The key file holds its public key in the clear, after four strings and a count.</summary>
    private static byte[] EncryptedPublicKey()
    {
        var text = File.ReadAllText(_encrypted);
        ReadOnlySpan<byte> data = Convert.FromBase64String(text[PemEncoding.Find(text).Base64Data]);
        data = data["openssh-key-v1\0".Length..];
        for (var i = 0; i < 3; i++)
        {
            SshBlob.Take(ref data);
        }
        data = data[sizeof(uint)..];
        return SshBlob.Take(ref data);
    }

    private sealed class UnusableSigner(byte[] publicKey) : ISshSigner
    {
        public ReadOnlyMemory<byte> PublicKey => publicKey;

        public ValueTask<byte[]?> SignAsync(
            string algorithm,
            ReadOnlyMemory<byte> data,
            CancellationToken cancel
        ) => throw new InvalidOperationException("It cannot sign.");
    }

    /// <summary>Signs in this process, as a hardware key would outside it.</summary>
    private sealed class TestSigner : ISshSigner, IDisposable
    {
        private readonly RSA? _rsa;
        private readonly System.Security.Cryptography.ECDsa? _ecdsa;

        internal TestSigner(string algorithm)
        {
            if (algorithm.StartsWith("rsa", StringComparison.Ordinal))
            {
                _rsa = RSA.Create(2048);
                var key = _rsa.ExportParameters(false);
                PublicKey = SshBlob.Join(
                    "ssh-rsa"u8.ToArray(),
                    key.Exponent!,
                    [0, .. key.Modulus!]
                );
            }
            else
            {
                var curve = algorithm[^8..];
                _ecdsa = System.Security.Cryptography.ECDsa.Create(
                    ECCurve.CreateFromFriendlyName(curve)
                );
                var point = _ecdsa.ExportParameters(false).Q;
                PublicKey = SshBlob.Join(
                    Encoding.ASCII.GetBytes(algorithm),
                    Encoding.ASCII.GetBytes(curve),
                    [4, .. point.X!, .. point.Y!]
                );
            }
        }

        public ReadOnlyMemory<byte> PublicKey { get; }

        internal List<string> Requests { get; } = [];

        internal Func<byte[]?>? Result { get; init; }

        public async ValueTask<byte[]?> SignAsync(
            string algorithm,
            ReadOnlyMemory<byte> data,
            CancellationToken cancel
        )
        {
            Requests.Add(algorithm);
            await Task.Yield();
            return Result is null
                ? SshBlob.Join(Encoding.ASCII.GetBytes(algorithm), Sign(data.Span))
                : Result();
        }

        public void Dispose()
        {
            _rsa?.Dispose();
            _ecdsa?.Dispose();
        }

        private byte[] Sign(ReadOnlySpan<byte> data)
        {
            if (_rsa is not null)
            {
                return _rsa.SignData(data, HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1);
            }
            var hash = _ecdsa!.KeySize == 256 ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA384;
            var both = _ecdsa.SignData(data, hash);
            var half = both.Length / 2;
            // A leading zero keeps the numbers positive.
            return SshBlob.Join([0, .. both[..half]], [0, .. both[half..]]);
        }
    }
}
