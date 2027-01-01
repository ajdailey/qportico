using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Contract;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>Two real servers, one behind the other.</summary>
[Collection(nameof(AgentTests))]
public sealed class JumpTests() : SshContract(Subject.Own)
{
    /// <summary>Both hosts ask for new keys about once for each megabyte, in the middle of each other's data.</summary>
    [Fact]
    public async Task A_long_transfer_over_two_hosts_loses_nothing()
    {
        OpenSshHost.SkipWhereMissing();
        await using var jump = await OpenSshHost.StartAsync(Folder.File("jump"), "RekeyLimit 1M");
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"), "RekeyLimit 1M");
        await using var connection = await Connector.ConnectAsync(
            Behind(jump, host),
            new Questions { Passphrases = [OpenSshHost.Passphrase] },
            CancellationToken.None
        );
        await using (
            var command = await connection.StartCommandAsync("cat", CancellationToken.None)
        )
        {
            await LongTransfer.RunAsync(command);
        }
        Assert.Equal("two\n", await connection.RunAsync("echo two"));
    }

    /// <summary>Three servers take one key. Their key exchange is a hybrid one, so there is no warning.</summary>
    [Fact]
    public async Task A_protected_key_of_the_whole_way_is_asked_for_once()
    {
        OpenSshHost.SkipWhereMissing();
        await using var first = await OpenSshHost.StartAsync(Folder.File("first"));
        await using var second = await OpenSshHost.StartAsync(Folder.File("second"));
        await using var last = await OpenSshHost.StartAsync(Folder.File("last"));
        var line = await File.ReadAllTextAsync(first.KeyFile + ".pub", CancellationToken.None);
        await second.AcceptAsync(line);
        await last.AcceptAsync(line);
        var key = new SshKeyFileCredential(first.KeyFile);
        var way = second.Target(Folder.File("second_hosts"), key) with
        {
            Route = new SshJump(first.Target(Folder.File("first_hosts"), key)),
        };
        var target = last.Target(KnownHosts, key) with { Route = new SshJump(way) };
        var questions = new Questions { Passphrases = [OpenSshHost.Passphrase] };

        await using var connection = await Connector.ConnectAsync(
            target,
            questions,
            CancellationToken.None
        );

        Assert.Equal("one\n", await connection.RunAsync("echo one"));
        Assert.Equal(
            [$"passphrase 1 user_key and for {way} and for {target}"],
            questions.Asked.Where(each => each.StartsWith("passphrase", StringComparison.Ordinal))
        );
        Assert.True(
            connection.Protection.Level == KeyExchangeProtection.Classical
                || questions.Protections.IsEmpty
        );
    }

    /// <summary>A cancel at each question of a route over two jump hosts ends what is open and reaches no further.</summary>
    /// <param name="last">The host whose question is canceled.</param>
    /// <param name="atKey">At the question about its key; otherwise at that for a passphrase.</param>
    [Theory]
    [InlineData(0, true)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(2, false)]
    public async Task A_cancel_at_any_step_of_a_chain_ends_every_connection(int last, bool atKey)
    {
        OpenSshHost.SkipWhereMissing();
        await using var first = await OpenSshHost.StartAsync(Folder.File("a"), "LogLevel DEBUG1");
        await using var second = await OpenSshHost.StartAsync(Folder.File("b"), "LogLevel DEBUG1");
        await using var third = await OpenSshHost.StartAsync(Folder.File("c"), "LogLevel DEBUG1");
        OpenSshHost[] hosts = [first, second, third];
        SshTarget? target = null;
        for (var i = 0; i < hosts.Length; i++)
        {
            var known = Folder.File($"known{i}");
            var next = hosts[i].Target(known, new SshKeyFileCredential(hosts[i].KeyFile));
            File.Delete(known);
            target = target is null ? next : next with { Route = new SshJump(target) };
        }
        using var cancel = new CancellationTokenSource();
        var (keys, passphrases) = (0, 0);
        var questions = new Questions
        {
            Trust = async (_, token) =>
            {
                if (keys++ == last && atKey)
                {
                    await cancel.CancelAsync();
                    token.ThrowIfCancellationRequested();
                }
                return SshTrust.Always;
            },
            Passphrase = async token =>
            {
                if (passphrases++ == last && !atKey)
                {
                    await cancel.CancelAsync();
                    token.ThrowIfCancellationRequested();
                }
                return await Questions.TypedAsync(OpenSshHost.Passphrase);
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Connector.ConnectAsync(target!, questions, cancel.Token)
        );

        Assert.Equal((last + 1, atKey ? last : last + 1), (keys, passphrases));
        foreach (var (i, host) in hosts.Index())
        {
            if (i <= last)
            {
                // A login that was not finished ends in one way, an open session in another.
                await Wait.Until(() =>
                    Has(host, "Connection closed by")
                    || Has(host, "Connection reset by")
                    || Has(host, "Received disconnect from")
                );
            }
            else
            {
                Assert.False(Has(host, "Connection from"));
            }
            Assert.Equal(i < last || (i == last && !atKey), File.Exists(Folder.File($"known{i}")));
        }

        static bool Has(OpenSshHost host, string text) =>
            host.Lines.Any(line => line.Contains(text, StringComparison.Ordinal));
    }

    /// <summary>The key exchange alone would give no warning.</summary>
    [Fact]
    public async Task A_jump_host_with_only_SHA_1_signatures_is_told()
    {
        OpenSshHost.SkipWhereMissing();
        const string option = "PubkeyAcceptedAlgorithms ssh-rsa";
        Assert.SkipUnless(await OpenSshHost.KnowsAsync(option), "sshd has no SHA-1 signatures.");
        await using var jump = await OpenSshHost.StartAsync(Folder.File("jump"), option);
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"));
        var path = Folder.File("rsa");
        await Tool.RunAsync("ssh-keygen", ["-q", "-t", "rsa", "-b", "2048", "-N", "", "-f", path]);
        await jump.AcceptAsync(await File.ReadAllTextAsync(path + ".pub", CancellationToken.None));
        var way = jump.Target(Folder.File("jump_hosts"), new SshKeyFileCredential(path)) with
        {
            AllowWeak = true,
        };
        var questions = new Questions { Passphrases = [OpenSshHost.Passphrase] };

        await using var connection = await Connector.ConnectAsync(
            host.Target(KnownHosts, new SshKeyFileCredential(host.KeyFile)) with
            {
                Route = new SshJump(way),
            },
            questions,
            CancellationToken.None
        );

        Assert.Equal(
            [new SshWeakness(SshAlgorithmKind.LoginSignature, "ssh-rsa")],
            Assert.Single(questions.Protections).Weak
        );
        Assert.Empty(connection.Protection.Weak);
    }

    /// <summary>The destination gets the agent, and the jump host does not.</summary>
    [Fact]
    public async Task The_agent_is_forwarded_to_the_destination_alone()
    {
        await ForwardingTests.SkipWhereItCannotRunAsync();
        await using var jump = await OpenSshHost.StartAsync(Folder.File("jump"), "LogLevel DEBUG1");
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
        var target = Behind(jump, host);
        await using var connection = await Connector.ConnectAsync(
            target with
            {
                AgentForwarding = new SshAgentForwarding { KeyFile = key },
                Route = new SshJump(
                    ((SshJump)target.Route!).Host with
                    {
                        AgentForwarding = new SshAgentForwarding(),
                    }
                ),
            },
            questions,
            CancellationToken.None
        );

        var signature = await connection.RunAsync(
            $"echo text | ssh-keygen -Y sign -n mock -f '{key}.pub' 2>&1"
        );

        Assert.Contains("BEGIN SSH SIGNATURE", signature);
        Assert.Equal(new SshDataSigning("mock"), Assert.Single(questions.AgentUses).Purpose);
        Assert.Contains(jump.Lines, line =>
            line.Contains("direct-tcpip", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(jump.Lines, line =>
            line.Contains("auth-agent", StringComparison.Ordinal)
        );
    }

    private SshTarget Behind(OpenSshHost jump, OpenSshHost host) =>
        host.Target(KnownHosts, new SshKeyFileCredential(host.KeyFile)) with
        {
            Route = new SshJump(
                jump.Target(Folder.File("jump_hosts"), new SshKeyFileCredential(jump.KeyFile))
            ),
        };
}
