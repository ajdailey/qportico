using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Contract;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>
/// Host and user certificates made by <c>ssh-keygen</c>, against the system's server and agent. Runs alone,
/// because it changes a variable of the process.
/// </summary>
[Collection(nameof(AgentTests))]
public sealed class CertificateTests() : SshContract(Subject.Own)
{
    private string Authority => Folder.File("authority");

    [Fact]
    public async Task A_host_certificate_makes_the_host_trusted()
    {
        await using var host = await StartAsync();
        var questions = new Questions { Passphrases = [OpenSshHost.Passphrase] };

        await using var connection = await Connector.ConnectAsync(
            CertifiedTarget(host, new SshKeyFileCredential(host.KeyFile)),
            questions,
            CancellationToken.None
        );

        Assert.Equal(["passphrase 1 user_key"], questions.Asked);
        var certificate = connection.Protection.Certificate!;
        Assert.Equal("mock host", certificate.Id);
        Assert.Equal("ssh-ed25519", certificate.AuthorityType);
        Assert.Contains(
            certificate.AuthorityFingerprint,
            await Tool.RunAsync("ssh-keygen", ["-l", "-f", Authority + ".pub"]),
            StringComparison.Ordinal
        );
        Assert.NotNull(certificate.ValidUntil);
    }

    /// <summary>The server shows its plain key first, because the known one is of the same type.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_changed_key_with_a_certificate_logs_in(bool isOldRevoked)
    {
        await using var host = await StartAsync();
        var target = host.Target(KnownHosts, new SshKeyFileCredential(host.KeyFile));
        var old = Folder.File("old");
        await Tool.GenerateKeyAsync(old, "");
        string[] lines =
        [
            $"@cert-authority * {(await File.ReadAllTextAsync(Authority + ".pub", CancellationToken.None)).Trim()}",
            $"[127.0.0.1]:{host.Port} {(await File.ReadAllTextAsync(old + ".pub", CancellationToken.None)).Trim()}",
            .. isOldRevoked
                ?
                [
                    $"@revoked * {(await File.ReadAllTextAsync(old + ".pub", CancellationToken.None)).Trim()}",
                ]
                : (string[])[],
        ];
        await File.WriteAllLinesAsync(KnownHosts, lines, CancellationToken.None);
        var questions = new Questions { Passphrases = [OpenSshHost.Passphrase] };

        await using var connection = await Connector.ConnectAsync(
            target,
            questions,
            CancellationToken.None
        );

        Assert.NotNull(connection.Protection.Certificate);
        Assert.Equal(["passphrase 1 user_key"], questions.Asked);
        Assert.Equal(isOldRevoked ? 0 : 1, questions.Replaced.Count);
        Assert.Equal(lines, await File.ReadAllLinesAsync(KnownHosts, CancellationToken.None));
    }

    [Fact]
    public async Task A_host_certificate_for_another_name_is_no_reason_to_trust()
    {
        await using var host = await StartAsync(principal: "lake.example");
        SshHostKeyWarning? warning = null;
        var questions = new Questions
        {
            TrustOther = shown =>
            {
                warning = shown;
                return SshTrust.No;
            },
        };

        var e = await Assert.ThrowsAsync<SshException>(() =>
            Connector.ConnectAsync(CertifiedTarget(host), questions, CancellationToken.None)
        );

        Assert.Equal(SshFailure.HostNotTrusted, e.Failure);
        Assert.Equal(SshCertificateProblem.OtherName, warning!.Certificate);
    }

    /// <summary>The server knows only the authority, so the plain key cannot have logged in.</summary>
    [Theory]
    [InlineData("ed25519")]
    [InlineData("rsa")]
    [InlineData("ecdsa")]
    public async Task A_user_certificate_from_a_file_logs_in(string type)
    {
        await using var host = await StartAsync();
        var key = await CreateUserKeyAsync(type);

        await using (
            await Connector.ConnectAsync(
                CertifiedTarget(host, new SshKeyFileCredential(key)),
                new Questions(),
                CancellationToken.None
            )
        )
        {
            // The login has succeeded.
        }

        File.Delete(key + "-cert.pub");
        var e = await Assert.ThrowsAsync<SshException>(() =>
            Connector.ConnectAsync(
                CertifiedTarget(host, new SshKeyFileCredential(key)),
                new Questions(),
                CancellationToken.None
            )
        );
        Assert.Equal(SshFailure.LoginRefused, e.Failure);
    }

    /// <summary>
    /// A key limited to a host signs only for a connection the agent knows to lead there, and only a request
    /// that names the host's key. The agent has the certificate alone.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task The_agents_key_limited_to_a_host_logs_in_there_only(
        bool isAllowed,
        bool certifiedHost
    )
    {
        await using var host = await StartAsync();
        var key = await CreateUserKeyAsync("ed25519");
        var target = certifiedHost
            ? CertifiedTarget(host, new SshAgentCredential())
            : host.Target(KnownHosts, new SshAgentCredential());
        // The agent compares a host certificate with the name in this file, which has no port.
        var names = Folder.File("agent_hosts");
        var known = await File.ReadAllTextAsync(KnownHosts, CancellationToken.None);
        await File.WriteAllTextAsync(
            names,
            known.Replace($"[127.0.0.1]:{host.Port}", "127.0.0.1", StringComparison.Ordinal)
                + $"elsewhere {await File.ReadAllTextAsync(key + ".pub", CancellationToken.None)}",
            CancellationToken.None
        );
        var limit = isAllowed ? "127.0.0.1" : "elsewhere";
        await using var agent = await TestAgent.StartAsync(Folder.File("agent"));
        await agent.RunAsync("ssh-add", "-q", "-H", names, "-h", limit, key);

        var connecting = Connector.ConnectAsync(target, new Questions(), CancellationToken.None);

        if (isAllowed)
        {
            await using var connection = await connecting;
            Assert.Equal(certifiedHost, connection.Protection.Certificate is not null);
            return;
        }
        var e = await Assert.ThrowsAsync<SshException>(() => connecting);
        Assert.Equal(SshFailure.LoginRefused, e.Failure);
    }

    /// <summary>Starts a server with a host certificate that takes users of the same authority.</summary>
    private async Task<OpenSshHost> StartAsync(string principal = "127.0.0.1")
    {
        OpenSshHost.SkipWhereMissing();
        await Tool.GenerateKeyAsync(Authority, "");
        var folder = Folder.File("host");
        var certificate = Path.Combine(folder, "host_key-cert.pub");
        return await OpenSshHost.StartAsync(
            folder,
            async () =>
                await SignAsync(
                    Path.Combine(folder, "host_key.pub"),
                    ["-h", "-I", "mock host", "-n", principal, "-V", "-1h:+1h"]
                ),
            $"HostCertificate \"{certificate}\"",
            $"TrustedUserCAKeys \"{Authority}.pub\""
        );
    }

    private async Task<string> CreateUserKeyAsync(string type)
    {
        var path = Folder.File("certified_key");
        await Tool.RunAsync("ssh-keygen", ["-q", "-t", type, "-N", "", "-f", path]);
        await SignAsync(path + ".pub", ["-I", "mock user", "-n", Environment.UserName]);
        return path;
    }

    private Task<string> SignAsync(string publicKey, string[] options) =>
        Tool.RunAsync("ssh-keygen", ["-q", "-s", Authority, .. options, publicKey]);

    /// <summary>A target that knows only the authority.</summary>
    private SshTarget CertifiedTarget(OpenSshHost host, params SshCredential[] credentials)
    {
        var target = host.Target(KnownHosts, credentials);
        File.WriteAllText(
            KnownHosts,
            $"@cert-authority [127.0.0.1]:{host.Port} {File.ReadAllText(Authority + ".pub")}"
        );
        return target;
    }
}
