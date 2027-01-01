using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Contract;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>
/// The keys, certificates and agents that a target names, against the system's server and agent. Runs alone,
/// because it changes a variable of the process.
/// </summary>
[Collection(nameof(AgentTests))]
public sealed class NamedKeyTests() : SshContract(Subject.Own)
{
    private string Authority => Folder.File("authority");

    private string Key => Folder.File("agent_key");

    private string Socket => Folder.File("agent");

    /// <summary>The server knows only the authority, and the agent only the plain key.</summary>
    [Fact]
    public async Task The_agents_key_logs_in_with_a_certificate_from_a_file()
    {
        OpenSshHost.SkipWhereMissing();
        await Tool.GenerateKeyAsync(Authority, "");
        await using var host = await OpenSshHost.StartAsync(
            Folder.File("host"),
            $"TrustedUserCAKeys \"{Authority}.pub\""
        );
        await Tool.GenerateKeyAsync(Key, "");
        await using var agent = await TestAgent.StartAsync(Socket);
        await agent.RunAsync("ssh-add", "-q", Key);
        await Tool.RunAsync(
            "ssh-keygen",
            ["-q", "-s", Authority, "-I", "mock", "-n", Environment.UserName, Key + ".pub"]
        );
        var target = host.Target(KnownHosts, new SshAgentCredential());

        var e = await Assert.ThrowsAsync<SshException>(() => ConnectAsync(target));
        Assert.Equal(SshFailure.LoginRefused, e.Failure);
        await using var connection = await ConnectAsync(
            target with
            {
                Certificates = [Key + "-cert.pub"],
            }
        );

        Assert.Equal("text\n", await connection.RunAsync("echo text"));
    }

    [Fact]
    public async Task The_named_agent_and_no_other_is_asked()
    {
        OpenSshHost.SkipWhereMissing();
        await using var host = await StartAsync();
        await using var agent = await TestAgent.StartAsync(Socket);
        await agent.RunAsync("ssh-add", "-q", Key);

        await using (
            await ConnectAsync(host.Target(KnownHosts, new SshAgentCredential { Address = Socket }))
        )
        {
            // The login has succeeded.
        }

        // The variable of the process still leads to the agent with the key.
        var e = await Assert.ThrowsAsync<SshException>(() =>
            ConnectAsync(
                host.Target(KnownHosts, new SshAgentCredential { Address = Folder.File("missing") })
            )
        );
        Assert.Equal(SshFailure.LoginRefused, e.Failure);
    }

    /// <summary>
    /// More keys than the server allows would end the login before the right one's turn. The server's log tells
    /// which ones came, because not every server stops the login.
    /// </summary>
    [Fact]
    public async Task Only_the_named_key_of_a_full_agent_is_tried()
    {
        OpenSshHost.SkipWhereMissing();
        await using var host = await StartAsync();
        await using var agent = await TestAgent.StartAsync(Socket);
        for (var i = 0; i < 7; i++)
        {
            var other = Folder.File($"other{i}");
            await Tool.GenerateKeyAsync(other, "");
            await agent.RunAsync("ssh-add", "-q", other);
        }
        await agent.RunAsync("ssh-add", "-q", Key);

        await using (
            var connection = await ConnectAsync(
                host.Target(KnownHosts, new SshAgentCredential { Only = [Key] })
            )
        )
        {
            Assert.Equal("text\n", await connection.RunAsync("echo text"));
        }

        await Wait.Until(() => Logged(host, "Accepted publickey"));
        Assert.False(Logged(host, "Failed publickey"));
        // The same without the name, so that the log would have told.
        try
        {
            await using var connection = await ConnectAsync(
                host.Target(KnownHosts, new SshAgentCredential())
            );
        }
        catch (SshException e)
        {
            Assert.Equal(SshFailure.LoginRefused, e.Failure);
        }
        await Wait.Until(() => Logged(host, "Failed publickey"));
    }

    private static bool Logged(OpenSshHost host, string text) =>
        host.Lines.Any(line => line.Contains(text, StringComparison.Ordinal));

    private async Task<OpenSshHost> StartAsync()
    {
        var host = await OpenSshHost.StartAsync(Folder.File("host"));
        await Tool.GenerateKeyAsync(Key, "");
        await host.AcceptAsync(await File.ReadAllTextAsync(Key + ".pub", CancellationToken.None));
        return host;
    }

    private Task<ISshConnection> ConnectAsync(SshTarget target) =>
        Connector.ConnectAsync(target, new Questions(), CancellationToken.None);
}
