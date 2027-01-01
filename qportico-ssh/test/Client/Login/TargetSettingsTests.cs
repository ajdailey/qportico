using System.Net;
using System.Net.Sockets;
using QPortico.Core.Concurrency;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>Settings of the target on their way through a whole login.</summary>
public sealed class TargetSettingsTests
{
    /// <summary>The port listens, so only the kind of its address keeps the client away.</summary>
    [Fact]
    public async Task The_kind_of_address_counts_for_the_connection()
    {
        using var folder = new TemporaryFolder();
        using var workers = new Workers(new TestLog());
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var target = new SshTarget(
            "127.0.0.1",
            "someone",
            ((IPEndPoint)listener.LocalEndpoint).Port
        )
        {
            KnownHosts = [folder.File("known_hosts")],
            AddressFamily = AddressFamily.InterNetworkV6,
        };

        var e = await Assert.ThrowsAsync<SshException>(() =>
            Subject
                .Own.Create(workers)
                .ConnectAsync(target, new Questions(), CancellationToken.None)
                .Bounded()
        );

        Assert.Equal(SshFailure.Unreachable, e.Failure);
        Assert.False(listener.Pending());
    }

    [Fact]
    public async Task The_session_shows_the_name_for_the_hosts_key()
    {
        await using var scene = new LoginScene
        {
            Change = target => target with { KeyName = "farm" },
        };
        await scene.StartAsync();
        var login = await scene.SucceedAsync();

        Assert.Equal("farm", login.Protection.HostKey.KeyName);
        Assert.Equal("mock.example", login.Protection.HostKey.Host);
    }
}
