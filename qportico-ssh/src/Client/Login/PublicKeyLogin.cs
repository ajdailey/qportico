using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Login;

/// <summary>What the logins with keys of one connection share.</summary>
/// <param name="SessionId">The identifier of the connection, which every signature covers.</param>
/// <param name="HostKey">The host's key or certificate, as the host sent it.</param>
/// <param name="AllowWeak">Whether SHA-1 counts for this host.</param>
internal sealed record KeyLogins(
    ReadOnlyMemory<byte> SessionId,
    ReadOnlyMemory<byte> HostKey,
    bool AllowWeak
)
{
    /// <summary>
    /// The keys the host has answered, in Base64: each is offered once, also when two credentials have it.
    /// </summary>
    internal HashSet<string> Answered { get; } = [];

    /// <summary>
    /// The signatures the host has refused: a key as in <see cref="Answered"/>, and an algorithm. A file that
    /// starts anew goes on with the next one.
    /// </summary>
    internal HashSet<(string Key, string Algorithm)> Refused { get; } = [];

    /// <summary>The weak algorithms the host has accepted.</summary>
    internal HashSet<string> Weak { get; } = [];

    /// <summary>What to tell the user when only SHA-1 would have done; null otherwise.</summary>
    internal SshMismatch? Mismatch { get; set; }
}

/// <summary>
/// A login with the keys of one credential (RFC 4252 Sec 7). The host is asked about each key first, and
/// only one it names is used to sign.
/// </summary>
/// <param name="source">Has the keys.</param>
/// <param name="dialog">Sends the requests.</param>
/// <param name="shared">What the other keys of this login have shown.</param>
internal sealed class PublicKeyLogin(IKeySource source, LoginDialog dialog, KeyLogins shared)
    : ILoginMethod
{
    /// <summary>
    /// The most bytes of the user's and the host's key together in one request. The rest is for the signature
    /// and the names. Only two certificates near their bound have more.
    /// </summary>
    internal const int MostKeyBytes = PacketSender.LongestPayload - WireLimits.Signature - 4_096;

    /// <summary>The algorithms left to try with <see cref="_key"/>.</summary>
    private readonly Queue<string> _algorithms = [];

    private OfferedKey? _key;

    public string Name => "publickey";

    public bool Spent { get; private set; }

    public async Task<bool> TryAsync()
    {
        if (_key is null && !await NextAsync().ConfigureAwait(false))
        {
            Spent = true;
            return false;
        }
        var key = _key!;
        var algorithm = _algorithms.Dequeue();
        var answer = await dialog
            .RequestAsync(
                Write(key, algorithm, signed: false),
                static (ref writer, request) => writer.Bytes(request.Span),
                continues: true
            )
            .ConfigureAwait(false);
        if (answer.Result == LoginResult.Continues)
        {
            var named = PublicKeyOk.Parse(answer.Payload.Span);
            if (
                named.Algorithm != key.NameFor(algorithm)
                || !named.Key.Span.SequenceEqual(key.Blob.Span)
            )
            {
                throw new ProtocolException("The host accepts another key than the one offered.");
            }
            if (await SignAsync(key, algorithm).ConfigureAwait(false) is not { } signed)
            {
                // Another credential can have the same key and be able to sign.
                Drop(refused: false);
                return false;
            }
            answer = signed;
        }
        switch (answer.Result)
        {
            case LoginResult.Refused:
                shared.Refused.Add((NameOf(key), algorithm));
                if (_algorithms.Count == 0)
                {
                    shared.Answered.Add(NameOf(key));
                    NoteMismatch(key.Type);
                    Drop(refused: true);
                }
                return false;
            default:
                shared.Answered.Add(NameOf(key));
                if (Offers.IsWeakLogin(algorithm))
                {
                    shared.Weak.Add(algorithm);
                }
                Drop(refused: false);
                return answer.Result == LoginResult.Accepted;
        }
    }

    /// <summary>
    /// Another method has its turn: no private key stays in memory meanwhile. When the host takes keys again,
    /// they are offered anew, except with the algorithms it has refused.
    /// </summary>
    internal void Rest()
    {
        if (source.Rest())
        {
            _algorithms.Clear();
            _key = null;
        }
    }

    /// <summary>Takes the next key the host could accept.</summary>
    private async Task<bool> NextAsync()
    {
        while (await source.OfferAsync().ConfigureAwait(false) is { } key)
        {
            var algorithms = Offers.ForLogin(
                key.Type,
                dialog.SignatureAlgorithms,
                shared.AllowWeak
            );
            var left = algorithms
                .Where(name => !shared.Refused.Contains((NameOf(key), name)))
                .ToList();
            if (algorithms.Count == 0)
            {
                NoteMismatch(key.Type);
            }
            else if (left.Count > 0 && !shared.Answered.Contains(NameOf(key)))
            {
                _key = key;
                left.ForEach(_algorithms.Enqueue);
                return true;
            }
            source.Release(refused: true);
        }
        return false;
    }

    private async Task<LoginAnswer?> SignAsync(OfferedKey key, string algorithm)
    {
        var request = Write(key, algorithm, signed: true);
        var data = new byte[sizeof(uint) + shared.SessionId.Length + request.Length];
        var writer = new WireWriter(data);
        writer.String(shared.SessionId.Span);
        writer.Bytes(request.Span);
        var signature = await source.SignAsync(algorithm, data).ConfigureAwait(false);
        if (signature is null)
        {
            return null;
        }
        return await dialog
            .RequestAsync((request, signature), static (ref writer, state) =>
            {
                writer.Bytes(state.request.Span);
                writer.String(state.signature);
            })
            .ConfigureAwait(false);
    }

    private ReadOnlyMemory<byte> Write(OfferedKey key, string algorithm, bool signed)
    {
        // Not a conditional expression: its null would become an empty key.
        ReadOnlyMemory<byte>? hostKey = null;
        if (BindsHost(key))
        {
            hostKey = shared.HostKey;
        }
        var buffer = new byte[WireLimits.Packet];
        var writer = new WireWriter(buffer);
        LoginRequests.WritePublicKey(
            ref writer,
            dialog.User,
            key.NameFor(algorithm),
            key.Blob.Span,
            hostKey,
            signed
        );
        return buffer.AsMemory(0, writer.Length);
    }

    /// <summary>
    /// Whether the request names the host's key, which an agent needs for a key limited to hosts. Without
    /// room for it the plain request goes out.
    /// </summary>
    private bool BindsHost(OfferedKey key) =>
        dialog.TakesHostBound && key.Blob.Length + shared.HostKey.Length <= MostKeyBytes;

    private void Drop(bool refused)
    {
        source.Release(refused);
        _algorithms.Clear();
        _key = null;
    }

    /// <summary>
    /// The host refused an RSA key in every form we have for it, or takes none of them. When it can know
    /// SHA-1 only, the user can allow that.
    /// </summary>
    private void NoteMismatch(string keyType)
    {
        if (!shared.AllowWeak && Offers.WeakLoginWouldHelp(keyType, dialog.SignatureAlgorithms))
        {
            shared.Mismatch ??= new SshMismatch(
                SshAlgorithmKind.LoginSignature,
                [.. (dialog.SignatureAlgorithms ?? []).Take(Transport.Negotiation.MostNames)],
                WeakWouldHelp: true
            );
        }
    }

    private static string NameOf(OfferedKey key) => Convert.ToBase64String(key.Blob.Span);
}
