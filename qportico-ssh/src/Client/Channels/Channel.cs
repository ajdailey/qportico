using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// One channel (RFC 4254 Sec 5): what has arrived, its ends, and the waits for them.
/// <see cref="ChannelSending"/> has what is to be sent. A caller uses it through <see cref="ChannelStream"/>, the
/// receive flow and the send flow directly. One lock guards the state of both, and nothing waits inside it.
/// </summary>
/// <remarks>
/// Every wait ends with an exception of its own when the channel or the connection ends. Data that came
/// before the end can still be read, unless the caller itself has closed the channel.
/// </remarks>
internal sealed class Channel
{
    /// <summary>The most data in one packet, in both directions (RFC 4253 Sec 6.1).</summary>
    internal const int MostData = 32 * 1024;

    private readonly ReceiveWindow _window;
    private readonly ChannelTable _table;
    private readonly HostRequest? _onRequest;
    private readonly ChannelSending _sending;
    private readonly Lock _lock = new();
    private readonly ReceiveBuffer _buffer = new();
    private readonly HostAnswer _opened = new();
    private readonly TaskCompletionSource<bool> _ended = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    private bool _hostEnded;
    private bool _hostClosed;
    private bool _disposed;

    private SshException? _lost;

    /// <summary>Makes a channel; <see cref="Open"/> asks the host for it.</summary>
    /// <param name="number">Our number of the channel.</param>
    /// <param name="window">The data the host can send ahead of the reader.</param>
    /// <param name="table">Knows the channel by its number.</param>
    /// <param name="sender">Sends its messages.</param>
    /// <param name="onRequest">Takes the host's requests; null for a channel of a tunnel.</param>
    /// <param name="type">What to ask the host for; null for a session.</param>
    internal Channel(
        uint number,
        ReceiveWindow window,
        ChannelTable table,
        SendLoop sender,
        HostRequest? onRequest,
        OwnRequest? type
    )
    {
        Number = number;
        (_window, _table, _onRequest) = (window, table, onRequest);
        _sending = new ChannelSending(this, window, sender, type);
    }

    internal uint Number { get; }

    /// <summary>The tunnel it belongs to; null for a program or the agent.</summary>
    internal TunnelChannels? Tunnel { get; init; }

    /// <summary>Whether a program runs in it. The others belong to a tunnel or the agent.</summary>
    internal bool IsSession => _onRequest is not null;

    /// <summary>Whether the host has asked for it, and has no answer yet. Needs no lock.</summary>
    internal bool IsAsked => _sending.IsAsked;

    /// <summary>
    /// Whether we have given the channel up. The table keeps it until the host has closed it. Needs no lock.
    /// </summary>
    internal bool Closes => _sending.Closes;

    /// <summary>
    /// Whether we have given the channel up before the host has answered our request for it. Needs no lock.
    /// </summary>
    internal bool IsUnanswered => _sending.IsUnanswered;

    /// <summary>Wakes the reader.</summary>
    internal Wakeup Readable { get; } = new();

    /// <summary>
    /// Ends when the host has closed the channel, which is true, or before that when it is disposed or the
    /// connection has ended. <see cref="EndOfInput"/> then has the reason.
    /// </summary>
    internal Task<bool> Ended => _ended.Task;

    /// <inheritdoc cref="ChannelSending.Left"/>
    internal Task Left => _sending.Left;

    /// <summary>Asks the host to open the channel. Called once, by the table.</summary>
    internal void Open()
    {
        lock (_lock)
        {
            _sending.Signal();
        }
    }

    /// <summary>The host asks for the channel. Called once, by the table.</summary>
    internal void Ask(in ChannelOpen message)
    {
        lock (_lock)
        {
            _sending.Ask(message);
        }
    }

    /// <summary>Agrees to a channel the host has asked for.</summary>
    internal void Accept()
    {
        lock (_lock)
        {
            _sending.Accept();
            _sending.Signal();
        }
    }

    /// <summary>Closes a channel the host has asked for, with a reason for the host.</summary>
    internal void Refuse(uint reason)
    {
        lock (_lock)
        {
            _sending.Refusal = reason;
        }
        Dispose();
    }

    /// <summary>Waits for the host to open the channel. Dispose the channel when the wait fails.</summary>
    /// <exception cref="SshException">The host refused it, or the connection has ended.</exception>
    internal Task OpenedAsync(TimeProvider time, CancellationToken cancel) =>
        _opened.WaitAsync(time, cancel);

    /// <summary>Sends requests in order. Nobody waits here for their answers.</summary>
    internal void Request(IEnumerable<OwnRequest> requests)
    {
        lock (_lock)
        {
            foreach (var request in requests)
            {
                _sending.Requests.Add(request);
            }
            if (EndOfInput() is not null)
            {
                _sending.Requests.GiveUp(() => EndOfInput()!);
            }
            _sending.Signal();
        }
    }

    /// <summary>Sends a request in place of the last one, when that is still here. Does nothing after the end.</summary>
    internal void RequestLatest(OwnRequest request)
    {
        lock (_lock)
        {
            if (EndOfInput() is null)
            {
                _sending.Requests.Replace(request);
                _sending.Signal();
            }
        }
    }

    /// <summary>Reads what has arrived.</summary>
    /// <returns>
    /// The number of bytes, 0 once the host has ended its output, and whether it is error text. Null when
    /// nothing is there yet: wait for <see cref="Readable"/>.
    /// </returns>
    /// <exception cref="IOException">The channel is disposed or the connection has ended.</exception>
    internal (int Count, bool IsError)? TryRead(Span<byte> buffer)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                throw Disposed();
            }
            if (!_buffer.IsEmpty)
            {
                var part = _buffer.Take(buffer);
                Release(part.Count);
                return part;
            }
            return _hostEnded || _hostClosed ? (0, false)
                : _lost is null ? null
                : throw _lost.Copy();
        }
    }

    /// <summary>Takes a write, or finds an earlier one on its way.</summary>
    /// <param name="data">The data, which is copied.</param>
    /// <param name="copy">A copy of long data. The channel takes it over and sets it to null.</param>
    /// <param name="isTaken">Whether the write was taken.</param>
    /// <returns>The end of the write that is on its way: this one, or the earlier one.</returns>
    /// <exception cref="IOException">The channel or the connection has ended.</exception>
    internal Task<bool> Write(ReadOnlySpan<byte> data, ref Secret? copy, out bool isTaken)
    {
        lock (_lock)
        {
            if (EndOfInput() is { } failure)
            {
                throw failure;
            }
            isTaken = data.IsEmpty || _sending.Data.Sending is null;
            if (data.IsEmpty)
            {
                return Task.FromResult(true);
            }
            if (_sending.Data.Sending is { } earlier)
            {
                return earlier;
            }
            var sending = copy is null ? _sending.Data.Fill(data) : _sending.Data.Fill(copy);
            copy = null;
            _sending.Signal();
            return sending;
        }
    }

    /// <summary>
    /// Ends when nothing written is on its way: true when all is out, false when the channel has ended.
    /// </summary>
    internal Task<bool> Written
    {
        get
        {
            lock (_lock)
            {
                return _sending.Data.Sending ?? Task.FromResult(EndOfInput() is null);
            }
        }
    }

    /// <summary>Ends the input after all earlier data.</summary>
    internal void CloseInput()
    {
        lock (_lock)
        {
            _sending.EndInput();
            _sending.Signal();
        }
    }

    /// <summary>
    /// Closes the channel. Every wait ends at once, and what was not sent is dropped. The number stays
    /// known until the host has closed the channel too.
    /// </summary>
    internal void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _buffer.Clear();
            _sending.Close();
            GiveUp(Disposed);
            if (!_sending.OpenSent)
            {
                _sending.Cancel();
                _table.Remove(Number);
            }
            _sending.Signal();
        }
    }

    /// <summary>The connection has ended.</summary>
    internal void Lose(SshException reason)
    {
        lock (_lock)
        {
            if (_lost is null)
            {
                _lost = reason;
                _sending.Stop();
                _sending.Data.Abort();
                GiveUp(reason.Copy);
            }
        }
    }

    /// <summary>The host has opened the channel.</summary>
    internal void Confirm(in ChannelOpenConfirmation message)
    {
        lock (_lock)
        {
            ThrowIfNotOpening();
            _sending.Open(message);
            _opened.Agree();
            _sending.Signal();
        }
    }

    /// <summary>The host has not opened the channel.</summary>
    internal void Refuse(ChannelOpenFailure message)
    {
        lock (_lock)
        {
            ThrowIfNotOpening();
            _sending.Cancel();
            _table.Remove(Number);
            _opened.Fail(
                Refused(
                    $"The host did not open the channel ({message.Reason}): "
                        + WireReader.CleanLine(message.Description, WireLimits.Text)
                )
            );
        }
    }

    /// <summary>The host takes more data.</summary>
    internal void Grant(uint bytes)
    {
        lock (_lock)
        {
            ThrowIfNotOpen();
            _sending.Data.Grant(bytes);
            _sending.Signal();
        }
    }

    /// <summary>Data of the host. It is copied.</summary>
    internal void Receive(in ChannelData message)
    {
        lock (_lock)
        {
            ThrowIfNotOpen();
            _window.Use(message.Data.Length);
            if (_sending.Closes || _hostEnded || _lost is not null)
            {
                return;
            }
            if (message.Kind is not (null or ChannelData.ErrorOutput))
            {
                // RFC 4254 has one kind only. The others use up the window all the same.
                Release(message.Data.Length);
                return;
            }
            _buffer.Add(message.Data, message.Kind is not null);
            Readable.Set();
        }
    }

    /// <summary>The host sends no more data.</summary>
    internal void EndOutput()
    {
        lock (_lock)
        {
            ThrowIfNotOpen();
            _hostEnded = true;
            _sending.EndGrants();
            Readable.Set();
        }
    }

    /// <summary>The host has closed the channel. We close it too (RFC 4254 Sec 5.3).</summary>
    internal void CloseByHost()
    {
        lock (_lock)
        {
            ThrowIfNotOpen();
            _hostClosed = true;
            _sending.CloseToo();
            GiveUp(static () => Refused("The host closed the channel."));
            RemoveIfClosed();
            _sending.Signal();
        }
    }

    /// <summary>A request of the host. We agree to none.</summary>
    internal void Take(in ChannelRequest request)
    {
        lock (_lock)
        {
            ThrowIfNotOpen();
            if (request.WantReply && !_sending.Closes)
            {
                _sending.Refuse();
                _sending.Signal();
            }
        }
        _onRequest?.Invoke(request.Type, request.Data);
    }

    /// <summary>The host's answer to the oldest of our requests that wanted one.</summary>
    internal void Answer(bool agrees)
    {
        lock (_lock)
        {
            ThrowIfNotOpen();
            _sending.Requests.Answer(agrees);
        }
    }

    /// <summary>Takes the next short message to send; null when there is none. Only the send flow.</summary>
    internal Outgoing? TakeShort()
    {
        lock (_lock)
        {
            var message = _sending.TakeShort();
            if (message is not null)
            {
                RemoveIfClosed();
            }
            _sending.Signal();
            return message;
        }
    }

    /// <summary>
    /// Takes one packet of data to send; null when there is none. Only the send flow, which then calls
    /// <see cref="Sent"/>.
    /// </summary>
    internal Outgoing? TakeData()
    {
        lock (_lock)
        {
            var message = _sending.TakeData();
            _sending.Signal();
            return message;
        }
    }

    /// <summary>The bytes of a packet of data that was taken.</summary>
    internal ReadOnlySpan<byte> Part(int start, int count) => _sending.Data.Part(start, count);

    /// <summary>The packet of data taken last has ended; see <see cref="SendSlot.Sent"/>.</summary>
    internal void Sent(bool isOut)
    {
        lock (_lock)
        {
            _sending.Data.Sent(isOut);
            _sending.Signal();
        }
    }

    private void RemoveIfClosed()
    {
        if (_sending.Closed && _hostClosed)
        {
            _table.Remove(Number);
        }
    }

    private void Release(int count)
    {
        _window.Release(count);
        _sending.Signal();
    }

    /// <summary>Ends every wait but that of a write, which <see cref="SendSlot"/> ends.</summary>
    /// <param name="fail">Makes an exception for each.</param>
    private void GiveUp(Func<IOException> fail)
    {
        _opened.Fail(fail());
        _sending.Requests.GiveUp(fail);
        _ended.TrySetResult(_hostClosed);
        Readable.Set();
    }

    /// <summary>Why nothing more can be sent; null when it can.</summary>
    internal IOException? EndOfInput() =>
        _disposed ? Disposed()
        : _lost is not null ? _lost.Copy()
        : _hostClosed ? new IOException("The host has closed the channel.")
        : _sending.InputEnds ? new IOException("The input has been closed.")
        : null;

    private void ThrowIfNotOpening()
    {
        if (!_sending.OpenSent || _sending.IsOpen)
        {
            throw new ProtocolException($"The host opens channel {Number} without being asked.");
        }
    }

    private void ThrowIfNotOpen()
    {
        if (!_sending.IsOpen || _hostClosed)
        {
            throw new ProtocolException($"The host uses channel {Number}, which is not open.");
        }
    }

    private static IOException Disposed() => new("The channel has been closed.");

    private static SshException Refused(string message) => new(SshFailure.RequestRefused, message);
}
