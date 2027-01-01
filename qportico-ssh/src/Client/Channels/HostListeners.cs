using System.Net;
using System.Text;
using System.Threading.Channels;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// The addresses the host listens at for us (RFC 4254 Sec 7.1). It takes a connection only for one of them, and
/// only while the tunnel is open. Callable from any thread.
/// </summary>
internal sealed class HostListeners(GlobalRequests requests, IClientLog log, TimeProvider time)
{
    private readonly Lock _lock = new();
    private readonly List<HostListener> _open = [];

    /// <summary>
    /// The address the host has listened at, by port; null for a port with several. It outlives the tunnel: a
    /// connection to a closed one can still come, and must not reach the target of another.
    /// </summary>
    private readonly Dictionary<int, string?> _addresses = [];

    /// <summary>
    /// The requests without an answer, those given up included, and some the host has answered since. <see
    /// cref="GlobalRequests.MostWaiting"/> bounds those without an answer. None for port 0.
    /// </summary>
    private readonly List<(string Address, int Port, HostAnswer Answer)> _asked = [];

    /// <summary>Lets the host listen. A cancel makes it stop when it agrees later.</summary>
    /// <param name="address">The address, as the host understands it; empty for every address.</param>
    /// <param name="port">The port; 0 lets the host pick one.</param>
    /// <param name="channels">Marks the channels of the tunnel.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <exception cref="SshException">
    /// The host refused or gave no answer, an earlier request for the address has no answer yet, or the connection
    /// has ended.
    /// </exception>
    internal async Task<HostListener> ListenAsync(
        string address,
        int port,
        TunnelChannels channels,
        CancellationToken cancel
    )
    {
        if (Encoding.UTF8.GetByteCount(address) > WireLimits.Text)
        {
            throw new SshException(SshFailure.RequestRefused, "The address is too long.");
        }
        var answer = new HostAnswer();
        HostListener? listener = null;
        var isGivenUp = false;
        Register(address, port, answer);
        try
        {
            requests.Ask(Request("tcpip-forward", address, port, answer), OnAgreement);
        }
        catch
        {
            // It was not sent, so no answer comes.
            Unregister(answer);
            throw;
        }
        try
        {
            await answer.WaitAsync(time, cancel).ConfigureAwait(false);
            return listener!;
        }
        catch
        {
            lock (_lock)
            {
                isGivenUp = true;
            }
            listener?.Dispose();
            throw;
        }

        // In the receive flow: the first connection can be the host's next message.
        void OnAgreement(ReadOnlySpan<byte> payload)
        {
            var bound = port == 0 ? ForwardedConnection.ParseBoundPort(payload) : port;
            if (bound == 0)
            {
                throw new ProtocolException("The host does not say at which port it listens.");
            }
            lock (_lock)
            {
                Remember(address, bound);
                if (!isGivenUp)
                {
                    if (_open.Any(each => each.Port == bound && each.Address == address))
                    {
                        throw new ProtocolException("The host gives one address to two tunnels.");
                    }
                    listener = new HostListener(address, bound, Close)
                    {
                        Channels = channels,
                        Blocked = new BoundedLog(log, time, 1, Tunnel.WarningPause),
                    };
                    _open.Add(listener);
                    return;
                }
            }
            Stop(address, bound);
        }
    }

    /// <summary>
    /// Finds the listener of a connection. Some hosts name the address in another way than we did, so the port is
    /// enough when the host has never listened at it for another address of ours. Each tunnel that could be meant logs
    /// the first refusal.
    /// </summary>
    /// <returns>The listener; null when we did not ask for the address, or have closed it.</returns>
    internal HostListener? Find(string address, int port)
    {
        List<HostListener> untold;
        lock (_lock)
        {
            var atPort = _open.FindAll(each => each.Port == port);
            if (atPort.Find(each => each.Address == address) is { } exact)
            {
                return exact;
            }
            if (atPort.Count == 1 && _addresses.GetValueOrDefault(port) is not null)
            {
                return atPort[0];
            }
            untold = atPort.FindAll(each => !each.HasToldRefusal);
            untold.ForEach(each => each.HasToldRefusal = true);
        }
        foreach (var each in untold)
        {
            log.Warning(
                $"The tunnel at {ShownText.Of($"{each.Listening[0]}")} refused a connection that the host "
                    + $"names {ShownText.Of($"{address}:{port}")}: this port has had another address too, so its "
                    + "tunnel is not certain. Further ones are not logged"
            );
        }
        return null;
    }

    private void Remember(string address, int port) =>
        _addresses[port] =
            !_addresses.TryGetValue(port, out var earlier) || earlier == address ? address : null;

    /// <summary>
    /// Notes a request, unless another one for the address has no answer. That one can be given up, now or later, and
    /// the host gets its stop only after it has agreed: the stop would end the tunnel of the second request.
    /// </summary>
    private void Register(string address, int port, HostAnswer answer)
    {
        if (port == 0)
        {
            // The host picks another port for each.
            return;
        }
        lock (_lock)
        {
            _asked.RemoveAll(each => each.Answer.HasCome);
            if (_asked.Exists(each => each.Port == port && each.Address == address))
            {
                throw new SshException(
                    SshFailure.RequestRefused,
                    "The host has not answered an earlier request to listen at this address yet."
                );
            }
            _asked.Add((address, port, answer));
        }
    }

    private void Unregister(HostAnswer answer)
    {
        lock (_lock)
        {
            _asked.RemoveAll(each => each.Answer == answer);
        }
    }

    private void Close(HostListener listener)
    {
        lock (_lock)
        {
            _open.Remove(listener);
        }
        Stop(listener.Address, listener.Port);
    }

    /// <summary>
    /// Without a reply: nobody would wait for it. The host reads it before a later request for the same address.
    /// </summary>
    private void Stop(string address, int port) =>
        requests.Tell(Request("cancel-tcpip-forward", address, port, null));

    private static OwnRequest Request(string type, string address, int port, HostAnswer? answer) =>
        new(
            type,
            OwnRequest.Encode((address, port), static (ref writer, at) =>
                ForwardedConnection.WriteAddress(ref writer, at.address, at.port)
            ),
            answer
        );
}

/// <summary>An address at which the host listens for us.</summary>
/// <param name="address">The address as we asked for it.</param>
/// <param name="port">The port in use.</param>
/// <param name="close">Tells the host to stop.</param>
internal sealed class HostListener(string address, int port, Action<HostListener> close) : IEntrance
{
    /// <summary>The channels that wait for the tunnel; <see cref="ChannelTable.MostAsked"/> bounds them.</summary>
    private readonly Channel<Channel> _waiting =
        System.Threading.Channels.Channel.CreateUnbounded<Channel>();

    private int _disposed;

    internal string Address => address;

    internal int Port => port;

    /// <summary>Marks the channels of the tunnel.</summary>
    internal required TunnelChannels Channels { get; init; }

    /// <summary>Takes the warnings of <see cref="WarnBlocked"/>, which the host can cause without end.</summary>
    internal required BoundedLog Blocked { private get; init; }

    /// <summary>Whether the log has a refusal of <see cref="HostListeners.Find"/>, which guards it.</summary>
    internal bool HasToldRefusal { get; set; }

    public IReadOnlyList<EndPoint> Listening { get; } = [EveryAddress.Shown(address, port)];

    /// <summary>Says why the tunnel opens no more connections for now.</summary>
    internal void WarnBlocked(string reason) =>
        Blocked.Warning(
            $"The tunnel at {ShownText.Of($"{Listening[0]}")} refuses connections: {reason}"
        );

    /// <summary>The host has a connection. Called by the receive flow, which it does not hold up.</summary>
    internal void Offer(Channel channel)
    {
        if (!_waiting.Writer.TryWrite(channel))
        {
            channel.Refuse(ChannelOpenFailure.Prohibited);
        }
    }

    public async Task<Link> AcceptAsync(CancellationToken cancel) =>
        new ChannelLink(await _waiting.Reader.ReadAsync(cancel).ConfigureAwait(false));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        close(this);
        _waiting.Writer.Complete();
        while (_waiting.Reader.TryRead(out var channel))
        {
            channel.Refuse(ChannelOpenFailure.Prohibited);
        }
    }
}
