using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Proxy;

/// <summary>What a proxy wants for a login with HTTP Digest (RFC 7616 Sec 3.3), one character for each byte.</summary>
internal sealed record DigestChallenge
{
    /// <summary>The name of the login.</summary>
    internal const string Scheme = "Digest";

    private const string _session = "-sess";

    private DigestChallenge() { }

    internal required DigestHash Hash { get; init; }

    /// <summary>The name of the algorithm as the proxy wrote it; null when it wrote none, which means MD5.</summary>
    internal required string? Algorithm { get; init; }

    /// <summary>Whether the nonces go into the hash of the password as well.</summary>
    internal required bool IsSession { get; init; }

    internal required string Realm { get; init; }

    internal required string Nonce { get; init; }

    /// <summary>A text that goes back as it came.</summary>
    internal required string? Opaque { get; init; }

    /// <summary>Whether the user name goes out as a hash.</summary>
    internal required bool HashesUser { get; init; }

    /// <summary>Whether the proxy says that only the nonce of the last request was too old.</summary>
    internal required bool IsStale { get; init; }

    /// <summary>Returns the best login with Digest among those offered; null when none can be used.</summary>
    /// <param name="offered">What the proxy offers.</param>
    /// <param name="has">Whether this computer has a hash. Only a test gives another answer.</param>
    internal static DigestChallenge? BestOf(
        IEnumerable<HttpChallenge> offered,
        Func<DigestHash, bool>? has = null
    ) =>
        offered
            .Select(Of)
            .OfType<DigestChallenge>()
            .OrderBy(each => each.Hash)
            .FirstOrDefault(each => (has ?? HttpDigest.Has)(each.Hash));

    /// <summary>Whether this only replaces the nonce of a request with <paramref name="used"/>.</summary>
    internal bool Renews(DigestChallenge used) =>
        IsStale && Hash == used.Hash && Realm == used.Realm;

    /// <summary>
    /// Reads one. Without <c>qop</c> the answer would have no random number of ours, and a false proxy could look
    /// it up in a table made before.
    /// </summary>
    private static DigestChallenge? Of(HttpChallenge offered)
    {
        if (
            offered is not { Parameters: { } values }
            || !offered.Name.Equals(Scheme, StringComparison.OrdinalIgnoreCase)
            || !values.TryGetValue("realm", out var realm)
            || values.GetValueOrDefault("nonce") is not { Length: > 0 } nonce
            || !HasAuth(values.GetValueOrDefault("qop", ""))
        )
        {
            return null;
        }
        var algorithm = values.GetValueOrDefault("algorithm");
        var name = (algorithm ?? "MD5").ToUpperInvariant();
        var isSession = name.EndsWith(_session, StringComparison.OrdinalIgnoreCase);
        DigestHash? hash = (isSession ? name[..^_session.Length] : name) switch
        {
            "SHA-256" => DigestHash.Sha256,
            "SHA-512-256" => DigestHash.Sha512Of256,
            "MD5" => DigestHash.Md5,
            _ => null,
        };
        return hash is not { } known
            ? null
            : new()
            {
                Hash = known,
                Algorithm = algorithm,
                IsSession = isSession,
                Realm = realm,
                Nonce = nonce,
                Opaque = values.GetValueOrDefault("opaque"),
                HashesUser = IsTrue(values, "userhash"),
                IsStale = IsTrue(values, "stale"),
            };
    }

    private static bool HasAuth(string list) =>
        list.Split(',')
            .Any(each => each.Trim(' ', '\t').Equals("auth", StringComparison.OrdinalIgnoreCase));

    private static bool IsTrue(IReadOnlyDictionary<string, string> values, string name) =>
        values.GetValueOrDefault(name, "").Equals("true", StringComparison.OrdinalIgnoreCase);
}
