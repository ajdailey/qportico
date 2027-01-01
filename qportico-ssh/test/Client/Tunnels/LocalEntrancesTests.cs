using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Tunnels;

/// <summary>Where a tunnel listens for each text a user can write. No test asks DNS or opens a socket.</summary>
public sealed class LocalEntrancesTests
{
    private const string _name = "mock.example";

    private readonly TestLog _log = new();
    private readonly ManualTime _time = new();
    private readonly List<FakeEntrance> _open = [];
    private readonly List<string> _asked = [];

    /// <summary>What the system says about an address; null when it can be used.</summary>
    private Func<IPEndPoint, SocketError?> _refuse = _ => null;

    private bool _hides;

    /// <summary>What a probe of one address says; null when nobody listens there.</summary>
    private Func<IPEndPoint, SocketError?> _listener = _ => null;

    /// <summary>The port the system gives for port 0.</summary>
    private int _nextPort = 5_000;

    [Theory]
    [InlineData("localhost", "127.0.0.1:80 [::1]:80")]
    [InlineData("LocalHost", "127.0.0.1:80 [::1]:80")]
    [InlineData("*", "0.0.0.0:80 [::]:80")]
    [InlineData("192.0.2.1", "192.0.2.1:80")]
    [InlineData("0.0.0.0", "0.0.0.0:80")]
    [InlineData("::", "[::]:80")]
    [InlineData("::1", "[::1]:80")]
    [InlineData("::ffff:192.0.2.1", "192.0.2.1:80")]
    public async Task What_is_no_name_is_not_looked_up(string host, string addresses)
    {
        using var entrance = await OpenAsync(host, "203.0.113.9");

        Assert.Equal(addresses.Split(' '), entrance.Listening.Select(each => $"{each}"));
        Assert.Empty(_asked);
    }

    [Theory]
    [InlineData("127.0.1.1", "127.0.1.1:80")]
    [InlineData("192.0.2.1", "192.0.2.1:80")]
    [InlineData("::ffff:192.0.2.1 192.0.2.1", "192.0.2.1:80")]
    [InlineData("192.0.2.1 2001:db8::1 ::1", "192.0.2.1:80 [2001:db8::1]:80 [::1]:80")]
    [InlineData("fe80::1%3", "[fe80::1%3]:80")]
    public async Task A_name_stands_for_all_its_addresses(string answer, string addresses)
    {
        using var entrance = await OpenAsync(_name, answer);

        Assert.Equal(addresses.Split(' '), entrance.Listening.Select(each => $"{each}"));
        Assert.Equal([_name], _asked);
    }

    /// <summary>DNS must not widen what the user wrote, nor leave a part of it out.</summary>
    [Theory]
    [InlineData("203.0.113.9", "not of this computer")]
    [InlineData("192.0.2.1 203.0.113.9", "not of this computer")]
    [InlineData("2001:db8::9", "not of this computer")]
    [InlineData("0.0.0.0", "every address")]
    [InlineData("::", "every address")]
    [InlineData("::%3", "every address")]
    [InlineData("::ffff:0.0.0.0", "every address")]
    [InlineData("192.0.2.1 0.0.0.0", "every address")]
    [InlineData("", "0 addresses")]
    public async Task An_answer_that_is_not_this_computer_fails(string answer, string reason)
    {
        var e = await UnusableAsync(_name, answer);

        Assert.Contains(reason, e.Message, StringComparison.Ordinal);
        Assert.Contains(_name, e.Message, StringComparison.Ordinal);
        Assert.Empty(_open);
    }

    [Theory]
    [InlineData(LocalEntrances.MostAddresses, true)]
    [InlineData(LocalEntrances.MostAddresses + 1, false)]
    public async Task A_name_has_a_limited_number_of_addresses(int count, bool opens)
    {
        var answer = string.Join(' ', Enumerable.Range(1, count).Select(each => $"127.0.0.{each}"));
        if (opens)
        {
            using var entrance = await OpenAsync(_name, answer);
            Assert.Equal(count, entrance.Listening.Count);
            return;
        }

        Assert.Contains(
            $"{count} addresses",
            (await UnusableAsync(_name, answer)).Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task A_name_the_system_does_not_know_fails()
    {
        var entrances = Create((_, _) => throw new SocketException((int)SocketError.HostNotFound));

        await UnusableAsync(entrances, _name);
    }

    [Fact]
    public async Task Without_the_addresses_of_this_computer_a_name_fails()
    {
        var entrances = new LocalEntrances(_log, _time)
        {
            Resolve = (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback]),
            Own = () => throw new NetworkInformationException(5),
            Listen = Listen,
        };

        await UnusableAsync(entrances, _name);
    }

    /// <summary>The look-up of some systems goes on after a cancel.</summary>
    [Fact]
    public async Task A_slow_look_up_can_be_canceled()
    {
        using var cancel = new CancellationTokenSource();
        var opening = Create((_, _) => new TaskCompletionSource<IPAddress[]>().Task)
            .OpenAsync(new DnsEndPoint(_name, 80), cancel.Token);
        Assert.False(opening.IsCompleted);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening.Bounded());
        Assert.Empty(_open);
    }

    [Fact]
    public async Task A_look_up_without_an_answer_ends()
    {
        var opening = Create((_, _) => new TaskCompletionSource<IPAddress[]>().Task)
            .OpenAsync(new DnsEndPoint(_name, 80), CancellationToken.None);

        _time.Advance(LocalEntrances.LookupLimit);

        var e = await Assert.ThrowsAsync<SshException>(() => opening.Bounded());
        Assert.Equal(SshFailure.AddressUnavailable, e.Failure);
    }

    /// <summary>Another program there would get what the user's programs send.</summary>
    [Theory]
    [InlineData("localhost", "127.0.0.1", SocketError.AddressAlreadyInUse)]
    [InlineData("localhost", "::1", SocketError.AddressAlreadyInUse)]
    [InlineData("localhost", "::1", SocketError.AccessDenied)]
    [InlineData("localhost", "127.0.0.1", SocketError.AddressNotAvailable)]
    [InlineData("*", "0.0.0.0", SocketError.AddressAlreadyInUse)]
    [InlineData("*", "::", SocketError.AddressAlreadyInUse)]
    [InlineData(_name, "2001:db8::1", SocketError.AddressNotAvailable)]
    [InlineData(_name, "2001:db8::1", SocketError.AddressFamilyNotSupported)]
    [InlineData("::1", "::1", SocketError.AddressFamilyNotSupported)]
    public async Task An_address_that_fails_fails_all(string host, string bad, SocketError error)
    {
        _refuse = address => address.Address.Equals(IPAddress.Parse(bad)) ? error : null;

        var e = await UnusableAsync(host, "192.0.2.1 2001:db8::1");

        Assert.Contains(bad, e.Message, StringComparison.Ordinal);
        // The user's port is not tried again.
        Assert.InRange(_open.Count, 0, 1);
        Assert.All(_open, each => Assert.True(each.IsDisposed));
    }

    [Theory]
    [InlineData("localhost", "127.0.0.1:80", SocketError.AddressFamilyNotSupported)]
    [InlineData("localhost", "127.0.0.1:80", SocketError.AddressNotAvailable)]
    [InlineData("*", "0.0.0.0:80", SocketError.ProtocolNotSupported)]
    [InlineData("*", "0.0.0.0:80", SocketError.ProtocolFamilyNotSupported)]
    public async Task Without_IPv6_the_IPv4_address_is_enough(
        string host,
        string address,
        SocketError error
    )
    {
        _refuse = each => each.AddressFamily == AddressFamily.InterNetworkV6 ? error : null;

        using var entrance = await OpenAsync(host);

        Assert.Equal([address], entrance.Listening.Select(each => $"{each}"));
        Assert.Contains(_log.Lines, line => line.Contains("no IPv6", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(SocketError.AddressAlreadyInUse)]
    [InlineData(SocketError.AccessDenied)]
    public async Task Port_0_is_one_that_is_free_at_every_address(SocketError error)
    {
        _refuse = each => each.ToString() is "[::1]:5000" or "[::1]:5001" ? error : null;

        using var entrance = await OpenAsync("localhost", port: 0);

        Assert.Equal(
            ["127.0.0.1:5002", "[::1]:5002"],
            entrance.Listening.Select(each => $"{each}")
        );
        Assert.Equal([true, true, false, false], _open.Select(each => each.IsDisposed));
    }

    [Fact]
    public async Task The_search_for_a_free_port_ends()
    {
        _refuse = each =>
            each.AddressFamily == AddressFamily.InterNetworkV6
                ? SocketError.AddressAlreadyInUse
                : null;

        await UnusableAsync("localhost", port: 0);

        Assert.Equal(LocalEntrances.MostPorts, _open.Count);
        Assert.All(_open, each => Assert.True(each.IsDisposed));
    }

    /// <summary>On macOS the socket at all addresses opens beside another program at one of them.</summary>
    [Theory]
    [InlineData("*", "192.0.2.1", false)]
    [InlineData("*", "2001:db8::1", false)]
    [InlineData("*", "fe80::1%2", false)]
    [InlineData("0.0.0.0", "192.0.2.1", false)]
    [InlineData("0.0.0.0", "2001:db8::1", true)]
    [InlineData("::", "2001:db8::1", false)]
    [InlineData("::", "192.0.2.1", true)]
    [InlineData("localhost", "192.0.2.1", true)]
    public async Task A_hidden_listener_fails_a_tunnel_at_all_addresses(
        string host,
        string used,
        bool opens
    )
    {
        _hides = true;
        _listener = part => $"{part.Address}" == used ? SocketError.AddressAlreadyInUse : null;
        if (opens)
        {
            using var entrance = await OpenAsync(host);
            return;
        }

        var e = await UnusableAsync(host);

        Assert.Contains(used, e.Message, StringComparison.Ordinal);
        Assert.All(_open, each => Assert.True(each.IsDisposed));
    }

    [Fact]
    public async Task Port_0_avoids_a_hidden_listener()
    {
        _hides = true;
        _listener = part =>
            part.ToString() == "192.0.2.1:5000" ? SocketError.AddressAlreadyInUse : null;

        using var entrance = await OpenAsync("*", port: 0);

        Assert.Equal(["0.0.0.0:5001", "[::]:5001"], entrance.Listening.Select(each => $"{each}"));
    }

    /// <summary>One that has gone since, or a port the account may not use at one address.</summary>
    [Theory]
    [InlineData(SocketError.AddressNotAvailable)]
    [InlineData(SocketError.AccessDenied)]
    public async Task An_address_that_cannot_be_asked_does_not_fail_the_tunnel(SocketError error)
    {
        _hides = true;
        _listener = _ => error;

        using var entrance = await OpenAsync("*");

        Assert.Equal(2, entrance.Listening.Count);
        Assert.Contains(_log.Lines, line =>
            line.Contains("does not say", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task Where_the_system_refuses_by_itself_nothing_is_probed()
    {
        _listener = _ => SocketError.AddressAlreadyInUse;

        using var entrance = await OpenAsync("*");

        Assert.Equal(2, entrance.Listening.Count);
    }

    private Task<IEntrance> OpenAsync(string host, string answer = "", int port = 80) =>
        Create(answer).OpenAsync(new DnsEndPoint(host, port), CancellationToken.None).Bounded();

    private Task<SshException> UnusableAsync(string host, string answer = "", int port = 80) =>
        UnusableAsync(Create(answer), host, port);

    private static async Task<SshException> UnusableAsync(
        LocalEntrances entrances,
        string host,
        int port = 80
    )
    {
        var e = await Assert.ThrowsAsync<SshException>(() =>
            entrances.OpenAsync(new DnsEndPoint(host, port), CancellationToken.None).Bounded()
        );
        Assert.Equal(SshFailure.AddressUnavailable, e.Failure);
        return e;
    }

    private LocalEntrances Create(string answer) =>
        Create(
            (name, _) =>
            {
                _asked.Add(name);
                return Task.FromResult<IPAddress[]>([
                    .. answer
                        .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Select(IPAddress.Parse),
                ]);
            }
        );

    private LocalEntrances Create(Func<string, CancellationToken, Task<IPAddress[]>> resolve) =>
        new(_log, _time)
        {
            Resolve = resolve,
            // The zone of a network card can differ from the one in an answer.
            Own = () =>
                [
                    IPAddress.Parse("192.0.2.1"),
                    IPAddress.Parse("2001:db8::1"),
                    IPAddress.Parse("fe80::1%2"),
                ],
            Listen = Listen,
            HidesListeners = _hides,
            Probe = part =>
            {
                if (_listener(part) is { } error)
                {
                    throw new SocketException((int)error);
                }
            },
        };

    private FakeEntrance Listen(IPEndPoint address)
    {
        var bound = new IPEndPoint(address.Address, address.Port == 0 ? _nextPort++ : address.Port);
        if (_refuse(bound) is { } error)
        {
            throw new SocketException((int)error);
        }
        var entrance = new FakeEntrance(bound);
        _open.Add(entrance);
        return entrance;
    }
}
