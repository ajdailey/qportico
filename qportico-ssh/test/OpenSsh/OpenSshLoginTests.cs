using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>Logins on a real server.</summary>
public sealed class OpenSshLoginTests() : OpenSshLoginContract(Subject.Own)
{
    /// <summary>The host wants two keys, and lists the same method after the first.</summary>
    [Fact]
    public async Task A_host_that_wants_two_keys_gets_both()
    {
        await using var host = await StartAsync("AuthenticationMethods publickey,publickey");
        var second = Folder.File("second");
        await Tool.GenerateKeyAsync(second, "");
        await host.AcceptAsync(File.ReadAllText(second + ".pub"));
        var first = new SshKeyFileCredential(host.KeyFile);

        await using (
            await ConnectAsync(host.Target(KnownHosts, first, new SshKeyFileCredential(second)))
        )
        {
            // The login has succeeded.
        }

        await FailAsync(
            host.Target(KnownHosts, first),
            new Questions { Passphrases = [OpenSshHost.Passphrase] },
            SshFailure.LoginRefused
        );
    }

    /// <summary>As a server from before 2016. Without the setting the login fails, and says why.</summary>
    [Fact]
    public async Task A_host_that_knows_only_SHA_1_signatures_needs_the_setting()
    {
        OpenSshHost.SkipWhereMissing();
        const string option = "PubkeyAcceptedAlgorithms ssh-rsa";
        Assert.SkipUnless(await OpenSshHost.KnowsAsync(option), "sshd has no SHA-1 signatures.");
        await using var host = await StartAsync(option);
        var path = Folder.File("rsa");
        await Tool.RunAsync("ssh-keygen", ["-q", "-t", "rsa", "-b", "2048", "-N", "", "-f", path]);
        await host.AcceptAsync(File.ReadAllText(path + ".pub"));
        var target = host.Target(KnownHosts, new SshKeyFileCredential(path));

        var e = await Assert.ThrowsAsync<SshException>(() => ConnectAsync(target));
        Assert.Equal(SshFailure.LoginRefused, e.Failure);
        Assert.Equal(SshAlgorithmKind.LoginSignature, e.Mismatch?.Kind);
        Assert.True(e.Mismatch!.WeakWouldHelp);

        await using var connection = await ConnectAsync(target with { AllowWeak = true });
        Assert.Contains(connection.Protection.Weak, weak =>
            weak is { Kind: SshAlgorithmKind.LoginSignature, Name: "ssh-rsa" }
        );
    }

    /// <summary>OpenSSH says goodbye in place of its last refusal.</summary>
    [Fact]
    public async Task Too_many_wrong_keys_are_a_refused_login()
    {
        await using var host = await StartAsync("MaxAuthTries 2");
        var keys = new List<SshCredential>();
        for (var i = 0; i < 3; i++)
        {
            await Tool.GenerateKeyAsync(Folder.File($"key{i}"), "");
            keys.Add(new SshKeyFileCredential(Folder.File($"key{i}")));
        }

        await FailAsync(
            host.Target(KnownHosts, [.. keys]),
            new Questions(),
            SshFailure.LoginRefused
        );
    }
}

/// <summary>Logins that only a real server shows. The tests skip where it cannot run.</summary>
public abstract class OpenSshLoginContract : OpenSshHostTests
{
    private protected OpenSshLoginContract(Subject subject)
        : base(subject) { }

    [Fact]
    public async Task A_hybrid_key_exchange_is_used_and_satisfies_the_requirement()
    {
        await using var host = await StartAsync();
        var target = Target(host) with { Required = KeyExchangeProtection.HybridPostQuantum };

        await using var connection = await ConnectAsync(target);

        Assert.Equal(KeyExchangeProtection.HybridPostQuantum, connection.Protection.Level);
        Assert.Equal("ssh-ed25519", connection.Protection.HostKey.Type);
    }

    [Fact]
    public async Task A_classical_host_is_accepted_only_when_no_more_is_required()
    {
        await using var host = await StartAsync("KexAlgorithms curve25519-sha256");
        var target = Target(host);

        await using var connection = await ConnectAsync(target);

        Assert.Equal("curve25519-sha256", connection.Protection.KeyExchange);
        Assert.Equal(KeyExchangeProtection.Classical, connection.Protection.Level);
        await FailAsync(
            target with
            {
                Required = KeyExchangeProtection.HybridPostQuantum,
            },
            new Questions(),
            SshFailure.ProtectionTooWeak
        );
    }

    [Fact]
    public async Task A_changed_key_ends_the_attempt()
    {
        await using var host = await StartAsync();
        await using var other = await OpenSshHost.StartAsync(Folder.File("other"));
        var target = Target(host);
        File.WriteAllText(
            KnownHosts,
            File.ReadAllText(KnownHosts).Replace($":{host.Port} ", $":{other.Port} ")
        );
        var questions = new Questions();

        await FailAsync(target with { Port = other.Port }, questions, SshFailure.HostKeyChanged);

        Assert.Empty(questions.Asked);
    }

    [Fact]
    public async Task A_key_file_logs_in_with_its_passphrase()
    {
        await using var host = await StartAsync();
        var questions = new Questions { Passphrases = ["wrong", OpenSshHost.Passphrase] };

        await using var connection = await Connector.ConnectAsync(
            Target(host),
            questions,
            CancellationToken.None
        );

        Assert.Equal(["passphrase 1 user_key", "passphrase 2 user_key"], questions.Asked);
    }

    [Fact]
    public async Task A_banner_is_shown()
    {
        var notice = Folder.File("notice");
        File.WriteAllText(notice, "Mock notice\nline 2\n");
        await using var host = await StartAsync($"Banner \"{notice}\"");
        var questions = new Questions { Passphrases = [OpenSshHost.Passphrase] };

        await using var connection = await Connector.ConnectAsync(
            Target(host),
            questions,
            CancellationToken.None
        );

        Assert.Equal(["Mock notice\nline 2\n"], questions.Banners);
    }
}
