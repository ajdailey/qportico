using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Transport;

/// <summary>The result of a key exchange whose signature was verified.</summary>
/// <param name="Algorithms">What protects the connection.</param>
/// <param name="Host">The key the host proved it holds, or its certificate for that key.</param>
/// <param name="SessionId">The identifier of the connection, which login signatures cover.</param>
/// <param name="Signature">The host's signature over it, for an agent that verifies it.</param>
internal sealed record ExchangeResult(
    Algorithms Algorithms,
    HostIdentity Host,
    ReadOnlyMemory<byte> SessionId,
    ReadOnlyMemory<byte> Signature
)
{
    /// <summary>The key itself, also when a certificate came with it.</summary>
    internal PublicKey HostKey => Host.Key;

    /// <summary>The weak algorithms in use, of both directions.</summary>
    internal IReadOnlyList<SshWeakness> Weak { get; } = Offers.FindWeak(Algorithms, Host.Key);
}

/// <summary>
/// The key exchanges of a connection (RFC 4253 Sec 7 to 9). They run in the receive flow, which
/// reads nothing else meanwhile; <see cref="SendGate"/> keeps the send flow back.
/// </summary>
/// <param name="reader">Gets the new keys with the host's <c>NEWKEYS</c>.</param>
/// <param name="gate">Sends our messages, and gets the new keys with our <c>NEWKEYS</c>.</param>
/// <param name="versions">The version lines.</param>
/// <param name="notes">Takes the messages in between that mean nothing.</param>
/// <param name="log">Learns when the host is not strict, and which weak algorithms are in use.</param>
internal sealed class KeyExchange(
    PacketReader reader,
    SendGate gate,
    Versions versions,
    HostNotes notes,
    IClientLog log
)
{
    /// <summary>The messages without a meaning that a host can put into one exchange.</summary>
    internal const int MostExtras = 1_024;

    private ExchangeResult? _first;
    private Phase _phase = Phase.FirstExchange;
    private int _extras;

    /// <summary>Makes our key pair; a recorded exchange has its own.</summary>
    internal Func<string, KeyAgreement> CreateAgreement { get; set; } = KeyAgreement.Create;

    /// <summary>
    /// Runs the first exchange. After an exception the connection is of no more use.
    /// </summary>
    /// <param name="decide">
    /// Decides on the host's key, once the host has proved that it holds it. An exception refuses
    /// the key, and nothing is sent after it. It must end soon after its token is canceled, which
    /// also happens when the host hangs up; an <see cref="SshException"/> it still throws then is the result.
    /// </param>
    /// <param name="cancel">Ends the exchange.</param>
    /// <exception cref="ProtocolException">The host broke a rule, or its signature is wrong.</exception>
    /// <exception cref="SshException">Nothing in common, or the host ended the connection.</exception>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal async Task<ExchangeResult> RunAsync(
        Func<HostIdentity, CancellationToken, Task> decide,
        CancellationToken cancel
    )
    {
        var clientInit = await gate.StartAsync(cancel).ConfigureAwait(false);
        var hostInit = (
            await ReadAsync(MessageType.KeyExchangeInit, cancel).ConfigureAwait(false)
        ).ToArray();
        var algorithms = Negotiation.Match(gate.Offers, KeyExchangeInit.Parse(hostInit));
        if (!algorithms.Strict)
        {
            log.Information("The host does not know the strict key exchange");
        }
        else if (_extras > 0)
        {
            throw new ProtocolException("A message came before the host's KEXINIT.");
        }
        else
        {
            _phase = Phase.StrictExchange;
        }
        _first = await AgreeAsync(clientInit, hostInit, algorithms, decide, cancel)
            .ConfigureAwait(false);
        log.Information(
            $"Uses {algorithms.KeyExchange}, the host key {algorithms.HostKey}, "
                + $"{algorithms.CipherToHost} to the host and {algorithms.CipherToClient} back"
        );
        foreach (var weakness in _first.Weak)
        {
            log.Warning($"In use although weak: {weakness.Kind} {weakness.Name}");
        }
        gate.Offers = gate.Offers.Keep(algorithms);
        return _first;
    }

    /// <summary>
    /// Runs a later exchange, for the host's <c>KEXINIT</c>: it asks for new keys, or answers us. The
    /// algorithms, the host's key and the session's identifier stay those of the first one.
    /// </summary>
    /// <param name="hostInit">The host's <c>KEXINIT</c>; not changed any more.</param>
    /// <param name="cancel">Ends the exchange.</param>
    /// <exception cref="ProtocolException">
    /// The host broke a rule, shows another key or other algorithms, or asks without end.
    /// </exception>
    /// <exception cref="SshException">The host ended the connection.</exception>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal async Task RenewAsync(byte[] hostInit, CancellationToken cancel)
    {
        _phase = Phase.NewExchange;
        _extras = 0;
        var clientInit = await gate.StartAsync(cancel).ConfigureAwait(false);
        var algorithms = MatchAgain(KeyExchangeInit.Parse(hostInit));
        await AgreeAsync(clientInit, hostInit, algorithms, null, cancel).ConfigureAwait(false);
        log.Debug("New keys are in use");
    }

    /// <summary>
    /// The user cannot help here, so this is no <c>NoCommonAlgorithm</c>, which could suggest to
    /// allow weak ones.
    /// </summary>
    private Algorithms MatchAgain(KeyExchangeInit host)
    {
        try
        {
            return Negotiation.Match(gate.Offers, host);
        }
        catch (SshException e)
        {
            throw new ProtocolException("The host offers other algorithms than at first.", e);
        }
    }

    /// <summary>Everything after both <c>KEXINIT</c>s.</summary>
    private async Task<ExchangeResult> AgreeAsync(
        byte[] clientInit,
        byte[] hostInit,
        Algorithms algorithms,
        Func<HostIdentity, CancellationToken, Task>? decide,
        CancellationToken cancel
    )
    {
        if (algorithms.SkipGuess)
        {
            await reader.ReadAsync(cancel).ConfigureAwait(false);
        }

        using var agreement = CreateAgreement(algorithms.KeyExchange);
        await gate.SendNowAsync(
                agreement.PublicValue,
                static (ref writer, value) => ExchangeReply.WriteInit(ref writer, value.Span),
                cancel
            )
            .ConfigureAwait(false);
        var reply = ExchangeReply.Parse(
            (await ReadAsync(MessageType.ExchangeReply, cancel).ConfigureAwait(false)).Span
        );
        if (_first is not null && !reply.HostKey.Span.SequenceEqual(_first.Host.Blob.Span))
        {
            throw new ProtocolException("The host shows another key than at first.");
        }
        var identity = ParseIdentity(reply.HostKey.Span, algorithms.HostKey);
        using var shared = agreement.Agree(reply.PublicValue.Span);
        // The private key has done its work, and the user can take long to decide.
        agreement.Dispose();
        var record = new ExchangeRecord
        {
            ClientVersion = versions.Client.Span,
            HostVersion = versions.Host.Span,
            ClientInit = clientInit,
            HostInit = hostInit,
            HostKey = reply.HostKey.Span,
            ClientValue = agreement.PublicValue.Span,
            HostValue = reply.PublicValue.Span,
        };
        var hash = agreement.ExchangeHash(record, shared);
        Signatures.Verify(
            identity.Key,
            Certificate.PlainName(algorithms.HostKey),
            hash,
            reply.Signature.Span,
            allowSha1: gate.Offers.AllowWeak
        );
        if (decide is not null)
        {
            await reader
                .AskAsync(
                    async stop =>
                    {
                        await decide(identity, stop).ConfigureAwait(false);
                        return true;
                    },
                    cancel
                )
                .ConfigureAwait(false);
        }

        var sessionId = _first?.SessionId ?? hash;
        var keys = agreement.DeriveKeys(shared, hash, sessionId);
        // Each direction changes its keys right after its own NEWKEYS.
        await gate.SwitchAsync(algorithms, keys, cancel).ConfigureAwait(false);
        Payload.Empty(
            (await ReadAsync(MessageType.NewKeys, cancel).ConfigureAwait(false)).Span,
            MessageType.NewKeys
        );
#pragma warning disable CA2000 // The reader owns it, and disposes it when it has ended.
        reader.SwitchTo(
            PacketCiphers.Create(
                algorithms.CipherToClient,
                algorithms.MacToClient,
                keys,
                toHost: false
            ),
            resetSequence: algorithms.Strict
        );
#pragma warning restore CA2000
        gate.Finish(algorithms);
        return new ExchangeResult(algorithms, identity, sessionId, reply.Signature);
    }

    /// <summary>
    /// Reads the host's key. How long it is shows only here, and the user can help when it is too short.
    /// </summary>
    private HostIdentity ParseIdentity(ReadOnlySpan<byte> blob, string algorithm)
    {
        try
        {
            return HostIdentity.Parse(blob, algorithm, gate.Offers.LeastRsaBits);
        }
        catch (ShortKeyException e)
        {
            throw Negotiation.ShortKey(gate.Offers, e.Bits);
        }
    }

    /// <summary>
    /// Reads the next message of the exchange. When it is not strict, the host can send messages in
    /// between that mean nothing (RFC 4253 Sec 11).
    /// </summary>
    private async ValueTask<ReadOnlyMemory<byte>> ReadAsync(byte expected, CancellationToken cancel)
    {
        while (true)
        {
            var payload = await reader.ReadAsync(cancel).ConfigureAwait(false);
            var type = payload.Span[0];
            if (!_phase.Allows(type))
            {
                throw new ProtocolException($"Message {type} is not allowed in {_phase}.");
            }
            if (!notes.Take(payload.Span, verified: _first is not null))
            {
                return type == expected
                    ? payload
                    : throw new ProtocolException($"Message {type} came instead of {expected}.");
            }
            if (++_extras > MostExtras)
            {
                throw new ProtocolException("The host sends too much during a key exchange.");
            }
        }
    }
}
