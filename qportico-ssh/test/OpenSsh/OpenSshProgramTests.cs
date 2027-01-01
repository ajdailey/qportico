using System.Net;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>Shells, commands and tunnels on a real server. The tests skip where it cannot run.</summary>
public abstract class OpenSshProgramTests(Subject subject) : OpenSshHostTests(subject)
{
    private static readonly TerminalSize _size = new(80, 24);

    /// <summary>The host names the connection to each program, so equal names prove one login.</summary>
    [Fact]
    public async Task Two_shells_and_a_command_share_one_login()
    {
        await using var host = await StartAsync();
        await using var connection = await ConnectAsync(Target(host));
        await using var first = await OpenShellAsync(connection);
        await using var second = await OpenShellAsync(connection);

        var name = (await connection.RunAsync("echo $SSH_CONNECTION")).Trim();
        await first.WriteAsync("echo \"[$SSH_CONNECTION]\"\r");
        await second.WriteAsync("echo \"[$SSH_CONNECTION]\"\r");

        Assert.EndsWith($"127.0.0.1 {host.Port}", name, StringComparison.Ordinal);
        await first.ReadUntilAsync($"[{name}]");
        await second.ReadUntilAsync($"[{name}]");
    }

    [Fact]
    public async Task A_shell_follows_the_size_and_reports_its_status()
    {
        await using var host = await StartAsync();
        await using var connection = await ConnectAsync(Target(host));
        await using var shell = await OpenShellAsync(connection);

        await shell.WriteAsync("echo \"[$TERM $(stty size)]\"\r");
        await shell.ReadUntilAsync("[xterm-256color 24 80]");
        shell.Resize(new TerminalSize(132, 43));
        await shell.WriteAsync("echo \"[$(stty size)]\"\r");
        await shell.ReadUntilAsync("[43 132]");
        await shell.WriteAsync("exit 3\r");

        while (await shell.ReadAsync(new byte[1024], CancellationToken.None).AsTask().Bounded() > 0)
        {
            // What the shell prints as it ends.
        }
        Assert.Equal(new ProgramExit(3), await shell.WaitForExitAsync(CancellationToken.None));
    }

    /// <summary>A login must not reach the history or the start files of the account.</summary>
    [Fact]
    public async Task A_command_runs_in_the_home_of_the_test()
    {
        await using var host = await StartAsync();
        await using var connection = await ConnectAsync(Target(host));

        AssertNeutral(host, await connection.RunAsync(_report));
    }

    [Fact]
    public async Task A_shell_runs_in_the_home_of_the_test()
    {
        await using var host = await StartAsync();
        await using var connection = await ConnectAsync(Target(host));
        await using var shell = await OpenShellAsync(connection);

        await shell.WriteAsync($"({_report}) > report; echo \"[$?]\"\r");
        await shell.ReadUntilAsync("[0]");

        AssertNeutral(host, File.ReadAllText(Path.Combine(host.Home, "report")));
    }

    [Theory]
    [InlineData("exit 3", 3, null)]
    [InlineData("kill -TERM $$", 143, "TERM")]
    public async Task The_way_a_command_stops_is_reported(string line, int status, string? signal)
    {
        await using var host = await StartAsync();
        await using var connection = await ConnectAsync(Target(host));
        await using var command = await connection.StartCommandAsync(line, CancellationToken.None);

        Assert.Equal(
            new ProgramExit(status, signal),
            await command.WaitForExitAsync(CancellationToken.None).Bounded()
        );
    }

    [Fact]
    public async Task A_killed_host_ends_the_connection()
    {
        await using var host = await StartAsync();
        await using var connection = await ConnectAsync(Target(host));
        await using var command = await connection.StartCommandAsync("cat", CancellationToken.None);
        var reading = command.ReadAsync(new byte[1], CancellationToken.None).AsTask();

        host.Kill();

        await connection.Closed.WaitAsync();
        var e = await Assert.ThrowsAsync<SshException>(() => reading.Bounded());
        Assert.Equal(SshFailure.ConnectionLost, e.Failure);
    }

    [Theory]
    [InlineData("local")]
    [InlineData("remote")]
    [InlineData("proxy")]
    [InlineData("proxy4")]
    [InlineData("proxy4a")]
    public async Task Each_tunnel_carries_both_directions(string kind)
    {
        await using var echo = new EchoServer();
        await using var host = await StartAsync();
        await using var connection = await ConnectAsync(Target(host));
        await using var tunnel = await TunnelClient.OpenAsync(connection, kind, echo.Address);

        using var client = await TunnelClient.DialAsync(tunnel, kind, echo.Address);

        Assert.Equal("text" + EchoServer.Goodbye, await TunnelClient.TalkAsync(client));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public async Task A_local_tunnel_is_reached_at_both_addresses(string address)
    {
        IPv6.SkipWhereMissing();
        await using var echo = new EchoServer();
        await using var host = await StartAsync();
        await using var connection = await ConnectAsync(Target(host));
        await using var tunnel = await connection.OpenLocalTunnelAsync(
            new DnsEndPoint(SshListen.Local, 0),
            echo.Address,
            CancellationToken.None
        );

        using var client = await TunnelClient.ReachAsync(tunnel, IPAddress.Parse(address));

        Assert.Equal("text" + EchoServer.Goodbye, await TunnelClient.TalkAsync(client));
    }

    /// <summary>The host listens for itself alone unless its administrator allows more, and says so to nobody.</summary>
    [Theory]
    [InlineData("127.0.0.1", "no")]
    [InlineData("::1", "no")]
    [InlineData("127.0.0.1", "clientspecified")]
    [InlineData("::1", "clientspecified")]
    public async Task A_remote_tunnel_at_every_address_has_both_families(
        string address,
        string gateway
    )
    {
        IPv6.SkipWhereMissing();
        await using var echo = new EchoServer();
        await using var host = await StartAsync($"GatewayPorts {gateway}");
        await using var connection = await ConnectAsync(Target(host));
        await using var tunnel = await connection.OpenRemoteTunnelAsync(
            new DnsEndPoint(SshListen.Every, 0),
            echo.Address,
            CancellationToken.None
        );
        Assert.Equal(SshListen.Every, ((DnsEndPoint)Assert.Single(tunnel.Listening)).Host);

        using var client = await TunnelClient.ReachAsync(tunnel, IPAddress.Parse(address));

        Assert.Equal("text" + EchoServer.Goodbye, await TunnelClient.TalkAsync(client));
    }

    [Fact]
    public async Task A_host_that_forbids_tunnels_refuses_them()
    {
        await using var echo = new EchoServer();
        await using var host = await StartAsync("AllowTcpForwarding no");
        await using var connection = await ConnectAsync(Target(host));

        var e = await Assert.ThrowsAsync<SshException>(() =>
            TunnelClient.OpenAsync(connection, "remote", echo.Address)
        );
        await using var tunnel = await TunnelClient.OpenAsync(connection, "local", echo.Address);
        await TunnelClient.RefusedAsync(tunnel, "local", echo.Address);

        Assert.Equal(SshFailure.RequestRefused, e.Failure);
        Assert.Empty(echo.Connections);
        Assert.False(connection.Closed.IsCancellationRequested);
    }

    /// <summary>Prints the folder, the shell, the history file and the environment.</summary>
    private const string _report = "pwd; echo \"$0 ${HISTFILE-none}\"; env";

    private void AssertNeutral(OpenSshHost host, string report)
    {
        var lines = report.Split('\n');
        Assert.Equal([host.Home, "/bin/sh none"], lines[..2]);
        Assert.Contains($"HOME={host.Home}", lines);
        Assert.StartsWith(Folder.File(""), host.Home, StringComparison.Ordinal);
        // The temporary folder itself can lie in the account's home folder.
        Assert.DoesNotContain(
            host.AccountHome + "/",
            report.Replace(Folder.File(""), "", StringComparison.Ordinal) + "/",
            StringComparison.Ordinal
        );
    }

    private static Task<ITerminalChannel> OpenShellAsync(ISshConnection connection) =>
        connection.OpenShellAsync("xterm-256color", _size, CancellationToken.None);
}
