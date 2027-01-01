using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>The channels of a connection by our numbers. A number is used once. Callable from any thread.</summary>
/// <param name="sender">Sends the messages of the channels.</param>
internal sealed class ChannelTable(SendLoop sender)
{
    /// <summary>The programs open at once. A tunnel bounds its own channels.</summary>
    internal const int MostOpen = 256;

    /// <summary>
    /// The open channels of programs and the agent that we have closed and the host has not. Only a host that never
    /// does reaches it, and the connection ends.
    /// </summary>
    internal const int MostClosing = 4_096;

    /// <summary>
    /// The sessions we have given up before the host has answered. No more are opened, and the connection stays.
    /// </summary>
    internal const int MostUnanswered = 4_096;

    /// <summary>
    /// The channels of all tunnels that we have given up and the host still holds, past the bound of each in <see
    /// cref="TunnelChannels"/>. A host does nothing wrong when it connects to a silent address for longer than we wait,
    /// or keeps a channel for a target that does not take its data. So no more are opened, and the connection stays.
    /// </summary>
    internal const int MostHeld = 4_096;

    /// <summary>The channels the host has asked for that wait for our answer, of one tunnel and of the agent.</summary>
    internal const int MostAsked = 64;

    private readonly Lock _lock = new();
    private readonly Dictionary<uint, Channel> _channels = [];
    private uint _next;
    private SshException? _ended;

    /// <summary>The channels it knows.</summary>
    internal int Count
    {
        get
        {
            lock (_lock)
            {
                return _channels.Count;
            }
        }
    }

    /// <summary>Makes a channel and asks the host to open it.</summary>
    /// <param name="window">The data the host can send ahead of the reader.</param>
    /// <param name="onRequest">Takes the host's requests about it; null for none.</param>
    /// <param name="type">What to open; null for a session.</param>
    /// <param name="tunnel">The tunnel it is for; null for a session.</param>
    /// <exception cref="SshException">Too many are open or without an answer, or the connection has ended.</exception>
    /// <exception cref="ProtocolException">The host leaves too many open that we have closed; not for a tunnel.</exception>
    /// <exception cref="TunnelBlockedException">The host still holds too many of tunnels.</exception>
    internal Channel Open(
        int window,
        HostRequest? onRequest,
        OwnRequest? type = null,
        TunnelChannels? tunnel = null
    )
    {
        Channel channel;
        lock (_lock)
        {
            if (_ended is not null)
            {
                throw _ended.Copy();
            }
            var open = _channels.Values.Count(each => each.IsSession && !each.Closes);
            if (type is null && open >= MostOpen)
            {
                throw new SshException(SshFailure.RequestRefused, $"{open} programs are open.");
            }
            if (tunnel is not null)
            {
                if (HeldTooMany(tunnel) is { } held)
                {
                    throw new TunnelBlockedException(held);
                }
            }
            else if (
                _channels.Values.Count(each => each.Tunnel is null && each.IsUnanswered)
                >= MostUnanswered
            )
            {
                throw new SshException(
                    SshFailure.RequestRefused,
                    "The host leaves too many requests for a channel without an answer."
                );
            }
            channel = Add(window, onRequest, type, tunnel);
        }
        channel.Open();
        return channel;
    }

    /// <summary>
    /// Tells whether the host holds so many channels we have given up that the tunnel must open no more: too many of
    /// this tunnel, or of all.
    /// </summary>
    /// <returns>Their number; null when there is room.</returns>
    internal int? HeldTooMany(TunnelChannels tunnel)
    {
        lock (_lock)
        {
            var (own, all) = (0, 0);
            foreach (var channel in _channels.Values)
            {
                if (channel.Tunnel is not null && channel.Closes)
                {
                    all++;
                    own += channel.Tunnel == tunnel ? 1 : 0;
                }
            }
            return own >= tunnel.MostHeld ? own
                : all >= MostHeld ? all
                : null;
        }
    }

    /// <summary>
    /// Whether <see cref="MostAsked"/> channels of the tunnel wait for our answer, so that <see cref="Ask"/> gives no
    /// more.
    /// </summary>
    /// <param name="tunnel">The tunnel; null for the agent.</param>
    internal bool HasAskedTooMany(TunnelChannels? tunnel)
    {
        lock (_lock)
        {
            return _channels.Values.Count(each => each.IsAsked && each.Tunnel == tunnel)
                >= MostAsked;
        }
    }

    /// <summary>
    /// Makes a channel the host has asked for. It opens with <see cref="Channel.Accept"/>, and disposing it before
    /// that refuses it. The caller has counted the answer, and has asked <see cref="HeldTooMany"/> for a tunnel.
    /// </summary>
    /// <param name="message">The host's request.</param>
    /// <param name="window">The data the host can send ahead of the reader.</param>
    /// <param name="tunnel">The tunnel it is for; null for the agent.</param>
    /// <returns>The channel; null when too many wait for an answer or the connection has ended.</returns>
    /// <exception cref="ProtocolException">The host leaves too many open that we have closed; not for a tunnel.</exception>
    internal Channel? Ask(in ChannelOpen message, int window, TunnelChannels? tunnel)
    {
        Channel channel;
        lock (_lock)
        {
            if (_ended is not null || HasAskedTooMany(tunnel))
            {
                return null;
            }
            channel = Add(window, null, null, tunnel);
        }
        // Only the receive flow asks, so none of the next ones is counted before this.
        channel.Ask(message);
        return channel;
    }

    private Channel Add(
        int window,
        HostRequest? onRequest,
        OwnRequest? type,
        TunnelChannels? tunnel
    )
    {
        if (
            tunnel is null
            && _channels.Values.Count(each =>
                each.Tunnel is null && each.Closes && !each.IsUnanswered
            ) >= MostClosing
        )
        {
            throw new ProtocolException("The host does not close its channels.");
        }
        if (_next == uint.MaxValue)
        {
            throw new SshException(SshFailure.RequestRefused, "All channel numbers are used.");
        }
        var channel = new Channel(_next++, new ReceiveWindow(window), this, sender, onRequest, type)
        {
            Tunnel = tunnel,
        };
        _channels.Add(channel.Number, channel);
        return channel;
    }

    /// <summary>Finds the channel of a message of the host.</summary>
    /// <exception cref="ProtocolException">There is none, or it is closed on both sides.</exception>
    internal Channel Find(uint number)
    {
        lock (_lock)
        {
            return _channels.TryGetValue(number, out var channel)
                ? channel
                : throw new ProtocolException($"The host uses channel {number}, which is unknown.");
        }
    }

    /// <summary>Forgets a channel: it is closed on both sides, or was never opened.</summary>
    internal void Remove(uint number)
    {
        lock (_lock)
        {
            _channels.Remove(number);
        }
    }

    /// <summary>
    /// Ends every channel, and refuses new ones. The numbers stay known, because the host can still be
    /// sending.
    /// </summary>
    internal void End(SshException reason)
    {
        Channel[] channels;
        lock (_lock)
        {
            _ended = reason;
            channels = [.. _channels.Values];
        }
        foreach (var channel in channels)
        {
            channel.Lose(reason);
        }
    }
}
