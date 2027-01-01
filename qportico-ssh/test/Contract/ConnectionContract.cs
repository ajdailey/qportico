using System.Net;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Contract;

/// <summary>The end of a connection.</summary>
public abstract class ConnectionContract(Subject subject) : SshContract(subject)
{
    private static readonly DnsEndPoint _anyPort = new("127.0.0.1", 0);

    [Fact]
    public async Task A_host_that_goes_away_ends_everything()
    {
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var shell = await connection.OpenShellAsync(
            "a",
            new TerminalSize(80, 24),
            CancellationToken.None
        );
        await shell.ReadUntilAsync("a 80x24\n");
        await using var tunnel = await connection.OpenProxyTunnelAsync(
            _anyPort,
            CancellationToken.None
        );
        var reading = shell.ReadAsync(new byte[1], CancellationToken.None).AsTask();
        var stopping = shell.WaitForExitAsync(CancellationToken.None);

        host.DropConnections();

        await connection.Closed.WaitAsync();
        await tunnel.Stopped.WaitAsync();
        shell.Resize(new TerminalSize(80, 25));
        await LostAsync(() => reading);
        await LostAsync(() => stopping);
        await LostAsync(() => shell.WriteAsync("late").AsTask());
        await LostAsync(() => connection.StartCommandAsync("cat", CancellationToken.None));
        await LostAsync(() =>
            connection.OpenShellAsync("a", new TerminalSize(80, 24), CancellationToken.None)
        );
        await LostAsync(() => connection.OpenProxyTunnelAsync(_anyPort, CancellationToken.None));
        await LostAsync(() =>
            connection.OpenRemoteTunnelAsync(
                new DnsEndPoint("127.0.0.1", 0),
                new DnsEndPoint("127.0.0.1", 1),
                CancellationToken.None
            )
        );
    }

    [Fact]
    public async Task Disposing_ends_everything()
    {
        await using var host = CreateHost();
        var connection = await ConnectAsync(host);
        await using var command = await connection.StartCommandAsync(
            "wait",
            CancellationToken.None
        );
        var tunnel = await connection.OpenProxyTunnelAsync(_anyPort, CancellationToken.None);
        var reading = command.ReadAsync(new byte[1], CancellationToken.None).AsTask();

        await connection.DisposeAsync().AsTask().Bounded();

        Assert.True(connection.Closed.IsCancellationRequested);
        Assert.True(tunnel.Stopped.IsCancellationRequested);
        await LostAsync(() => reading);
        await LostAsync(() => connection.StartCommandAsync("cat", CancellationToken.None));
        await host.Programs.Single().Closed.Bounded();
        await connection.DisposeAsync();
    }

    /// <summary>The network drops everything, so only the missing answers tell.</summary>
    [Fact]
    public async Task A_silent_host_ends_the_connection()
    {
        await using var host = CreateHost();
        await using var relay = new Relay(host.Port);
        var target = Target(host, new SshPasswordCredential()) with
        {
            Port = relay.Port,
            // Long enough for a busy host to answer in time, and four of them stay within the wait.
            KeepAlive = TestSettings.Bound / 10,
        };
        await using var connection = await Connector.ConnectAsync(
            target,
            new Questions { Passwords = ["right"] },
            CancellationToken.None
        );
        Assert.Equal("text", await connection.RunAsync("print text"));

        relay.GoSilent();

        await connection.Closed.WaitAsync();
        await LostAsync(() => connection.StartCommandAsync("cat", CancellationToken.None));
    }

    private static async Task LostAsync(Func<Task> operation)
    {
        var e = await Assert.ThrowsAsync<SshException>(() => operation().Bounded());
        Assert.True(e.Failure == SshFailure.ConnectionLost, e.ToString());
    }
}
