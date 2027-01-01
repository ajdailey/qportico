using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// What a channel still has to send, and in which order: the request to open it, refusals, <c>CLOSE</c>, our
/// requests, grants and <c>EOF</c>, and its data. It tells the send flow about work the flow does not know of.
/// The channel guards it with its lock.
/// </summary>
/// <param name="channel">The channel the send flow asks for its messages.</param>
/// <param name="window">The data the host can send ahead of the reader.</param>
/// <param name="sender">Sends the messages.</param>
/// <param name="type">What we ask the host to open; null for a session, or when the host asks.</param>
internal sealed class ChannelSending(
    Channel channel,
    ReceiveWindow window,
    SendLoop sender,
    OwnRequest? type
)
{
    private readonly TaskCompletionSource _left = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    private uint _hostNumber;

    /// <summary>The host has asked for the channel, and has no answer yet.</summary>
    private volatile bool _isAsked;

    /// <summary>We agree to a channel the host has asked for.</summary>
    private bool _accepts;

    /// <summary>Data of a write was dropped, or the host takes none: no <c>EOF</c> before <c>CLOSE</c>.</summary>
    private bool _isCut;

    /// <summary>The requests of the host we still have to refuse.</summary>
    private int _refusals;

    private volatile bool _closes;
    private volatile bool _isOpen;
    private volatile bool _closed;
    private bool _inputEnded;
    private bool _grants = true;
    private bool _stopped;
    private bool _isUrgent;
    private bool _isReady;

    /// <summary>The write of the caller that is on its way.</summary>
    internal SendSlot Data { get; } = new();

    internal OwnRequests Requests { get; } = new();

    /// <summary>Whether a channel of the host waits for our answer. Needs no lock.</summary>
    internal bool IsAsked => _isAsked;

    /// <summary>The reason given when a channel of the host is closed before it was accepted.</summary>
    internal uint Refusal { get; set; } = ChannelOpenFailure.ConnectFailed;

    /// <summary>Whether the host was asked to open the channel, or has our answer.</summary>
    internal bool OpenSent { get; private set; }

    /// <summary>Whether the host has opened the channel.</summary>
    internal bool IsOpen => _isOpen;

    /// <summary>Whether we have given the channel up. Needs no lock.</summary>
    internal bool Closes => _closes;

    /// <summary>Whether <c>CLOSE</c> is taken, or the channel was never open. Nothing more is sent.</summary>
    internal bool Closed => _closed;

    /// <summary>
    /// Ends when nothing more is sent: <c>CLOSE</c> is taken, so that any later message follows it, the channel was
    /// never open, or the connection has ended.
    /// </summary>
    internal Task Left => _left.Task;

    /// <summary>
    /// Whether the channel was given up before the host has answered the request to open it. Needs no lock.
    /// </summary>
    internal bool IsUnanswered => _closes && !_isOpen && !_closed;

    /// <summary>Whether <c>EOF</c> follows the data.</summary>
    internal bool InputEnds { get; private set; }

    private bool HasShort =>
        !_stopped
        && !Closed
        && (
            IsOpen
                ? _refusals > 0 || _closes || Requests.HasWork || HasGrant || EndsInput
                : !OpenSent && (!_isAsked || _accepts)
        );

    private bool HasGrant => window.Grant > 0 && _grants;

    private bool EndsInput => InputEnds && !_inputEnded && Data.Sending is null;

    private bool HasData => !_stopped && IsOpen && !_closes && Data.HasPacket;

    /// <summary>The host has opened the channel.</summary>
    internal void Open(in ChannelOpenConfirmation message)
    {
        _isOpen = true;
        Take(message.Sender, message.Window, message.MaximumPacket);
    }

    /// <summary>The host asks for the channel. The caller has counted the answer.</summary>
    internal void Ask(in ChannelOpen message)
    {
        _isAsked = true;
        Take(message.Sender, message.Window, message.MaximumPacket);
    }

    /// <summary>Agrees to what the host has asked for. The channel is open from the confirmation on.</summary>
    internal void Accept() => _accepts = true;

    /// <summary>The channel never opens.</summary>
    internal void Cancel()
    {
        if (_isAsked)
        {
            _isAsked = false;
            sender.Add(Outgoing.Refuse(_hostNumber, Refusal));
        }
        _closed = true;
        _left.TrySetResult();
    }

    /// <summary>Refuses a request of the host.</summary>
    /// <exception cref="ProtocolException">Too many answers wait.</exception>
    internal void Refuse()
    {
        sender.CountAnswer();
        _refusals++;
    }

    /// <summary>Sends <c>EOF</c> once all earlier data is out.</summary>
    internal void EndInput() => InputEnds = true;

    /// <summary>The host sends no more data, so it needs no more room.</summary>
    internal void EndGrants() => _grants = false;

    /// <summary>
    /// Drops what is not sent, then sends <c>CLOSE</c>. <c>EOF</c> goes before it only when the host has all data:
    /// a host can take <c>CLOSE</c> alone for a connection that broke off.
    /// </summary>
    internal void Close()
    {
        _isCut |= Data.Sending is not null;
        Data.Abort();
        _closes = true;
    }

    /// <summary>The host has closed: sends <c>CLOSE</c>, and only refusals before it.</summary>
    internal void CloseToo()
    {
        _isCut = true;
        Data.AbortRest();
        _closes = true;
    }

    /// <summary>The connection has ended: nothing more is sent.</summary>
    internal void Stop()
    {
        _stopped = true;
        _left.TrySetResult();
    }

    /// <summary>Takes the next short message; null when there is none.</summary>
    internal Outgoing? TakeShort()
    {
        _isUrgent = false;
        return HasShort ? NextShort() : null;
    }

    /// <summary>Takes one packet of data; null when there is none.</summary>
    internal Outgoing? TakeData()
    {
        _isReady = false;
        return HasData ? Outgoing.Data(channel, _hostNumber, Data.Take()) : null;
    }

    /// <summary>Tells the send flow about work it does not know of. Call it after each change.</summary>
    internal void Signal()
    {
        if (!_isUrgent && HasShort)
        {
            _isUrgent = true;
            sender.AddUrgent(channel);
        }
        if (!_isReady && HasData)
        {
            _isReady = true;
            sender.AddReady(channel);
        }
    }

    private void Take(uint number, uint size, uint most)
    {
        if (most == 0)
        {
            throw new ProtocolException("The host opens a channel without room for data.");
        }
        _hostNumber = number;
        Data.Open(size, (int)Math.Min(most, Channel.MostData));
    }

    private Outgoing NextShort()
    {
        if (!OpenSent)
        {
            OpenSent = true;
            if (!_isAsked)
            {
                return Outgoing.Open(channel.Number, window.Size, type);
            }
            _isAsked = false;
            _isOpen = true;
            return Outgoing.Confirm(_hostNumber, channel.Number, window.Size);
        }
        // Before CLOSE: nothing may follow it.
        if (_refusals > 0)
        {
            _refusals--;
            return Outgoing.Signal(_hostNumber, MessageType.ChannelFailure);
        }
        if (_closes && (_isCut || !EndsInput))
        {
            _closed = true;
            _left.TrySetResult();
            return Outgoing.Signal(_hostNumber, MessageType.ChannelClose);
        }
        if (Requests.HasWork)
        {
            return Outgoing.Ask(_hostNumber, Requests.Take());
        }
        if (HasGrant)
        {
            return Outgoing.Grant(_hostNumber, window.TakeGrant());
        }
        _inputEnded = true;
        return Outgoing.Signal(_hostNumber, MessageType.ChannelEof);
    }
}
