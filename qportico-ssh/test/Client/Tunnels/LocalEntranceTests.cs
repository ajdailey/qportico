using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Tunnels;

/// <summary>How the host is told who connected.</summary>
public sealed class LocalEntranceTests
{
    private const int _gone = 25;

    [Fact]
    public async Task Clients_that_reset_before_they_are_accepted_do_not_fail_it()
    {
        using var entrance = new LocalEntrance(new IPEndPoint(IPAddress.Loopback, 0));
        var address = (IPEndPoint)entrance.Listening[0];
        for (var i = 0; i < _gone; i++)
        {
            using var client = new Socket(SocketType.Stream, ProtocolType.Tcp);
            await client.ConnectAsync(address, CancellationToken.None).AsTask().Bounded();
            client.LingerState = new LingerOption(true, 0);
        }
        using var last = new Socket(SocketType.Stream, ProtocolType.Tcp);
        await last.ConnectAsync(address, CancellationToken.None).AsTask().Bounded();
        var origin = LocalEntrance.ShownOrigin((IPEndPoint)last.LocalEndPoint!);

        // Some systems hand over a client that has gone, and its reads then fail.
        for (var i = 0; i <= _gone; i++)
        {
            using var link = await entrance.AcceptAsync(CancellationToken.None).Bounded();
            if (origin.Equals(link.Origin))
            {
                return;
            }
        }
        Assert.Fail("The last client was not accepted.");
    }

    /// <summary>
    /// Windows would give another program one address of a tunnel that listens at all of them. macOS does so for a
    /// program of the same account, see the next test.
    /// </summary>
    [Theory]
    [InlineData("0.0.0.0", false)]
    [InlineData("0.0.0.0", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("127.0.0.1", true)]
    [InlineData("::", false)]
    [InlineData("::", true)]
    [InlineData("::1", false)]
    [InlineData("::1", true)]
    public void Nobody_else_can_listen_at_a_part_of_its_address(string tunnel, bool insists)
    {
        var isEvery = tunnel is "0.0.0.0" or "::";
        var isIPv6 = tunnel.Contains(':', StringComparison.Ordinal);
        if (isIPv6)
        {
            IPv6.SkipWhereMissing();
        }
        Assert.SkipWhen(
            OperatingSystem.IsMacOS() && isEvery,
            "macOS gives a program of the same account one of the addresses."
        );
        Assert.SkipWhen(
            OperatingSystem.IsWindows()
                && isEvery
                && Environment.GetEnvironmentVariable("QPORTICO_TEST_ALL_ADDRESSES") != "1",
            "Windows would ask to add a firewall rule. Set QPORTICO_TEST_ALL_ADDRESSES=1 to run it."
        );
        using var entrance = new LocalEntrance(new IPEndPoint(IPAddress.Parse(tunnel), 0));
        var port = ((IPEndPoint)entrance.Listening[0]).Port;
        var part = isIPv6 ? IPAddress.IPv6Loopback : IPAddress.Loopback;
        using var other = new Socket(part.AddressFamily, SocketType.Stream, ProtocolType.Tcp);

        if (insists)
        {
            other.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        }

        Assert.Throws<SocketException>(() =>
        {
            other.Bind(new IPEndPoint(part, port));
            other.Listen();
        });
    }

    /// <summary>A known limit, which the README and the user guide state. A failure here means that it is gone.</summary>
    [Theory]
    [InlineData("0.0.0.0", "127.0.0.1")]
    [InlineData("::", "::1")]
    public async Task On_macOS_a_program_of_the_account_can_take_one_of_all_addresses(
        string tunnel,
        string part
    )
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Other systems refuse the second program.");
        using var entrance = new LocalEntrance(new IPEndPoint(IPAddress.Parse(tunnel), 0));
        var address = new IPEndPoint(
            IPAddress.Parse(part),
            ((IPEndPoint)entrance.Listening[0]).Port
        );
        using var other = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        other.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        other.Bind(address);
        other.Listen();
        using var client = new Socket(SocketType.Stream, ProtocolType.Tcp);

        await client.ConnectAsync(address, CancellationToken.None).AsTask().Bounded();

        using var taken = await other.AcceptAsync(CancellationToken.None).AsTask().Bounded();
        Assert.Equal(
            ((IPEndPoint)client.LocalEndPoint!).Port,
            ((IPEndPoint)taken.RemoteEndPoint!).Port
        );
    }

    /// <summary>
    /// A client comes while the address closes. Whoever has its connection then must close it, or the client waits
    /// without an end. Only some rounds meet that moment.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_client_that_comes_at_the_end_is_not_left_waiting(bool cancels)
    {
        for (var round = 0; round < 300; round++)
        {
            using var stop = new CancellationTokenSource();
            using var client = new TcpClient(AddressFamily.InterNetwork);
            var entrance = new LocalEntrance(new IPEndPoint(IPAddress.Loopback, 0));
            Task<Link> accept;
            Task connect;
            try
            {
                accept = entrance.AcceptAsync(stop.Token);
                connect = client
                    .ConnectAsync((IPEndPoint)entrance.Listening[0], CancellationToken.None)
                    .AsTask();
                if (cancels)
                {
                    await stop.CancelAsync();
                }
            }
            finally
            {
                entrance.Dispose();
            }
            if (await Record.ExceptionAsync(() => accept.Bounded()) is null)
            {
                (await accept).Dispose();
            }

            if (await Record.ExceptionAsync(() => connect.Bounded()) is not SocketException)
            {
                await TunnelClient.EndedAsync(client);
            }
        }
    }

    [Fact]
    public void A_socket_without_a_client_is_closed_and_no_link()
    {
        using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);

        using var link = LocalEntrance.Open(socket);

        Assert.Null(link);
        Assert.True(socket.SafeHandle.IsClosed);
    }

    [Theory]
    [InlineData("192.0.2.1", "192.0.2.1")]
    [InlineData("::ffff:192.0.2.1", "192.0.2.1")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("fe80::1%7", "fe80::1")]
    public void An_address_is_shown_without_what_only_this_computer_knows(
        string address,
        string shown
    )
    {
        var origin = LocalEntrance.ShownOrigin(new IPEndPoint(IPAddress.Parse(address), 9));

        Assert.Equal((shown, 9), ($"{origin.Address}", origin.Port));
    }

    /// <summary>
    /// A program that is starting has a copy of the handle until its own code runs. The test's copy stays all the time.
    /// </summary>
    [Fact]
    public async Task A_copy_of_its_handle_does_not_keep_the_port()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux starts a program with a copy.");
        using var entrance = new LocalEntrance(new IPEndPoint(IPAddress.Loopback, 0));
        var address = (IPEndPoint)entrance.Listening[0];
        var accept = entrance.AcceptAsync(CancellationToken.None);
        using var probe = new Socket(SocketType.Stream, ProtocolType.Tcp);
        await probe.ConnectAsync(address, CancellationToken.None).AsTask().Bounded();
        using var link = await accept.Bounded();
        var next = entrance.AcceptAsync(CancellationToken.None);

        using var copy = new SafeFileHandle(Duplicate(HandleOf(entrance)), ownsHandle: true);
        Assert.False(copy.IsInvalid);
        entrance.Dispose();

        await Assert.ThrowsAnyAsync<ObjectDisposedException>(() => next.Bounded());
        using var again = new LocalEntrance(address);
        Assert.Equal([address], again.Listening);
    }

    private static int HandleOf(LocalEntrance entrance) => (int)SocketOf(entrance).Handle;

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_socket")]
    private static extern ref Socket SocketOf(LocalEntrance entrance);

    [DllImport("libc", EntryPoint = "dup")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Duplicate(int file);
}
