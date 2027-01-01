using System.Net;
using System.Net.Sockets;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>What only a real server shows. The tests skip where it cannot run.</summary>
public sealed class OpenSshTests() : OpenSshProgramTests(Subject.Own)
{
    /// <summary>The server's own words for the program that connected.</summary>
    [Theory]
    [InlineData("local")]
    [InlineData("proxy")]
    public async Task The_server_learns_the_origin_of_a_tunneled_connection(string kind)
    {
        await using var echo = new EchoServer();
        await using var host = await StartAsync("LogLevel DEBUG1");
        await using var connection = await ConnectAsync(Target(host));
        await using var tunnel = await TunnelClient.OpenAsync(connection, kind, echo.Address);

        using var client = await TunnelClient.DialAsync(tunnel, kind, echo.Address);

        var port = ((IPEndPoint)client.Client.LocalEndPoint!).Port;
        await Wait.Until(() =>
            host.Lines.Any(line => line.Contains($"originator 127.0.0.1 port {port}"))
        );
    }

    /// <summary>
    /// New keys about twice for each megabyte, with data under way in both directions. The known-hosts file
    /// is missing by then, and nobody is asked again.
    /// </summary>
    [Fact]
    public async Task New_keys_during_a_long_transfer_lose_nothing()
    {
        await using var host = await StartAsync("RekeyLimit 1M");
        var questions = new Questions { Passphrases = [OpenSshHost.Passphrase] };
        await using var connection = await Connector.ConnectAsync(
            Target(host),
            questions,
            CancellationToken.None
        );
        File.Delete(KnownHosts);
        var protection = connection.Protection;
        await using var command = await connection.StartCommandAsync("cat", CancellationToken.None);

        await LongTransfer.RunAsync(command);

        Assert.Equal(protection, connection.Protection);
        Assert.Equal(["passphrase 1 user_key"], questions.Asked);
    }

    /// <summary>The same for a tunnel.</summary>
    [Fact]
    public async Task New_keys_lose_nothing_of_a_tunnel()
    {
        await using var host = await StartAsync("RekeyLimit 1M");
        await using var echo = new EchoServer();
        await using var connection = await ConnectAsync(Target(host));
        await using var tunnel = await TunnelClient.OpenAsync(connection, "local", echo.Address);
        using var client = await TunnelClient.DialAsync(tunnel, "local", echo.Address);

        await LongTransfer.RunAsync(client);
    }

    /// <summary>A killed test process would otherwise leave its server running.</summary>
    [Fact]
    public async Task The_server_ends_with_the_tests()
    {
        await using var host = await StartAsync();

        await host.LetGoAsync();

        using var client = new TcpClient();
        await Assert.ThrowsAsync<SocketException>(() =>
            client.ConnectAsync("127.0.0.1", host.Port, CancellationToken.None).AsTask().Bounded()
        );
    }
}
