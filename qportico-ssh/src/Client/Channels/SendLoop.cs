using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// The send flow. It takes the goodbye first, then answers and other short messages, then one packet of
/// data from each ready channel in turn, so no channel holds up another. No caller waits for it here:
/// what a channel has to send stays in the channel.
/// </summary>
/// <param name="link">Sends the messages.</param>
internal sealed class SendLoop(MessageLink link)
{
    /// <summary>The answers a host can have waiting. More have a host that asks and does not read.</summary>
    internal const int MostAnswers = 1_024;

    private readonly Lock _lock = new();
    private readonly Wakeup _work = new();
    private readonly Queue<Outgoing> _messages = [];

    /// <summary>The channels with something short to send, each at most once.</summary>
    private readonly Queue<Channel> _urgent = [];

    /// <summary>The channels with data and a window for it, each at most once.</summary>
    private readonly Queue<Channel> _ready = [];

    private readonly TaskCompletionSource _ended = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    private int _answers;
    private bool _saysGoodbye;
    private volatile bool _stopped;

    /// <summary>Ends when the loop has.</summary>
    internal Task Ended => _ended.Task;

    /// <summary>Sends until the goodbye is out, <see cref="Stop"/> is called, or the link fails.</summary>
    internal async Task RunAsync()
    {
        try
        {
            while (!_stopped)
            {
                if (!TryTake(out var message))
                {
                    await _work.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                    continue;
                }
                var isOut = false;
                try
                {
                    // Without a token: only the end of the connection ends a message that is under way.
                    await link.SendAsync(message, Outgoing.Write, CancellationToken.None)
                        .ConfigureAwait(false);
                    isOut = true;
                }
                finally
                {
                    message.Source?.Sent(isOut);
                }
                if (message.Type == MessageType.Disconnect)
                {
                    return;
                }
            }
        }
        finally
        {
            _ended.TrySetResult();
        }
    }

    /// <summary>Sends <c>DISCONNECT</c> next, and nothing after it.</summary>
    internal void SayGoodbye()
    {
        lock (_lock)
        {
            _saysGoodbye = true;
        }
        _work.Set();
    }

    /// <summary>Ends the loop when it waits for work. Close the link to end it in a message.</summary>
    internal void Stop()
    {
        _stopped = true;
        _work.Set();
    }

    /// <summary>Sends a short message of ours. The caller bounds how many wait.</summary>
    internal void Add(in Outgoing message)
    {
        lock (_lock)
        {
            _messages.Enqueue(message);
        }
        _work.Set();
    }

    /// <summary>Sends an answer to the host.</summary>
    /// <exception cref="ProtocolException">Too many wait.</exception>
    internal void Answer(in Outgoing answer)
    {
        CountAnswer();
        Add(answer);
    }

    /// <summary>Counts an answer that a channel keeps and sends itself.</summary>
    /// <exception cref="ProtocolException">Too many wait.</exception>
    internal void CountAnswer()
    {
        lock (_lock)
        {
            if (_answers == MostAnswers)
            {
                throw new ProtocolException("The host asks without taking the answers.");
            }
            _answers++;
        }
    }

    /// <summary>A channel has something short to send. It calls once until it was asked.</summary>
    internal void AddUrgent(Channel channel)
    {
        lock (_lock)
        {
            _urgent.Enqueue(channel);
        }
        _work.Set();
    }

    /// <summary>A channel has data to send. It calls once until it was asked.</summary>
    internal void AddReady(Channel channel)
    {
        lock (_lock)
        {
            _ready.Enqueue(channel);
        }
        _work.Set();
    }

    private bool TryTake(out Outgoing message)
    {
        while (true)
        {
            Channel? channel;
            bool urgent;
            lock (_lock)
            {
                if (_saysGoodbye)
                {
                    message = new Outgoing { Type = MessageType.Disconnect };
                    return true;
                }
                if (_messages.TryDequeue(out message))
                {
                    _answers -= message.IsAnswer ? 1 : 0;
                    return true;
                }
                urgent = _urgent.TryDequeue(out channel);
                if (!urgent && !_ready.TryDequeue(out channel))
                {
                    return false;
                }
            }
            // Outside the lock: a channel calls this class while it holds its own.
            if ((urgent ? channel!.TakeShort() : channel!.TakeData()) is { } taken)
            {
                message = taken;
                if (message.IsAnswer)
                {
                    lock (_lock)
                    {
                        _answers--;
                    }
                }
                return true;
            }
        }
    }
}
