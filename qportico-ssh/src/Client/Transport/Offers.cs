using System.Globalization;
using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Transport;

/// <summary>
/// The algorithms we offer, in our order: the first one the host has too is used.
/// <c>Client.Crypto</c> has every one of them.
/// </summary>
internal sealed record Offers
{
    /// <summary>
    /// What our first <c>KEXINIT</c> says beside the key exchanges: we read <c>EXT_INFO</c>, and know
    /// the strict key exchange by both of its names.
    /// </summary>
    internal static readonly string[] Markers =
    [
        "ext-info-c",
        "kex-strict-c",
        "kex-strict-c-v00@openssh.com",
    ];

    /// <summary>The host's names of this kind.</summary>
    internal static readonly string[] HostMarkers =
    [
        "ext-info-s",
        "kex-strict-s",
        "kex-strict-s-v00@openssh.com",
    ];

    /// <summary>The only compression offered.</summary>
    internal static readonly string[] Compression = ["none"];

    private static readonly string[] _weakKeyExchanges =
    [
        "diffie-hellman-group14-sha1",
        "diffie-hellman-group1-sha1",
    ];

    /// <summary>The certificate form of each is weak too.</summary>
    private static readonly string[] _weakHostKeys = ["ssh-rsa"];

    private static readonly string[] _rsaSignatures = ["rsa-sha2-512", "rsa-sha2-256"];

    private static readonly string[] _weakCiphers = ["aes256-cbc", "aes128-cbc", "3des-cbc"];

    private static readonly string[] _weakMacs = ["hmac-sha1"];

    /// <summary>
    /// Whether the user allows SHA-1, CBC and short RSA keys for this host. Set only by
    /// <see cref="AddWeak"/>.
    /// </summary>
    internal bool AllowWeak { get; private init; }

    /// <summary>The least bits of the host's RSA key.</summary>
    internal int LeastRsaBits => AllowWeak ? PublicKey.LeastWeakRsaBits : PublicKey.LeastRsaBits;

    /// <summary>The least protection the user accepts.</summary>
    internal KeyExchangeProtection Required { get; private init; }

    /// <summary>
    /// Whether the connection is strict; null before the first exchange, which alone decides it.
    /// </summary>
    internal bool? Strict { get; private init; }

    internal IReadOnlyList<string> KeyExchanges { get; init; } =
    [
        "mlkem768x25519-sha256",
        "sntrup761x25519-sha512",
        "sntrup761x25519-sha512@openssh.com",
        "curve25519-sha256",
        "curve25519-sha256@libssh.org",
        "ecdh-sha2-nistp256",
        "ecdh-sha2-nistp384",
        "ecdh-sha2-nistp521",
        "diffie-hellman-group16-sha512",
        "diffie-hellman-group14-sha256",
    ];

    internal IReadOnlyList<string> HostKeys { get; init; } =
    [
        "ssh-ed25519",
        "ecdsa-sha2-nistp256",
        "ecdsa-sha2-nistp384",
        "ecdsa-sha2-nistp521",
        "rsa-sha2-512",
        "rsa-sha2-256",
    ];

    /// <summary>
    /// ChaCha20-Poly1305 is last: it needs a strict key exchange, and the cipher is chosen before we
    /// know whether the host has one. For both directions, unless
    /// <see cref="CiphersToClient"/> is set.
    /// </summary>
    internal IReadOnlyList<string> Ciphers { get; init; } =
    [
        "aes256-gcm@openssh.com",
        "aes128-gcm@openssh.com",
        "aes256-ctr",
        "aes128-ctr",
        "chacha20-poly1305@openssh.com",
    ];

    internal IReadOnlyList<string> CiphersToClient
    {
        get => field ?? Ciphers;
        init;
    }

    internal IReadOnlyList<string> Macs { get; init; } =
    [
        "hmac-sha2-256-etm@openssh.com",
        "hmac-sha2-512-etm@openssh.com",
        "hmac-sha2-256",
        "hmac-sha2-512",
    ];

    internal IReadOnlyList<string> MacsToClient
    {
        get => field ?? Macs;
        init;
    }

    /// <summary>Makes the lists for one host.</summary>
    /// <param name="required">The least protection; no key exchange below it is offered.</param>
    /// <param name="knownTypes">
    /// The types of the keys known for this host. They move to the front, so that it shows a known
    /// key when it still has one.
    /// </param>
    /// <param name="allowWeak">Whether to add the weak names; see <see cref="AddWeak"/>.</param>
    /// <exception cref="ArgumentException">
    /// Weak algorithms are allowed and a hybrid key exchange is required.
    /// </exception>
    internal static Offers Create(
        KeyExchangeProtection required = KeyExchangeProtection.Classical,
        bool allowWeak = false,
        params string[] knownTypes
    )
    {
        if (allowWeak && required > KeyExchangeProtection.Classical)
        {
            throw new ArgumentException(
                "Weak algorithms contradict a required hybrid key exchange.",
                nameof(allowWeak)
            );
        }
        var all = new Offers();
        var offers = all with
        {
            Required = required,
            KeyExchanges =
            [
                .. all.KeyExchanges.Where(name => KeyExchangeAlgorithms.Classify(name) >= required),
            ],
            HostKeys =
            [
                .. all.HostKeys.OrderByDescending(name => knownTypes.Contains(KeyType(name))),
            ],
        };
        return allowWeak ? offers.AddWeak() : offers;
    }

    /// <summary>
    /// Adds the weak names behind all others, also behind those of a known key's type: one is used only
    /// when the host shares nothing better.
    /// </summary>
    internal Offers AddWeak() =>
        this with
        {
            AllowWeak = true,
            KeyExchanges = [.. KeyExchanges, .. _weakKeyExchanges],
            HostKeys = [.. HostKeys, .. _weakHostKeys],
            Ciphers = [.. Ciphers, .. _weakCiphers],
            Macs = [.. Macs, .. _weakMacs],
        };

    /// <summary>
    /// Adds the certificate form of each host key in front of the plain ones, the weak ones apart. Only for a
    /// host with a known authority: without one no certificate can arrive.
    /// </summary>
    /// <param name="plainFirst">The key types whose plain form stays in front, the weak ones excepted.</param>
    internal Offers WithCertificates(params string[] plainFirst)
    {
        var first = HostKeys
            .Where(name => plainFirst.Contains(KeyType(name)) && !_weakHostKeys.Contains(name))
            .ToList();
        var groups = HostKeys.GroupBy(_weakHostKeys.Contains).OrderBy(group => group.Key);
        return this with
        {
            HostKeys =
            [
                .. first,
                .. groups.SelectMany(names =>
                    names.Select(Certificate.NameFor).Concat(names.Except(first))
                ),
            ],
        };
    }

    /// <summary>Finds what is weak in a connection, in either direction and each once.</summary>
    internal static IReadOnlyList<SshWeakness> FindWeak(Algorithms used, PublicKey hostKey)
    {
        (SshAlgorithmKind Kind, string[] Weak, string? Used)[] all =
        [
            (SshAlgorithmKind.KeyExchange, _weakKeyExchanges, used.KeyExchange),
            (SshAlgorithmKind.HostKey, _weakHostKeys, Certificate.PlainName(used.HostKey)),
            (SshAlgorithmKind.Cipher, _weakCiphers, used.CipherToHost),
            (SshAlgorithmKind.Cipher, _weakCiphers, used.CipherToClient),
            (SshAlgorithmKind.Mac, _weakMacs, used.MacToHost),
            (SshAlgorithmKind.Mac, _weakMacs, used.MacToClient),
        ];
        var found = all.Where(each => each.Weak.Contains(each.Used))
            .Select(each => new SshWeakness(each.Kind, each.Used!))
            .Distinct()
            .ToList();
        if (hostKey.IsShort)
        {
            var bits = hostKey.Bits.ToString(CultureInfo.InvariantCulture);
            found.Add(new SshWeakness(SshAlgorithmKind.HostKeySize, bits));
        }
        return found;
    }

    /// <summary>
    /// The signature algorithms to try for a login with a key, in our order. The weak one comes last,
    /// and only for a host that names no better one.
    /// </summary>
    /// <param name="keyType">The type of the key.</param>
    /// <param name="hostTakes">What the host takes; null when it does not say.</param>
    /// <param name="allowWeak">Whether the user allows SHA-1 for this host.</param>
    internal static IReadOnlyList<string> ForLogin(
        string keyType,
        IReadOnlyList<string>? hostTakes,
        bool allowWeak
    )
    {
        if (keyType != PublicKey.RsaType)
        {
            return hostTakes is null || hostTakes.Contains(keyType) || NamesOnlyRsa(hostTakes)
                ? [keyType]
                : [];
        }
        var strong = _rsaSignatures.Where(name => hostTakes?.Contains(name) != false);
        if (hostTakes is not null)
        {
            strong = strong.Take(1);
        }
        return
        [
            .. strong,
            .. allowWeak && WeakLoginWouldHelp(keyType, hostTakes) ? _weakHostKeys : [],
        ];
    }

    /// <summary>Whether SHA-1 can be all a host takes for a login with a key: it names no better one.</summary>
    internal static bool WeakLoginWouldHelp(string keyType, IReadOnlyList<string>? hostTakes) =>
        keyType == PublicKey.RsaType
        && (
            hostTakes is null
            || (_weakHostKeys.Any(hostTakes.Contains) && !_rsaSignatures.Any(hostTakes.Contains))
        );

    /// <summary>
    /// OpenSSH 7.4, the server of RHEL 7, names its RSA signatures only and takes the other key types too.
    /// </summary>
    private static bool NamesOnlyRsa(IReadOnlyList<string> hostTakes) =>
        hostTakes.Count > 0
        && hostTakes.All(name => _rsaSignatures.Contains(name) || _weakHostKeys.Contains(name));

    /// <summary>Whether a login signature by an algorithm is weak.</summary>
    internal static bool IsWeakLogin(string algorithm) => _weakHostKeys.Contains(algorithm);

    /// <summary>
    /// Makes the offer for every later exchange: only what the first one chose, so the protection the
    /// user saw stays. A cipher with its own tag uses no MAC, and those lists stay as they are.
    /// </summary>
    internal Offers Keep(Algorithms chosen) =>
        this with
        {
            Strict = chosen.Strict,
            KeyExchanges = [chosen.KeyExchange],
            HostKeys = [chosen.HostKey],
            Ciphers = [chosen.CipherToHost],
            CiphersToClient = [chosen.CipherToClient],
            Macs = chosen.MacToHost is { } toHost ? [toHost] : Macs,
            MacsToClient = chosen.MacToClient is { } toClient ? [toClient] : MacsToClient,
        };

    /// <summary>Makes a <c>KEXINIT</c>. The markers count only in the first one.</summary>
    internal KeyExchangeInit ToInit(ReadOnlyMemory<byte> cookie) =>
        new()
        {
            Cookie = cookie,
            KeyExchanges = Strict is null ? [.. KeyExchanges, .. Markers] : KeyExchanges,
            HostKeys = HostKeys,
            CiphersToHost = Ciphers,
            CiphersToClient = CiphersToClient,
            MacsToHost = Macs,
            MacsToClient = MacsToClient,
            CompressionToHost = Compression,
            CompressionToClient = Compression,
        };

    /// <summary>The type of the key that signs with an algorithm; RSA has several algorithms.</summary>
    private static string KeyType(string algorithm) =>
        algorithm.StartsWith("rsa-", StringComparison.Ordinal) ? "ssh-rsa" : algorithm;
}
