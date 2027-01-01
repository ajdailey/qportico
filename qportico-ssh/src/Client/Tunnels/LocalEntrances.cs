using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Tunnels;

/// <summary>
/// Opens the addresses on this computer that a tunnel listens at: all of them or none. Another program could hold one
/// that is left out, and get what the user's programs send. Callable from any thread.
/// </summary>
/// <remarks>
/// Each address has a socket of its own, <c>0.0.0.0</c> and <c>::</c> too. The IPv4 part then works without IPv6, and
/// another program is noticed in each family as by a tunnel at that address alone.
/// </remarks>
/// <param name="log">Learns when IPv6 is left out.</param>
/// <param name="time">The clock.</param>
internal sealed class LocalEntrances(IClientLog log, TimeProvider time)
{
    /// <summary>The most addresses of a name.</summary>
    internal const int MostAddresses = 32;

    /// <summary>The time to look up a name.</summary>
    internal static readonly TimeSpan LookupLimit = TimeSpan.FromSeconds(10);

    /// <summary>The ports that are tried to find one free at every address.</summary>
    internal const int MostPorts = 20;

    /// <summary>Finds the addresses of a name.</summary>
    internal Func<string, CancellationToken, Task<IPAddress[]>> Resolve { get; init; } =
        Dns.GetHostAddressesAsync;

    /// <summary>Finds the addresses of this computer.</summary>
    /// <exception cref="NetworkInformationException">The system does not tell.</exception>
    internal Func<IEnumerable<IPAddress>> Own { get; init; } = FindOwn;

    /// <summary>Listens at one address.</summary>
    /// <exception cref="SocketException">The address cannot be used.</exception>
    internal Func<IPEndPoint, IEntrance> Listen { get; init; } =
        address => new LocalEntrance(address);

    /// <summary>See <see cref="OsTraits.HidesListeners"/>.</summary>
    internal bool HidesListeners { get; init; } = OsTraits.Current.HidesListeners;

    /// <summary>See <see cref="LocalEntrance.Probe"/>.</summary>
    internal Action<IPEndPoint> Probe { get; init; } = LocalEntrance.Probe;

    /// <summary>Opens the addresses.</summary>
    /// <param name="listen">See <see cref="ISshConnection.OpenLocalTunnelAsync"/>.</param>
    /// <param name="cancel">Ends the look-up.</param>
    /// <exception cref="SshException">An address cannot be used.</exception>
    internal async Task<IEntrance> OpenAsync(DnsEndPoint listen, CancellationToken cancel)
    {
        if (listen.Host == SshListen.Every)
        {
            return Open([IPAddress.Any, IPAddress.IPv6Any], listen.Port, canLackIPv6: true);
        }
        if (listen.Host.Equals(SshListen.Local, StringComparison.OrdinalIgnoreCase))
        {
            // Not looked up: a changed hosts file could widen it.
            return Open(
                [IPAddress.Loopback, IPAddress.IPv6Loopback],
                listen.Port,
                canLackIPv6: true
            );
        }
        var addresses = IPAddress.TryParse(listen.Host, out var address)
            ? [Plain(address)]
            : await FindAsync(listen.Host, cancel).ConfigureAwait(false);
        return Open(addresses, listen.Port, canLackIPv6: false);
    }

    private IEntrance Open(IReadOnlyList<IPAddress> addresses, int port, bool canLackIPv6)
    {
        for (var ports = 1; ; ports++)
        {
            try
            {
                return OpenOnce(addresses, port, canLackIPv6);
            }
            catch (SshException e)
                when (port == 0
                    && ports < MostPorts
                    && addresses.Count > 1
                    && e.InnerException
                        is SocketException
                        {
                            SocketErrorCode: SocketError.AddressAlreadyInUse
                                or SocketError.AccessDenied
                        }
                )
            {
                // The port was free at the first address, and another program has it at a later one.
            }
        }
    }

    private IEntrance OpenOnce(IReadOnlyList<IPAddress> addresses, int port, bool canLackIPv6)
    {
        var open = new List<IEntrance>();
        try
        {
            foreach (var address in addresses)
            {
                var next = new IPEndPoint(address, port);
                try
                {
                    open.Add(Listen(next));
                }
                catch (SocketException e)
                    when (canLackIPv6
                        && address.AddressFamily == AddressFamily.InterNetworkV6
                        && IsMissing(e.SocketErrorCode)
                    )
                {
                    log.Information(
                        $"This computer has no IPv6, so the tunnel listens at {open[0].Listening[0]} only"
                    );
                    continue;
                }
                catch (SocketException e)
                {
                    throw Unusable($"{next}: {e.Message}", e);
                }
                port = ((IPEndPoint)open[^1].Listening[0]).Port;
                if (HidesListeners && IsEvery(address))
                {
                    FindListeners(address.AddressFamily, port);
                }
            }
            return open is [var only] ? only : new JoinedEntrance(open);
        }
        catch
        {
            open.ForEach(each => each.Dispose());
            throw;
        }
    }

    /// <summary>Fails when another program listens at one address of this computer.</summary>
    private void FindListeners(AddressFamily family, int port)
    {
        foreach (var address in ReadOwn($"port {port}").Where(each => each.AddressFamily == family))
        {
            var part = new IPEndPoint(address, port);
            try
            {
                Probe(part);
            }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse)
            {
                throw Unusable($"{part}: {e.Message}", e);
            }
            catch (SocketException e)
            {
                // The address has gone, or the port is one below 1024, where macOS allows only a socket at all addresses.
                log.Information(
                    $"The system does not say whether another program listens at {part}: {e.Message}"
                );
            }
        }
    }

    /// <summary>
    /// Whether the system has no such address, so that no other program can have it either. An address in use or
    /// denied gives another error.
    /// </summary>
    private static bool IsMissing(SocketError error) =>
        error
            is SocketError.AddressFamilyNotSupported
                or SocketError.ProtocolFamilyNotSupported
                or SocketError.ProtocolNotSupported
                or SocketError.AddressNotAvailable;

    /// <summary>
    /// Looks up a name. DNS can answer anything, so each address must be one of this computer, and none may stand for
    /// all of them.
    /// </summary>
    private async Task<IReadOnlyList<IPAddress>> FindAsync(string name, CancellationToken cancel)
    {
        IPAddress[] answer;
        using var late = new CancellationTokenSource(LookupLimit, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(late.Token, cancel);
        try
        {
            // Some systems do not end a look-up that has started.
            answer = await Resolve(name, either.Token)
                .WaitAsync(either.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw Unusable($"{name}: no answer for {LookupLimit.TotalSeconds} s");
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            throw Unusable($"{name}: {e.Message}", e);
        }
        IPAddress[] addresses = [.. answer.Select(Plain).Distinct()];
        if (addresses.Length is 0 or > MostAddresses)
        {
            throw Unusable(
                $"{name} has {addresses.Length} addresses; a tunnel listens at 1 to {MostAddresses}"
            );
        }
        var own = ReadOwn(name).Select(WithoutZone).ToHashSet();
        foreach (var address in addresses)
        {
            if (WithoutZone(address) is var bare && IsEvery(bare))
            {
                throw Unusable(
                    $"{name} has the address {address}, which stands for every address of this computer"
                );
            }
            if (!IPAddress.IsLoopback(bare) && !own.Contains(bare))
            {
                throw Unusable($"{name} has the address {address}, which is not of this computer");
            }
        }
        return addresses;
    }

    private List<IPAddress> ReadOwn(string name)
    {
        try
        {
            return [.. Own()];
        }
        catch (NetworkInformationException e)
        {
            throw Unusable($"{name}: the addresses of this computer are not known: {e.Message}", e);
        }
    }

    private static IEnumerable<IPAddress> FindOwn() =>
        NetworkInterface
            .GetAllNetworkInterfaces()
            .SelectMany(each => each.GetIPProperties().UnicastAddresses)
            .Select(each => each.Address);

    private static bool IsEvery(IPAddress address) =>
        address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any);

    /// <summary>An IPv4 address in its own form: the sockets for IPv6 take no other.</summary>
    private static IPAddress Plain(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    /// <summary>The system does not give the network card everywhere.</summary>
    private static IPAddress WithoutZone(IPAddress address) => new(address.GetAddressBytes());

    private static SshException Unusable(string reason, Exception? cause = null) =>
        new(SshFailure.AddressUnavailable, reason, cause);
}
