using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Contract;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>OpenSSH's programs on a real server with an agent of the test.</summary>
[Collection(nameof(AgentTests))]
public sealed class ForwardingTests() : SshContract(Subject.Own)
{
    /// <summary>The login elsewhere is one to the same server, with the key that only the agent has.</summary>
    [Fact]
    public async Task Programs_on_the_host_see_the_key_and_log_in_with_it()
    {
        await SkipWhereItCannotRunAsync();
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"));
        var key = Folder.File("agent_key");
        await Tool.GenerateKeyAsync(key, "");
        await using var agent = await TestAgent.StartAsync(Folder.File("agent"));
        await agent.RunAsync("ssh-add", "-q", key);
        // Only the login from the host needs it.
        await host.AcceptAsync(await File.ReadAllTextAsync($"{key}.pub", CancellationToken.None));
        var questions = new Questions { Passphrases = [OpenSshHost.Passphrase] };
        await using var connection = await Connector.ConnectAsync(
            host.Target(KnownHosts, new SshKeyFileCredential(host.KeyFile)) with
            {
                AgentForwarding = new SshAgentForwarding(),
            },
            questions,
            CancellationToken.None
        );
        var login =
            $"ssh -F /dev/null -o BatchMode=yes -o IdentityFile=none -o UpdateHostKeys=no "
            + $"-o UserKnownHostsFile='{KnownHosts}' -o GlobalKnownHostsFile=/dev/null "
            + $"-o StrictHostKeyChecking=yes -p {host.Port} {Environment.UserName}@127.0.0.1 echo two";

        var listed = await connection.RunAsync("ssh-add -l 2>&1");
        var refused = await connection.RunAsync($"{login} 2>&1 || echo refused");
        questions.Allow = (_, _) => Task.FromResult(true);
        var allowed = await connection.RunAsync($"{login} 2>&1");
        var removed = await connection.RunAsync("ssh-add -D 2>&1 || echo refused");

        var fingerprint = (await Tool.RunAsync("ssh-keygen", ["-l", "-f", $"{key}.pub"])).Split(
            ' '
        )[1];
        Assert.Contains(fingerprint, listed);
        // With the comment of the key.
        Assert.Contains(" test ", listed);
        Assert.Contains("refused", refused);
        Assert.EndsWith("two\n", allowed, StringComparison.Ordinal);
        Assert.Contains("refused", removed);
        Assert.Contains(fingerprint, await agent.RunAsync("ssh-add", "-l"));
        Assert.Equal(2, questions.AgentUses.Count);
        Assert.All(questions.AgentUses, use =>
        {
            Assert.Equal((fingerprint, "test"), (use.Key.Fingerprint, use.Comment));
            var purpose = Assert.IsType<SshLoginSigning>(use.Purpose);
            Assert.Equal(Environment.UserName, purpose.User);
            // Both sides know the login that names the host since OpenSSH 8.9.
            Assert.Equal(
                connection.Protection.HostKey.Fingerprint,
                Assert.IsType<SshKeyName>(purpose.HostKey).Fingerprint
            );
        });
    }

    [Fact]
    public async Task A_signed_file_shows_its_kind()
    {
        await SkipWhereItCannotRunAsync();
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"));
        var key = Folder.File("agent_key");
        await Tool.GenerateKeyAsync(key, "");
        await using var agent = await TestAgent.StartAsync(Folder.File("agent"));
        await agent.RunAsync("ssh-add", "-q", key);
        var questions = new Questions
        {
            Passphrases = [OpenSshHost.Passphrase],
            Allow = (_, _) => Task.FromResult(true),
        };
        await using var connection = await Connector.ConnectAsync(
            host.Target(KnownHosts, new SshKeyFileCredential(host.KeyFile)) with
            {
                AgentForwarding = new SshAgentForwarding { KeyFile = key },
            },
            questions,
            CancellationToken.None
        );

        var signature = await connection.RunAsync(
            $"echo text | ssh-keygen -Y sign -n mock -f '{key}.pub' 2>&1"
        );

        Assert.Contains("BEGIN SSH SIGNATURE", signature);
        Assert.Equal(new SshDataSigning("mock"), Assert.Single(questions.AgentUses).Purpose);
    }

    /// <summary>
    /// The agent learns from us that a program on the host asks, so it hides a key that is for the login to this
    /// host only.
    /// </summary>
    [Fact]
    public async Task Keys_limited_to_hosts_do_not_show()
    {
        await SkipWhereItCannotRunAsync();
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"));
        await using var agent = await TestAgent.StartAsync(Folder.File("agent"));
        var target = host.Target(KnownHosts, new SshAgentCredential()) with
        {
            AgentForwarding = new SshAgentForwarding(),
        };
        var here = Folder.File("here_key");
        var free = Folder.File("free_key");
        await Tool.GenerateKeyAsync(here, "");
        await Tool.GenerateKeyAsync(free, "");
        // The agent's file has no port in its names.
        var names = Folder.File("agent_hosts");
        var known = await File.ReadAllTextAsync(KnownHosts, CancellationToken.None);
        await File.WriteAllTextAsync(
            names,
            known.Replace($"[127.0.0.1]:{host.Port}", "127.0.0.1", StringComparison.Ordinal),
            CancellationToken.None
        );
        await agent.RunAsync("ssh-add", "-q", "-H", names, "-h", "127.0.0.1", here);
        await agent.RunAsync("ssh-add", "-q", free);
        await host.AcceptAsync(await File.ReadAllTextAsync($"{here}.pub", CancellationToken.None));

        // The same key logs us in, so the agent does take it for this host.
        await using var connection = await Connector.ConnectAsync(
            target,
            new Questions(),
            CancellationToken.None
        );
        var listed = await connection.RunAsync("ssh-add -L 2>&1");

        Assert.Equal(
            (await File.ReadAllTextAsync($"{free}.pub", CancellationToken.None)).Split(' ')[1],
            Assert.Single(listed.Split('\n', StringSplitOptions.RemoveEmptyEntries)).Split(' ')[1]
        );
    }

    [Fact]
    public async Task A_host_that_does_not_allow_it_still_runs_programs()
    {
        OpenSshHost.SkipWhereMissing();
        await using var host = await OpenSshHost.StartAsync(
            Folder.File("host"),
            "AllowAgentForwarding no"
        );
        await using var connection = await Connector.ConnectAsync(
            host.Target(KnownHosts, new SshKeyFileCredential(host.KeyFile)) with
            {
                AgentForwarding = new SshAgentForwarding(),
            },
            new Questions { Passphrases = [OpenSshHost.Passphrase] },
            CancellationToken.None
        );

        Assert.Equal("none\n", await connection.RunAsync("echo ${SSH_AUTH_SOCK:-none}"));
    }

    /// <summary>From 10.1 the server puts the socket into the account's home, which no test may touch.</summary>
    internal static async Task SkipWhereItCannotRunAsync()
    {
        OpenSshHost.SkipWhereMissing();
        var (_, output, errors) = await Tool.TryAsync("ssh", ["-V"]);
        var version = $"{output}{errors}".Split('_', ',', ' ')[1].Split('p')[0];
        Assert.SkipWhen(
            !Version.TryParse(version, out var number) || number >= new Version(10, 1),
            $"OpenSSH {version} can write to the account's home."
        );
    }
}
