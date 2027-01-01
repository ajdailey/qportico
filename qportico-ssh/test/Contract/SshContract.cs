using QPortico.Core.Concurrency;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Contract;

/// <summary>
/// What the tests of <see cref="ISshConnector"/> share. They use only the interface, so they run
/// against any implementation.
/// </summary>
public abstract class SshContract : IAsyncDisposable
{
    private readonly Workers _workers = new(new TestLog());
    private readonly Subject _subject;

    private protected SshContract(Subject subject)
    {
        _subject = subject;
        Connector = subject.Create(_workers);
    }

    private protected ISshConnector Connector { get; }

    private protected TemporaryFolder Folder { get; } = new();

    private protected string KnownHosts => Folder.File("known_hosts");

    public async ValueTask DisposeAsync()
    {
        // Deleted last, and also when a check fails here.
        using var folder = Folder;
        GC.SuppressFinalize(this);
        Assert.Empty(await _workers.CloseAsync(TestSettings.Bound));
        _workers.Dispose();
    }

    /// <summary>Starts a server. The test skips where it shares no cipher with the client.</summary>
    private protected ManagedHost CreateHost(HostBehavior? behavior = null) =>
        new(behavior, _subject.Ciphers);

    /// <summary>Marks the host as known, so that a test is not about its key.</summary>
    private protected SshTarget Target(ManagedHost host, params SshCredential[] credentials)
    {
        File.WriteAllText(KnownHosts, host.KnownHostsLine + "\n");
        return new SshTarget("127.0.0.1", "someone", host.Port)
        {
            Credentials = credentials,
            KnownHosts = [KnownHosts],
            Timeout = TestSettings.Bound,
        };
    }

    private protected Task<ISshConnection> ConnectAsync(
        ManagedHost host,
        SshTunnelLimits? tunnels = null
    ) =>
        Connector.ConnectAsync(
            Target(host, new SshPasswordCredential()) with
            {
                Tunnels = tunnels ?? new(),
            },
            new Questions { Passwords = ["right"] },
            CancellationToken.None
        );

    /// <summary>Checks that every secret the user gave was disposed.</summary>
    private protected static void CheckCleared(Questions questions, int given)
    {
        Assert.Equal(given, questions.Given.Count);
        Assert.All(questions.Given, secret =>
            Assert.Throws<ObjectDisposedException>(() => secret.Span.Length)
        );
    }

    /// <summary>Connects, expects a failure and returns it.</summary>
    private protected async Task<SshException> FailAsync(
        SshTarget target,
        Questions questions,
        SshFailure failure
    )
    {
        var e = await Assert.ThrowsAsync<SshException>(async () =>
        {
            await using var connection = await Connector.ConnectAsync(
                target,
                questions,
                CancellationToken.None
            );
        });
        Assert.True(e.Failure == failure, e.ToString());
        return e;
    }
}
