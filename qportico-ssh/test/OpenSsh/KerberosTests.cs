using System.Net.Security;
using System.Security.Principal;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Kerberos;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Tests.Client;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>
/// The system's Kerberos with a real realm and the system's <c>sshd</c>. <c>kerberos/run.sh</c> starts them in a
/// container. Anywhere else the tests skip, because they would use the user's tickets.
/// </summary>
public sealed class KerberosTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly TestLog _log = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_ticket_logs_in_without_a_question()
    {
        await using var host = await StartAsync();

        using var login = await ConnectAsync(host, "host.mock.test", new SshKerberosCredential());

        Assert.DoesNotContain(_log.Lines, IsNotUsed);
    }

    /// <summary>The library takes the name from the resolver, as it would from a forged answer.</summary>
    [Fact]
    public async Task A_name_the_resolver_changes_gets_no_token()
    {
        await using var host = await StartAsync();

        await RefuseAsync(host, "alias.mock.test");

        Assert.Contains(_log.Lines, line =>
            line.Contains(
                "The ticket is for host/real.mock.test and not for host/alias.mock.test",
                StringComparison.Ordinal
            )
        );
    }

    [Fact]
    public async Task A_host_without_a_service_in_the_realm_costs_nothing()
    {
        await using var host = await StartAsync();

        await RefuseAsync(host, "none.mock.test");

        Assert.Contains(_log.Lines, line =>
            line.Contains("There is no ticket for host/none.mock.test", StringComparison.Ordinal)
        );
    }

    /// <summary>
    /// The next method must get the answers to its own requests.
    /// </summary>
    [Fact]
    public async Task After_a_ticket_the_host_cannot_read_a_key_logs_in()
    {
        await using var host = await StartAsync();

        using var login = await ConnectAsync(
            host,
            "wrong.mock.test",
            new SshKerberosCredential(),
            new SshKeyFileCredential(host.KeyFile)
        );

        Assert.DoesNotContain(_log.Lines, IsNotUsed);
    }

    /// <summary>The ticket can be forwarded, so only our settings keep the credentials here.</summary>
    [Fact]
    public void The_host_can_check_the_code_and_gets_no_credentials()
    {
        SkipWithoutRealm();
        var message = "mock message"u8.ToArray();
        using var context = new SystemKerberos().Open("host.mock.test");
        using var host = new NegotiateAuthentication(
            new NegotiateAuthenticationServerOptions { Package = "Kerberos" }
        );

        var answer = host.GetOutgoingBlob(context.Token.Span, out var status);

        Assert.Equal(NegotiateAuthenticationStatusCode.Completed, status);
        Assert.Equal("tester@MOCK.TEST", host.RemoteIdentity.Name);
        Assert.NotEqual(TokenImpersonationLevel.Delegation, host.ImpersonationLevel);
        using var mic = context.Finish(answer, message);
        Assert.True(host.VerifyIntegrityCheck(message, mic.Span));
        message[0] ^= 1;
        Assert.False(host.VerifyIntegrityCheck(message, mic.Span));
    }

    /// <summary>Each message comes from the host, and goes to the system's library.</summary>
    [Fact]
    public void A_damaged_token_of_the_host_gives_no_code()
    {
        SkipWithoutRealm();
        byte[] answer = [];
        var mutator = new Mutator(Mutator.Seed, [Answer()]);
        for (var i = 0; i < _damaged; i++)
        {
            answer = mutator.Next();
            using var context = new SystemKerberos().Open("host.mock.test");
            Assert.Throws<IOException>(() => context.Finish(answer, [1]));
        }
        Assert.Throws<IOException>(() =>
        {
            using var context = new SystemKerberos().Open("host.mock.test");
            context.Finish([], [1]);
        });
        // One for another login of the same user, at the same host.
        using var other = new SystemKerberos().Open("host.mock.test");
        answer = Answer();
        Assert.Throws<IOException>(() => other.Finish(answer, [1]));
    }

    private const int _damaged = 1_000;

    /// <summary>Plays the host for one login.</summary>
    private static byte[] Answer()
    {
        using var context = new SystemKerberos().Open("host.mock.test");
        using var host = new NegotiateAuthentication(
            new NegotiateAuthenticationServerOptions { Package = "Kerberos" }
        );
        var answer = host.GetOutgoingBlob(context.Token.Span, out var status);
        Assert.Equal(NegotiateAuthenticationStatusCode.Completed, status);
        return answer!;
    }

    private static bool IsNotUsed(string line) =>
        line.StartsWith("Kerberos is not used", StringComparison.Ordinal);

    private static void SkipWithoutRealm() =>
        Assert.SkipWhen(
            Environment.GetEnvironmentVariable("QPORTICO_TEST_REALM") is null,
            "Only kerberos/run.sh has a realm for the tests."
        );

    private async Task<OpenSshHost> StartAsync()
    {
        SkipWithoutRealm();
        OpenSshHost.SkipWhereMissing();
        return await OpenSshHost.StartAsync(_folder.File("host"), "GSSAPIAuthentication yes");
    }

    private async Task RefuseAsync(OpenSshHost host, string name)
    {
        var e = await Assert.ThrowsAsync<SshException>(() =>
            ConnectAsync(host, name, new SshKerberosCredential())
        );
        Assert.Equal(SshFailure.LoginRefused, e.Failure);
    }

    private async Task<OpenLogin> ConnectAsync(
        OpenSshHost host,
        string name,
        params SshCredential[] credentials
    )
    {
        await using var workers = new TestWorkers(_log);
        var target = new SshTarget(name, Environment.UserName, host.Port)
        {
            Credentials = credentials,
            KnownHosts = [_folder.File("known_hosts")],
            Timeout = TestSettings.Bound,
        };
        var questions = new Questions
        {
            Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            Passphrases = [OpenSshHost.Passphrase],
        };
        return await new LoginAttempt(target, questions, new LoginParts(workers.Workers, _log))
            .RunAsync(CancellationToken.None)
            .Bounded();
    }
}
