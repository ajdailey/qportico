using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Transport;

/// <summary>
/// The connection to a host as messages, from the first key exchange on. It changes the keys by
/// itself, and lets only through what the host may send at the time.
/// </summary>
/// <remarks>
/// After the login two flows can use it at once: one calls <see cref="ReadAsync"/>, the other
/// <see cref="SendAsync"/>. A new key exchange runs inside <see cref="ReadAsync"/>, so one flow must
/// always be receiving. After an exception of either, close it, which ends the other.
/// </remarks>
internal sealed class MessageLink : IDisposable
{
    private readonly Stream _stream;
    private readonly PacketReader _reader;
    private readonly PacketSender _sender;
    private readonly RekeyPolicy _policy;
    private readonly ExchangeDeadline _deadline;
    private readonly SendGate _gate;
    private readonly HostNotes _notes;
    private readonly KeyExchange _exchange;
    private Phase _phase = Phase.FirstExchange;
    private int _closed;

    /// <summary>What the host has granted in all.</summary>
    private long _granted;

    /// <summary>Makes the link; <see cref="ExchangeAsync"/> comes next.</summary>
    /// <param name="stream">The connection, after the version lines. It belongs to the link.</param>
    /// <param name="versions">The version lines.</param>
    /// <param name="offers">The algorithms we accept.</param>
    /// <param name="log">Receives the host's notes.</param>
    /// <param name="time">The clock for new keys.</param>
    /// <param name="policy">When new keys are due; tests have lower limits.</param>
    internal MessageLink(
        Stream stream,
        Versions versions,
        Offers offers,
        IClientLog log,
        TimeProvider time,
        RekeyPolicy? policy = null
    )
    {
        _stream = stream;
        _reader = new PacketReader(stream);
        _sender = new PacketSender(stream);
        _policy = policy ?? new RekeyPolicy(time);
        _deadline = new ExchangeDeadline(time, Close);
        _gate = new SendGate(_sender, _policy, _deadline) { Offers = offers };
        _notes = new HostNotes(log);
        _exchange = new KeyExchange(_reader, _gate, versions, _notes, log);
    }

    /// <summary>Makes our key pairs; a recorded exchange has its own.</summary>
    internal Func<string, KeyAgreement> CreateAgreement
    {
        init => _exchange.CreateAgreement = value;
    }

    /// <summary>The random bytes of our first <c>KEXINIT</c>; a recorded exchange has its own.</summary>
    internal ReadOnlyMemory<byte> Cookie
    {
        init => _gate.Cookie = value;
    }

    /// <summary>The packets of the host so far, those of key exchanges included. For any thread.</summary>
    internal long Received => _reader.Received;

    /// <summary>The number of the packet with the message read last, for <c>UNIMPLEMENTED</c>.</summary>
    internal uint LastSequence => _reader.LastSequence;

    /// <summary>See <see cref="SendGate.Writes"/>. For any thread.</summary>
    internal long Writes => _gate.Writes;

    /// <summary>Runs the first key exchange. See <see cref="KeyExchange.RunAsync"/>.</summary>
    internal async Task<ExchangeResult> ExchangeAsync(
        Func<HostIdentity, CancellationToken, Task> decide,
        CancellationToken cancel
    )
    {
        var result = await _exchange.RunAsync(decide, cancel).ConfigureAwait(false);
        _phase = Phase.Login;
        return result;
    }

    /// <summary>
    /// Asks the user during the login, between two reads. See <see cref="PacketReader.AskAsync"/>.
    /// </summary>
    internal Task<T> AskAsync<T>(
        Func<CancellationToken, ValueTask<T>> ask,
        CancellationToken cancel
    )
    {
        ThrowIfPlain();
        return _reader.AskAsync(ask, cancel);
    }

    /// <summary>
    /// Call it for the host's <c>USERAUTH_SUCCESS</c>, before a second flow starts. It lifts the
    /// bounds on what comes before, and from now on we ask for new keys when they are due.
    /// </summary>
    internal void LoggedIn()
    {
        ThrowIfPlain();
        _phase = Phase.Open;
        _reader.LoggedIn = true;
        _gate.AsksForKeys = true;
    }

    /// <summary>
    /// Reads the next message from above the transport. New keys and the host's notes are handled on
    /// the way. After an exception, a cancel included, nothing more is read.
    /// </summary>
    /// <returns>The message, type included; valid until the next call.</returns>
    /// <exception cref="ProtocolException">The host broke a rule.</exception>
    /// <exception cref="SshException">The host ended the connection.</exception>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal async ValueTask<ReadOnlyMemory<byte>> ReadAsync(CancellationToken cancel)
    {
        ThrowIfPlain();
        try
        {
            while (true)
            {
                var payload = await _reader.ReadAsync(cancel).ConfigureAwait(false);
                _policy.Received(_reader.Traffic);
                var type = payload.Span[0];
                if (!_phase.Allows(type))
                {
                    throw new ProtocolException($"Message {type} is not allowed in {_phase}.");
                }
                if (type == MessageType.KeyExchangeInit)
                {
                    await _exchange.RenewAsync(payload.ToArray(), cancel).ConfigureAwait(false);
                }
                else if (!_notes.Take(payload.Span, verified: true))
                {
                    var data = ChannelData.CountIn(payload.Span);
                    _policy.ReceivedData(data);
                    // The host's KEXINIT comes after what is under way, which can be the whole of the
                    // windows on a slow connection.
                    if ((data > 0 || IsProgress(payload.Span)) && _deadline.Runs)
                    {
                        _deadline.Restart();
                    }
                    return payload;
                }
            }
        }
        catch (Exception e)
        {
            _reader.Dispose();
            if (Explain(e, cancel) is { } reason)
            {
                throw reason;
            }
            throw;
        }
    }

    /// <summary>
    /// Sends a message, one at a time. It can wait for new keys. A cancel means that the message was not
    /// sent, and the link stays usable. Once the message is on its way a cancel has no effect, and only
    /// <see cref="Close"/> ends the wait for a host that takes nothing. Until <see cref="LoggedIn"/> a
    /// cancel ends that wait too, and the link with it.
    /// </summary>
    /// <param name="state">What the message is made from.</param>
    /// <param name="write">Writes it; called once, when its turn has come.</param>
    /// <param name="cancel">Gives the message up, as long as it is not on its way.</param>
    /// <param name="multiple">Hides the length; see <see cref="PacketCipher.Seal"/>.</param>
    /// <exception cref="ProtocolException">The host did not finish an exchange.</exception>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal async ValueTask SendAsync<T>(
        T state,
        MessageWriter<T> write,
        CancellationToken cancel,
        int multiple = 0
    )
    {
        ThrowIfPlain();
        try
        {
            await _gate.SendAsync(state, write, multiple, cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (Explain(e, cancel) is { } reason)
        {
            throw reason;
        }
    }

    /// <summary>
    /// Closes the connection, from any thread. Every wait ends with an exception, and nothing more is
    /// sent.
    /// </summary>
    internal void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }
        _gate.End();
        try
        {
            _stream.Dispose();
        }
        catch (IOException)
        {
            // It is closed all the same, and there is no one here to tell.
        }
    }

    /// <summary>
    /// Closes the connection and clears the keys. Call it once both flows have ended. Our
    /// <c>KEXINIT</c> can still be on its way then, when the caller that found new keys due was
    /// canceled. That does no harm: it is sealed already, holds no secret, and ends with the stream.
    /// </summary>
    public void Dispose()
    {
        Close();
        _deadline.Dispose();
        _reader.Dispose();
        _sender.Dispose();
    }

    /// <summary>
    /// Whether the message grants a window and so shows that the host has read data of ours. A host can
    /// grant for nothing, so grants count only up to the data we have sent.
    /// </summary>
    private bool IsProgress(ReadOnlySpan<byte> payload)
    {
        if (payload[0] != MessageType.WindowAdjust)
        {
            return false;
        }
        var bytes = WindowAdjust.Parse(payload).Bytes;
        var before = _granted;
        _granted += bytes;
        return bytes > 0 && before < _gate.SentData;
    }

    /// <summary>Gives the reason for a failure that <see cref="Close"/> has caused.</summary>
    private Exception? Explain(Exception failure, CancellationToken cancel)
    {
        if (_deadline.Passed is { } limit && !cancel.IsCancellationRequested)
        {
            return new ProtocolException(
                $"The host kept new keys waiting for {limit.TotalSeconds} s.",
                failure
            );
        }
        return failure is ObjectDisposedException && Volatile.Read(ref _closed) != 0
            ? new IOException("The connection has ended.", failure)
            : null;
    }

    /// <summary>Nothing of a login may go out, or count, before the first keys.</summary>
    private void ThrowIfPlain()
    {
        if (_phase == Phase.FirstExchange)
        {
            throw new InvalidOperationException("The first key exchange has not been done.");
        }
    }
}
