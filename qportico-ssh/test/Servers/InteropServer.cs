using System.Globalization;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Servers;

/// <summary>
/// A server that <c>scripts/ssh-interop.sh</c> starts, and what our client must agree on with it. Whoever changes a line
/// changes the table in the module's <c>TESTING.md</c>.
/// </summary>
/// <param name="Name">Its name in the script.</param>
/// <param name="KeyExchange">The key exchange.</param>
/// <param name="HostKey">The type of its key.</param>
/// <param name="Cipher">The cipher.</param>
internal sealed record InteropServer(string Name, string KeyExchange, string HostKey, string Cipher)
{
    internal const string User = "tester";

    internal const string Password = "mock-password";

    private const string _gcm = "aes256-gcm@openssh.com";

    private const string _hybrid = "mlkem768x25519-sha256";

    private static readonly Dictionary<string, int> _ports = Started();

    internal static readonly InteropServer[] All =
    [
        new("openssh-current", _hybrid, "ssh-ed25519", _gcm),
        new("openssh-7.4", "curve25519-sha256", "ssh-ed25519", _gcm),
        new("openssh-6.6", "curve25519-sha256@libssh.org", "ssh-ed25519", _gcm)
        {
            HasRsaWithSha2 = false,
            AsksForNewKeys = false,
        },
        new("openssh-6.6-rsa", "curve25519-sha256@libssh.org", "ssh-rsa", _gcm)
        {
            HasRsaWithSha2 = false,
            AsksForNewKeys = false,
            Weak = [new(SshAlgorithmKind.HostKey, "ssh-rsa")],
        },
        new("dropbear-current", _hybrid, "ssh-ed25519", "aes256-ctr") { HasQuestions = false },
        new("dropbear-2019", "curve25519-sha256", "ssh-rsa", "aes256-ctr")
        {
            HasQuestions = false,
            HasEd25519Login = false,
            HasRsaWithSha2 = false,
            Weak = [new(SshAlgorithmKind.HostKey, "ssh-rsa")],
        },
        new("device", "diffie-hellman-group14-sha256", "ssh-rsa", "aes128-ctr")
        {
            HasQuestions = false,
            HasShortReplyQueue = true,
            HasOneChannel = true,
        },
        new("device-weak", "diffie-hellman-group1-sha1", "ssh-rsa", "3des-cbc")
        {
            HasQuestions = false,
            HasEd25519Login = false,
            HasRsaWithSha2 = false,
            HasOneChannel = true,
            Weak =
            [
                new(SshAlgorithmKind.KeyExchange, "diffie-hellman-group1-sha1"),
                new(SshAlgorithmKind.HostKey, "ssh-rsa"),
                new(SshAlgorithmKind.Cipher, "3des-cbc"),
                new(SshAlgorithmKind.Mac, "hmac-sha1"),
                new(SshAlgorithmKind.HostKeySize, "1024"),
            ],
        },
        new("mina", _hybrid, "ecdsa-sha2-nistp256", _gcm)
        {
            HasTerminal = false,
            HasHalfClose = false,
        },
    ];

    /// <summary>What is in use although weak. The login needs <see cref="SshTarget.AllowWeak"/> when there is any.</summary>
    internal SshWeakness[] Weak { get; init; } = [];

    /// <summary>Whether it has the keyboard-interactive login.</summary>
    internal bool HasQuestions { get; init; } = true;

    internal bool HasEd25519Login { get; init; } = true;

    /// <summary>Whether it takes a login with an RSA key that signs over SHA-2.</summary>
    internal bool HasRsaWithSha2 { get; init; } = true;

    /// <summary>Whether a shell gets a terminal with a size.</summary>
    internal bool HasTerminal { get; init; } = true;

    /// <summary>Whether it asks for new keys. OpenSSH 6.6 does not, whatever its <c>RekeyLimit</c>.</summary>
    internal bool AsksForNewKeys { get; init; } = true;

    /// <summary>
    /// Whether a connection of a remote tunnel still brings data after the program at the host has ended its side.
    /// </summary>
    internal bool HasHalfClose { get; init; } = true;

    /// <summary>
    /// Whether it can end the connection when it has much to send during new keys. It then logs "Full reply queue",
    /// also with <c>ssh</c>.
    /// </summary>
    internal bool HasShortReplyQueue { get; init; }

    /// <summary>Whether a connection carries one program or tunneled connection at a time.</summary>
    internal bool HasOneChannel { get; init; }

    internal bool IsWeak => Weak.Length > 0;

    private int Port => _ports[Name];

    /// <summary>Finds a server. The test skips without the script.</summary>
    internal static InteropServer Get(string name)
    {
        Assert.SkipWhen(_ports.Count == 0, "Only scripts/ssh-interop.sh has the servers.");
        return All.Single(each => each.Name == name);
    }

    internal static SshKeyFileCredential Key(string type) => new($"/keys/{type}");

    /// <summary>A user who gives the password, also as an answer.</summary>
    internal static Questions Asked() =>
        new()
        {
            Passwords = [Password],
            Answer = request =>
                [.. request.Questions.Select(question => question.Secret ? Password : "")],
        };

    /// <summary>A login on it, with <see cref="SshTarget.AllowWeak"/> where it needs that.</summary>
    internal SshTarget Target(string knownHosts, params SshCredential[] credentials) =>
        new("127.0.0.1", User, Port)
        {
            Credentials = credentials,
            KnownHosts = [knownHosts],
            Timeout = TestSettings.Bound,
            AllowWeak = IsWeak,
        };

    private static Dictionary<string, int> Started() =>
        (Environment.GetEnvironmentVariable("QPORTICO_INTEROP") ?? "")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(each => each.Split('='))
            .ToDictionary(
                pair => pair[0],
                pair => int.Parse(pair[1], CultureInfo.InvariantCulture)
            );
}
