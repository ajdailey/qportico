using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Transport;

/// <summary>Writes one message. Make it static, so that sending allocates nothing.</summary>
internal delegate void MessageWriter<in T>(ref WireWriter writer, T state);

/// <summary>
/// Decides who uses the sender, one message at a time. From our <c>KEXINIT</c> to our <c>NEWKEYS</c>
/// only the key exchange may; the others wait (RFC 4253 Sec 7.1).
/// </summary>
/// <remarks>
/// The send flow calls <see cref="SendAsync"/> and the receive flow the rest, except
/// <see cref="End"/>. Before the login has ended, one flow does both.
/// </remarks>
#pragma warning disable CA1001 // The semaphore holds nothing of the system; see the field.
internal sealed class SendGate(PacketSender sender, RekeyPolicy policy, ExchangeDeadline deadline)
#pragma warning restore CA1001
{
    /// <summary>
    /// Whoever holds it owns the sender and the fields below. Not disposed: a flow that waits for it
    /// would then wait for good.
    /// </summary>
    private readonly SemaphoreSlim _turn = new(1, 1);

    private readonly TaskCompletionSource _ended = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    /// <summary>Our <c>KEXINIT</c> of the exchange that runs.</summary>
    private byte[] _init = [];

    /// <summary>What ended the gate, when it was our <c>KEXINIT</c>; set before its end.</summary>
    private Exception? _failure;

    /// <summary>The channel data sent. New keys do not reset it.</summary>
    private long _data;

    /// <summary>Counts the start and the end of each write, so it is odd during one.</summary>
    private long _writes;

    /// <summary>What the messages that are held wait for; null when they may go.</summary>
    private TaskCompletionSource? _held;

    /// <summary>
    /// Whether an exchange runs, up to the host's <c>NEWKEYS</c>, which can come after ours. Set by
    /// the owner of the turn. The receive flow alone ends it, without the turn: the send flow can be
    /// in the middle of a message that the host takes only when we go on receiving.
    /// </summary>
    private volatile bool _running;

    /// <summary>The next offer. Set after the first exchange, before there are two flows.</summary>
    internal required Offers Offers { get; set; }

    /// <summary>The random bytes of our first <c>KEXINIT</c>; a recorded exchange has its own.</summary>
    internal ReadOnlyMemory<byte> Cookie { private get; set; } =
        RandomBytes.Create(KeyExchangeInit.CookieLength);

    /// <summary>
    /// Whether we ask for new keys. Set once the login has succeeded: before, one flow does both, and
    /// a message held for an exchange would keep it from receiving.
    /// </summary>
    internal bool AsksForKeys { get; set; }

    /// <summary>
    /// The channel data sent. It does not change while an exchange holds the messages. Readable from any
    /// thread.
    /// </summary>
    internal long SentData => Volatile.Read(ref _data);

    /// <summary>
    /// Changes with the start and the end of each write to the stream, and is odd during one. Readable
    /// from any thread.
    /// </summary>
    internal long Writes => Volatile.Read(ref _writes);

    private bool IsLater => Offers.Strict is not null;

    /// <summary>
    /// Sends a message from above the transport. Asks for new keys first when they are due, and waits
    /// while an exchange holds it.
    /// </summary>
    /// <remarks>
    /// A cancel means that the message was not sent, and the connection stays usable. It counts until the
    /// message is written. From then on the message goes out as a whole and the cancel has no effect, so
    /// a host that takes nothing keeps the caller waiting until the stream is closed. Before
    /// <see cref="AsksForKeys"/> is set a cancel also ends the write, and the connection with it.
    /// Our <c>KEXINIT</c> goes on after a cancel, because the exchange belongs to all messages.
    /// </remarks>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal async ValueTask SendAsync<T>(
        T state,
        MessageWriter<T> write,
        int multiple,
        CancellationToken cancel
    )
    {
        while (true)
        {
            Task next;
            var owned = true;
            await _turn.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                ThrowIfEnded();
                if (AsksForKeys && !_running && policy.IsDue(sender.Traffic))
                {
                    deadline.Start();
                    owned = false;
                    next = AskAsync();
                }
                else if (_held is null)
                {
                    // The turn can come at the same moment as the cancel. Once sealed, a packet that is
                    // not sent as a whole ends the connection.
                    cancel.ThrowIfCancellationRequested();
                    var ends = AsksForKeys ? CancellationToken.None : cancel;
                    await WriteAsync(state, write, multiple, ends).ConfigureAwait(false);
                    return;
                }
                else
                {
                    next = Task.WhenAny(_held.Task, _ended.Task);
                }
            }
            finally
            {
                if (owned)
                {
                    _turn.Release();
                }
            }
            await next.WaitAsync(cancel).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Starts an exchange, or joins the one the send flow has started. Nothing else is sent until
    /// <see cref="SwitchAsync"/>.
    /// </summary>
    /// <param name="cancel">Ends the connection.</param>
    /// <returns>Our <c>KEXINIT</c>.</returns>
    /// <exception cref="ProtocolException">The host asks for new keys too often.</exception>
    internal async ValueTask<byte[]> StartAsync(CancellationToken cancel)
    {
        if (IsLater)
        {
            // Before the wait: a host that takes nothing keeps the send flow's turn from ending.
            deadline.Start();
        }
        await _turn.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            ThrowIfEnded();
            if (!_running)
            {
                if (IsLater)
                {
                    policy.HostAsks(_data);
                }
                await SendInitAsync(cancel).ConfigureAwait(false);
            }
            return _init;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Sends a message that no exchange holds back: those of the exchange itself.</summary>
    internal async ValueTask SendNowAsync<T>(
        T state,
        MessageWriter<T> write,
        CancellationToken cancel
    )
    {
        await _turn.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            ThrowIfEnded();
            await WriteAsync(state, write, 0, cancel).ConfigureAwait(false);
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Sends our <c>NEWKEYS</c>, changes the keys and lets the held messages go, in one turn: nothing
    /// can come between.
    /// </summary>
    internal async ValueTask SwitchAsync(
        Algorithms algorithms,
        KeyDerivation keys,
        CancellationToken cancel
    )
    {
        await _turn.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            ThrowIfEnded();
            await WriteAsync(
                    MessageType.NewKeys,
                    static (ref writer, type) => writer.Byte(type),
                    0,
                    cancel
                )
                .ConfigureAwait(false);
#pragma warning disable CA2000 // The sender owns it, and disposes it when it has ended.
            sender.SwitchTo(
                PacketCiphers.Create(
                    algorithms.CipherToHost,
                    algorithms.MacToHost,
                    keys,
                    toHost: true
                ),
                resetSequence: algorithms.Strict
            );
#pragma warning restore CA2000
            _held?.TrySetResult();
            _held = null;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Ends the exchange: both directions have new keys. From here a new one can start.</summary>
    /// <param name="algorithms">What the new keys are for.</param>
    internal void Finish(Algorithms algorithms)
    {
        // The flag comes last. The send flow asks for new keys as soon as it is clear: with the old
        // limits it would ask again at once, and a deadline it starts would be stopped here.
        policy.Renewed(algorithms);
        deadline.Stop();
        _running = false;
    }

    /// <summary>Ends every wait. Call it from any thread, and close the stream too.</summary>
    internal void End() => _ended.TrySetResult();

    /// <summary>
    /// Asks for new keys. Takes the turn over and gives it back at the end. No caller can cancel it, only
    /// the end of the connection. It does not fail: the gate has ended then, and tells why.
    /// </summary>
    private async Task AskAsync()
    {
        await SendInitAsync(CancellationToken.None)
            .AsTask()
            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _turn.Release();
    }

    /// <summary>
    /// Only the owner of the turn. Any failure ends the gate: messages would wait for an exchange that
    /// never starts.
    /// </summary>
    private async ValueTask SendInitAsync(CancellationToken cancel)
    {
        try
        {
            var cookie = IsLater ? RandomBytes.Create(KeyExchangeInit.CookieLength) : Cookie;
            _init = Encode(Offers.ToInit(cookie));
            _held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _running = true;
            await WriteAsync(_init, static (ref writer, init) => writer.Bytes(init), 0, cancel)
                .ConfigureAwait(false);
            deadline.Handed();
        }
        catch (Exception e)
        {
            _failure = e;
            End();
            throw;
        }
    }

    /// <summary>Only the owner of the turn.</summary>
    private async ValueTask WriteAsync<T>(
        T state,
        MessageWriter<T> write,
        int multiple,
        CancellationToken cancel
    )
    {
        var writer = sender.Start();
        write(ref writer, state);
        Volatile.Write(ref _data, _data + ChannelData.CountIn(writer.Written));
        Volatile.Write(ref _writes, _writes + 1);
        try
        {
            await sender.SendAsync(writer.Length, multiple, cancel).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _writes, _writes + 1);
        }
    }

    private void ThrowIfEnded()
    {
        if (_ended.Task.IsCompleted)
        {
            throw new IOException("The connection has ended.", _failure);
        }
    }

    private static byte[] Encode(KeyExchangeInit init)
    {
        var buffer = new byte[WireLimits.Packet];
        var writer = new WireWriter(buffer);
        init.Write(ref writer);
        return buffer[..writer.Length];
    }
}
